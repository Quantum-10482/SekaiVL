using CP;
using UnityEngine;

namespace Sekai
{
	public class EnvironmentConfig
	{
		// Master data sources. MoeSekai (default) answers with a Last-Modified and no ETag; its other host,
		// metadata.exmeaning.com, is left out: its edge keeps files for 2 hours, so a new version could come with old tables.
		public const string DEFAULT_MASTER_DATA_BASE_URL = "https://metadata.pjsk.moe/jp/";
		public const string GITHUB_MASTER_DATA_BASE_URL = "https://raw.githubusercontent.com/StarMoe-org/moesekai-masterdata-jp/main/";
		public const string MIRROR_GHFAST_MASTER_DATA_BASE_URL = "https://ghfast.top/https://raw.githubusercontent.com/StarMoe-org/moesekai-masterdata-jp/main/";
		public const string MIRROR_GHPROXY_MASTER_DATA_BASE_URL = "https://gh-proxy.com/https://raw.githubusercontent.com/StarMoe-org/moesekai-masterdata-jp/main/";
		public const string PREF_MASTER_DATA_BASE_URL = "MASTER_DATA_BASE_URL";

		/// <summary>The sources offered on the settings page, also the order they are tried in.</summary>
		public static readonly string[] MasterDataSourceNames = { "MoeSekai 源", "GitHub", "ghfast", "gh-proxy" };

		public static readonly string[] MasterDataSourceUrls =
		{
			DEFAULT_MASTER_DATA_BASE_URL, GITHUB_MASTER_DATA_BASE_URL, MIRROR_GHFAST_MASTER_DATA_BASE_URL, MIRROR_GHPROXY_MASTER_DATA_BASE_URL
		};

		public const string SIGNED_COOKIE_URL_BASE = "https://issue.sekai.colorfulpalette.org/";
		public const string VERSION_API_URL_BASE_FORMAT = "https://game-version.sekai.colorfulpalette.org/{0}/{1}";

		private static AppInfoResponse appInfo;
		private static ApplicationLocalVersionData versionData;

		public static string ClientVersionAPI { get; set; } = "7.1.0";
		public static string ClientAppHash { get; set; } = "833770f2-7169-40b3-bb69-c0d27f312156";
		public static string EnvironmentProfile { get; set; } = "production";

		public static string SignedCookieAPIUrlBase => SIGNED_COOKIE_URL_BASE;

		public static string MasterDataBaseUrl
		{
			get
			{
				// An address shared by all ReSekai apps (the launcher's settings page) goes before the app's own.
				string shared = ReSekai.ReSekaiShared.MasterAddress;
				if (shared != null) return shared;
				string saved = PlayerPrefs.GetString(PREF_MASTER_DATA_BASE_URL, DEFAULT_MASTER_DATA_BASE_URL);
				if (string.IsNullOrEmpty(saved)) return DEFAULT_MASTER_DATA_BASE_URL;
				return saved.EndsWith("/") ? saved : (saved + "/");
			}
			set
			{
				string v = string.IsNullOrEmpty(value) ? DEFAULT_MASTER_DATA_BASE_URL : value.Trim();
				if (!v.EndsWith("/")) v += "/";
				PlayerPrefs.SetString(PREF_MASTER_DATA_BASE_URL, v);
				PlayerPrefs.Save();
			}
		}

		public static AppInfoResponse AppInfo => appInfo;

		public static string AssetBundleUrlBase
		{
			get
			{
				if (appInfo != null)
				{
					return $"https://{appInfo.profile}-{appInfo.assetbundleHostHash}-assetbundle.sekai.colorfulpalette.org/";
				}
				global::CP.LogUtility.LogError("[EnvironmentConfig] appInfo is null");
				return string.Empty;
			}
		}

		public static string AssetBundleSecondaryUrlBase
		{
			get
			{
				if (appInfo != null)
				{
					return $"https://{appInfo.profile}-{appInfo.assetbundleHostHash}-assetbundle.sekai.colorfulpalette.net/";
				}
				return string.Empty;
			}
		}

		public static string AssetBundleInfoUrlBase
		{
			get
			{
				if (appInfo != null)
				{
					return $"https://{appInfo.profile}-{appInfo.assetbundleHostHash}-assetbundle-info.sekai.colorfulpalette.org/api/";
				}
				global::CP.LogUtility.LogError("[EnvironmentConfig] appInfo is null");
				return string.Empty;
			}
		}

		public static ApplicationLocalVersionData VersionData
		{
			get
			{
				if (versionData == null)
				{
					versionData = ApplicationLocalVersionData.LoadFromStorage();
				}
				return versionData;
			}
			set
			{
				versionData = value;
			}
		}

		public static string AssetBundleDataVersion => VersionData?.AssetVersion ?? string.Empty;

		public static string AssetHash => VersionData?.AssetHash ?? string.Empty;

		public static bool EnableDebugger => false;
		public static bool EnableErrorSound => false;

		public static void SetAppInfo(AppInfoResponse response)
		{
			appInfo = response;
		}

		public static void SetupLogFliter()
		{
		}
	}
}
