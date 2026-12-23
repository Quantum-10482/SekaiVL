using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Optional remote control for AI agents and scripts, the same in every ReSekai app. Plain HTTP first: <c>GET /help</c>
	/// is the whole manual (one sentence with its address and the token sets up any agent), <c>/api/&lt;tool&gt;</c> takes
	/// JSON and answers JSON. The same tools are also served as MCP (Streamable HTTP) on <c>/mcp</c>.
	/// Off unless switched on in the settings or started with <c>-remote [port]</c>; everything but the manual needs the
	/// token, which only unlocks this program (no commands, no files outside its own folders).
	/// This file is the transport. Each app adds, in its own part of this partial class: <c>Tools()</c> (its tool list),
	/// <c>AgentName</c> and <c>McpInstructions</c>, and its manual as Resources/resekai/remote_help.md. The player tools
	/// SekaiVL and SekaiMV share are in ReSekai.Player/ReSekaiPlayerRemote.cs.
	/// </summary>
	public sealed partial class ReSekaiRemote : MonoBehaviour
	{
		public static int DefaultPort => ReSekaiApp.RemotePort;
		private const string PrefToken = "REMOTE_TOKEN";
		private const string PrefLan = "REMOTE_LAN";
		private const int MaxHeader = 16 * 1024;
		private const int MaxBody = 4 * 1024 * 1024;
		private const int CallTimeoutSec = 120;
		private const int MaxBatch = 200;
		private const int MaxImages = 64;
		private const string JsonType = "application/json; charset=utf-8";
		private const string MarkdownType = "text/markdown; charset=utf-8";
		private static readonly string[] ProtocolVersions = { "2025-06-18", "2025-03-26" };

		private static ReSekaiRemote instance;
		private static TcpListener listener;
		private static volatile string token = string.Empty;
		private static readonly ConcurrentQueue<Call> calls = new ConcurrentQueue<Call>();
		private static readonly object authLock = new object();
		/// <summary>Wrong tokens per LAN address. Loopback is never locked: a 16+ character token cannot be guessed, and a lock only shut out the owner.</summary>
		private static readonly Dictionary<IPAddress, (int failures, DateTime lockedUntil)> authFailures = new Dictionary<IPAddress, (int, DateTime)>();
		private static List<Tool> tools;
		private static string appVersion = string.Empty;
		private static List<string> urls = new List<string>();
		private static string helpTemplate;
		private static readonly object imageLock = new object();
		private static readonly Dictionary<string, byte[]> images = new Dictionary<string, byte[]>();
		private static readonly Queue<string> imageOrder = new Queue<string>();
		private static int imageCounter;

		private Call current;

		public static bool IsRunning => listener != null;
		public static int Port { get; private set; } = DefaultPort;
		public static bool Lan { get; private set; }
		public static string Token => token;
		public static string LastError { get; private set; } = string.Empty;

		public static bool LanPreference
		{
			get => PlayerPrefs.GetInt(PrefLan, 0) != 0;
			set => PlayerPrefs.SetInt(PrefLan, value ? 1 : 0);
		}

		// ------------------------------------------------------------------ start / stop

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void StartFromCommandLine()
		{
			string[] args = CommandLine();
			int i = Array.IndexOf(args, "-remote");
			if (i < 0) return;
			int port = DefaultPort;
			if (i + 1 < args.Length && int.TryParse(args[i + 1], out int p) && p > 0 && p < 65536) port = p;
			int t = Array.IndexOf(args, "-remote-token");
			string given = t >= 0 && t + 1 < args.Length ? args[t + 1] : null;
			Start(port, given, Array.IndexOf(args, "-remote-lan") >= 0);
		}

		/// <summary>Main thread only. A given token must have at least 16 characters; otherwise the saved one is used.</summary>
		public static bool Start(int port, string givenToken, bool lan)
		{
			Stop();
			if (!string.IsNullOrEmpty(givenToken) && givenToken.Length < 16)
			{
				LastError = "令牌至少 16 个字符";
				return false;
			}
			token = !string.IsNullOrEmpty(givenToken) ? givenToken : SavedToken();
			if (ReSekaiWeb.Active)
			{
				LastError = "网页版不能开远程控制";
				return false;
			}
			try
			{
				var l = new TcpListener(lan ? IPAddress.Any : IPAddress.Loopback, port);
				l.Start();
				listener = l;
			}
			catch (Exception ex)
			{
				LastError = $"端口 {port} 无法使用：{ex.Message}";
				return false;
			}
			Port = port;
			Lan = lan;
			LastError = string.Empty;
			appVersion = Application.version;
			urls = FindUrls();
			if (helpTemplate == null) helpTemplate = Resources.Load<TextAsset>("resekai/remote_help")?.text ?? "说明文件缺失（Resources/resekai/remote_help.md）。工具列表见 GET /tools。";
			if (instance == null)
			{
				var go = new GameObject("ReSekaiRemote");
				DontDestroyOnLoad(go);
				instance = go.AddComponent<ReSekaiRemote>();
				OnCreated(go);
			}
			new Thread(AcceptLoop) { IsBackground = true, Name = "ReSekaiRemote" }.Start(listener);
			Debug.Log($"[ReSekaiRemote] listening on {(lan ? "all addresses" : "127.0.0.1")}:{port}");
			return true;
		}

		/// <summary>The accept thread sits in a blocking call the IL2CPP shutdown waits on for ever: close the socket first.</summary>
		private void OnApplicationQuit() => Stop();

		public static void Stop()
		{
			TcpListener l = listener;
			listener = null;
			try
			{
				l?.Stop();
			}
			catch (SocketException)
			{
			}
		}

		public static void NewToken()
		{
			PlayerPrefs.SetString(PrefToken, RandomToken());
			PlayerPrefs.Save();
			if (IsRunning) token = PlayerPrefs.GetString(PrefToken);
		}

		private static string SavedToken()
		{
			string saved = PlayerPrefs.GetString(PrefToken, string.Empty);
			if (saved.Length >= 16) return saved;
			NewToken();
			return PlayerPrefs.GetString(PrefToken);
		}

		private static string RandomToken()
		{
			var bytes = new byte[16];
			using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
			return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
		}

		/// <summary>Base addresses (http://host:port), this machine first.</summary>
		public static IReadOnlyList<string> Urls => urls;

		/// <summary>
		/// The one sentence to paste into any agent: where the manual is and the token. The token can be shown in
		/// plain text; it only unlocks this player.
		/// </summary>
		public static string AgentPrompt()
		{
			string baseUrl = urls.Count > 0 ? urls[urls.Count - 1] : $"http://127.0.0.1:{Port}";
			return $"请通过 HTTP 远程控制我电脑上的 {AgentName}：先用 GET 打开 {baseUrl}/help?token={token} 读完整说明，再按说明调用 {baseUrl}/api/ 下的接口（令牌：{token}）。";
		}

		private static List<string> FindUrls()
		{
			var hosts = new List<string> { "127.0.0.1" };
			if (Lan)
			{
				try
				{
					foreach (NetworkInterface ni in NetworkInterface.GetAllNetworkInterfaces())
					{
						if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
						foreach (UnicastIPAddressInformation address in ni.GetIPProperties().UnicastAddresses)
						{
							if (address.Address.AddressFamily == AddressFamily.InterNetwork) hosts.Add(address.Address.ToString());
						}
					}
				}
				catch (Exception)
				{
					// Not every platform lists its interfaces; the loopback address still works with port forwarding.
				}
			}
			return hosts.Distinct().Select(h => $"http://{h}:{Port}").ToList();
		}

		internal static string[] CommandLine()
		{
#if UNITY_ANDROID && !UNITY_EDITOR
			// adb shell am start -n <package>/com.unity3d.player.UnityPlayerActivity -e unity "-remote"
			try
			{
				using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
				using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
				using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
				{
					string extra = intent.Call<string>("getStringExtra", "unity");
					return string.IsNullOrEmpty(extra) ? new string[0] : extra.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
				}
			}
			catch (Exception)
			{
				return new string[0];
			}
#else
			return Environment.GetCommandLineArgs();
#endif
		}

		// ------------------------------------------------------------------ HTTP (worker threads)

		private static void AcceptLoop(object state)
		{
			var l = (TcpListener)state;
			while (true)
			{
				TcpClient client;
				try
				{
					client = l.AcceptTcpClient();
				}
				catch (Exception)
				{
					return;
				}
				ThreadPool.QueueUserWorkItem(_ => Serve(client));
			}
		}

		private static void Serve(TcpClient client)
		{
			using (client)
			{
				try
				{
					client.ReceiveTimeout = 15000;
					client.SendTimeout = 15000;
					NetworkStream stream = client.GetStream();
					if (!ReadRequest(stream, out string method, out string path, out Dictionary<string, string> headers, out byte[] body))
					{
						Respond(stream, 400, null, null);
						return;
					}
					IPAddress from = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
					int status = Handle(method, path, headers, body, from, out byte[] reply, out string type);
					Respond(stream, status, reply, type);
				}
				catch (Exception)
				{
					// The client went away; nothing to report to.
				}
			}
		}

		private static bool ReadRequest(Stream stream, out string method, out string path, out Dictionary<string, string> headers, out byte[] body)
		{
			method = path = null;
			headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			body = null;
			var buffer = new byte[MaxHeader];
			int filled = 0, headerEnd = -1;
			while (headerEnd < 0)
			{
				if (filled == buffer.Length) return false;
				int n = stream.Read(buffer, filled, buffer.Length - filled);
				if (n <= 0) return false;
				filled += n;
				for (int i = Math.Max(0, filled - n - 3); i + 3 < filled; i++)
				{
					if (buffer[i] == '\r' && buffer[i + 1] == '\n' && buffer[i + 2] == '\r' && buffer[i + 3] == '\n')
					{
						headerEnd = i;
						break;
					}
				}
			}
			string[] lines = Encoding.ASCII.GetString(buffer, 0, headerEnd).Split(new[] { "\r\n" }, StringSplitOptions.None);
			string[] first = lines[0].Split(' ');
			if (first.Length < 2) return false;
			method = first[0];
			path = first[1];
			for (int i = 1; i < lines.Length; i++)
			{
				int colon = lines[i].IndexOf(':');
				if (colon > 0) headers[lines[i].Substring(0, colon).Trim()] = lines[i].Substring(colon + 1).Trim();
			}
			int length = 0;
			if (headers.TryGetValue("Content-Length", out string text) && (!int.TryParse(text, out length) || length < 0 || length > MaxBody)) return false;
			body = new byte[length];
			int have = Math.Min(length, filled - headerEnd - 4);
			Array.Copy(buffer, headerEnd + 4, body, 0, have);
			while (have < length)
			{
				int n = stream.Read(body, have, length - have);
				if (n <= 0) return false;
				have += n;
			}
			return true;
		}

		private static void Respond(Stream stream, int status, byte[] body, string type)
		{
			string reason = status == 200 ? "OK" : status == 202 ? "Accepted" : status == 401 ? "Unauthorized" : status == 403 ? "Forbidden"
				: status == 404 ? "Not Found" : status == 405 ? "Method Not Allowed" : status == 409 ? "Conflict" : status == 429 ? "Too Many Requests"
				: status == 500 ? "Internal Server Error" : status == 504 ? "Gateway Timeout" : "Bad Request";
			var header = new StringBuilder();
			header.Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n");
			if (body != null) header.Append("Content-Type: ").Append(type ?? JsonType).Append("\r\n");
			if (status == 405) header.Append("Allow: GET, POST\r\n");
			header.Append("Content-Length: ").Append(body?.Length ?? 0).Append("\r\nConnection: close\r\n\r\n");
			byte[] head = Encoding.ASCII.GetBytes(header.ToString());
			stream.Write(head, 0, head.Length);
			if (body != null) stream.Write(body, 0, body.Length);
		}

		private static int Handle(string method, string path, Dictionary<string, string> headers, byte[] body, IPAddress from, out byte[] reply, out string type)
		{
			reply = null;
			type = JsonType;
			int mark = path.IndexOf('?');
			string route = (mark >= 0 ? path.Substring(0, mark) : path).TrimEnd('/');
			Dictionary<string, string> query = ParseQuery(mark >= 0 ? path.Substring(mark + 1) : string.Empty);
			headers.TryGetValue("Host", out string host);
			string baseUrl = "http://" + (string.IsNullOrEmpty(host) ? $"127.0.0.1:{Port}" : host);
			if (method == "GET" && (route == string.Empty || route == "/help"))
			{
				// The manual needs no token: it tells any agent how to connect. With the right token it fills it into the examples.
				bool known = query.TryGetValue("token", out string given) && TokenEquals(given);
				reply = Encoding.UTF8.GetBytes(HelpText(baseUrl, known ? token : null));
				type = MarkdownType;
				return 200;
			}
			if (method == "GET" && route == "/tools")
			{
				reply = Json(new JObject { ["tools"] = ToolList() });
				return 200;
			}
			bool api = route.StartsWith("/api/", StringComparison.Ordinal);
			bool file = route.StartsWith("/files/", StringComparison.Ordinal);
			if (!api && !file && route != "/mcp")
			{
				reply = Json(HttpError("没有这个地址；说明见 GET /help"));
				return 404;
			}
			// Web pages must not reach the player through the browser.
			if (headers.TryGetValue("Origin", out string origin) && !origin.StartsWith("http://127.0.0.1", StringComparison.Ordinal)
				&& !origin.StartsWith("http://localhost", StringComparison.Ordinal)) return 403;
			if (!Authorize(headers, query, from))
			{
				reply = Json(HttpError("令牌不对或没给：加请求头 Authorization: Bearer <令牌>，或在地址后加 ?token=<令牌>"));
				return 401;
			}
			if (file) return ServeImage(method, route.Substring("/files/".Length), out reply, out type);
			if (api) return HandleApi(method, route.Substring("/api/".Length), query, body, baseUrl, out reply);
			if (method != "POST") return 405;

			JObject request;
			try
			{
				request = JObject.Parse(Encoding.UTF8.GetString(body));
			}
			catch (Exception)
			{
				reply = Json(RpcError(null, -32700, "JSON 解析失败"));
				return 400;
			}
			JToken id = request["id"];
			if (id == null) return 202; // notification
			JObject parameters = request["params"] as JObject ?? new JObject();
			switch ((string)request["method"])
			{
				case "initialize":
					string asked = (string)parameters["protocolVersion"];
					reply = Json(RpcResult(id, new JObject
					{
						["protocolVersion"] = ProtocolVersions.Contains(asked) ? asked : ProtocolVersions[0],
						["capabilities"] = new JObject { ["tools"] = new JObject() },
						["serverInfo"] = new JObject { ["name"] = ReSekaiApp.Product.ToLowerInvariant(), ["version"] = appVersion },
						["instructions"] = McpInstructions
					}));
					return 200;
				case "ping":
					reply = Json(RpcResult(id, new JObject()));
					return 200;
				case "tools/list":
					reply = Json(RpcResult(id, new JObject
					{
						["tools"] = new JArray(Tools().Select(t => new JObject { ["name"] = t.Name, ["description"] = t.Description, ["inputSchema"] = t.Schema }))
					}));
					return 200;
				case "tools/call":
					Tool tool = Tools().FirstOrDefault(t => t.Name == (string)parameters["name"]);
					if (tool == null)
					{
						reply = Json(RpcError(id, -32602, "没有这个工具：" + parameters["name"]));
						return 200;
					}
					Call call = RunCall(tool, parameters["arguments"] as JObject ?? new JObject(), true);
					reply = Json(RpcResult(id, new JObject { ["content"] = call.Content, ["isError"] = call.IsError }));
					return 200;
				default:
					reply = Json(RpcError(id, -32601, "不支持：" + request["method"]));
					return 200;
			}
		}

		/// <summary>
		/// Token from the Authorization header or <c>?token=</c>. In LAN mode an address with 5 wrong tokens in a row
		/// waits a minute; only that address, so nobody on the network can lock the owner out. Connections from this
		/// machine are never locked.
		/// </summary>
		private static bool Authorize(Dictionary<string, string> headers, Dictionary<string, string> query, IPAddress from)
		{
			if (from != null && from.IsIPv4MappedToIPv6) from = from.MapToIPv4();
			bool limited = from != null && !IPAddress.IsLoopback(from);
			lock (authLock)
			{
				DateTime now = DateTime.UtcNow;
				(int failures, DateTime lockedUntil) state = default;
				if (limited && authFailures.TryGetValue(from, out state) && now < state.lockedUntil) return false;
				string given = null;
				if (headers.TryGetValue("Authorization", out string header) && header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) given = header.Substring(7).Trim();
				else if (query.TryGetValue("token", out string fromQuery)) given = fromQuery;
				if (TokenEquals(given))
				{
					if (limited) authFailures.Remove(from);
					return true;
				}
				if (!limited) return false;
				if (authFailures.Count > 256) authFailures.Clear();
				authFailures[from] = state.failures + 1 >= 5 ? (0, now.AddMinutes(1)) : (state.failures + 1, default(DateTime));
				return false;
			}
		}

		/// <summary>Constant-time comparison with the current token.</summary>
		private static bool TokenEquals(string given)
		{
			string expected = token;
			if (string.IsNullOrEmpty(given) || expected.Length < 16) return false;
			byte[] a = Encoding.UTF8.GetBytes(given);
			byte[] b = Encoding.UTF8.GetBytes(expected);
			int diff = a.Length ^ b.Length;
			for (int i = 0; i < a.Length && i < b.Length; i++) diff |= a[i] ^ b[i];
			return diff == 0;
		}

		// ------------------------------------------------------------------ plain HTTP API

		/// <summary>Arguments from the query string (minus the token), then the JSON body on top.</summary>
		private static int HandleApi(string method, string name, Dictionary<string, string> query, byte[] body, string baseUrl, out byte[] reply)
		{
			reply = null;
			if (method != "GET" && method != "POST") return 405;
			var args = new JObject();
			foreach (KeyValuePair<string, string> pair in query)
			{
				if (pair.Key != "token") args[pair.Key] = QueryValue(pair.Value);
			}
			string text = method == "POST" && body != null ? Encoding.UTF8.GetString(body).Trim() : string.Empty;
			if (text.Length > 0)
			{
				JToken parsed;
				try
				{
					parsed = JToken.Parse(text);
				}
				catch (Exception)
				{
					reply = Json(HttpError("请求体不是合法的 JSON"));
					return 400;
				}
				if (!(parsed is JObject fields))
				{
					reply = Json(HttpError("请求体要是 JSON 对象，例如 {\"time\":12.5}"));
					return 400;
				}
				foreach (JProperty field in fields.Properties()) args[field.Name] = field.Value;
			}
			if (name == "batch") return RunBatch(args, baseUrl, out reply);
			Tool tool = Tools().FirstOrDefault(t => t.Name == name);
			if (tool == null)
			{
				reply = Json(HttpError($"没有这个工具：{name}。可用：{string.Join("、", Tools().Select(t => t.Name))}、batch；说明见 GET /help"));
				return 404;
			}
			Call call = RunCall(tool, args, false);
			reply = Json(CallReply(call, baseUrl));
			return call.IsError ? call.Status : 200;
		}

		private static int RunBatch(JObject args, string baseUrl, out byte[] reply)
		{
			if (!(args["calls"] is JArray list) || list.Count == 0)
			{
				reply = Json(HttpError("batch 需要 calls：[{\"tool\":\"工具名\",\"args\":{…}}, …]"));
				return 400;
			}
			if (list.Count > MaxBatch)
			{
				reply = Json(HttpError($"batch 一次最多 {MaxBatch} 个调用"));
				return 400;
			}
			bool stopOnError = args["stop_on_error"]?.Type != JTokenType.Boolean || (bool)args["stop_on_error"];
			var results = new JArray();
			bool allOk = true;
			foreach (JToken item in list)
			{
				string name = (item as JObject)?["tool"]?.ToString();
				Tool tool = Tools().FirstOrDefault(t => t.Name == name);
				JObject result = tool == null
					? new JObject { ["ok"] = false, ["tool"] = name, ["error"] = "没有这个工具" }
					: CallReply(RunCall(tool, item["args"] as JObject ?? new JObject(), false), baseUrl);
				results.Add(result);
				if (!(bool)result["ok"])
				{
					allOk = false;
					if (stopOnError) break;
				}
			}
			reply = Json(new JObject { ["ok"] = allOk, ["done"] = results.Count, ["total"] = list.Count, ["results"] = results });
			return 200;
		}

		/// <summary>Hands the call to the main thread and waits for it.</summary>
		private static Call RunCall(Tool tool, JObject args, bool forMcp)
		{
			var call = new Call(tool, args, forMcp);
			calls.Enqueue(call);
			if (!call.Finished.Wait(TimeSpan.FromSeconds(CallTimeoutSec)))
			{
				call.Abandoned = true;
				call.Fail("超时：程序可能在后台或卡住了", 504);
			}
			return call;
		}

		private static JObject CallReply(Call call, string baseUrl)
		{
			var o = new JObject { ["ok"] = !call.IsError, ["tool"] = call.Tool.Name };
			if (call.IsError)
			{
				o["error"] = call.Error;
				return o;
			}
			if (call.Result != null) o["result"] = call.Result;
			if (call.Messages.Count > 0) o["message"] = string.Join("\n", call.Messages);
			// The token is in the address so that agents which can only open a URL can fetch the picture.
			if (call.Images.Count > 0) o["image"] = $"{baseUrl}/files/{call.Images[0]}?token={Uri.EscapeDataString(token)}";
			if (call.Images.Count > 1) o["images"] = new JArray(call.Images.Select(i => $"{baseUrl}/files/{i}?token={Uri.EscapeDataString(token)}"));
			return o;
		}

		private static string StoreImage(byte[] data, string extension)
		{
			lock (imageLock)
			{
				string name = $"shot-{++imageCounter:D5}.{extension}";
				images[name] = data;
				imageOrder.Enqueue(name);
				while (imageOrder.Count > MaxImages) images.Remove(imageOrder.Dequeue());
				return name;
			}
		}

		private static int ServeImage(string method, string name, out byte[] reply, out string type)
		{
			type = JsonType;
			reply = null;
			if (method != "GET") return 405;
			lock (imageLock)
			{
				images.TryGetValue(name, out reply);
			}
			if (reply == null)
			{
				reply = Json(HttpError($"图片不存在或已过期（只保留最近 {MaxImages} 张），重新截图"));
				return 404;
			}
			type = name.EndsWith(".png", StringComparison.Ordinal) ? "image/png" : "image/jpeg";
			return 200;
		}

		private static Dictionary<string, string> ParseQuery(string query)
		{
			var result = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (string pair in query.Split('&'))
			{
				if (pair.Length == 0) continue;
				int eq = pair.IndexOf('=');
				string key = Uri.UnescapeDataString((eq >= 0 ? pair.Substring(0, eq) : pair).Replace('+', ' '));
				result[key] = eq >= 0 ? Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' ')) : string.Empty;
			}
			return result;
		}

		/// <summary>Numbers, true/false/null, [arrays] and {objects} as JSON; anything else as text.</summary>
		private static JToken QueryValue(string text)
		{
			string t = text.Trim();
			if (t.Length > 0 && (char.IsDigit(t[0]) || t[0] == '-' || t[0] == '[' || t[0] == '{' || t[0] == '"' || t == "true" || t == "false" || t == "null"))
			{
				try
				{
					return JToken.Parse(t);
				}
				catch (Exception)
				{
				}
			}
			return text;
		}

		private static JObject HttpError(string message) => new JObject { ["ok"] = false, ["error"] = message };

		private static JArray ToolList() =>
			new JArray(Tools().Select(t => new JObject { ["name"] = t.Name, ["description"] = t.Description, ["input_schema"] = t.Schema }));

		private static JObject RpcResult(JToken id, JToken result) => new JObject { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

		private static JObject RpcError(JToken id, int code, string message) => new JObject
		{
			["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JObject { ["code"] = code, ["message"] = message }
		};

		private static byte[] Json(JToken value) => Encoding.UTF8.GetBytes(value.ToString(Newtonsoft.Json.Formatting.None));

		// ------------------------------------------------------------------ main thread

		private sealed class Tool
		{
			public string Name;
			public string Description;
			public JObject Schema;
			public Func<ReSekaiRemote, Call, IEnumerator> Run;
		}

		private sealed class Call
		{
			public readonly Tool Tool;
			public readonly JObject Args;
			/// <summary>MCP clients get pictures inline (base64); HTTP clients get an address.</summary>
			public readonly bool ForMcp;
			public readonly JArray Content = new JArray();
			public readonly List<string> Messages = new List<string>();
			public readonly List<string> Images = new List<string>();
			public readonly ManualResetEventSlim Finished = new ManualResetEventSlim();
			public volatile bool Abandoned;
			public JToken Result;
			public bool IsError;
			public string Error;
			public int Status = 200;

			public Call(Tool tool, JObject args, bool forMcp)
			{
				Tool = tool;
				Args = args;
				ForMcp = forMcp;
			}

			public void Text(string text)
			{
				Messages.Add(text);
				Content.Add(new JObject { ["type"] = "text", ["text"] = text });
			}

			public void Json(JToken value)
			{
				Result = value;
				Content.Add(new JObject { ["type"] = "text", ["text"] = value.ToString(Newtonsoft.Json.Formatting.None) });
			}

			public void Image(byte[] data, bool png = false)
			{
				Images.Add(StoreImage(data, png ? "png" : "jpg"));
				if (ForMcp) Content.Add(new JObject { ["type"] = "image", ["data"] = Convert.ToBase64String(data), ["mimeType"] = png ? "image/png" : "image/jpeg" });
			}

			/// <param name="status">HTTP status for the plain API: 400 bad arguments, 409 wrong state, 504 timeout.</param>
			public void Fail(string message, int status)
			{
				lock (Content)
				{
					if (IsError) return;
					IsError = true;
					Error = message;
					Status = status;
					Content.Clear();
					Content.Add(new JObject { ["type"] = "text", ["text"] = message });
				}
			}
		}

		/// <summary>Reflection calls into the game wrap its exceptions.</summary>
		private static Exception Unwrap(Exception ex) => ex is System.Reflection.TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;

		/// <summary>Bad arguments 400, wrong state 409, missing file 404, timeout 504, anything else 500.</summary>
		private static int StatusFor(Exception ex) =>
			ex is ArgumentException || ex is FormatException || ex is InvalidCastException || ex is OverflowException ? 400
			: ex is FileNotFoundException ? 404
			: ex is InvalidOperationException ? 409
			: ex is TimeoutException ? 504
			: 500;

		/// <summary>True while a tool runs; the UI scan and gestures use it to tell the badge apart.</summary>
		public static bool Busy => instance != null && instance.current != null;

		/// <summary>The longest frame since the last status call that reported it (SekaiCP's status).</summary>
		private static float longestFrame;

		// What an app may add (partial methods it need not write): set up the remote's object, hide the badge
		// (SekaiCP while it captures the UI), clean up.
		static partial void OnCreated(GameObject go);
		static partial void HideBadge(ref bool hide);
		partial void OnDestroying();

		private void Update()
		{
			longestFrame = Mathf.Max(longestFrame, Time.unscaledDeltaTime);
			if (current != null) return;
			while (calls.TryDequeue(out Call call))
			{
				if (call.Abandoned) continue;
				current = call;
				StartCoroutine(Execute(call));
				break;
			}
		}

		private IEnumerator Execute(Call call)
		{
			IEnumerator steps = null;
			try
			{
				steps = call.Tool.Run(this, call);
			}
			catch (Exception ex)
			{
				Exception cause = Unwrap(ex);
				call.Fail(cause.Message, StatusFor(cause));
			}
			while (steps != null && !call.Abandoned)
			{
				object step;
				try
				{
					if (!steps.MoveNext()) break;
					step = steps.Current;
				}
				catch (Exception ex)
				{
					Exception cause = Unwrap(ex);
					if (cause.GetType().Namespace != "System" || cause is NullReferenceException || cause is MissingMemberException)
					{
						Debug.LogException(cause);
					}
					call.Fail(cause.Message, StatusFor(cause));
					break;
				}
				yield return step;
			}
			call.Finished.Set();
			current = null;
		}

		public const float BadgeHeight = 24f;

		private static int badgePlacedFrame = -10;

		private static string BadgeText => Busy ? "远程操作中" : "远程控制已开启";

		private static bool BadgeHidden
		{
			get
			{
				bool hide = !IsRunning;
				HideBadge(ref hide);
				return hide;
			}
		}

		/// <summary>How wide the mark that says the remote control is on is: 0 when there is none to show; the dot alone is a circle.</summary>
		public static float BadgeWidth(bool dotOnly = false)
		{
			if (BadgeHidden) return 0f;
			return dotOnly ? BadgeHeight : ReSekaiGui.Measure(BadgeText, 12) + 38f;
		}

		/// <summary>
		/// Draws that mark in the place a screen keeps for it (inside the screen's own Begin/End). A screen that keeps none
		/// gets it at the top centre.
		/// </summary>
		public static void DrawBadge(Rect rect)
		{
			badgePlacedFrame = Time.frameCount;
			if (Event.current.type == EventType.Repaint && !BadgeHidden) Badge(rect);
		}

		private static void Badge(Rect rect)
		{
			// Slate and almost opaque, as the player's bars: over a bright stage its words must not take the picture's colour.
			float radius = rect.height / 2f;
			ReSekaiGui.Round(rect, radius, new Color(ReSekaiGui.SlateDeep.r, ReSekaiGui.SlateDeep.g, ReSekaiGui.SlateDeep.b, 0.95f));
			ReSekaiGui.RoundOutline(rect, radius, 1.5f, ReSekaiGui.Alpha(ReSekaiGui.SlatePalette.Cut, 0.7f));
			if (rect.width < 60f)
			{
				ReSekaiGui.Dot(rect.center.x, rect.center.y, 3.5f, ReSekaiGui.SlatePalette.Cut);
				return;
			}
			ReSekaiGui.Dot(rect.x + 15f, rect.center.y, 3.5f, ReSekaiGui.SlatePalette.Cut);
			ReSekaiGui.Text(new Rect(rect.x + 25f, rect.y, rect.width - 30f, rect.height), BadgeText, 12, Color.white);
		}

		private void OnGUI()
		{
			// The start screen says it in its header; the player keeps a place for it in its top bar.
			if (Event.current.type != EventType.Repaint || BadgeHidden) return;
			if (Time.frameCount - ReSekaiLauncher.ShownFrame <= 1 || Time.frameCount - badgePlacedFrame <= 1) return;
			GUI.depth = -1000;
			ReSekaiGui.Begin();
			float width = BadgeWidth();
			Badge(new Rect(ReSekaiGui.Area.center.x - width / 2f, ReSekaiGui.Area.y + 4f, width, BadgeHeight));
			ReSekaiGui.End();
		}

		private void OnDestroy()
		{
			OnDestroying();
			if (instance == this) instance = null;
		}

		// ------------------------------------------------------------------ tool helpers

		private static JObject Schema(string properties, params string[] required)
		{
			var schema = new JObject { ["type"] = "object", ["properties"] = JObject.Parse(properties) };
			if (required.Length > 0)
			{
				schema["required"] = new JArray(required.Cast<object>().ToArray());
			}
			return schema;
		}

		private IEnumerator Help(Call c)
		{
			c.Text(HelpText($"http://127.0.0.1:{Port}", token));
			yield break;
		}

		/// <summary>The manual (Resources/resekai/remote_help.md) with this program's address and, when known, its token.</summary>
		private static string HelpText(string baseUrl, string knownToken) => (helpTemplate ?? string.Empty)
			.Replace("{{BASE}}", baseUrl).Replace("{{PORT}}", Port.ToString()).Replace("{{TOKEN}}", knownToken ?? "<令牌>").Replace("{{VERSION}}", appVersion);
	}
}
