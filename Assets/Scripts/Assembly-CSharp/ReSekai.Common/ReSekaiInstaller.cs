using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// Puts a downloaded release (<see cref="ReSekaiUpdate"/>) in place of this app.
	/// Windows: the zip is unpacked into _update in the app's own folder; then the new version is started from there with
	/// "-resekai-apply-update", waits for this one to end, copies its files over (all of them or none, and only its own: what
	/// the user keeps there stays), starts the app again and goes. Android: the system's package installer.
	/// </summary>
	public static class ReSekaiInstaller
	{
		/// <summary>The app's file in a release, or null where it cannot be installed from here.</summary>
		public static string FileName(string version)
		{
#if UNITY_STANDALONE_WIN
			return $"{ReSekaiApp.Product}-Windows-{version}.zip";
#elif UNITY_ANDROID
			return $"{ReSekaiApp.Product}-Android-{version}.apk";
#else
			return null;
#endif
		}

		/// <summary>The app ends and comes back by itself (Windows), instead of the system asking (Android).</summary>
		public static bool Restarts => Application.platform != RuntimePlatform.Android;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
		private const string ApplySwitch = "-resekai-apply-update";

		/// <summary>The folder the app is in.</summary>
		private static string Home => Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));

		public static string Folder => Path.Combine(Home, "_update");

		private static string Unpacked => Path.Combine(Folder, "new");

		/// <summary>Why this copy cannot be updated from here, or null.</summary>
		public static string WhyNot()
		{
			if (Path.GetFileName(Path.GetFullPath(Application.dataPath)) != ReSekaiApp.Product + "_Data") return "程序改过文件名，不能自动更新，已打开发布页";
			try
			{
				Directory.CreateDirectory(Folder);
				string probe = Path.Combine(Folder, "probe");
				File.WriteAllText(probe, string.Empty);
				File.Delete(probe);
				return null;
			}
			catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
			{
				return "程序所在的文件夹不能写入，已打开发布页";
			}
		}

		/// <summary>Unpacks the release next to the app.</summary>
		public static UniTask PrepareAsync(string file, CancellationToken ct)
		{
			string to = Unpacked, exe = ReSekaiApp.Product + ".exe";
			return UniTask.RunOnThreadPool(() =>
			{
				if (Directory.Exists(to)) Directory.Delete(to, true);
				ReSekaiUnzip.Extract(file, to, exe, ct);
			}, cancellationToken: ct);
		}

		public static void Install(string file)
		{
			string exe = Path.Combine(Unpacked, ReSekaiApp.Product + ".exe");
			string log = Path.Combine(Folder, "update.log");
			Launch(exe, $"-batchmode -nographics -logFile \"{log}\" {ApplySwitch} \"{Path.Combine(Home, ".")}\" {GetCurrentProcessId()}", Unpacked); // the dot: E:\ would end in \"
			Application.Quit();
		}

		public static string TakeFailure() => null;

		// ------------------------------------------------------------------ the new version, installing itself

		/// <summary>Runs before anything else of the app: the start that installs, or tidying up after one.</summary>
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void OnStart()
		{
			string[] args = Environment.GetCommandLineArgs();
			int i = Array.IndexOf(args, ApplySwitch);
			if (i >= 0 && i + 2 < args.Length)
			{
				Apply(args[i + 1], args[i + 2]);
				return;
			}
			string folder = Folder, done = Path.Combine(folder, "done.txt"), failed = Path.Combine(folder, "failed.txt");
			if (File.Exists(failed)) lastFailure = File.ReadAllText(failed);
			else if (!File.Exists(done)) return; // nothing, or a download to go on with
			new Thread(() =>
			{
				// The one that installed may need a moment to be gone. The two marks go last, so what is left is tried again next time.
				for (int n = 0; n < 20; n++)
				{
					Thread.Sleep(1000);
					try
					{
						foreach (string d in Directory.GetDirectories(folder)) Directory.Delete(d, true);
						foreach (string f in Directory.GetFiles(folder))
						{
							if (f != done && f != failed) File.Delete(f);
						}
						Directory.Delete(folder, true);
						return;
					}
					catch (Exception)
					{
					}
				}
			}) { IsBackground = true }.Start();
		}

		private static string lastFailure;

		/// <summary>What the last update said when it did not work (the old version is still there), once; null when it did.</summary>
		public static string TakeLastFailure()
		{
			string f = lastFailure;
			lastFailure = null;
			return f;
		}

		private static void Apply(string home, string pid)
		{
			home = Path.GetFullPath(home);
			string folder = Path.Combine(home, "_update");
			string from = Path.GetDirectoryName(Path.GetFullPath(Application.dataPath));
			try
			{
				WaitForEnd(uint.Parse(pid));
				ReSekaiFileSwap.Replace(from, home, Path.Combine(folder, "old"));
				File.WriteAllText(Path.Combine(folder, "done.txt"), Application.version);
			}
			catch (Exception ex)
			{
				Debug.LogException(ex);
				try
				{
					File.WriteAllText(Path.Combine(folder, "failed.txt"), ex.Message);
				}
				catch (Exception)
				{
				}
			}
			try
			{
				Launch(Path.Combine(home, ReSekaiApp.Product + ".exe"), string.Empty, home);
			}
			finally
			{
				// Nothing of this start was set up: no need to end it properly.
				TerminateProcess(GetCurrentProcess(), 0);
			}
		}

		/// <summary>Waits for the old version to end; one that hangs on its way out is ended.</summary>
		private static void WaitForEnd(uint pid)
		{
			IntPtr process = OpenProcess(0x00100001, false, pid); // SYNCHRONIZE | PROCESS_TERMINATE
			if (process == IntPtr.Zero) return;
			if (WaitForSingleObject(process, 30000) != 0)
			{
				TerminateProcess(process, 1);
				WaitForSingleObject(process, 5000);
			}
			CloseHandle(process);
		}

		private static void Launch(string exe, string arguments, string folder)
		{
			long code = ShellExecuteW(IntPtr.Zero, "open", exe, arguments, folder, 1).ToInt64();
			if (code <= 32) throw new IOException($"启动不了 {Path.GetFileName(exe)}（{code}）");
		}

		[DllImport("shell32.dll", CharSet = CharSet.Unicode)]
		private static extern IntPtr ShellExecuteW(IntPtr window, string verb, string file, string parameters, string directory, int show);

		[DllImport("kernel32.dll")]
		private static extern uint GetCurrentProcessId();

		[DllImport("kernel32.dll")]
		private static extern IntPtr GetCurrentProcess();

		[DllImport("kernel32.dll")]
		private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

		[DllImport("kernel32.dll")]
		private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

		[DllImport("kernel32.dll")]
		private static extern bool TerminateProcess(IntPtr process, uint code);

		[DllImport("kernel32.dll")]
		private static extern bool CloseHandle(IntPtr handle);
#elif UNITY_ANDROID && !UNITY_EDITOR
		public static string Folder => Path.Combine(Application.temporaryCachePath, "update");

		public static string TakeLastFailure() => null;

		public static string WhyNot() => null;

		public static UniTask PrepareAsync(string file, CancellationToken ct) => UniTask.CompletedTask;

		public static void Install(string file)
		{
			using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
			using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
			using (var installer = new AndroidJavaClass("com.resekai.common.ReSekaiInstaller"))
			{
				installer.CallStatic("install", activity, file);
			}
		}

		/// <summary>Why the install ended without installing, once; null while it goes on.</summary>
		public static string TakeFailure()
		{
			if (Time.frameCount % 15 != 0) return null;
			using (var installer = new AndroidJavaClass("com.resekai.common.ReSekaiInstaller"))
			{
				return installer.CallStatic<string>("takeFailure");
			}
		}
#else
		public static string Folder => Path.Combine(Application.temporaryCachePath, "update");

		public static string TakeLastFailure() => null;

		public static string WhyNot() => "这里不能自动更新，已打开发布页";

		public static UniTask PrepareAsync(string file, CancellationToken ct) => UniTask.CompletedTask;

		public static void Install(string file)
		{
		}

		public static string TakeFailure() => null;
#endif
	}

	/// <summary>Copies a folder's files over another's: all of them, or (when one cannot be replaced) none.</summary>
	public static class ReSekaiFileSwap
	{
		private const string Suffix = ".resekai-new";

		/// <summary>How long a file somebody still holds is tried.</summary>
		public static int PatienceMs = 15000;

		public static void Replace(string from, string to, string backup)
		{
			from = Path.GetFullPath(from).TrimEnd('/', '\\');
			string[] files = Directory.GetFiles(from, "*", SearchOption.AllDirectories);
			var names = new string[files.Length];
			for (int i = 0; i < files.Length; i++) names[i] = files[i].Substring(from.Length + 1);
			if (Directory.Exists(backup)) Directory.Delete(backup, true);

			// The long part first, with the old version untouched: everything beside its place.
			int copied = 0, swapped = 0;
			try
			{
				for (; copied < names.Length; copied++)
				{
					string target = Path.Combine(to, names[copied]);
					Directory.CreateDirectory(Path.GetDirectoryName(target));
					File.Copy(files[copied], target + Suffix, true);
				}
				for (; swapped < names.Length; swapped++)
				{
					string target = Path.Combine(to, names[swapped]), old = Path.Combine(backup, names[swapped]);
					Directory.CreateDirectory(Path.GetDirectoryName(old));
					if (File.Exists(target)) Retry(() => File.Move(target, old));
					try
					{
						Retry(() => File.Move(target + Suffix, target));
					}
					catch
					{
						if (File.Exists(old)) File.Move(old, target);
						throw;
					}
				}
			}
			catch
			{
				for (int i = swapped - 1; i >= 0; i--)
				{
					string target = Path.Combine(to, names[i]), old = Path.Combine(backup, names[i]);
					Retry(() => File.Delete(target));
					if (File.Exists(old)) Retry(() => File.Move(old, target));
				}
				for (int i = 0; i < names.Length; i++)
				{
					try
					{
						File.Delete(Path.Combine(to, names[i]) + Suffix);
					}
					catch (Exception)
					{
					}
				}
				throw;
			}
		}

		private static void Retry(Action action)
		{
			DateTime end = DateTime.UtcNow.AddMilliseconds(PatienceMs);
			while (true)
			{
				try
				{
					action();
					return;
				}
				catch (Exception ex) when ((ex is IOException || ex is UnauthorizedAccessException) && DateTime.UtcNow < end)
				{
					Thread.Sleep(250);
				}
			}
		}
	}

	/// <summary>Unpacks a release's zip (stored and deflated entries) from disk; ZipArchive is in an assembly Unity does not reference.</summary>
	public static class ReSekaiUnzip
	{
		/// <summary>The folder in the zip that holds <paramref name="marker"/> becomes <paramref name="to"/>.</summary>
		public static void Extract(string zip, string to, string marker, CancellationToken ct)
		{
			using (var s = new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
			{
				byte[] tail = Read(s, Math.Max(0L, s.Length - 22 - 0xFFFF), (int)Math.Min(s.Length, 22 + 0xFFFF));
				int end = tail.Length - 22;
				while (end >= 0 && U32(tail, end) != 0x06054b50u) end--;
				if (end < 0) throw new InvalidDataException("压缩包不完整");
				byte[] list = Read(s, U32(tail, end + 16), (int)U32(tail, end + 12));
				int count = U16(tail, end + 10);

				string root = null;
				for (int pass = 0; pass < 2; pass++)
				{
					int at = 0;
					for (int n = 0; n < count; n++)
					{
						if (at + 46 > list.Length || U32(list, at) != 0x02014b50u) throw new InvalidDataException("压缩包目录损坏");
						int nameLength = U16(list, at + 28);
						string name = Encoding.UTF8.GetString(list, at + 46, nameLength).Replace('\\', '/');
						int entry = at;
						at += 46 + nameLength + U16(list, at + 30) + U16(list, at + 32);
						if (name.EndsWith("/", StringComparison.Ordinal)) continue;
						if (pass == 0)
						{
							if (name == marker || name.EndsWith("/" + marker, StringComparison.Ordinal))
							{
								string folder = name.Substring(0, name.Length - marker.Length);
								if (root == null || folder.Length < root.Length) root = folder;
							}
							continue;
						}
						ct.ThrowIfCancellationRequested();
						if (!name.StartsWith(root, StringComparison.Ordinal)) continue;
						Extract(s, list, entry, Inside(to, name.Substring(root.Length)));
					}
					if (root == null) throw new InvalidDataException("压缩包里没有 " + marker);
				}
			}
		}

		private static void Extract(FileStream s, byte[] list, int at, string target)
		{
			int method = U16(list, at + 10);
			long packed = U32(list, at + 20), size = U32(list, at + 24), header = U32(list, at + 42);
			byte[] local = Read(s, header, 30);
			if (U32(local, 0) != 0x04034b50u) throw new InvalidDataException("压缩包损坏");
			s.Position = header + 30 + U16(local, 26) + U16(local, 28);
			Directory.CreateDirectory(Path.GetDirectoryName(target));
			using (var o = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
			{
				var buffer = new byte[1 << 16];
				Stream from = method == 8 ? new DeflateStream(s, CompressionMode.Decompress, true) : method == 0 ? (Stream)s : throw new InvalidDataException("压缩方式不支持");
				long left = method == 0 ? packed : size;
				while (left > 0)
				{
					int got = from.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
					if (got <= 0) throw new InvalidDataException("压缩包不完整");
					o.Write(buffer, 0, got);
					left -= got;
				}
				if (from != s) from.Dispose();
			}
		}

		/// <summary>The path of an entry; never outside <paramref name="to"/>.</summary>
		private static string Inside(string to, string name)
		{
			string root = Path.GetFullPath(to).TrimEnd('/', '\\') + Path.DirectorySeparatorChar, path = Path.GetFullPath(Path.Combine(root, name));
			if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("压缩包里的路径不对：" + name);
			return path;
		}

		private static byte[] Read(FileStream s, long at, int length)
		{
			var data = new byte[length];
			s.Position = at;
			for (int got = 0; got < length;)
			{
				int n = s.Read(data, got, length - got);
				if (n <= 0) throw new InvalidDataException("压缩包不完整");
				got += n;
			}
			return data;
		}

		private static int U16(byte[] d, int at) => d[at] | d[at + 1] << 8;

		private static uint U32(byte[] d, int at) => (uint)(d[at] | d[at + 1] << 8 | d[at + 2] << 16 | d[at + 3] << 24);
	}
}
