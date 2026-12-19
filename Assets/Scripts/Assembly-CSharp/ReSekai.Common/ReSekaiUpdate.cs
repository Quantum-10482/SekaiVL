using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace ReSekai
{
	/// <summary>
	/// New releases of this app. Looks for one when a start screen opens, at most once a day and only while the user
	/// leaves it on: update.json of the CNB mirror (cnb.cool/MetaSekaiLab/&lt;product&gt;) and the latest release on GitHub
	/// (StarMoe-org/&lt;product&gt;). Plain GETs that carry nothing about the user; no answer means no notice, and the last
	/// answer is kept, so the notice also shows offline. <see cref="Start"/> downloads the release here, from whichever
	/// place answers, and checks its SHA-256; <see cref="Install"/> hands it to <see cref="ReSekaiInstaller"/>.
	/// </summary>
	public static class ReSekaiUpdate
	{
		public enum State
		{
			/// <summary>Not checked since the app started (what the last check found still counts).</summary>
			Idle,
			Checking,
			Failed,
			Done
		}

		/// <summary>Where the update itself is.</summary>
		public enum Step
		{
			None,
			Downloading,
			/// <summary>Checked and unpacked: <see cref="Install"/> can go.</summary>
			Ready,
			Installing,
			Failed
		}

		/// <summary>A release and its file for this system.</summary>
		private sealed class Release
		{
			public string Version;
			public string Page;
			public string File;
			public string Sha256;
			public long Size;
			public bool OnCnb, OnGitHub;
		}

		private const string GitHubOwner = "StarMoe-org";
		private const string CnbOwner = "MetaSekaiLab";
		private const string PrefAuto = "RESEKAI_UPDATE_AUTO";
		private const string PrefChecked = "RESEKAI_UPDATE_CHECKED";
		private const string PrefLatest = "RESEKAI_UPDATE_LATEST";
		private const string PrefPage = "RESEKAI_UPDATE_PAGE";
		private const long DaySeconds = 24 * 60 * 60;

		/// <summary>A download that gets less than this in <see cref="SpeedWindow"/> seconds goes on at the next place, if there is one.</summary>
		private const long SlowBytes = 600 * 1024;
		private const float SpeedWindow = 15f;

		public static State Current { get; private set; }

		public static Step Phase { get; private set; }

		/// <summary>0..1 of the download.</summary>
		public static float Progress { get; private set; }

		/// <summary>Why the update did not work; null when nothing went wrong.</summary>
		public static string Error { get; private set; }

		/// <summary>The release the last check found; null until one found a file for this system.</summary>
		private static Release release;

		private static string readyFile;
		private static CancellationTokenSource cts;

		/// <summary>Version of the newest release seen, e.g. 2.3.1; empty before the first answer.</summary>
		public static string Latest => PlayerPrefs.GetString(PrefLatest, string.Empty);

		/// <summary>That release's page, where the downloads are.</summary>
		public static string Page => PlayerPrefs.GetString(PrefPage, GitHubPage);

		private static string GitHubPage => $"https://github.com/{GitHubOwner}/{ReSekaiApp.Product}/releases/latest";

		private static string CnbRepo => $"https://cnb.cool/{CnbOwner}/{ReSekaiApp.Product}";

		/// <summary>The newest release seen is newer than this app.</summary>
		public static bool Newer => ReSekaiApp.Current.Open && Compare(Latest, Application.version) > 0;

		public static bool Busy => Phase == Step.Downloading || Phase == Step.Installing;

		/// <summary>Check by itself when a start screen opens (on by default).</summary>
		public static bool Auto
		{
			get => ReSekaiShared.Bool(ReSekaiShared.UpdateAuto, PlayerPrefs.GetInt(PrefAuto, 1) != 0);
			set
			{
				PlayerPrefs.SetInt(PrefAuto, value ? 1 : 0);
				PlayerPrefs.Save();
				ReSekaiShared.Follow(ReSekaiShared.UpdateAuto, value);
			}
		}

		// ------------------------------------------------------------------ looking for a release

		/// <summary>Checks when the user leaves it on and the last answer is a day old.</summary>
		public static void CheckIfDue()
		{
			// The page is always the published version.
			if (ReSekaiWeb.Active || !ReSekaiApp.Current.Open || Current != State.Idle) return;
			if (TestSource != null || TestNow)
			{
				Check().Forget();
				return;
			}
			long.TryParse(PlayerPrefs.GetString(PrefChecked, "0"), out long last);
			if (Auto && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - last >= DaySeconds) Check().Forget();
		}

		public static async UniTaskVoid Check()
		{
			if (!ReSekaiApp.Current.Open) return;
			await CheckAsync();
		}

		private static async UniTask CheckAsync()
		{
			if (Current == State.Checking)
			{
				await UniTask.WaitWhile(() => Current == State.Checking);
				return;
			}
			Current = State.Checking;
			try
			{
				Release found;
				if (TestSource != null)
				{
					found = await FromCnbAsync(TestSource + "/update.json");
				}
				else
				{
					UniTask<Release> github = FromGitHubAsync();
					Release cnb = await FromCnbAsync(CnbRepo + "/-/git/raw/main/update.json");
					// GitHub does not answer everywhere; with CNB's answer in hand it only gets a moment more.
					(bool answered, Release other) = await UniTask.WhenAny(github, UniTask.Delay(cnb != null ? 3000 : 12000, DelayType.Realtime));
					found = Merge(cnb, answered ? other : null);
				}
				if (found == null) throw new Exception("no source answered");
				release = found;
				PlayerPrefs.SetString(PrefLatest, found.Version);
				PlayerPrefs.SetString(PrefPage, found.Page);
				PlayerPrefs.SetString(PrefChecked, DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());
				PlayerPrefs.Save();
				Current = State.Done;
			}
			catch (Exception ex)
			{
				Debug.Log("[ReSekaiUpdate] check failed: " + ex.Message);
				Current = State.Failed;
			}
		}

		/// <summary>The newer of two answers; for the same release, both places. GitHub's checksum counts, the mirror is a copy.</summary>
		private static Release Merge(Release cnb, Release github)
		{
			if (cnb == null || github == null) return cnb ?? github;
			int newer = Compare(cnb.Version, github.Version);
			if (newer != 0) return newer > 0 ? cnb : github;
			cnb.OnGitHub = github.OnGitHub;
			if (github.Sha256 != null && github.Sha256 != cnb.Sha256)
			{
				if (cnb.Sha256 != null)
				{
					Debug.LogWarning("[ReSekaiUpdate] the mirror's file is not GitHub's");
					cnb.OnCnb = false;
				}
				cnb.Sha256 = github.Sha256;
				cnb.Size = github.Size;
			}
			return cnb;
		}

		/// <summary>{"version": "2.4.2", "files": [{"name": …, "size": …, "sha256": …}]}; null when it cannot be had.</summary>
		private static async UniTask<Release> FromCnbAsync(string url)
		{
			try
			{
				JObject o = await GetJsonAsync(url);
				var r = new Release { Version = (string)o["version"], Page = CnbRepo + "/-/releases", OnCnb = true };
				if (Parse(r.Version) == null) throw new Exception("no version");
				TakeFile(r, o["files"] as JArray, f => (string)f["sha256"]);
				return r;
			}
			catch (Exception ex)
			{
				Debug.Log("[ReSekaiUpdate] CNB: " + ex.Message);
				return null;
			}
		}

		private static async UniTask<Release> FromGitHubAsync()
		{
			try
			{
				JObject o = await GetJsonAsync($"https://api.github.com/repos/{GitHubOwner}/{ReSekaiApp.Product}/releases/latest");
				var r = new Release { Version = ((string)o["tag_name"] ?? string.Empty).TrimStart('v', 'V'), Page = (string)o["html_url"] ?? GitHubPage, OnGitHub = true };
				if (Parse(r.Version) == null) throw new Exception("no tag_name");
				TakeFile(r, o["assets"] as JArray, f =>
				{
					string digest = (string)f["digest"] ?? string.Empty;
					return digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest.Substring(7) : null;
				});
				return r;
			}
			catch (Exception ex)
			{
				Debug.Log("[ReSekaiUpdate] GitHub: " + ex.Message);
				return null;
			}
		}

		private static void TakeFile(Release r, JArray files, Func<JToken, string> sha256)
		{
			string name = ReSekaiInstaller.FileName(r.Version);
			JToken file = name == null ? null : files?.FirstOrDefault(f => (string)f["name"] == name);
			if (file == null) return;
			r.File = name;
			r.Size = (long?)file["size"] ?? 0L;
			r.Sha256 = sha256(file)?.ToLowerInvariant();
		}

		private static async UniTask<JObject> GetJsonAsync(string url)
		{
			using (UnityWebRequest req = UnityWebRequest.Get(url))
			{
				req.timeout = 10;
				req.SetRequestHeader("Accept", "application/json");
				req.SetRequestHeader("User-Agent", ReSekaiApp.Product + "/" + Application.version);
				try
				{
					await req.SendWebRequest();
				}
				catch (UnityWebRequestException)
				{
					// The result below says what went wrong.
				}
				if (req.result != UnityWebRequest.Result.Success) throw new Exception(req.error);
				return JObject.Parse(req.downloadHandler.text);
			}
		}

		// ------------------------------------------------------------------ getting it

		/// <summary>
		/// One tap: downloads the newest release (what is already there goes on), checks it and makes it ready. Where it
		/// cannot be installed from here, its page opens instead.
		/// </summary>
		public static async UniTaskVoid Start()
		{
			if (Busy || Phase == Step.Ready) return;
			Phase = Step.Downloading;
			Progress = 0f;
			Error = null;
			cts?.Dispose();
			cts = new CancellationTokenSource();
			CancellationToken ct = cts.Token;
			try
			{
				if (release == null || Compare(release.Version, Application.version) <= 0) await CheckAsync();
				ct.ThrowIfCancellationRequested();
				if (release == null) throw new Exception("连不上 CNB 和 GitHub，稍后再试");
				if (Compare(release.Version, Application.version) <= 0)
				{
					Phase = Step.None;
					return;
				}
				string not = release.File == null || string.IsNullOrEmpty(release.Sha256) ? "这个版本不能在程序里更新，已打开发布页" : ReSekaiInstaller.WhyNot();
				if (not != null)
				{
					Application.OpenURL(release.Page);
					throw new Exception(not);
				}
				string file = await DownloadAsync(release, ct);
				Progress = 1f;
				await ReSekaiInstaller.PrepareAsync(file, ct);
				readyFile = file;
				Phase = Step.Ready;
				Debug.Log("[ReSekaiUpdate] ready: " + file);
			}
			catch (OperationCanceledException)
			{
				Phase = Step.None;
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiUpdate] " + ex);
				Error = ex.Message;
				Phase = Step.Failed;
			}
		}

		public static void Cancel()
		{
			if (Phase == Step.Downloading) cts?.Cancel();
		}

		/// <summary>Installs what is ready: on Windows the app restarts as the new version, on Android the system asks.</summary>
		public static void Install()
		{
			if (Phase != Step.Ready) return;
			Error = null;
			Phase = Step.Installing;
			try
			{
				ReSekaiInstaller.Install(readyFile);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				Error = ex.Message;
				Phase = Step.Ready;
			}
		}

		/// <summary>Every frame of a start screen: what the system says about the install, and the test switch.</summary>
		public static void Tick()
		{
			if (TestNow && Phase == Step.None && Newer && Current == State.Done && Error == null) Start().Forget();
			if (TestNow && TestSource != null && Phase == Step.Ready && Error == null) Install();
			if (Phase != Step.Installing) return;
			string failed = ReSekaiInstaller.TakeFailure();
			if (failed == null) return;
			Error = failed;
			Phase = Step.Ready;
		}

		private static IEnumerable<string> Places(Release r)
		{
			string path = $"/releases/download/v{r.Version}/{r.File}";
			string github = $"https://github.com/{GitHubOwner}/{ReSekaiApp.Product}{path}";
			if (TestSource != null)
			{
				yield return TestSource + "/" + r.File;
				yield break;
			}
			if (r.OnCnb) yield return CnbRepo + "/-" + path;
			if (!r.OnGitHub) yield break;
			yield return github;
			yield return "https://ghfast.top/" + github;
			yield return "https://gh-proxy.com/" + github;
		}

		private static async UniTask<string> DownloadAsync(Release r, CancellationToken ct)
		{
			string folder = ReSekaiInstaller.Folder;
			Directory.CreateDirectory(folder);
			string file = Path.Combine(folder, r.File), part = file + ".part";
			foreach (string old in Directory.GetFiles(folder).Where(f => f != file && f != part)) ReSekaiCache.TryDelete(old);
			if (File.Exists(file))
			{
				if (await Sha256Async(file, ct) == r.Sha256) return file;
				File.Delete(file);
			}
			// First the places in order, each left when it is slow; then again with patience.
			List<string> places = Places(r).ToList();
			Exception last = null;
			for (int i = 0; i < places.Count * 2; i++)
			{
				string url = places[i % places.Count];
				try
				{
					await FetchAsync(url, part, r.Size, i >= places.Count || places.Count == 1, ct);
					if (await Sha256Async(part, ct) != r.Sha256)
					{
						File.Delete(part);
						throw new Exception("文件校验不对");
					}
					File.Move(part, file);
					return file;
				}
				catch (Exception ex) when (!(ex is OperationCanceledException))
				{
					last = ex;
					Debug.LogWarning($"[ReSekaiUpdate] {new Uri(url).Host}: {ex.Message}");
				}
			}
			throw new Exception("下载失败：" + (last != null ? last.Message : "没有下载地址"));
		}

		/// <summary>Downloads into <paramref name="part"/>, going on where it ends.</summary>
		private static async UniTask FetchAsync(string url, string part, long size, bool patient, CancellationToken ct)
		{
			long have = File.Exists(part) ? new FileInfo(part).Length : 0L;
			if (size > 0 && have == size) return;
			if (size > 0 && have > size)
			{
				File.Delete(part);
				have = 0L;
			}
			bool ok = false;
			try
			{
				using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET, new DownloadHandlerFile(part, have > 0L), null))
				{
					if (have > 0L) req.SetRequestHeader("Range", $"bytes={have}-");
					UnityWebRequestAsyncOperation op = req.SendWebRequest();
					float since = Time.realtimeSinceStartup;
					ulong then = 0;
					while (!op.isDone)
					{
						await UniTask.Delay(200, DelayType.Realtime);
						if (ct.IsCancellationRequested)
						{
							ok = IsPart(req, have);
							req.Abort();
							ct.ThrowIfCancellationRequested();
						}
						ulong now = req.downloadedBytes;
						if (size > 0) Progress = Mathf.Clamp01((float)((have + (double)now) / size));
						if (Time.realtimeSinceStartup - since < SpeedWindow) continue;
						if (now - then < (patient ? 1UL : (ulong)SlowBytes))
						{
							ok = IsPart(req, have);
							req.Abort();
							throw new Exception("下载太慢");
						}
						since = Time.realtimeSinceStartup;
						then = now;
					}
					ok = IsPart(req, have);
					if (!ok || req.result != UnityWebRequest.Result.Success) throw new Exception($"{req.responseCode} {req.error}");
				}
			}
			finally
			{
				// An error page, or the whole file after a piece of it: only what was there before is good.
				if (!ok) Truncate(part, have);
			}
		}

		/// <summary>What was written is the piece that was asked for (read it before Abort, which forgets the answer).</summary>
		private static bool IsPart(UnityWebRequest req, long have) =>
			req.responseCode == 206 || (have == 0L && (req.responseCode == 200 || req.result == UnityWebRequest.Result.Success));

		private static void Truncate(string path, long length)
		{
			try
			{
				if (!File.Exists(path)) return;
				if (length <= 0L)
				{
					File.Delete(path);
					return;
				}
				using (var s = new FileStream(path, FileMode.Open, FileAccess.Write))
				{
					if (s.Length > length) s.SetLength(length);
				}
			}
			catch (IOException ex)
			{
				Debug.LogWarning("[ReSekaiUpdate] " + ex.Message);
			}
		}

		private static UniTask<string> Sha256Async(string path, CancellationToken ct) => UniTask.RunOnThreadPool(() =>
		{
			using (var sha = SHA256.Create())
			using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
			{
				return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", string.Empty).ToLowerInvariant();
			}
		}, cancellationToken: ct);

		// ------------------------------------------------------------------ texts

		/// <summary>One line for the settings page.</summary>
		public static string Describe()
		{
			switch (Phase)
			{
			case Step.Downloading:
				return Progress >= 1f ? "下载好了，正在准备…" : Progress > 0f ? $"正在下载 {Latest}：{Mathf.FloorToInt(Progress * 100f)}%" : "正在连接…";
			case Step.Ready:
				return (Error != null ? Error + "。" : string.Empty) + (ReSekaiInstaller.Restarts ? $"{Latest} 下载好了，重启后就是新版本。" : $"{Latest} 下载好了，可以安装，数据保留。");
			case Step.Installing:
				return ReSekaiInstaller.Restarts ? "正在重启…" : "按系统的提示安装，装好后重新打开。";
			case Step.Failed:
				return "更新没成功：" + Error + "。";
			}
			if (Current == State.Checking) return "正在检查…";
			if (Newer) return $"有新版本 {Latest}。" + (Application.platform == RuntimePlatform.Android ? "直接覆盖安装，数据保留。" : string.Empty);
			if (Current == State.Failed) return "检查失败：连不上 CNB 和 GitHub，稍后再试。";
			return Latest.Length > 0 ? "已是最新版本。" : "还没有检查过。";
		}

		/// <summary>For the remote control's status.</summary>
		public static JObject ToJson() => new JObject
		{
			["current"] = Application.version, ["latest"] = Latest, ["newer"] = Newer, ["page"] = Page,
			["state"] = Current.ToString().ToLowerInvariant(), ["auto"] = Auto, ["step"] = Phase.ToString().ToLowerInvariant(),
			["progress"] = Math.Round(Progress, 3), ["error"] = Error
		};

		/// <summary>Compares dotted version numbers part by part (a missing part is 0); one that doesn't parse is older.</summary>
		public static int Compare(string a, string b)
		{
			int[] x = Parse(a), y = Parse(b);
			if (x == null || y == null) return x == null ? (y == null ? 0 : -1) : 1;
			for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
			{
				int d = (i < x.Length ? x[i] : 0).CompareTo(i < y.Length ? y[i] : 0);
				if (d != 0) return d;
			}
			return 0;
		}

		private static int[] Parse(string version)
		{
			if (string.IsNullOrEmpty(version)) return null;
			string[] parts = version.Split('.');
			var numbers = new int[parts.Length];
			for (int i = 0; i < parts.Length; i++)
			{
				if (!int.TryParse(parts[i], out numbers[i])) return null;
			}
			return numbers;
		}

		// ------------------------------------------------------------------ testing

		private static string testSource;

		/// <summary>-update-source &lt;address&gt;: a folder with update.json and the file, in place of the real releases; -update-now gets the release without a tap (and installs one of that folder).</summary>
		private static string TestSource
		{
			get
			{
				if (testSource == null)
				{
					string[] args = ReSekaiRemote.CommandLine();
					int i = Array.IndexOf(args, "-update-source");
					testSource = i >= 0 && i + 1 < args.Length ? args[i + 1].TrimEnd('/') : string.Empty;
					TestNow = Array.IndexOf(args, "-update-now") >= 0;
				}
				return testSource.Length > 0 ? testSource : null;
			}
		}

		private static bool TestNow { get; set; }
	}
}
