using System;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Settings every ReSekai app on this computer reads from one place (Shared/settings.json, where the cache location
	/// already was): interface size, where assets and master data come from, looking for updates. (The master data address
	/// is the one setting kept outside this folder, in EnvironmentConfig: its getter asks <see cref="MasterAddress"/> first.) An app uses a shared
	/// value only when the file has that key; without it (no launcher wrote one) each app keeps its own setting as before.
	/// Changing such a setting in an app's own page changes the shared value too, so the apps and the launcher agree.
	/// Order of precedence stays: command line, then this file, then the app's own value.
	/// </summary>
	public static class ReSekaiShared
	{
		public const string UiSize = "uiSize";
		public const string AssetSource = "assetSource";
		public const string MasterUrl = "masterUrl";
		public const string UpdateAuto = "updateAuto";
		/// <summary>界面颜色 (0 浅色, 1 深色, 2 跟随系统): always shared, every app writes it (ReSekaiGui.ThemeIndex).</summary>
		public const string UiTheme = "uiTheme";

		/// <summary>
		/// What this build knows of the shared settings; the launcher shows a build without it as one that keeps its own.
		/// 1: uiSize, assetSource, masterUrl, updateAuto.
		/// </summary>
		public const int Level = 1;

		/// <summary>
		/// The file every standalone build carries in StreamingAssets (written by ReSekaiBuild): product, version and
		/// <see cref="Level"/>, so that a launcher can tell them without starting the app.
		/// </summary>
		public const string ManifestName = "resekai.json";

		private static JObject data;

		private static JObject Data
		{
			get
			{
				if (data != null) return data;
				try
				{
					string file = ReSekaiCache.SettingsFile;
					if (File.Exists(file)) data = JObject.Parse(File.ReadAllText(file));
				}
				catch (Exception ex)
				{
					Debug.LogWarning("[ReSekaiShared] settings.json: " + ex.Message);
				}
				return data ?? (data = new JObject());
			}
		}

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void Init()
		{
			data = null;
		}

#if (UNITY_STANDALONE_WIN || UNITY_STANDALONE_OSX) && !UNITY_EDITOR
		/// <summary>
		/// Tells the launcher where this app is: Shared/apps/&lt;product&gt;.json with its place, version and <see cref="Level"/>.
		/// On Windows an app can be unpacked anywhere, and after one start the launcher finds it. Not in a -batchmode run
		/// (automation and tests must not move the launcher to another copy).
		/// </summary>
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void RegisterAtStart()
		{
			if (!Application.isBatchMode) Register();
		}

		/// <summary>Writes this app's entry (see <see cref="RegisterAtStart"/>).</summary>
		public static void Register()
		{
			try
			{
				string data = Application.dataPath;   // macOS: <app>/Contents, Windows: <folder>/<product>_Data
#if UNITY_STANDALONE_OSX
				string place = Path.GetDirectoryName(data);
#else
				string place = Path.Combine(Path.GetDirectoryName(data), ReSekaiApp.Product + ".exe");
#endif
				var entry = new JObject
				{
					["product"] = ReSekaiApp.Product,
					["version"] = Application.version,
					["path"] = place.Replace('\\', '/'),
					["sharedSettings"] = Level,
				};
				string file = Path.Combine(ReSekaiPaths.Shared, "apps", ReSekaiApp.Product + ".json");
				string text = entry.ToString();
				if (File.Exists(file) && File.ReadAllText(file) == text) return;
				Directory.CreateDirectory(Path.GetDirectoryName(file));
				ReSekaiCache.WriteAllBytes(file, Encoding.UTF8.GetBytes(text), replace: true);
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiShared] register: " + ex.Message);
			}
		}
#endif

		public static bool Has(string key)
		{
			JToken value = Data[key];
			return value != null && value.Type != JTokenType.Null;
		}

		public static int Int(string key, int fallback)
		{
			try { return Has(key) ? (int)Data[key] : fallback; }
			catch (Exception) { return fallback; }
		}

		public static bool Bool(string key, bool fallback)
		{
			try { return Has(key) ? (bool)Data[key] : fallback; }
			catch (Exception) { return fallback; }
		}

		public static string Text(string key, string fallback)
		{
			try { return Has(key) ? (string)Data[key] : fallback; }
			catch (Exception) { return fallback; }
		}

		/// <summary>
		/// The shared master data address (a whole http(s) address, ending in "/"), or null when there is none: then the
		/// app's own setting counts. Read by EnvironmentConfig.MasterDataBaseUrl; the app's own setting is left as it is.
		/// </summary>
		public static string MasterAddress
		{
			get
			{
				string text = Text(MasterUrl, null);
				if (string.IsNullOrWhiteSpace(text)) return null;
				text = text.Trim();
				if (!Uri.TryCreate(text, UriKind.Absolute, out Uri uri)) return null;
				if ((uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || string.IsNullOrEmpty(uri.Host)) return null;
				return text.EndsWith("/") ? text : text + "/";
			}
		}

		/// <summary>Writes the value when the key is shared already (see the class summary); other keys in the file stay.</summary>
		public static void Follow(string key, JToken value)
		{
			if (!Has(key)) return;
			Put(key, value);
		}

		/// <summary>Sets one key and keeps everything else in the file (also what a newer app or the launcher wrote).</summary>
		public static void Put(string key, JToken value)
		{
			try
			{
				string file = ReSekaiCache.SettingsFile;
				JObject now = File.Exists(file) ? JObject.Parse(File.ReadAllText(file)) : new JObject();
				now[key] = value;
				Directory.CreateDirectory(Path.GetDirectoryName(file));
				ReSekaiCache.WriteAllBytes(file, Encoding.UTF8.GetBytes(now.ToString()), replace: true);
				data = now;
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiShared] settings.json: " + ex.Message);
			}
		}
	}
}
