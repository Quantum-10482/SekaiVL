using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;
using Debug = UnityEngine.Debug;

namespace ReSekai
{
	/// <summary>What the shared sync needs to know about one app (<see cref="ReSekaiSync"/>).</summary>
	public sealed class ReSekaiSyncApp
	{
		/// <summary>Log prefix.</summary>
		public string Tag = "ReSekaiSync";

		/// <summary>Master tables the app's loader knows (names without ".json").</summary>
		public Func<List<string>> Tables;

		/// <summary>Tables never downloaded: they stay empty.</summary>
		public HashSet<string> SkipTables = new HashSet<string>();

		/// <summary>Tables that are one object instead of rows (SekaiMS: MySEKAI slot limits); skipped or absent ones are nil.</summary>
		public HashSet<string> ObjectTables = new HashSet<string>();

		/// <summary>
		/// Outside the page: file in the master folder holding this app's tables converted once (null = the app reads
		/// the JSON itself). Per app, since the apps read different tables.
		/// </summary>
		public string PackName;

		/// <summary>On the page: tables whose JSON stays beside the packed tables (read by the app itself).</summary>
		public string[] KeepJsonOnPage = Array.Empty<string>();

		/// <summary>
		/// On the page: after packing a new data version, start the page again instead of reading the tables in the same
		/// session (packing takes the heap about 1 GB up and it never shrinks; past 2 GB WebGL drawing breaks).
		/// </summary>
		public bool ReloadAfterPagePack;

		/// <summary>
		/// The master data of a version is complete in a folder: set it up in the app (folder, data version, status, cancel).
		/// Apps with <see cref="PackName"/> read it with <see cref="ReSekaiSync.ReadMasterAsync{T}"/>.
		/// </summary>
		public Func<string, string, Action<string>, CancellationToken, UniTask> LoadMaster;

		/// <summary>Hands the signed cookie to where the app's game code reads it (bundle, thumbnail downloads).</summary>
		public Action<string> SetCookie;
	}

	/// <summary>
	/// Account-free start shared by the ReSekai apps:
	/// 1. versions/current_version.json from the chosen master data source (the other ones as fallback);
	/// 2. the bundle manifest: on the official route the app info (game-version), a signed CloudFront cookie and the
	///    encrypted manifest, each kept on disk (manifest per asset version and hash, app info per app version, cookie
	///    for 3 hours), so a start with no new version asks nothing of the game's servers; with the mirror its index;
	/// 3. the master tables, as JSON, in parallel with 2; a new data version only downloads the tables that changed
	///    (the previous version's ETags or dates are sent along, an unchanged table is copied from its folder); when the
	///    source fails on them, the next source that has the same data version takes over.
	/// </summary>
	public static class ReSekaiSync
	{
		[Serializable]
		public class VersionInfo
		{
			public string appVersion;
			public string appHash;
			public string dataVersion;
			public string assetVersion;
			public string assetHash;
			public string systemProfile;
		}

		[Serializable]
		private class SavedAppInfo
		{
			public string appVersion;
			public string appHash;
			public long savedUtcTicks;
			public string domain;
			public string profile;
			public string assetbundleHostHash;
		}

		private const string PrefCookie = "CDN_COOKIE";
		private const string PrefCookieUtc = "CDN_COOKIE_UTC";
		private const double CookieTtlHours = 3.0;
		private const double AppInfoTtlHours = 24.0;
		private const string AppInfoFile = "appinfo.json";

		/// <summary>ETags of the master tables of a version ("table\tETag" lines), for the next version's download.</summary>
		private const string EtagFile = "_etag.txt";

		/// <summary>The same for sources without ETags: "table\tsource\tLast-Modified" lines (a date only holds at its own source).</summary>
		private const string ModifiedFile = "_modified.txt";

		/// <summary>Master table requests at once.</summary>
		private const int MasterWorkers = 16;

		/// <summary>Time limit of one master table, seconds.</summary>
		private const int TableTimeout = 60;

		/// <summary>A source of the versions that takes longer, seconds, has the others asked as well.</summary>
		private const float SlowAnswer = 2.5f;

		/// <summary>A source of the tables is slow when in this many seconds it gave neither this many KB a second nor this many tables.</summary>
		private const int SpeedWindow = 10, SlowKBytes = 150, SlowTables = 30;

		/// <summary>On the page the master folder keeps the packed tables instead of the JSON files.</summary>
		private const string PagePack = "_master.msgpack";

		public static bool IsReady { get; private set; }

		/// <summary>Master data version set up in the app, so a second sync does not read it again.</summary>
		public static string LoadedDataVersion { get; private set; }

		/// <summary>Versions of the last finished sync (null until one finished).</summary>
		public static VersionInfo Last { get; private set; }

		/// <summary>The app of this run (set by the first load or sync).</summary>
		private static ReSekaiSyncApp current;

		private static global::Sekai.AssetBundleManager Bundles => CP.SingletonMonoBehaviour<global::Sekai.AssetBundleManager>.Instance;

		public static string MasterDir(string dataVersion)
		{
			return Path.Combine(ReSekaiPaths.Master, string.IsNullOrEmpty(dataVersion) ? "local" : dataVersion);
		}

		// ------------------------------------------------------------------ start

		/// <summary>What the last sync left on disk; no network (the page fetches the mirror's index).</summary>
		public static async UniTask<bool> LoadCachedAsync(ReSekaiSyncApp app, Action<string> onStatus = null)
		{
			current = app;
			global::Sekai.ApplicationLocalVersionData ver = global::Sekai.EnvironmentConfig.VersionData;
			if (ver == null || string.IsNullOrEmpty(ver.DataVersion) || string.IsNullOrEmpty(ver.AssetVersion))
			{
				return false;
			}
			onStatus?.Invoke("读取本地数据…");
			try
			{
				string dir = MasterDir(ver.DataVersion);
				if (!HasMaster(app, dir))
				{
					return false;
				}
				if (LoadedDataVersion != ver.DataVersion)
				{
					await app.LoadMaster(dir, ver.DataVersion, onStatus, CancellationToken.None);
					LoadedDataVersion = ver.DataVersion;
				}
				if (ReSekaiSource.Mirror)
				{
					// The page keeps no manifest (the browser revalidates the index); elsewhere the last sync left a copy.
					onStatus?.Invoke("获取资源清单…");
					global::Sekai.AssetBundleInfo index = ReSekaiWeb.Active
						? await ReSekaiSource.LoadMirrorIndexAsync(CancellationToken.None)
						: await ReSekaiSource.LoadCachedMirrorIndexAsync();
					if (index != null)
					{
						InitMirror(index);
						IsReady = true;
						return true;
					}
					// No copy of the mirror's index yet: the official manifest from an earlier sync, if there is one.
					if (!ReSekaiSource.FallBack("no saved index")) return false;
				}
				InitBundles(localOnly: true);
				IsReady = await Bundles.LoadCachedResourceListAsync(ver.AssetVersion);
				return IsReady;
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				return false;
			}
		}

		/// <summary>
		/// Versions, manifest and master data. <paramref name="force"/> (the sync button) fetches the cookie, the app
		/// info, the manifest or the mirror's index again even when the saved ones are of the current version.
		/// </summary>
		public static async UniTask<bool> SyncAsync(ReSekaiSyncApp app, bool force, Action<string> onStatus, CancellationToken ct)
		{
			current = app;
			global::Sekai.ApplicationLocalVersionData version = global::Sekai.EnvironmentConfig.VersionData;
			string oldData = version.DataVersion, oldAsset = version.AssetVersion, oldHash = version.AssetHash;
			var total = Stopwatch.StartNew();
			var report = new StringBuilder();
			try
			{
				onStatus?.Invoke("1/3 获取版本信息…");
				(VersionInfo info, List<string> sources) = await FetchVersionInfoAsync(onStatus, ct);
				report.Append($"versions {total.ElapsedMilliseconds} ms");
				global::Sekai.EnvironmentConfig.ClientVersionAPI = info.appVersion;
				global::Sekai.EnvironmentConfig.ClientAppHash = info.appHash;
				if (!string.IsNullOrEmpty(info.systemProfile))
				{
					global::Sekai.EnvironmentConfig.EnvironmentProfile = info.systemProfile;
				}
				version.DataVersion = info.dataVersion;
				version.AssetVersion = info.assetVersion;
				version.AssetHash = info.assetHash;

				// The bundle manifest and the master tables do not depend on each other: both at once.
				string dir = MasterDir(info.dataVersion);
				string bundleStatus = string.Empty, masterStatus = string.Empty;
				void Show() => onStatus?.Invoke("2/3 " + string.Join("　", new[] { bundleStatus, masterStatus }.Where(s => s.Length > 0)));
				using (var linked = CancellationTokenSource.CreateLinkedTokenSource(ct))
				{
					UniTask<string> master = DownloadMasterAsync(app, info.dataVersion, sources, dir, text => { masterStatus = text; Show(); }, linked.Token).Preserve();
					string bundles;
					try
					{
						bundles = await PrepareBundlesAsync(info, force, text => { bundleStatus = text; Show(); }, ct);
					}
					catch
					{
						linked.Cancel();
						try { await master; } catch (Exception) { }
						throw;
					}
					report.Append($", {bundles}, master {await master}");
				}

				onStatus?.Invoke("3/3 解析主数据…");
				if (app.ReloadAfterPagePack && ReSekaiWeb.Active && LoadedDataVersion != info.dataVersion && !File.Exists(Path.Combine(dir, PagePack)))
				{
					// First visit for this data version: pack, then start the page again: it reads the packed tables like any later visit.
					await PackOnPageAsync(app, dir, onStatus, ct);
					global::Sekai.ApplicationLocalVersionData.SaveToStorage(version);
					onStatus?.Invoke("3/3 主数据整理好了，重新载入页面…");
					ReSekaiWeb.ReloadPage();
					await UniTask.Never(ct);
				}
				if (LoadedDataVersion != info.dataVersion)
				{
					var parse = Stopwatch.StartNew();
					await app.LoadMaster(dir, info.dataVersion, onStatus, ct);
					LoadedDataVersion = info.dataVersion;
					report.Append($", master set up {parse.ElapsedMilliseconds} ms");
				}

				global::Sekai.ApplicationLocalVersionData.SaveToStorage(version);
				ReSekaiCache.KeepNewest(ReSekaiPaths.Master, 2, dir, folders: true);
				ReSekaiWeb.SyncFiles();
				Last = info;
				IsReady = true;
				Debug.Log($"[{app.Tag}] synced in {total.ElapsedMilliseconds} ms: {report}");
				onStatus?.Invoke($"已同步  游戏 {info.appVersion}  数据 {info.dataVersion}");
				return true;
			}
			catch (Exception ex)
			{
				version.DataVersion = oldData;
				version.AssetVersion = oldAsset;
				version.AssetHash = oldHash;
				if (ex is OperationCanceledException)
				{
					onStatus?.Invoke("已取消");
				}
				else
				{
					Debug.LogException(ex);
					onStatus?.Invoke("同步失败：" + ReSekaiErrors.Describe(ex));
				}
				return false;
			}
		}

		/// <summary>The versions, and the sources to take the tables from: the one that answered, then the ones not tried yet.</summary>
		private static async UniTask<(VersionInfo, List<string>)> FetchVersionInfoAsync(Action<string> onStatus, CancellationToken ct)
		{
			string configured = global::Sekai.EnvironmentConfig.MasterDataBaseUrl;
			string[] known = global::Sekai.EnvironmentConfig.MasterDataSourceUrls;
			if (!known.Contains(configured)) return (await GetVersionInfoAsync(configured, ct), new List<string> { configured });

			// The configured source first. One that does not answer soon, fails or is behind what is already here leaves the
			// choice to whichever of the others answers.
			string here = global::Sekai.EnvironmentConfig.VersionData.DataVersion;
			var answers = new List<(string url, VersionInfo info)>();
			Exception last = null;
			int asking = 0;
			using (var all = CancellationTokenSource.CreateLinkedTokenSource(ct))
			{
				async UniTaskVoid Ask(string url)
				{
					asking++;
					try
					{
						answers.Add((url, await GetVersionInfoAsync(url, all.Token)));
					}
					catch (Exception ex)
					{
						if (!(ex is OperationCanceledException)) last = ex;
					}
					finally
					{
						asking--;
					}
				}

				bool Good() => answers.Any(a => ReSekaiUpdate.Compare(a.info.dataVersion, here) >= 0);
				float since = Time.realtimeSinceStartup;
				Ask(configured).Forget();
				await UniTask.WaitUntil(() => asking == 0 || answers.Count > 0 || Time.realtimeSinceStartup - since > SlowAnswer, cancellationToken: ct);
				if (!Good())
				{
					onStatus?.Invoke("1/3 换用其他主数据源…");
					foreach (string url in known.Where(k => k != configured)) Ask(url).Forget();
					await UniTask.WaitUntil(() => asking == 0 || Good(), cancellationToken: ct);
				}
				all.Cancel();
			}
			if (answers.Count == 0) throw last ?? new Exception("没有可用的主数据源");
			(string url, VersionInfo info) best = answers[0];
			foreach ((string url, VersionInfo info) a in answers)
			{
				if (ReSekaiUpdate.Compare(a.info.dataVersion, best.info.dataVersion) > 0) best = a;
			}
			if (best.url != configured) Debug.LogWarning($"[ReSekaiSync] master data from {best.url}, not {configured}");
			var sources = new List<string> { best.url };
			sources.AddRange(answers.Where(a => a.url != best.url).Select(a => a.url));
			sources.AddRange(known.Where(k => !sources.Contains(k)));
			return (best.info, sources);
		}

		private static async UniTask<VersionInfo> GetVersionInfoAsync(string baseUrl, CancellationToken ct)
		{
			string json = Encoding.UTF8.GetString(await GetBytesAsync(baseUrl + "versions/current_version.json", ct, 12));
			VersionInfo info = JsonConvert.DeserializeObject<VersionInfo>(json);
			if (info == null || string.IsNullOrEmpty(info.appVersion) || string.IsNullOrEmpty(info.assetVersion) || string.IsNullOrEmpty(info.dataVersion))
			{
				throw new Exception("版本信息格式不对");
			}
			return info;
		}

		// ------------------------------------------------------------------ bundle manifest

		/// <summary>The manifest for this sync; returns a line for the log.</summary>
		private static async UniTask<string> PrepareBundlesAsync(VersionInfo info, bool force, Action<string> onStatus, CancellationToken ct)
		{
			var watch = Stopwatch.StartNew();
			ReSekaiSource.ResetFallBack();
			if (ReSekaiSource.Mirror && !ReSekaiWeb.Active)
			{
				onStatus("镜像资源清单…");
				string has = await ReSekaiSource.PeekMirrorVersionAsync(ct);
				if (has == null)
				{
					ReSekaiSource.FallBack("no answer");
				}
				else if (ReSekaiUpdate.Compare(has, info.assetVersion) < 0)
				{
					// Behind the game: only when the official way does not work either.
					ReSekaiSource.FallBack($"it has {has}, the game {info.assetVersion}");
					try
					{
						return await PrepareOfficialAsync(info, force, onStatus, ct);
					}
					catch (Exception ex) when (!(ex is OperationCanceledException))
					{
						Debug.LogWarning("[ReSekaiSync] official bundles: " + ex.Message + "; the older mirror instead");
						ReSekaiSource.ResetFallBack();
					}
				}
			}
			if (ReSekaiSource.Mirror)
			{
				onStatus("镜像资源清单…");
				global::Sekai.AssetBundleInfo index = null;
				try
				{
					// Kept while the asset version is the same; the sync button fetches it again.
					index = await ReSekaiSource.LoadMirrorIndexAsync(ct, force ? null : info.assetVersion);
				}
				catch (Exception ex) when (!(ex is OperationCanceledException) && ReSekaiSource.FallBack(ex.Message))
				{
					onStatus("镜像资源清单获取失败，改用官方…");
				}
				if (index != null)
				{
					if (index.version != info.assetVersion)
					{
						Debug.LogWarning($"[ReSekaiSync] mirror has assets {index.version}, master data says {info.assetVersion}");
					}
					InitMirror(index);
					onStatus("资源清单就绪");
					return $"mirror index {watch.ElapsedMilliseconds} ms";
				}
			}
			return await PrepareOfficialAsync(info, force, onStatus, ct);
		}

		/// <summary>The game's own manifest, with the signature its downloads need.</summary>
		private static async UniTask<string> PrepareOfficialAsync(VersionInfo info, bool force, Action<string> onStatus, CancellationToken ct)
		{
			var watch = Stopwatch.StartNew();
			onStatus($"应用信息 {info.appVersion}…");
			bool appInfoSaved = await EnsureAppInfoAsync(info.appVersion, info.appHash, force, ct);
			InitBundles(localOnly: false);
			UniTask cookie = EnsureCookieAsync(force, ct).Preserve();
			if (!force && await Bundles.LoadCachedResourceListAsync(info.assetVersion))
			{
				// Bundles need the cookie only when they are downloaded: no need to wait for it here.
				CookieInBackground(cookie);
				onStatus("资源清单就绪");
				return $"app info {(appInfoSaved ? "saved" : "fetched")}, manifest from disk {watch.ElapsedMilliseconds} ms";
			}
			onStatus("下载签名…");
			await cookie;
			onStatus($"下载资源清单 {info.assetVersion}…");
			try
			{
				await RefreshManifestAsync(ct);
			}
			catch (Exception) when (!force && !ct.IsCancellationRequested)
			{
				// Most likely the saved cookie expired early.
				await EnsureCookieAsync(true, ct);
				await RefreshManifestAsync(ct);
			}
			onStatus("资源清单就绪");
			return $"app info {(appInfoSaved ? "saved" : "fetched")}, manifest downloaded {watch.ElapsedMilliseconds} ms";
		}

		private static void CookieInBackground(UniTask cookie)
		{
			UniTask.Void(async () =>
			{
				try
				{
					await cookie;
				}
				catch (Exception ex) when (!(ex is OperationCanceledException))
				{
					Debug.LogWarning("[ReSekaiSync] cookie (asked again before the next download): " + ex.Message);
				}
				catch (OperationCanceledException)
				{
				}
			});
		}

		private static void InitBundles(bool localOnly)
		{
			global::Sekai.AssetBundleMetaManager meta = CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance;
			meta.Initialize();
			meta.SetAssetBundleMeta();
			if (localOnly)
			{
				Bundles.InitializeForLocalCache();
			}
			else
			{
				Bundles.Initialize();
			}
		}

		/// <summary>The mirror's index as the manifest (the page has no bundle meta to set up).</summary>
		private static void InitMirror(global::Sekai.AssetBundleInfo index)
		{
			if (!ReSekaiWeb.Active)
			{
				global::Sekai.AssetBundleMetaManager meta = CP.SingletonMonoBehaviour<global::Sekai.AssetBundleMetaManager>.Instance;
				meta.Initialize();
				meta.SetAssetBundleMeta();
			}
			Bundles.InitializeWeb(index);
		}

		/// <summary>The official manifest, downloaded (the bundle manager is set up for the official hosts already).</summary>
		private static async UniTask RefreshManifestAsync(CancellationToken ct)
		{
			bool finished = false, ok = false;
			string error = string.Empty;
			Bundles.DownloadResourceList(r =>
			{
				finished = true;
				ok = r != null && r.HttpStatus == CP.HttpResult.Status.Success;
				if (!ok)
				{
					error = r != null ? $"HTTP {r.StatusCode} ({r.HttpStatus})" : "没有结果";
				}
			});
			await UniTask.WaitUntil(() => finished, PlayerLoopTiming.Update, ct);
			if (!ok)
			{
				throw new Exception("资源清单下载失败：" + error);
			}
		}

		// ------------------------------------------------------------------ app info and cookie

		private static string AppInfoPath => Path.Combine(ReSekaiPaths.Manifest, AppInfoFile);

		/// <summary>
		/// The bundle hosts of this app version (game-version): the saved answer while it is younger than a day, else asked
		/// again; if that fails, an older saved answer for the same version still serves. True when the saved one was used.
		/// </summary>
		private static async UniTask<bool> EnsureAppInfoAsync(string appVersion, string appHash, bool force, CancellationToken ct)
		{
			if (!force && ApplySavedAppInfo(appVersion, appHash, any: false))
			{
				return true;
			}
			try
			{
				await FetchAppInfoAsync(appVersion, appHash, ct);
				return false;
			}
			catch (Exception ex) when (!(ex is OperationCanceledException) && ApplySavedAppInfo(appVersion, appHash, any: true))
			{
				Debug.LogWarning("[ReSekaiSync] app info not refreshed, using the saved one: " + ex.Message);
				return true;
			}
		}

		/// <summary>Sets the saved app info of this version (<paramref name="any"/>: however old it is).</summary>
		private static bool ApplySavedAppInfo(string appVersion, string appHash, bool any)
		{
			try
			{
				if (string.IsNullOrEmpty(appVersion) || !File.Exists(AppInfoPath)) return false;
				SavedAppInfo saved = JsonUtility.FromJson<SavedAppInfo>(File.ReadAllText(AppInfoPath));
				if (saved == null || saved.appVersion != appVersion || saved.appHash != appHash || string.IsNullOrEmpty(saved.assetbundleHostHash))
				{
					return false;
				}
				if (!any && (DateTime.UtcNow - new DateTime(saved.savedUtcTicks, DateTimeKind.Utc)).TotalHours > AppInfoTtlHours)
				{
					return false;
				}
				global::Sekai.EnvironmentConfig.SetAppInfo(new global::Sekai.AppInfoResponse
				{
					domain = saved.domain,
					profile = saved.profile,
					assetbundleHostHash = saved.assetbundleHostHash
				});
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is ArgumentException)
			{
				return false;
			}
		}

		private static async UniTask FetchAppInfoAsync(string appVersion, string appHash, CancellationToken ct)
		{
			using (UnityWebRequest req = UnityWebRequest.Get(string.Format(global::Sekai.EnvironmentConfig.VERSION_API_URL_BASE_FORMAT, appVersion, appHash)))
			{
				req.SetRequestHeader("Accept", "application/octet-stream");
				req.SetRequestHeader("X-App-Version", appVersion);
				req.SetRequestHeader("X-App-Hash", appHash);
				req.SetRequestHeader("X-OS", ReSekaiSourcePlatform.Os);
				req.SetRequestHeader("X-Platform", ReSekaiSourcePlatform.Name);
				req.timeout = 20;
				try
				{
					await req.SendWebRequest().ToUniTask(cancellationToken: ct);
				}
				catch (UnityWebRequestException)
				{
				}
				if (req.result != UnityWebRequest.Result.Success)
				{
					throw new Exception($"应用信息获取失败 {req.responseCode} {req.error}" + ReSekaiSource.OfficialHint(req.url, req.responseCode));
				}
				byte[] plain = global::Sekai.APIManager.CreateCrypt().DecryptBytes(req.downloadHandler.data);
				global::Sekai.AppInfoResponse appInfo = CP.BinarySerializer.Deserialize<global::Sekai.AppInfoResponse>(plain);
				if (appInfo == null || string.IsNullOrEmpty(appInfo.assetbundleHostHash))
				{
					throw new Exception("应用信息解析失败");
				}
				global::Sekai.EnvironmentConfig.SetAppInfo(appInfo);
				try
				{
					var saved = new SavedAppInfo
					{
						appVersion = appVersion,
						appHash = appHash,
						savedUtcTicks = DateTime.UtcNow.Ticks,
						domain = appInfo.domain,
						profile = appInfo.profile,
						assetbundleHostHash = appInfo.assetbundleHostHash
					};
					ReSekaiCache.WriteAllBytes(AppInfoPath, Encoding.UTF8.GetBytes(JsonUtility.ToJson(saved, true)), replace: true);
				}
				catch (IOException ex)
				{
					Debug.LogWarning("[ReSekaiSync] app info not saved: " + ex.Message);
				}
			}
		}

		private static UniTask cookieInFlight;
		private static bool cookieBusy;

		/// <summary>The signed CloudFront cookie: the saved one while it is younger than 3 hours, else a new one.</summary>
		public static async UniTask EnsureCookieAsync(bool force, CancellationToken ct)
		{
			if (!force)
			{
				string cached = PlayerPrefs.GetString(PrefCookie, string.Empty);
				if (!string.IsNullOrEmpty(cached) && long.TryParse(PlayerPrefs.GetString(PrefCookieUtc, string.Empty), out long ticks)
					&& (DateTime.UtcNow - new DateTime(ticks, DateTimeKind.Utc)).TotalHours < CookieTtlHours)
				{
					current?.SetCookie(cached);
					return;
				}
				if (cookieBusy)
				{
					// One request at a time: the start's background request and a download that needs the cookie.
					await cookieInFlight;
					return;
				}
			}
			cookieBusy = true;
			cookieInFlight = SignCookieAsync(ct).Preserve();
			try
			{
				await cookieInFlight;
			}
			finally
			{
				cookieBusy = false;
			}
		}

		private static async UniTask SignCookieAsync(CancellationToken ct)
		{
			using (var req = new UnityWebRequest(global::Sekai.EnvironmentConfig.SIGNED_COOKIE_URL_BASE + "api/signature", UnityWebRequest.kHttpVerbPOST))
			{
				req.uploadHandler = new UploadHandlerRaw(Array.Empty<byte>());
				req.downloadHandler = new DownloadHandlerBuffer();
				req.SetRequestHeader("Accept", "application/octet-stream");
				req.SetRequestHeader("Content-Type", "application/octet-stream");
				req.SetRequestHeader("X-App-Version", global::Sekai.EnvironmentConfig.ClientVersionAPI);
				req.SetRequestHeader("X-App-Hash", global::Sekai.EnvironmentConfig.ClientAppHash);
				req.SetRequestHeader("X-OS", ReSekaiSourcePlatform.Os);
				req.SetRequestHeader("X-Platform", ReSekaiSourcePlatform.Name);
				req.SetRequestHeader("User-Agent", "UnityPlayer/2022.3.62f2 (UnityWebRequest/1.0, libcurl/8.5.0-DEV)");
				req.timeout = 20;
				try
				{
					await req.SendWebRequest().ToUniTask(cancellationToken: ct);
				}
				catch (UnityWebRequestException)
				{
				}
				if (req.result != UnityWebRequest.Result.Success)
				{
					throw new Exception($"下载签名失败 {req.responseCode} {req.error}" + ReSekaiSource.OfficialHint(req.url, req.responseCode));
				}
				string setCookie = req.GetResponseHeader("Set-Cookie") ?? req.GetResponseHeader("set-cookie");
				if (string.IsNullOrEmpty(setCookie))
				{
					throw new Exception("下载签名没有返回 Cookie");
				}
				var pairs = setCookie.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim())
					.Where(s => s.StartsWith("CloudFront-", StringComparison.OrdinalIgnoreCase)).ToList();
				string cookie = pairs.Count > 0 ? string.Join("; ", pairs) : setCookie;
				current?.SetCookie(cookie);
				PlayerPrefs.SetString(PrefCookie, cookie);
				PlayerPrefs.SetString(PrefCookieUtc, DateTime.UtcNow.Ticks.ToString());
				PlayerPrefs.Save();
			}
		}

		// ------------------------------------------------------------------ master data

		/// <summary>Tables this app downloads (the rest stay empty).</summary>
		private static List<string> WantedTables(ReSekaiSyncApp app)
		{
			return app.Tables().Where(t => !app.SkipTables.Contains(t)).ToList();
		}

		private static bool HasMaster(ReSekaiSyncApp app, string dir)
		{
			if (File.Exists(Path.Combine(dir, PagePack))) return true;
			return WantedTables(app).Any(t => File.Exists(Path.Combine(dir, t + ".json")));
		}

		/// <summary>
		/// The tables of a version that are not in its folder yet. Each download sends the ETag (or date) the same table had
		/// in the newest other version folder; unchanged tables (304) are copied from there. The tables come from the first
		/// of <paramref name="sources"/>; when one fails three times there, or takes the whole time limit, or they come too
		/// slowly, the rest come from the next source (round twice at most). Returns a line for the log.
		/// </summary>
		private static async UniTask<string> DownloadMasterAsync(ReSekaiSyncApp app, string dataVersion, List<string> sources, string dir, Action<string> onStatus, CancellationToken ct)
		{
			var watch = Stopwatch.StartNew();
			Directory.CreateDirectory(dir);
			// The page packs this version's tables and removes their JSON files, all but the ones the app reads itself.
			bool packed = File.Exists(Path.Combine(dir, PagePack));
			string absentList = Path.Combine(dir, "_absent.txt");
			var absent = new HashSet<string>(File.Exists(absentList) ? File.ReadAllLines(absentList) : new string[0]);
			List<string> todo = WantedTables(app)
				.Where(t => !absent.Contains(t) && !File.Exists(Path.Combine(dir, t + ".json")) && (!packed || app.KeepJsonOnPage.Contains(t)))
				.ToList();
			if (todo.Count == 0)
			{
				onStatus("主数据已是最新");
				return "0 tables to fetch";
			}
			string previous = PreviousMasterDir(dir);
			Dictionary<string, string> oldTags = previous != null ? ReadTags(previous, EtagFile) : new Dictionary<string, string>();
			Dictionary<string, string> oldDates = previous != null ? ReadTags(previous, ModifiedFile) : new Dictionary<string, string>();
			var newTags = new Dictionary<string, string>();
			var newDates = new Dictionary<string, string>();
			string baseUrl = sources[0];
			int nextSource = 1;
			bool switching = false;
			int done = 0, reused = 0, fetched = 0;
			long fetchedBytes = 0;
			var queue = new Queue<string>(todo);
			var meter = new Meter();
			// The first table that cannot be had ends the others on their way too.
			CancellationToken outer = ct;
			CancellationTokenSource stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
			Exception failure = null;
			ct = stop.Token;
			// Cancelled when the tables on their way are better asked for at another source.
			CancellationTokenSource atSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
			onStatus($"主数据 0/{todo.Count}");

			// All workers go on together at the next source; it must have this data version. False when there is none left.
			async UniTask<bool> NextSource(string failed, int rounds)
			{
				await UniTask.WaitWhile(() => switching, cancellationToken: ct);
				if (baseUrl != failed) return true;
				switching = true;
				try
				{
					while (nextSource < sources.Count * rounds)
					{
						string candidate = sources[nextSource++ % sources.Count];
						if (candidate == failed) continue;
						onStatus($"主数据换用 {new Uri(candidate).Host}…");
						try
						{
							if ((await GetVersionInfoAsync(candidate, ct)).dataVersion != dataVersion) continue;
						}
						catch (Exception) when (!ct.IsCancellationRequested)
						{
							continue;
						}
						Debug.LogWarning($"[{app.Tag}] master data: {failed} failed, going on with {candidate}");
						baseUrl = candidate;
						return true;
					}
					return false;
				}
				finally
				{
					switching = false;
				}
			}

			// Looks at the speed; a slow source is left for the next one, and after the last for the one that was fastest.
			async UniTaskVoid WatchSpeed(CancellationToken end)
			{
				var speeds = new Dictionary<string, double>();
				string at = null;
				long bytes = 0;
				int tables = 0;
				while (!await UniTask.Delay(SpeedWindow * 1000, DelayType.Realtime, cancellationToken: end).SuppressCancellationThrow())
				{
					long gotBytes = meter.Bytes - bytes;
					int gotTables = done - tables;
					bool whole = at == baseUrl; // the window was all this source's
					at = baseUrl;
					bytes = meter.Bytes;
					tables = done;
					// The last few may well be one big table: those are only given up when nothing comes at all.
					bool slow = gotBytes < SlowKBytes * 1024L * SpeedWindow && gotTables < SlowTables && (todo.Count - done > 3 || gotBytes == 0);
					if ((!whole && speeds.Count > 0) || !slow) continue;
					speeds[baseUrl] = gotBytes;
					string left = baseUrl;
					bool more = await NextSource(left, 1);
					if (end.IsCancellationRequested) return;
					if (!more) baseUrl = speeds.OrderByDescending(s => s.Value).First().Key;
					if (baseUrl != left)
					{
						Debug.LogWarning($"[{app.Tag}] master data: {left} is slow ({gotBytes / 1024 / SpeedWindow} KB/s)");
						CancellationTokenSource old = atSource;
						atSource = CancellationTokenSource.CreateLinkedTokenSource(ct);
						old.Cancel();
						old.Dispose();
					}
					if (!more) return;
					at = null;
				}
			}

			async UniTask Worker()
			{
				while (queue.Count > 0)
				{
					ct.ThrowIfCancellationRequested();
					string table = queue.Dequeue();
					string target = Path.Combine(dir, table + ".json");
					string oldFile = previous != null ? Path.Combine(previous, table + ".json") : null;
					if (oldFile != null && !File.Exists(oldFile)) oldFile = null;
					for (int attempt = 1; ; attempt++)
					{
						string from = baseUrl;
						string etag = null, date = null, since = null;
						if (oldFile != null)
						{
							oldTags.TryGetValue(table, out etag);
							if (oldDates.TryGetValue(table, out date) && date.StartsWith(from + "\t", StringComparison.Ordinal)) since = date.Substring(from.Length + 1);
						}
						var asked = Stopwatch.StartNew();
						try
						{
							(long code, byte[] data, string tag, string modified) = await GetTableAsync(from + "master/" + table + ".json", etag, since, meter, atSource.Token);
							if (code == 304)
							{
								try
								{
									CopyInto(oldFile, target);
								}
								catch (IOException)
								{
									// The old folder went meanwhile (another app's cleanup): download it after all.
									oldFile = null;
									continue;
								}
								if (etag != null) lock (newTags) newTags[table] = etag;
								if (date != null) lock (newDates) newDates[table] = date;
								reused++;
							}
							else if (code == 404)
							{
								lock (absent) absent.Add(table);
							}
							else
							{
								// Shared by all apps; another one may store the same table meanwhile.
								ReSekaiCache.WriteAllBytes(target, data);
								if (!string.IsNullOrEmpty(tag)) lock (newTags) newTags[table] = tag;
								else if (!string.IsNullOrEmpty(modified)) lock (newDates) newDates[table] = from + "\t" + modified;
								fetched++;
								fetchedBytes += data.Length;
							}
							break;
						}
						catch (OperationCanceledException) when (!ct.IsCancellationRequested)
						{
							attempt = 0; // another source now
						}
						catch (Exception ex) when (!ct.IsCancellationRequested)
						{
							bool slow = asked.Elapsed.TotalSeconds > TableTimeout - 5;
							if (ex is HttpStatusException && (slow || attempt >= 3) && await NextSource(from, 2)) attempt = 0;
							else if (attempt >= (slow ? 3 : 5))
							{
								failure = failure ?? ex;
								stop.Cancel();
								throw;
							}
							else await UniTask.Delay(1000 * attempt, DelayType.Realtime, cancellationToken: ct);
						}
					}
					done++;
					onStatus($"主数据 {done}/{todo.Count}");
				}
			}

			var watching = new CancellationTokenSource();
			try
			{
				if (sources.Count > 1) WatchSpeed(watching.Token).Forget();
				// Most answers of a new version are a few hundred bytes (304): the round trips are what takes time.
				await UniTask.WhenAll(Enumerable.Range(0, MasterWorkers).Select(_ => Worker()));
			}
			catch (Exception) when (failure != null && !outer.IsCancellationRequested)
			{
				// The others' cancelling may have been heard first.
				throw failure;
			}
			finally
			{
				watching.Cancel();
				watching.Dispose();
				// What finished stays useful even when the rest failed.
				SaveTags(dir, EtagFile, newTags);
				SaveTags(dir, ModifiedFile, newDates);
			}
			ReSekaiCache.WriteAllBytes(absentList, Encoding.UTF8.GetBytes(string.Join("\n", absent)), replace: true);
			return $"{fetched} tables fetched ({fetchedBytes >> 20} MB), {reused} unchanged copied from {(previous != null ? Path.GetFileName(previous) : "-")}, {watch.ElapsedMilliseconds} ms";
		}

		/// <summary>The newest other version folder that has ETags or dates (null if none).</summary>
		private static string PreviousMasterDir(string dir)
		{
			try
			{
				string parent = Path.GetDirectoryName(dir);
				string full = Path.GetFullPath(dir).TrimEnd('/', '\\');
				return new DirectoryInfo(parent).GetDirectories()
					.Where(d => !string.Equals(d.FullName.TrimEnd('/', '\\'), full, StringComparison.OrdinalIgnoreCase)
						&& (File.Exists(Path.Combine(d.FullName, EtagFile)) || File.Exists(Path.Combine(d.FullName, ModifiedFile))))
					.OrderByDescending(d => d.LastWriteTimeUtc)
					.Select(d => d.FullName)
					.FirstOrDefault();
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return null;
			}
		}

		private static Dictionary<string, string> ReadTags(string dir, string file)
		{
			var tags = new Dictionary<string, string>();
			try
			{
				string path = Path.Combine(dir, file);
				if (!File.Exists(path)) return tags;
				foreach (string line in File.ReadAllLines(path))
				{
					int tab = line.IndexOf('\t');
					if (tab > 0) tags[line.Substring(0, tab)] = line.Substring(tab + 1);
				}
			}
			catch (IOException)
			{
			}
			return tags;
		}

		/// <summary>Adds to the folder's ETags or dates (the other apps write theirs too; a lost line only costs one download).</summary>
		private static void SaveTags(string dir, string file, Dictionary<string, string> tags)
		{
			if (tags.Count == 0) return;
			try
			{
				Dictionary<string, string> all = ReadTags(dir, file);
				foreach (KeyValuePair<string, string> pair in tags) all[pair.Key] = pair.Value;
				string text = string.Join("\n", all.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key + "\t" + p.Value));
				ReSekaiCache.WriteAllBytes(Path.Combine(dir, file), Encoding.UTF8.GetBytes(text), replace: true);
			}
			catch (IOException ex)
			{
				Debug.LogWarning("[ReSekaiSync] master " + file + " not saved: " + ex.Message);
			}
		}

		private static void CopyInto(string source, string target)
		{
			string temp = ReSekaiCache.TempFor(target);
			try
			{
				File.Copy(source, temp, true);
			}
			catch
			{
				ReSekaiCache.TryDelete(temp);
				throw;
			}
			ReSekaiCache.Commit(temp, target);
		}

		/// <summary>Counts what the tables' downloads have received.</summary>
		private sealed class Meter
		{
			private readonly List<UnityWebRequest> live = new List<UnityWebRequest>();
			private long finished;

			public long Bytes => finished + live.Sum(r => (long)r.downloadedBytes);

			public void Add(UnityWebRequest r) => live.Add(r);

			public void Remove(UnityWebRequest r)
			{
				if (live.Remove(r)) finished += (long)r.downloadedBytes;
			}
		}

		/// <summary>
		/// One table: 200 with the data, its ETag and its Last-Modified, 304 when <paramref name="etag"/> still matches or
		/// it has not changed <paramref name="since"/>, or 404. The date is left out on the page: sending it makes the
		/// browser ask first (CORS), and MoeSekai does not allow that header.
		/// </summary>
		private static async UniTask<(long, byte[], string, string)> GetTableAsync(string url, string etag, string since, Meter meter, CancellationToken ct)
		{
			ct.ThrowIfCancellationRequested();
			using (UnityWebRequest req = UnityWebRequest.Get(url))
			{
				req.timeout = TableTimeout;
				meter.Add(req);
				if (!string.IsNullOrEmpty(etag))
				{
					req.SetRequestHeader("If-None-Match", etag);
				}
				if (!string.IsNullOrEmpty(since))
				{
					req.SetRequestHeader("If-Modified-Since", since);
				}
				try
				{
					await req.SendWebRequest().ToUniTask(cancellationToken: ct);
				}
				catch (UnityWebRequestException)
				{
				}
				finally
				{
					meter.Remove(req);
				}
				if (req.responseCode == 304 && !(string.IsNullOrEmpty(etag) && string.IsNullOrEmpty(since)))
				{
					return (304, null, null, null);
				}
				if (req.responseCode == 404)
				{
					return (404, null, null, null);
				}
				if (req.result != UnityWebRequest.Result.Success)
				{
					throw new HttpStatusException(req.responseCode, $"{new Uri(url).Host} 返回 {req.responseCode} {req.error}");
				}
				return (req.responseCode, req.downloadHandler.data, req.GetResponseHeader("ETag"), ReSekaiWeb.Active ? null : req.GetResponseHeader("Last-Modified"));
			}
		}

		/// <summary>
		/// The app's tables of a version as the game's master data object (<paramref name="deserialize"/> reads the msgpack
		/// map of all tables). Outside the page on the thread pool, from the app's packed copy when no table file is newer;
		/// on the page from the folder's packed tables.
		/// </summary>
		public static async UniTask<T> ReadMasterAsync<T>(ReSekaiSyncApp app, string dir, Func<byte[], T> deserialize, Action<string> onStatus, CancellationToken ct)
		{
			if (!ReSekaiWeb.Active)
			{
				return await UniTask.RunOnThreadPool(() => ReadPackedMaster(app, dir, deserialize), cancellationToken: ct);
			}
			string packedPath = Path.Combine(dir, PagePack);
			if (!File.Exists(packedPath))
			{
				await PackOnPageAsync(app, dir, onStatus, ct);
			}
			byte[] packed = File.ReadAllBytes(packedPath);
			onStatus?.Invoke("3/3 读取主数据…");
			await UniTask.Yield(ct);
			var watch = Stopwatch.StartNew();
			T result = deserialize(packed);
			Debug.Log($"[{app.Tag}] master data read: {watch.ElapsedMilliseconds} ms");
			return result;
		}

		private static T ReadPackedMaster<T>(ReSekaiSyncApp app, string dir, Func<byte[], T> deserialize)
		{
			var watch = Stopwatch.StartNew();
			string cachePath = string.IsNullOrEmpty(app.PackName) ? null : Path.Combine(dir, app.PackName);
			byte[] bytes = cachePath != null ? ReadAppPack(app, dir, cachePath) : null;
			bool cached = bytes != null;
			if (!cached)
			{
				List<string> tables = app.Tables();
				MemoryStream packed = BeginPack(tables.Count);
				foreach (string table in tables)
				{
					PackTable(packed, dir, table, app.SkipTables.Contains(table), app.ObjectTables.Contains(table));
				}
				bytes = packed.ToArray();
			}
			long packMs = watch.ElapsedMilliseconds;
			T result;
			try
			{
				result = deserialize(bytes);
			}
			catch (Exception ex) when (cached)
			{
				Debug.LogWarning($"[{app.Tag}] packed master unreadable, reading the JSON again: " + ex.Message);
				ReSekaiCache.TryDelete(cachePath);
				return ReadPackedMaster(app, dir, deserialize);
			}
			if (!cached && cachePath != null)
			{
				try
				{
					ReSekaiCache.WriteAllBytes(cachePath, bytes, replace: true);
				}
				catch (IOException ex)
				{
					Debug.LogWarning($"[{app.Tag}] packed master not saved: " + ex.Message);
				}
			}
			Debug.Log($"[{app.Tag}] master data: {(cached ? "packed copy read" : "JSON converted")} in {packMs} ms ({bytes.Length >> 10} KB), deserialized in {watch.ElapsedMilliseconds - packMs} ms");
			return result;
		}

		/// <summary>The app's packed copy, while no table file it reads is newer than it.</summary>
		private static byte[] ReadAppPack(ReSekaiSyncApp app, string dir, string path)
		{
			try
			{
				if (!File.Exists(path)) return null;
				DateTime packedAt = File.GetLastWriteTimeUtc(path);
				foreach (string table in app.Tables())
				{
					if (app.SkipTables.Contains(table)) continue;
					string json = Path.Combine(dir, table + ".json");
					if (File.Exists(json) && File.GetLastWriteTimeUtc(json) > packedAt) return null;
				}
				return File.ReadAllBytes(path);
			}
			catch (IOException)
			{
				return null;
			}
		}

		/// <summary>On the page: the JSON tables of a version into one packed file; the JSON files go (but the kept ones).</summary>
		private static async UniTask PackOnPageAsync(ReSekaiSyncApp app, string dir, Action<string> onStatus, CancellationToken ct)
		{
			var watch = Stopwatch.StartNew();
			List<string> tables = app.Tables();
			MemoryStream stream = BeginPack(tables.Count);
			for (int i = 0; i < tables.Count; i++)
			{
				// One table per frame: the page collects garbage only between frames.
				PackTable(stream, dir, tables[i], app.SkipTables.Contains(tables[i]), app.ObjectTables.Contains(tables[i]));
				onStatus?.Invoke($"3/3 解析主数据 {i + 1}/{tables.Count}");
				await UniTask.Yield(ct);
			}
			ReSekaiCache.WriteAllBytes(Path.Combine(dir, PagePack), stream.ToArray(), replace: true);
			foreach (string table in tables)
			{
				if (!app.KeepJsonOnPage.Contains(table))
				{
					ReSekaiCache.TryDelete(Path.Combine(dir, table + ".json"));
				}
			}
			Debug.Log($"[{app.Tag}] master data packed: {stream.Length >> 10} KB, {watch.ElapsedMilliseconds} ms");
		}

		private static MemoryStream BeginPack(int tableCount)
		{
			var packed = new MemoryStream(32 << 20);
			packed.WriteByte(0xde);
			packed.WriteByte((byte)(tableCount >> 8));
			packed.WriteByte((byte)tableCount);
			return packed;
		}

		/// <summary>
		/// One map entry: the table name, then its rows. Skipped or absent tables are empty arrays (the cache builder expects
		/// every table), or nil for a one-object table.
		/// </summary>
		/// <param name="skipped">
		/// A table the app never reads: empty even when another app downloaded it into the shared folder, so the pack is the
		/// same whichever apps ran before.
		/// </param>
		private static void PackTable(MemoryStream packed, string dir, string table, bool skipped, bool oneObject)
		{
			string path = Path.Combine(dir, table + ".json");
			string body = !skipped && File.Exists(path) ? File.ReadAllText(path).Trim() : "";
			if (body.Length == 0 || body[0] != (oneObject ? '{' : '['))
			{
				body = oneObject ? "null" : "[]";
			}
			byte[] key = Encoding.UTF8.GetBytes(table);
			if (key.Length < 32)
			{
				packed.WriteByte((byte)(0xa0 | key.Length));
			}
			else
			{
				packed.WriteByte(0xd9);
				packed.WriteByte((byte)key.Length);
			}
			packed.Write(key, 0, key.Length);
			byte[] value = ReSekaiJson.JsonToMsgpack(body);
			packed.Write(value, 0, value.Length);
		}

		// ------------------------------------------------------------------ bundles

		/// <summary>Names from the list that still have to be downloaded, with their dependencies.</summary>
		public static List<string> GetMissingBundles(List<string> bundleNames)
		{
			global::Sekai.AssetBundleManager abm = Bundles;
			var wanted = bundleNames.Where(b => !string.IsNullOrEmpty(b)).Distinct().ToList();
			var unknown = wanted.Where(b => !abm.ExistsBundleFile(b)).ToList();
			if (unknown.Count > 0)
			{
				Debug.LogWarning($"[ReSekaiSync] not in the manifest: {string.Join(", ", unknown)}");
			}
			// Dependencies count too: they are what the models actually load their materials from.
			var all = new HashSet<string>(wanted.Where(abm.ExistsBundleFile));
			foreach (string name in all.ToList())
			{
				foreach (string dependency in abm.GetDependencies(name) ?? Array.Empty<string>()) all.Add(dependency);
			}
			foreach (string name in all) abm.ForgetMissingBundle(name);
			return all.Where(b => abm.ExistsBundleFile(b) && abm.CheckNeedsDownload(b)).ToList();
		}

		/// <summary>
		/// Bundles the official servers keep refusing (403 with a new cookie too) that a download with skipRefused left out,
		/// this run. SekaiMS preloads every MySEKAI bundle of the manifest, and the manifest still lists a few files the
		/// servers no longer give out (mysekai/fixture/mdl_ext0001_door_door1 in 7.2.0.10, which no table names).
		/// </summary>
		public static readonly HashSet<string> Refused = new HashSet<string>();

		/// <param name="skipRefused">
		/// A file refused three times in a row (after a new cookie) is left out and the rest still comes (<see cref="Refused"/>);
		/// two rounds in a row without one file done is the network being refused, and fails as before.
		/// </param>
		public static UniTask DownloadBundlesAsync(List<string> needed, Action<string, float> onProgress, CancellationToken ct, bool skipRefused = false)
		{
			return DownloadBundlesAsync(needed, onProgress, ct, skipRefused, 0);
		}

		private static async UniTask DownloadBundlesAsync(List<string> needed, Action<string, float> onProgress, CancellationToken ct, bool skipRefused, int roundsWithoutProgress)
		{
			if (skipRefused) needed = needed.Where(b => !Refused.Contains(b)).ToList();
			if (needed.Count == 0) return;
			bool mirror = ReSekaiSource.Mirror && !ReSekaiWeb.Active && Last != null;
			int maxFailuresInARow = mirror ? 3 : 6; // the mirror has the official servers behind it
			global::Sekai.AssetBundleManager abm = Bundles;
			if (!ReSekaiSource.Mirror)
			{
				// The start may have left the cookie to the background (manifest from disk).
				await EnsureCookieAsync(false, ct);
				abm.RefreshSignedCookie();
			}
			bool done = false;
			int failures = 0, lastCompleted = 0;
			string error = null;
			string refused = null, refusing = null;
			int refusals = 0;

			async UniTaskVoid HandleError(global::Sekai.AssetBundleManager.DownloadInfo info)
			{
				if (info.CompletedNumber > lastCompleted)
				{
					lastCompleted = info.CompletedNumber;
					failures = 0;
				}
				failures++;
				int code = info.HttpResult != null ? info.HttpResult.StatusCode : 0;
				// What the user reads (the progress line, the final message); the raw result goes to the log.
				error = ReSekaiErrors.Describe(code, info.ResultCode.ToString());
				Debug.LogWarning($"[ReSekaiSync] download error {(code > 0 ? "HTTP " + code : info.ResultCode.ToString())} ({failures} in a row)");
				if (skipRefused && code == 403 && !ReSekaiSource.Mirror)
				{
					string name = BundleOfUrl(needed, info.BundleUrl);
					refusals = name != null && name == refusing ? refusals + 1 : 1;
					refusing = name;
					if (name != null && refusals >= 3)
					{
						refused = name;
						info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Cancel;
						return;
					}
				}
				if (ct.IsCancellationRequested || failures > maxFailuresInARow)
				{
					info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Cancel;
					return;
				}
				try
				{
					onProgress?.Invoke($"{error}，第 {failures} 次重试…", info.AllProgress);
					if (code == 403 && !ReSekaiSource.Mirror)
					{
						await EnsureCookieAsync(true, ct);
						abm.RefreshSignedCookie();
					}
					await UniTask.Delay(Math.Min(8000, 500 * failures * failures), DelayType.Realtime, cancellationToken: ct);
					info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Retry;
				}
				catch (OperationCanceledException)
				{
					info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Cancel;
				}
				catch (Exception ex)
				{
					Debug.LogException(ex);
					info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Retry;
				}
			}

			abm.StartBundleListDownload(
				needed,
				info =>
				{
					if (ct.IsCancellationRequested)
					{
						// Finishes the files in flight, so nothing half-written is left behind.
						info.ErrorAction = global::Sekai.AssetBundleManager.DownloadErrorAction.Cancel;
						onProgress?.Invoke("正在取消…", info.AllProgress);
						return;
					}
					double total = info.TotalFileSize / (1024.0 * 1024.0);
					onProgress?.Invoke($"下载 {info.CompletedNumber}/{info.FileNumber}（{total * info.AllProgress:F0}/{total:F0} MB）", Mathf.Clamp01(info.AllProgress));
				},
				info => done = true,
				info => HandleError(info).Forget(),
				parallelDLSize: 4);

			await UniTask.WaitUntil(() => done);
			ct.ThrowIfCancellationRequested();
			if (refused != null)
			{
				int stuck = lastCompleted > 0 ? 0 : roundsWithoutProgress + 1;
				if (stuck < 2)
				{
					Refused.Add(refused);
					Debug.LogWarning($"[ReSekaiSync] the servers refuse {refused} (403 with a new cookie); left out");
					await DownloadBundlesAsync(needed.Where(b => abm.ExistsBundleFile(b) && abm.CheckNeedsDownload(b)).ToList(), onProgress, ct, true, stuck);
					return;
				}
			}
			int left = needed.Count(abm.CheckNeedsDownload);
			if (left > 0 && mirror && ReSekaiSource.FallBack(error ?? "unknown"))
			{
				onProgress?.Invoke("镜像下载失败，改用官方…", 0f);
				await PrepareOfficialAsync(Last, false, _ => { }, ct);
				await DownloadBundlesAsync(needed.Where(b => abm.ExistsBundleFile(b) && abm.CheckNeedsDownload(b)).ToList(), onProgress, ct, skipRefused, 0);
				return;
			}
			if (left > 0)
			{
				throw new Exception($"还有 {left} 个文件没下载完（{error ?? "未知错误"}），再点一次会接着下");
			}
		}

		/// <summary>The bundle of the list a download address is for (the address ends in the bundle's name).</summary>
		private static string BundleOfUrl(List<string> names, string url)
		{
			if (string.IsNullOrEmpty(url)) return null;
			int query = url.IndexOf('?');
			string path = Uri.UnescapeDataString(query >= 0 ? url.Substring(0, query) : url);
			return names.FirstOrDefault(n => path.EndsWith("/" + n, StringComparison.Ordinal));
		}

		/// <summary>Files of the given bundles and their dependencies that are on disk.</summary>
		public static List<string> GetStoragePaths(List<string> bundleNames)
		{
			global::Sekai.AssetBundleManager abm = Bundles;
			var all = new HashSet<string>(bundleNames.Where(b => !string.IsNullOrEmpty(b) && abm.ExistsBundleFile(b)));
			foreach (string name in all.ToList())
			{
				foreach (string dependency in abm.GetDependencies(name) ?? Array.Empty<string>()) all.Add(dependency);
			}
			return all.Select(abm.GetDownloadedBundlePath).Where(p => p != null).Distinct().ToList();
		}

		// ------------------------------------------------------------------ http

		public class HttpStatusException : Exception
		{
			public long Code { get; }

			public HttpStatusException(long code, string message) : base(message)
			{
				Code = code;
			}
		}

		public static async UniTask<byte[]> GetBytesAsync(string url, CancellationToken ct, int timeoutSec)
		{
			using (UnityWebRequest req = UnityWebRequest.Get(url))
			{
				req.timeout = timeoutSec;
				try
				{
					await req.SendWebRequest().ToUniTask(cancellationToken: ct);
				}
				catch (UnityWebRequestException)
				{
				}
				if (req.result != UnityWebRequest.Result.Success)
				{
					throw new HttpStatusException(req.responseCode, $"{new Uri(url).Host} 返回 {req.responseCode} {req.error}" + ReSekaiSource.OfficialHint(url, req.responseCode));
				}
				return req.downloadHandler.data;
			}
		}
	}
}
