using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace ReSekai
{
	/// <summary>
	/// Where the game's asset bundles come from (settings page 资源来源, kept per app like the other settings).
	/// - Official (default): the game's own route, a signed CloudFront cookie, the app info and the encrypted manifest.
	/// - MoeSekai mirror: storage-2.pjsk.moe keeps the game's Android bundles as they are under their names, with a JSON
	///   index of them (<see cref="ReSekaiWeb.DefaultBundleIndex"/>); nothing is asked of the game's servers.
	/// The index carries the official crc and cache names, so files downloaded either way serve both. When the mirror
	/// does not answer, is behind the game or stops in the middle of a download, the official way takes over
	/// (<see cref="FallBack"/>) until the next sync. The page always uses the mirror (a browser cannot send the cookie).
	/// </summary>
	public static class ReSekaiSource
	{
		public static readonly string[] Names = { "官方", "MoeSekai 镜像" };
		private const int MirrorIndex = 1;
		// Not RESEKAI_ASSET_SOURCE: there 0 was the mirror.
		private const string Pref = "RESEKAI_ASSET_FROM";
		private const string CachedIndexName = "mirror-android.json";
		private static int index = -1;
		private static bool fellBack;

		/// <summary>Index into <see cref="Names"/>; applies from the next sync.</summary>
		public static int Index
		{
			get
			{
				if (index < 0) index = Mathf.Clamp(ReSekaiShared.Int(ReSekaiShared.AssetSource, PlayerPrefs.GetInt(Pref, 0)), 0, Names.Length - 1);
				return index;
			}
			set
			{
				index = Mathf.Clamp(value, 0, Names.Length - 1);
				fellBack = false;
				PlayerPrefs.SetInt(Pref, index);
				PlayerPrefs.Save();
				ReSekaiShared.Follow(ReSekaiShared.AssetSource, index);
			}
		}

		/// <summary>Bundles and their index come from the mirror, with no signature (chosen, and not fallen back from).</summary>
		public static bool Mirror => ReSekaiWeb.Active || (ReSekaiSourcePlatform.IsAndroid && Index == MirrorIndex && !fellBack);

		/// <summary>The mirror is chosen but this run went the official way after it failed.</summary>
		public static bool FellBack => fellBack && !ReSekaiWeb.Active;

		/// <summary>Start of a sync: the chosen source gets its chance again.</summary>
		public static void ResetFallBack() => fellBack = false;

		/// <summary>
		/// Appended to an error from the game's servers (<paramref name="url"/>): a 403 there, before any download, means
		/// they refuse this network, typically a proxy or VPN whose address they block.
		/// </summary>
		public static string OfficialHint(string url, long code)
		{
			if (code != 403) return string.Empty;
			string host;
			try { host = new Uri(url).Host; } catch (UriFormatException) { return string.Empty; }
			return host.Contains("colorfulpalette") ? "。官方服务器拒绝了当前网络（常见于被屏蔽的代理或 VPN），换个网络或关掉代理再试" : string.Empty;
		}

		/// <summary>The mirror failed (<paramref name="reason"/>): the official route until the next sync. False on the page, which has no other way.</summary>
		public static bool FallBack(string reason)
		{
			if (ReSekaiWeb.Active || Index != MirrorIndex) return false;
			fellBack = true;
			Debug.LogWarning("[ReSekaiSource] mirror unavailable, using the official CDN: " + reason);
			return true;
		}

		/// <summary>The asset version the mirror has, from the first bytes of its index (the whole is 15 MB); null when it does not say.</summary>
		public static async UniTask<string> PeekMirrorVersionAsync(CancellationToken ct)
		{
			string slot = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 600).ToString();
			using (UnityWebRequest req = UnityWebRequest.Get(ReSekaiWeb.DefaultBundleIndex + "?t=" + slot))
			{
				req.timeout = 10;
				req.SetRequestHeader("Range", "bytes=0-299");
				try
				{
					await req.SendWebRequest().ToUniTask(cancellationToken: ct);
				}
				catch (UnityWebRequestException)
				{
					return null;
				}
				string head = req.downloadHandler.text ?? string.Empty;
				Match m = Regex.Match(head.Length > 300 ? head.Substring(0, 300) : head, "\"assetVersion\"\\s*:\\s*\"([^\"]+)\"");
				return m.Success ? m.Groups[1].Value : null;
			}
		}

		private static string CachedIndex => Path.Combine(ReSekaiPaths.Manifest, CachedIndexName);

		/// <summary>
		/// The mirror's index, fetched; outside the page a copy stays beside the official manifests for starts without network.
		/// With <paramref name="reuseVersion"/> the copy is used instead when it is of that asset version (15 MB less per start).
		/// </summary>
		public static async UniTask<global::Sekai.AssetBundleInfo> LoadMirrorIndexAsync(CancellationToken ct, string reuseVersion = null)
		{
			if (ReSekaiWeb.Active) return await ReSekaiWeb.LoadBundleIndexAsync(ct);
			if (!string.IsNullOrEmpty(reuseVersion))
			{
				global::Sekai.AssetBundleInfo saved = await LoadCachedMirrorIndexAsync();
				if (saved != null && saved.version == reuseVersion)
				{
					Debug.Log($"[ReSekaiSource] saved mirror index {saved.version} reused");
					return saved;
				}
			}
			string url = ReSekaiWeb.DefaultBundleIndex;
			string json = await ReSekaiWeb.GetIndexText(url, ct);
			global::Sekai.AssetBundleInfo info = await ReSekaiWeb.Run(() => ReSekaiWeb.ParseBundleIndex(json, url), ct);
			try
			{
				ReSekaiCache.WriteAllBytes(CachedIndex, Encoding.UTF8.GetBytes(json), replace: true);
			}
			catch (IOException ex)
			{
				Debug.LogWarning("[ReSekaiSource] index copy: " + ex.Message);
			}
			return info;
		}

		/// <summary>The copy of the mirror's index from the last sync; null when there is none (or on the page).</summary>
		public static async UniTask<global::Sekai.AssetBundleInfo> LoadCachedMirrorIndexAsync()
		{
			string path = CachedIndex;
			if (ReSekaiWeb.Active || !File.Exists(path)) return null;
			try
			{
				return await ReSekaiWeb.Run(() => ReSekaiWeb.ParseBundleIndex(File.ReadAllText(path, Encoding.UTF8), path));
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiSource] cached index: " + ex.Message);
				return null;
			}
		}
	}
}
