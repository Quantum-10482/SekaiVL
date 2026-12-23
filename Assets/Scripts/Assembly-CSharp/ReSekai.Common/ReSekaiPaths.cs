using System;
using System.IO;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Where the ReSekai apps keep files. Internal storage is under the company folder "ReSekai"
	/// (Windows: %USERPROFILE%\AppData\LocalLow\ReSekai\&lt;product&gt;, settings in HKCU\Software\ReSekai\&lt;product&gt;);
	/// files made for the user go to the system folders under the product name (Videos\SekaiVL).
	/// </summary>
	public static class ReSekaiPaths
	{
		private static string appData;

		/// <summary>This app's own folder (Application.persistentDataPath). First read on the main thread (done at startup).</summary>
		public static string AppData => appData ?? (appData = Application.persistentDataPath);

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void Init()
		{
			appData = null;
			_ = AppData;
		}

		/// <summary>
		/// Folder shared by all ReSekai apps on this computer (LocalLow\ReSekai\Shared): settings.json, and by default
		/// the download cache. Android keeps it inside the app, apps there cannot share files.
		/// </summary>
		public static string Shared
		{
			get
			{
#if (UNITY_ANDROID || UNITY_WEBGL) && !UNITY_EDITOR
				return Path.Combine(AppData, "Shared");
#else
				return Path.Combine(Path.GetDirectoryName(AppData.TrimEnd('/', '\\')), "Shared");
#endif
			}
		}

		/// <summary>Root of the shared download cache: Shared, or the folder chosen in the settings.</summary>
		public static string Cache => ReSekaiCache.Root;

		/// <summary>Encrypted asset manifests, one file per asset version.</summary>
		public static string Manifest => Path.Combine(Cache, "manifest");

		/// <summary>Master data JSON (plain, as downloaded), one folder per data version.</summary>
		public static string Master => Path.Combine(Cache, "master");

		/// <summary>
		/// Downloaded bundles, one file per bundle version (see <see cref="BundleFile"/>). In the browser they only live
		/// for the session: the HTTP cache keeps them between visits (<see cref="ReSekaiWeb"/>).
		/// </summary>
		public static string Bundles => ReSekaiWeb.Active ? ReSekaiWeb.SessionFolder + "/bundles" : Path.Combine(Cache, "bundles");

		/// <summary>Bundles converted for desktop GPUs.</summary>
		public static string Patched => ReSekaiWeb.Active ? ReSekaiWeb.SessionFolder + "/patched" : Path.Combine(Cache, "patched");

		/// <summary>
		/// File of one bundle version: the game's cache folder and file name plus the version hash, so apps and versions
		/// never overwrite a file another app has open.
		/// </summary>
		public static string BundleFile(string cacheDirectoryName, string cacheFileName, string hash, uint crc)
		{
			string version = string.IsNullOrEmpty(hash) ? crc.ToString("x8") : hash;
			string name = cacheFileName + "." + version;
			return string.IsNullOrEmpty(cacheDirectoryName) ? Bundles + "/" + name : Bundles + "/" + cacheDirectoryName + "/" + name;
		}

		/// <summary>This app's list of the bundles it has (the game's client bundle info); per session in the browser.</summary>
		public static string BundleIndex => ReSekaiWeb.Active ? ReSekaiWeb.SessionFolder + "/data" : Path.Combine(AppData, "data");

		/// <summary>The user's own app data (CP: profile cards).</summary>
		public static string User => Path.Combine(AppData, "user");

		/// <summary>Camera keyframes and other replay settings.</summary>
		public static string Replays => Path.Combine(AppData, "replays");

		/// <summary>Recordings when the system Videos folder is not available.</summary>
		public static string Renders => Path.Combine(AppData, "renders");

		public static string Videos => UserFolder(Environment.SpecialFolder.MyVideos) ?? Renders;

		public static string Documents => UserFolder(Environment.SpecialFolder.MyDocuments) ?? Path.Combine(AppData, "documents");

		public static string Pictures => UserFolder(Environment.SpecialFolder.MyPictures) ?? Path.Combine(AppData, "pictures");

		/// <summary>Gallery folder of recordings on Android (MediaStore relative path).</summary>
		public static string AndroidMovies => "Movies/" + ReSekaiApp.Product;

		/// <summary>Gallery folder of screenshots on Android (MediaStore relative path).</summary>
		public static string AndroidPictures => "Pictures/" + ReSekaiApp.Product;

		private static string UserFolder(Environment.SpecialFolder folder)
		{
#if UNITY_STANDALONE || UNITY_EDITOR
			string root = Environment.GetFolderPath(folder);
			if (!string.IsNullOrEmpty(root)) return Path.Combine(root, ReSekaiApp.Product);
#endif
			return null;
		}
	}
}
