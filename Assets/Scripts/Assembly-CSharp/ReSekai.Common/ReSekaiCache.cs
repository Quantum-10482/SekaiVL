using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// The download cache shared by all ReSekai apps (manifest, master, bundles, patched under <see cref="Root"/>).
	/// Several apps, and several versions of one app, read and write it at the same time:
	/// - files are written under a temporary name and then moved into place; when the file is already there, another app
	///   stored the same content (bundle files carry their version in the name) and it is kept;
	/// - while apps run nothing is deleted that another app may still need, except by <see cref="Clean"/> and the
	///   cleanup of old versions, which skip files that are open. An app downloads again what it finds missing.
	/// </summary>
	public static class ReSekaiCache
	{
		[Serializable]
		private sealed class Settings
		{
			public string cacheRoot = string.Empty;
		}

		private static string root;
		private static int tempCounter;
		private static readonly string TempTag = Guid.NewGuid().ToString("N").Substring(0, 8);

		/// <summary>Settings of all ReSekai apps on this computer.</summary>
		public static string SettingsFile => Path.Combine(ReSekaiPaths.Shared, "settings.json");

		public static string DefaultRoot => ReSekaiPaths.Shared;

		/// <summary>
		/// Where the cache is for this run. Read at startup; a new location takes effect at the next start. A test run can
		/// start with <c>-cache-root &lt;folder&gt;</c> to use another folder without changing the setting.
		/// </summary>
		public static string Root => root ?? (root = CommandLineRoot() ?? (string.IsNullOrWhiteSpace(ConfiguredRoot) ? DefaultRoot : ConfiguredRoot));

		private static string CommandLineRoot()
		{
			string[] args = Environment.GetCommandLineArgs();
			for (int i = 0; i + 1 < args.Length; i++)
			{
				if (args[i] == "-cache-root" && !string.IsNullOrWhiteSpace(args[i + 1]))
				{
					return Path.GetFullPath(args[i + 1]);
				}
			}
			return null;
		}

		/// <summary>The location in the settings (empty = default); may differ from <see cref="Root"/> until the next start.</summary>
		public static string ConfiguredRoot => ReadSettings().cacheRoot ?? string.Empty;

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void Init()
		{
			root = null;
			_ = Root;
		}

		private static Settings ReadSettings()
		{
			try
			{
				if (File.Exists(SettingsFile))
				{
					return JsonUtility.FromJson<Settings>(File.ReadAllText(SettingsFile)) ?? new Settings();
				}
			}
			catch (Exception ex)
			{
				Debug.LogWarning("[ReSekaiCache] settings: " + ex.Message);
			}
			return new Settings();
		}

		/// <summary>Moves the cache of all apps from their next start (empty = default). Files at the old place stay.</summary>
		public static void SetRoot(string folder)
		{
			Settings settings = ReadSettings();
			settings.cacheRoot = string.IsNullOrWhiteSpace(folder) ? string.Empty : Path.GetFullPath(folder.Trim());
			if (!string.IsNullOrEmpty(settings.cacheRoot))
			{
				Directory.CreateDirectory(settings.cacheRoot);
			}
			WriteAllBytes(SettingsFile, Encoding.UTF8.GetBytes(JsonUtility.ToJson(settings, true)), replace: true);
		}

		// ---------------------------------------------------------------- writing

		/// <summary>A temporary name next to the file, unique for this process and call.</summary>
		public static string TempFor(string path)
		{
			return $"{path}.{TempTag}{Interlocked.Increment(ref tempCounter)}.part";
		}

		/// <summary>
		/// Puts a finished temporary file in place. If the file is there already it is kept and the temporary file is
		/// dropped, unless <paramref name="replace"/>; a file another app has open is kept either way.
		/// </summary>
		public static void Commit(string temp, string path, bool replace = false)
		{
			if (File.Exists(path))
			{
				if (!replace || !TryDelete(path))
				{
					TryDelete(temp);
					return;
				}
			}
			try
			{
				File.Move(temp, path);
			}
			catch (IOException) when (File.Exists(path))
			{
				TryDelete(temp);
			}
		}

		public static void WriteAllBytes(string path, byte[] data, bool replace = false)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			string temp = TempFor(path);
			try
			{
				File.WriteAllBytes(temp, data);
			}
			catch
			{
				TryDelete(temp);
				throw;
			}
			Commit(temp, path, replace);
		}

		public static bool TryDelete(string path)
		{
			try
			{
				if (File.Exists(path))
				{
					File.Delete(path);
				}
				return true;
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return false;
			}
		}

		/// <summary>A complete bundle file of the given size is on disk (stored by this or another app).</summary>
		public static bool IsComplete(string path, long size)
		{
			try
			{
				var info = new FileInfo(path);
				return info.Exists && (size <= 0 || info.Length == size);
			}
			catch (Exception)
			{
				return false;
			}
		}

		// ---------------------------------------------------------------- old versions

		/// <summary>
		/// Keeps <paramref name="current"/> and the newest <paramref name="keep"/> entries of a folder (files or folders,
		/// by last write time) and deletes the rest; entries another app has open stay.
		/// </summary>
		public static void KeepNewest(string folder, int keep, string current = null, bool folders = false, string pattern = "*")
		{
			try
			{
				if (!Directory.Exists(folder))
				{
					return;
				}
				var dir = new DirectoryInfo(folder);
				FileSystemInfo[] items = folders ? (FileSystemInfo[])dir.GetDirectories(pattern) : dir.GetFiles(pattern);
				string currentFull = current != null ? Path.GetFullPath(current).TrimEnd('/', '\\') : null;
				int kept = 0;
				foreach (FileSystemInfo item in items.OrderByDescending(i => i.LastWriteTimeUtc))
				{
					bool isCurrent = currentFull != null && string.Equals(item.FullName.TrimEnd('/', '\\'), currentFull, StringComparison.OrdinalIgnoreCase);
					if (isCurrent || kept++ < keep)
					{
						continue;
					}
					try
					{
						if (item is DirectoryInfo d)
						{
							d.Delete(true);
						}
						else
						{
							item.Delete();
						}
					}
					catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
					{
					}
				}
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				Debug.LogWarning("[ReSekaiCache] " + ex.Message);
			}
		}

		private static int sweepStarted;

		/// <summary>
		/// Once per run, after the asset manifest is loaded: deletes bundle files that are not in it and were not written
		/// for <see cref="KeepDays"/> days (another app on an older version downloads them again if it needs them),
		/// converted copies whose downloaded file is gone, and temporary files left by crashed runs.
		/// </summary>
		public static void SweepOldVersions(IEnumerable<string> currentBundleFiles)
		{
			// The page's bundles only live for the session.
			if (ReSekaiWeb.Active) return;
			if (Interlocked.Exchange(ref sweepStarted, 1) != 0)
			{
				return;
			}
			var current = new HashSet<string>(currentBundleFiles, StringComparer.OrdinalIgnoreCase);
			string bundles = ReSekaiPaths.Bundles;
			string patched = ReSekaiPaths.Patched;
			Task.Run(() =>
			{
				try
				{
					DateTime old = DateTime.UtcNow.AddDays(-KeepDays);
					DateTime stale = DateTime.UtcNow.AddDays(-1);
					var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					int deleted = 0;
					if (Directory.Exists(bundles))
					{
						string bundlesFull = new DirectoryInfo(bundles).FullName.TrimEnd('/', '\\');
						foreach (FileInfo file in new DirectoryInfo(bundles).EnumerateFiles("*", SearchOption.AllDirectories))
						{
							// The same string ReSekaiPaths.BundleFile builds: the patcher's file names hash it.
							string path = bundles + "/" + file.FullName.Substring(bundlesFull.Length + 1).Replace('\\', '/');
							bool isTemp = file.Name.EndsWith(".part", StringComparison.Ordinal);
							if ((isTemp && file.LastWriteTimeUtc < stale) || (!isTemp && !current.Contains(path) && file.LastWriteTimeUtc < old))
							{
								if (TryDelete(file.FullName)) deleted++;
								continue;
							}
							if (!isTemp)
							{
								prefixes.Add(ReSekaiBundlePatcher.PatchedPrefix(path));
							}
						}
					}
					if (Directory.Exists(patched))
					{
						foreach (FileInfo file in new DirectoryInfo(patched).EnumerateFiles())
						{
							bool isTemp = file.Name.EndsWith(".part", StringComparison.Ordinal);
							bool orphan = !isTemp && file.Name.Length > 16 && !prefixes.Contains(file.Name.Substring(0, 16)) && file.LastWriteTimeUtc < stale;
							if ((isTemp && file.LastWriteTimeUtc < stale) || orphan)
							{
								if (TryDelete(file.FullName)) deleted++;
							}
						}
					}
					if (deleted > 0)
					{
						Debug.Log($"[ReSekaiCache] removed {deleted} old files");
					}
				}
				catch (Exception ex)
				{
					Debug.LogWarning("[ReSekaiCache] sweep: " + ex.Message);
				}
			});
		}

		public const int KeepDays = 14;

		// ---------------------------------------------------------------- whole cache

		/// <summary>Size of the whole cache in bytes (walks the folders: call off the main thread).</summary>
		public static long Size()
		{
			long total = 0;
			foreach (string dir in CacheFolders())
			{
				try
				{
					if (Directory.Exists(dir))
					{
						total += new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
					}
				}
				catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
				{
				}
			}
			return total;
		}

		/// <summary>
		/// Deletes the cache of all apps. Files another app has open stay. Every app downloads again what it needs.
		/// Returns the bytes freed and the number of files that stayed.
		/// </summary>
		public static (long freed, int kept) Clean()
		{
			long freed = 0;
			int kept = 0;
			foreach (string dir in CacheFolders())
			{
				if (!Directory.Exists(dir))
				{
					continue;
				}
				foreach (FileInfo file in new DirectoryInfo(dir).GetFiles("*", SearchOption.AllDirectories))
				{
					long length = file.Length;
					if (TryDelete(file.FullName))
					{
						freed += length;
					}
					else
					{
						kept++;
					}
				}
				foreach (DirectoryInfo sub in new DirectoryInfo(dir).GetDirectories("*", SearchOption.AllDirectories).OrderByDescending(d => d.FullName.Length))
				{
					try
					{
						if (!sub.EnumerateFileSystemInfos().Any())
						{
							sub.Delete();
						}
					}
					catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
					{
					}
				}
			}
			return (freed, kept);
		}

		private static IEnumerable<string> CacheFolders()
		{
			yield return ReSekaiPaths.Bundles;
			yield return ReSekaiPaths.Patched;
			yield return ReSekaiPaths.Manifest;
			yield return ReSekaiPaths.Master;
		}
	}
}
