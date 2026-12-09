using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using ReSekai;

namespace Sekai.VLPlayer
{
	/// <summary>
	/// SekaiVL's part of the shared sync (<see cref="ReSekaiSync"/>): only the master tables the live player reads
	/// (<see cref="MasterDataManager.RequiredMasterJsonFiles"/>), read by its own master data manager from the JSON files.
	/// </summary>
	public static class VLCdnClient
	{
		private static readonly ReSekaiSyncApp App = new ReSekaiSyncApp
		{
			Tag = "VLCdnClient",
			Tables = () => MasterDataManager.RequiredMasterJsonFiles.Select(f => Path.GetFileNameWithoutExtension(f)).ToList(),
			LoadMaster = LoadMasterAsync,
			SetCookie = cookie => CP.SingletonMonoBehaviour<APIManager>.Instance.SignedCookieSignature = cookie
		};

		/// <summary>A sync with the servers finished in this run.</summary>
		public static bool IsCdnReady => ReSekaiSync.Last != null;

		/// <summary>Manifest and master data are loaded (synced, or from the last sync's files): downloaded lives open without network.</summary>
		public static bool IsOfflineReady => ReSekaiSync.IsReady;

		public static string GetMasterCacheDir(string dataVersion) => ReSekaiSync.MasterDir(dataVersion);

		/// <summary>Loads everything the last sync left on disk. No network involved.</summary>
		public static UniTask<bool> LoadCachedAsync(Action<string> onStatus = null) => ReSekaiSync.LoadCachedAsync(App, onStatus);

		public static UniTask<bool> SyncAllAsync(bool forceRefreshCookie = false, Action<string> onStatus = null, CancellationToken ct = default)
			=> ReSekaiSync.SyncAsync(App, forceRefreshCookie, onStatus, ct);

		public static List<string> GetMissingBundles(List<string> bundleNames) => ReSekaiSync.GetMissingBundles(bundleNames);

		public static UniTask DownloadBundlesAsync(List<string> needed, Action<string, float> onProgress, CancellationToken ct)
			=> ReSekaiSync.DownloadBundlesAsync(needed, onProgress, ct);

		public static List<string> GetStoragePaths(List<string> bundleNames) => ReSekaiSync.GetStoragePaths(bundleNames);

		private static async UniTask LoadMasterAsync(string dir, string dataVersion, Action<string> onStatus, CancellationToken ct)
		{
			try
			{
				await CP.SingletonMonoBehaviour<MasterDataManager>.Instance.LoadFromCacheDirectoryAsync(dir, dataVersion);
			}
			catch (JsonException)
			{
				// Cut off or an error page saved as data: start over next time instead of failing forever.
				// Only the tables this app reads; the folder is shared with the other apps.
				foreach (string file in MasterDataManager.RequiredMasterJsonFiles) ReSekaiCache.TryDelete(Path.Combine(dir, file));
				throw new Exception("主数据文件损坏，已清除，请重试");
			}
		}
	}
}
