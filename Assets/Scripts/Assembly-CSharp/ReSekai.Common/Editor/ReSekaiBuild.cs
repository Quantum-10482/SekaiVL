using System;
using System.IO;
using System.Linq;
using ReSekai;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Windows x64 build: <c>-executeMethod ReSekaiWindowsBuild.Run [-out Build/Windows/SekaiVL.exe] [-release] [-mono]</c>.</summary>
public static class ReSekaiWindowsBuild
{
	public static void Run()
	{
		ReSekaiApp.Info app = ReSekaiBuild.App();
		string destination = Path.GetFullPath(ReSekaiBuild.Arg("-out") ?? $"Build/Windows/{app.Product}.exe");
		Directory.CreateDirectory(Path.GetDirectoryName(destination));

		// OpenGLCore, which the converted GLES3 shaders of the official bundles need. Scripts on IL2CPP (about 15% less main
		// thread per frame than Mono; a clean build takes ~12 min and needs the Visual Studio C++ build tools); -mono builds them
		// on Mono instead, quicker for test builds.
		bool mono = Environment.GetCommandLineArgs().Contains("-mono");
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, mono ? ScriptingImplementation.Mono2x : ScriptingImplementation.IL2CPP);
		PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
		PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.OpenGLCore });
		PlayerSettings.defaultIsNativeResolution = false;
		PlayerSettings.defaultScreenWidth = 1600;
		PlayerSettings.defaultScreenHeight = 900;
		PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
		PlayerSettings.resizableWindow = true;
		PlayerSettings.runInBackground = true;
		PlayerSettings.stripEngineCode = false;
		// HDR display output is a macOS experiment (ReSekaiMacBuild -hdrdisplay); a Mac build leaves it in ProjectSettings.
		PlayerSettings.allowHDRDisplaySupport = false;
		PlayerSettings.useHDRDisplay = false;

		ReSekaiBuild.ApplyIcon(app);
		ReSekaiMacBuild.RestoreShaders();   // never ship shaders a killed macOS build left converted
		ReSekaiBuild.Build(destination, BuildTarget.StandaloneWindows64);
		MoveDebugFolders(Path.GetDirectoryName(destination), app.Product);

		// Valve's licence goes beside openvr_api.dll (SekaiVL's VR).
		string plugins = Path.Combine(Path.GetDirectoryName(destination), Path.GetFileNameWithoutExtension(destination) + "_Data", "Plugins", "x86_64");
		if (File.Exists(Path.Combine(plugins, "openvr_api.dll")))
		{
			File.Copy("Assets/Plugins/OpenVR/LICENSE-openvr.txt", Path.Combine(plugins, "LICENSE-openvr.txt"), true);
		}
	}

	/// <summary>
	/// IL2CPP leaves its generated C++ and symbols (&lt;Product&gt;_BackUpThisFolder_ButDontShipItWithYourGame, ~1.8 GB) in the player
	/// folder, and Burst its debug information: both go beside it into "&lt;folder&gt;-debug", so the folder holds only what ships.
	/// </summary>
	private static void MoveDebugFolders(string folder, string product)
	{
		string debug = folder.TrimEnd('\\', '/') + "-debug";
		foreach (string name in new[] { product + "_BackUpThisFolder_ButDontShipItWithYourGame", product + "_BurstDebugInformation_DoNotShip" })
		{
			string from = Path.Combine(folder, name);
			if (!Directory.Exists(from)) continue;
			string to = Path.Combine(debug, name);
			if (Directory.Exists(to)) Directory.Delete(to, true);
			Directory.CreateDirectory(debug);
			Directory.Move(from, to);
			Debug.Log($"[ReSekaiBuild] {name} moved to {debug}");
		}
	}
}

/// <summary>
/// macOS Apple Silicon app (Metal): <c>-executeMethod ReSekaiMacBuild.Run [-out Build/macOS/SekaiVL.app] [-release] [-il2cpp]</c>.
/// Scripts on Mono unless -il2cpp: the recorder starts ffmpeg with Process.Start, which IL2CPP does not implement.
/// The project's own shaders are GLSL only (rebuilt from the game's GLES3 programs); for the build they are converted to HLSL
/// (Native~/macOS/glsl2hlsl.py), which Unity compiles for Metal, and put back afterwards: the files in the project stay GLSL.
/// </summary>
public static class ReSekaiMacBuild
{
	public static void Run()
	{
		ReSekaiApp.Info app = ReSekaiBuild.App();
		string destination = Path.GetFullPath(ReSekaiBuild.Arg("-out") ?? $"Build/macOS/{app.Product}.app");
		Directory.CreateDirectory(Path.GetDirectoryName(destination));

		bool il2cpp = Environment.GetCommandLineArgs().Contains("-il2cpp");
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, il2cpp ? ScriptingImplementation.IL2CPP : ScriptingImplementation.Mono2x);
		PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);
		PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[] { GraphicsDeviceType.Metal });
		SetArchitecture("ARM64");
		PlayerSettings.defaultIsNativeResolution = false;
		PlayerSettings.defaultScreenWidth = 1600;
		PlayerSettings.defaultScreenHeight = 900;
		PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
		PlayerSettings.resizableWindow = true;
		PlayerSettings.runInBackground = true;
		PlayerSettings.stripEngineCode = false;
		// -hdrdisplay: lets the player switch the display to HDR output at run time (HDROutputSettings). Set on every
		// build so that a build without the switch is as before.
		PlayerSettings.allowHDRDisplaySupport = Environment.GetCommandLineArgs().Contains("-hdrdisplay");
		PlayerSettings.useHDRDisplay = PlayerSettings.allowHDRDisplaySupport;

		ReSekaiBuild.ApplyIcon(app);
		RestoreShaders();   // left over from a build that was killed
		try
		{
			ConvertShaders();
			ReSekaiBuild.Build(destination, BuildTarget.StandaloneOSX);
		}
		finally
		{
			RestoreShaders();
		}
		SetLanguage(Path.Combine(destination, "Contents", "Info.plist"));
		if (UsesCri()) BuildAudio(Path.Combine(destination, "Contents", "PlugIns", "cri_ware_unity.bundle"));
		if (HasPlugin("*Live2DCubismCore*")) BuildLive2D(Path.Combine(destination, "Contents", "PlugIns", "Live2DCubismCore.bundle"));
		if (HasPlugin("xlua.*")) BuildNative("build_xlua.sh", Path.Combine(destination, "Contents", "PlugIns", "xlua.bundle"), "macOS xLua 库编译失败（需要 Xcode 命令行工具）");
		if (HasRecorder()) BuildHdrEncoder(Path.Combine(destination, "Contents", "Helpers", "resekai-hdrenc"));
		Debug.Log($"[ReSekaiMacBuild] MAC_BUILD_DONE {destination}");
	}

	/// <summary>
	/// The apps are in Chinese only. Unity declares no language, and then macOS shows its own parts of them (the buttons of
	/// the open and save panels) in English on every Mac.
	/// </summary>
	private static void SetLanguage(string plist)
	{
		string text = Regex.Replace(File.ReadAllText(plist), @"(<key>CFBundleDevelopmentRegion</key>\s*<string>)[^<]*", "${1}zh_CN");
		if (!text.Contains("<key>CFBundleLocalizations</key>"))
		{
			text = text.Insert(text.LastIndexOf("</dict>", StringComparison.Ordinal), "  <key>CFBundleLocalizations</key>\n    <array>\n      <string>zh_CN</string>\n    </array>\n  ");
		}
		File.WriteAllText(plist, text);
	}

	/// <summary>Originals of the converted shaders while a build runs (Library is not in the repository).</summary>
	private static string ShaderBackup => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "ReSekaiGlslShaders"));

	/// <summary>
	/// Every .shader under Assets with a GLSLPROGRAM block is converted in place, all of them or none; the originals are kept
	/// in <see cref="ShaderBackup"/> with a list of where they belong, so a killed build is undone by the next one.
	/// </summary>
	private static void ConvertShaders()
	{
		string[] files = Directory.EnumerateFiles(Application.dataPath, "*.shader", SearchOption.AllDirectories)
			.Where(f => File.ReadAllText(f).Contains("GLSLPROGRAM"))
			.OrderBy(f => f, StringComparer.Ordinal)
			.ToArray();
		if (files.Length == 0) return;
		Directory.CreateDirectory(ShaderBackup);
		var list = new System.Text.StringBuilder();
		for (int i = 0; i < files.Length; i++)
		{
			File.Copy(files[i], Path.Combine(ShaderBackup, i + ".shader"), true);
			list.Append(i).Append('\t').Append(files[i]).Append('\n');
		}
		File.WriteAllText(Path.Combine(ShaderBackup, "list.tsv"), list.ToString());
		string listFile = Path.Combine(ShaderBackup, "paths.txt");
		File.WriteAllLines(listFile, files);
		string log = RunTool("python3", $"\"{Path.Combine(NativeDir(), "glsl2hlsl.py")}\" --inplace \"{listFile}\"", "着色器转换失败（需要 Xcode 命令行工具里的 python3）");
		Debug.Log($"[ReSekaiMacBuild] {log.Trim()}");
		AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
	}

	/// <summary>Puts the original GLSL shaders back after a build (also one that failed or was killed); every platform's build
	/// calls it first.</summary>
	internal static void RestoreShaders()
	{
		string list = Path.Combine(ShaderBackup, "list.tsv");
		if (!File.Exists(list)) return;
		int n = 0;
		foreach (string line in File.ReadAllLines(list))
		{
			string[] parts = line.Split('\t');
			if (parts.Length != 2) continue;
			File.Copy(Path.Combine(ShaderBackup, parts[0] + ".shader"), parts[1], true);
			n++;
		}
		File.Delete(list);   // the list goes first: without it a half-deleted backup is never read again
		Directory.Delete(ShaderBackup, true);
		AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
		Debug.Log($"[ReSekaiMacBuild] {n} GLSL shaders put back");
	}

	private static string RunTool(string file, string arguments, string failure)
	{
		var start = new System.Diagnostics.ProcessStartInfo(file, arguments)
		{
			UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
		};
		using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start);
		System.Threading.Tasks.Task<string> errors = process.StandardError.ReadToEndAsync();
		string log = process.StandardOutput.ReadToEnd();
		process.WaitForExit();
		log += errors.Result;
		if (process.ExitCode != 0) throw new InvalidOperationException($"{failure}：{log}");
		return log;
	}

	/// <summary>
	/// CRI has no macOS library for the game's sound data, so the app gets ReSekai's own (ReSekai.Common/Native~/macOS:
	/// open HCA decoder, CoreAudio), built here from source with the Xcode command line tools.
	/// </summary>
	private static void BuildAudio(string output)
	{
		string script = Path.Combine(NativeDir(), "build.sh");
		string log = RunTool("/bin/sh", $"\"{script}\" \"{output}\"", "macOS 音频库编译失败（需要 Xcode 命令行工具）");
		Debug.Log($"[ReSekaiMacBuild] {log.Trim()}");
	}

	/// <summary>An app has sound if it carries CRI's library for the other platforms (SekaiCP has none).</summary>
	private static bool UsesCri() => HasPlugin("*cri_ware_unity*");

	/// <summary>Whether the project carries a native library of that name for another platform.</summary>
	private static bool HasPlugin(string pattern)
	{
		string plugins = Path.Combine(Application.dataPath, "Plugins");
		return Directory.Exists(plugins) && Directory.EnumerateFiles(plugins, pattern, SearchOption.AllDirectories).Any();
	}

	/// <summary>
	/// The Live2D core library (SekaiST) exists in the project for Windows and Android only; the macOS one is built here
	/// from Purism Core's source (ReSekai.Common/Native~/macOS/third_party/purismcore, MIT).
	/// </summary>
	/// <summary>Apps with the shared player (ReSekai.Player) record videos.</summary>
	private static bool HasRecorder()
	{
		return File.Exists(Path.Combine(Application.dataPath, "Scripts", "Assembly-CSharp", "ReSekai.Player", "ReSekaiFrameSinks.cs"));
	}

	/// <summary>
	/// The recorder's Dolby Vision videos go through Apple's encoder, in a small tool of its own
	/// (Native~/macOS/resekai-hdrenc.swift). A Mac without the Swift compiler still builds the app: it only lacks that
	/// one choice, and says so in the recorder.
	/// </summary>
	private static void BuildHdrEncoder(string output)
	{
		try
		{
			string script = Path.Combine(NativeDir(), "build_hdrenc.sh");
			string log = RunTool("/bin/sh", $"\"{script}\" \"{output}\"", "杜比视界编码组件编译失败（需要 Xcode 命令行工具）");
			Debug.Log($"[ReSekaiMacBuild] {log.Trim()}");
		}
		catch (Exception ex)
		{
			Debug.LogWarning($"[ReSekaiMacBuild] no Dolby Vision encoder in this build: {ex.Message}");
		}
	}

	/// <summary>Runs one of Native~/macOS's build scripts, which takes the path of the library it makes.</summary>
	private static void BuildNative(string scriptName, string output, string failure)
	{
		string script = Path.Combine(NativeDir(), scriptName);
		string log = RunTool("/bin/sh", $"\"{script}\" \"{output}\"", failure);
		Debug.Log($"[ReSekaiMacBuild] {log.Trim()}");
	}

	private static void BuildLive2D(string output)
	{
		string script = Path.Combine(NativeDir(), "build_live2d.sh");
		string log = RunTool("/bin/sh", $"\"{script}\" \"{output}\"", "macOS Live2D 核心库编译失败（需要 Xcode 命令行工具）");
		Debug.Log($"[ReSekaiMacBuild] {log.Trim()}");
	}

	private static string NativeDir([System.Runtime.CompilerServices.CallerFilePath] string here = "")
	{
		return Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", "Native~", "macOS"));
	}

	/// <summary>UnityEditor.OSXStandalone.UserBuildSettings.architecture, by name: the type only exists with the Mac module.</summary>
	private static void SetArchitecture(string value)
	{
		Type settings = Type.GetType("UnityEditor.OSXStandalone.UserBuildSettings, UnityEditor.OSXStandalone.Extensions");
		System.Reflection.PropertyInfo property = settings?.GetProperty("architecture");
		if (property == null)
		{
			Debug.LogWarning("[ReSekaiMacBuild] architecture setting not found");
			return;
		}
		property.SetValue(null, Enum.Parse(property.PropertyType, value));
	}
}

/// <summary>Android arm64 APK: <c>-executeMethod ReSekaiAndroidBuild.Run [-out Build/Android/SekaiVL.apk] [-release]</c>.</summary>
public static class ReSekaiAndroidBuild
{
	public static void Run()
	{
		ReSekaiApp.Info app = ReSekaiBuild.App();
		string destination = Path.GetFullPath(ReSekaiBuild.Arg("-out") ?? $"Build/Android/{app.Product}.apk");
		Directory.CreateDirectory(Path.GetDirectoryName(destination));

#if UNITY_ANDROID
		string sdk = Environment.GetEnvironmentVariable("RESEKAI_LOCAL_ANDROID_SDK");
		if (!string.IsNullOrEmpty(sdk))
		{
			string normalizedSdk = sdk.Replace('\\', '/');
			EditorPrefs.SetString("AndroidSdkRoot", normalizedSdk);
			EditorPrefs.SetBool("SdkUseEmbedded", false);
			UnityEditor.Android.AndroidExternalToolsSettings.sdkRootPath = normalizedSdk;
		}
#endif
		PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, app.AndroidId);
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
		PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
		PlayerSettings.stripEngineCode = false;
		// HDR display output is a macOS experiment (ReSekaiMacBuild -hdrdisplay); a Mac build leaves it in ProjectSettings.
		PlayerSettings.allowHDRDisplaySupport = false;
		PlayerSettings.useHDRDisplay = false;
		EditorUserBuildSettings.buildAppBundle = false;

		// Release key from the environment (RESEKAI_ANDROID_KEYSTORE, _KEYSTORE_PASS, _KEY_ALIAS, _KEY_PASS), never from the
		// repository; without it the APK gets the debug key. The path is cleared again so it is not saved in ProjectSettings.
		string keystore = Environment.GetEnvironmentVariable("RESEKAI_ANDROID_KEYSTORE");
		bool signed = !string.IsNullOrEmpty(keystore);
		PlayerSettings.Android.useCustomKeystore = signed;
		if (signed)
		{
			PlayerSettings.Android.keystoreName = keystore;
			PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("RESEKAI_ANDROID_KEYSTORE_PASS");
			PlayerSettings.Android.keyaliasName = Environment.GetEnvironmentVariable("RESEKAI_ANDROID_KEY_ALIAS");
			PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("RESEKAI_ANDROID_KEY_PASS");
		}
		Debug.Log("[ReSekaiAndroidBuild] signing: " + (signed ? "release key " + PlayerSettings.Android.keyaliasName : "debug key"));
		try
		{
			ReSekaiBuild.ApplyIcon(app);
			ReSekaiMacBuild.RestoreShaders();   // never ship shaders a killed macOS build left converted
			ReSekaiBuild.Build(destination, BuildTarget.Android);
		}
		finally
		{
			PlayerSettings.Android.useCustomKeystore = false;
			PlayerSettings.Android.keystoreName = PlayerSettings.Android.keystorePass = string.Empty;
			PlayerSettings.Android.keyaliasName = PlayerSettings.Android.keyaliasPass = string.Empty;
		}
	}
}

#if UNITY_ANDROID
/// <summary>The permission to hand an update to the system's package installer (ReSekaiInstaller).</summary>
public sealed class ReSekaiAndroidManifest : UnityEditor.Android.IPostGenerateGradleAndroidProject
{
	public int callbackOrder => 0;

	public void OnPostGenerateGradleAndroidProject(string path)
	{
		const string permission = "android.permission.REQUEST_INSTALL_PACKAGES";
		string file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
		string xml = File.ReadAllText(file);
		if (xml.Contains(permission)) return;
		int end = xml.LastIndexOf("</manifest>", StringComparison.Ordinal);
		if (end < 0) throw new BuildFailedException("AndroidManifest.xml has no </manifest>");
		File.WriteAllText(file, xml.Insert(end, $"  <uses-permission android:name=\"{permission}\" />\n"));
	}
}
#endif

/// <summary>
/// WebGL 2 build for browsers: <c>-executeMethod ReSekaiWebBuild.Run [-out Build/Web/SekaiCP] [-release]</c>.
/// The page template (Web/index.html) and the CJK font (WebFonts) come from ReSekai.Common; framework.js gets the
/// GLSL preprocessor fix SekaiGacha needed with the same Unity version. Output is uncompressed: the host compresses.
/// </summary>
public static class ReSekaiWebBuild
{
	private const string Common = "Assets/Scripts/Assembly-CSharp/ReSekai.Common";
	private const string TemplateFolder = "Assets/WebGLTemplates/ReSekai";

	public static void Run()
	{
		ReSekaiApp.Info app = ReSekaiBuild.App();
		bool release = ReSekaiBuild.IsRelease;
		string destination = Path.GetFullPath(ReSekaiBuild.Arg("-out") ?? $"Build/Web/{app.Product}");
		Directory.CreateDirectory(destination);

		PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.WebGL, false);
		PlayerSettings.SetGraphicsAPIs(BuildTarget.WebGL, new[] { GraphicsDeviceType.OpenGLES3 });
		PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
		PlayerSettings.WebGL.decompressionFallback = false;
		PlayerSettings.WebGL.dataCaching = true;
		// The game code relies on NullReferenceException being thrown (and caught).
		PlayerSettings.WebGL.exceptionSupport = release ? WebGLExceptionSupport.FullWithoutStacktrace : WebGLExceptionSupport.FullWithStacktrace;
		PlayerSettings.WebGL.initialMemorySize = 512;
		PlayerSettings.WebGL.maximumMemorySize = 4096;
		PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
		PlayerSettings.WebGL.linkerTarget = WebGLLinkerTarget.Wasm;
		PlayerSettings.WebGL.nameFilesAsHashes = false;
		PlayerSettings.WebGL.showDiagnostics = false;
		PlayerSettings.WebGL.template = "PROJECT:ReSekai";
		PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Minimal);
		PlayerSettings.SetIl2CppCodeGeneration(NamedBuildTarget.WebGL, Il2CppCodeGeneration.OptimizeSize);
		// Engine classes used only by the downloaded bundles must stay.
		PlayerSettings.stripEngineCode = false;
		// HDR display output is a macOS experiment (ReSekaiMacBuild -hdrdisplay); a Mac build leaves it in ProjectSettings.
		PlayerSettings.allowHDRDisplaySupport = false;
		PlayerSettings.useHDRDisplay = false;
		// -webCodeOptimization <name> overrides (e.g. DiskSize when clang -O3 gets stuck on a decompiled method).
		string[] args = Environment.GetCommandLineArgs();
		int at = Array.IndexOf(args, "-webCodeOptimization");
		SetCodeOptimization(at >= 0 && at + 1 < args.Length ? args[at + 1] : release ? "RuntimeSpeed" : "BuildTimes");
		// A function-name table next to the build (Build/*.symbols.json), so wasm-function[N] in a crash can be named.
		SetDebugSymbols();
		// Every log line would otherwise carry a "PlatformGetStacktrace" in the browser console.
		PlayerSettings.SetStackTraceLogType(LogType.Log, StackTraceLogType.None);
		PlayerSettings.SetStackTraceLogType(LogType.Warning, StackTraceLogType.None);
		// The page sends nothing to Unity's services (the project inherited them from the game).
		UnityEditor.Analytics.AnalyticsSettings.enabled = false;
		UnityEditor.Analytics.PerformanceReportingSettings.enabled = false;
		UnityEditor.CrashReporting.CrashReportingSettings.enabled = false;

		string fontBundle = BuildFontBundle();
		PrepareTemplate();
		try
		{
			ReSekaiMacBuild.RestoreShaders();   // never ship shaders a killed macOS build left converted
			ReSekaiBuild.Build(destination, BuildTarget.WebGL);
		}
		finally
		{
			AssetDatabase.DeleteAsset("Assets/WebGLTemplates");
		}
		PatchFramework(Path.Combine(destination, "Build", Path.GetFileName(destination) + ".framework.js"));
		string fonts = Path.Combine(destination, "StreamingAssets", Path.GetDirectoryName(ReSekaiWeb.FontBundle));
		Directory.CreateDirectory(fonts);
		File.Copy(fontBundle, Path.Combine(destination, "StreamingAssets", ReSekaiWeb.FontBundle), true);
		File.Copy($"{Common}/WebFonts/LICENSE-SourceHanSans.txt", Path.Combine(fonts, "LICENSE-SourceHanSans.txt"), true);
		Debug.Log($"[ReSekaiWebBuild] WEB_BUILD_DONE {destination}");
	}

	/// <summary>UnityEditor.WebGL.UserBuildSettings.codeOptimization, by name: the type only exists with the WebGL module.</summary>
	private static void SetCodeOptimization(string value)
	{
		Type settings = Type.GetType("UnityEditor.WebGL.UserBuildSettings, UnityEditor.WebGL.Extensions");
		System.Reflection.PropertyInfo property = settings?.GetProperty("codeOptimization");
		if (property == null)
		{
			Debug.LogWarning("[ReSekaiWebBuild] code optimization setting not found");
			return;
		}
		property.SetValue(null, Enum.Parse(property.PropertyType, value));
	}

	/// <summary>PlayerSettings.WebGL.debugSymbolMode = External (Unity 2022.2+), else the older debugSymbols switch.</summary>
	private static void SetDebugSymbols()
	{
		System.Reflection.PropertyInfo mode = typeof(PlayerSettings.WebGL).GetProperty("debugSymbolMode");
		if (mode != null)
		{
			mode.SetValue(null, Enum.Parse(mode.PropertyType, "External"));
			return;
		}
		typeof(PlayerSettings.WebGL).GetProperty("debugSymbols")?.SetValue(null, true);
	}

	/// <summary>The CJK font as a WebGL asset bundle (the page has no system fonts).</summary>
	private static string BuildFontBundle()
	{
		string temp = Path.Combine("Temp", "ReSekaiWebFont");
		if (Directory.Exists(temp)) Directory.Delete(temp, true);
		Directory.CreateDirectory(temp);
		string name = Path.GetFileName(ReSekaiWeb.FontBundle);
		AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(temp,
			new[] { new AssetBundleBuild { assetBundleName = name, assetNames = new[] { $"{Common}/WebFonts/{ReSekaiWeb.FontAsset}.otf" } } },
			BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.WebGL);
		if (manifest == null) throw new InvalidOperationException("字体资源包构建失败");
		return Path.Combine(temp, name);
	}

	private static void PrepareTemplate()
	{
		Directory.CreateDirectory(TemplateFolder);
		File.Copy($"{Common}/Web/index.html", $"{TemplateFolder}/index.html", true);
		AssetDatabase.Refresh();
	}

	/// <summary>
	/// Unity 2022's WebGL GLSL preprocessor: a nested #else must respect whether its parent branch is active, and
	/// #line must be skipped (same fix as SekaiGacha). Matched by structure, the release framework.js is minified.
	/// </summary>
	private static void PatchFramework(string framework)
	{
		string source = File.ReadAllText(framework);
		// Development builds keep the spaces ("stack[stack.length - 1] = 1 - ..."), release builds are minified.
		var elseToggle = new Regex(@"(\w+)\[\1\.length\s*-\s*1\]\s*=\s*1\s*-\s*\1\[\1\.length\s*-\s*1\]");
		var extensionOnly = new Regex(@"(\w+)\s*!=\s*(['""])extension\2\)");
		var elsePatched = new Regex(@"(\w+)\[\1\.length\s*-\s*1\]\s*=\s*\(1\s*-\s*\1\[\1\.length\s*-\s*1\]\)\s*\*\s*\1\[\1\.length\s*-\s*2\]");
		var extensionPatched = new Regex(@"(\w+)\s*!=\s*(['""])extension\2\s*&&\s*\1\s*!=\s*\2line\2\)");
		if (elseToggle.Matches(source).Count == 0 && extensionOnly.Matches(source).Count == 0
			&& elsePatched.Matches(source).Count == 1 && extensionPatched.Matches(source).Count == 1)
		{
			Debug.Log("[ReSekaiWebBuild] framework.js already patched");
			return;
		}
		if (elseToggle.Matches(source).Count != 1 || extensionOnly.Matches(source).Count != 1)
		{
			throw new InvalidOperationException("WebGL 预处理器结构已变化：" + framework);
		}
		source = elseToggle.Replace(source, "$1[$1.length-1]=(1-$1[$1.length-1])*$1[$1.length-2]");
		source = extensionOnly.Replace(source, "$1!=$2extension$2&&$1!=$2line$2)");
		File.WriteAllText(framework, source);
		Debug.Log("[ReSekaiWebBuild] framework.js patched");
	}
}

internal static class ReSekaiBuild
{
	public static bool IsRelease => Array.IndexOf(Environment.GetCommandLineArgs(), "-release") >= 0;

	/// <summary>The app this project builds; company and product name must match <see cref="ReSekaiApp.All"/>.</summary>
	/// <summary>
	/// The app's icon: its mark from the start page (its code on its colour) with "ReSekai" under it, from Editor/Icons
	/// (drawn by Editor/Icons/make-icons.py). The default icon for every platform and the Windows one;
	/// on Android also the adaptive layers (colour behind, text in front) and the round icon.
	/// </summary>
	public static void ApplyIcon(ReSekaiApp.Info app)
	{
		const string folder = "Assets/Scripts/Assembly-CSharp/ReSekai.Common/Editor/Icons/";
		Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + app.Code + ".png");
		if (icon == null)
		{
			Debug.LogWarning($"[ReSekaiBuild] no icon for {app.Code} in {folder}");
			return;
		}
		PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
		int sizes = PlayerSettings.GetIconSizes(NamedBuildTarget.Standalone, IconKind.Any).Length;
		PlayerSettings.SetIcons(NamedBuildTarget.Standalone, Enumerable.Repeat(icon, sizes).ToArray(), IconKind.Any);
#if UNITY_ANDROID
		Texture2D back = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + app.Code + "-back.png");
		Texture2D front = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + app.Code + "-front.png");
		SetAndroidIcons(UnityEditor.Android.AndroidPlatformIconKind.Adaptive, back, front);
		SetAndroidIcons(UnityEditor.Android.AndroidPlatformIconKind.Round, icon);
		SetAndroidIcons(UnityEditor.Android.AndroidPlatformIconKind.Legacy, icon);
#endif
	}

#if UNITY_ANDROID
	private static void SetAndroidIcons(PlatformIconKind kind, params Texture2D[] layers)
	{
		PlatformIcon[] icons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, kind);
		foreach (PlatformIcon icon in icons) icon.SetTextures(layers);
		PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, kind, icons);
	}
#endif

	public static ReSekaiApp.Info App()
	{
		ReSekaiApp.Info app = ReSekaiApp.Find(PlayerSettings.productName);
		if (app == null || PlayerSettings.companyName != ReSekaiApp.Company)
		{
			throw new InvalidOperationException(
				$"ProjectSettings 的公司名/产品名 '{PlayerSettings.companyName}' / '{PlayerSettings.productName}' 不是 ReSekai 的程序");
		}
		return app;
	}

	public static string Arg(string name)
	{
		string[] arguments = Environment.GetCommandLineArgs();
		int index = Array.IndexOf(arguments, name);
		return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
	}

	public static void Build(string destination, BuildTarget target)
	{
		bool isRelease = IsRelease;
		// Standalone builds carry StreamingAssets/resekai.json (product, version, shared-settings level) for the launcher;
		// the file is there for the build only.
		string manifest = Path.Combine("Assets", "StreamingAssets", ReSekai.ReSekaiShared.ManifestName);
		bool standalone = target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneOSX;
		if (standalone)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(manifest));
			File.WriteAllText(manifest, "{\n  \"product\": \"" + PlayerSettings.productName + "\",\n  \"version\": \"" + PlayerSettings.bundleVersion
				+ "\",\n  \"sharedSettings\": " + ReSekai.ReSekaiShared.Level + "\n}\n");
			AssetDatabase.ImportAsset(manifest.Replace('\\', '/'));
		}
		try
		{
			BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
			{
				scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
				locationPathName = destination,
				target = target,
				options = isRelease ? BuildOptions.None : BuildOptions.Development
			});
			if (report.summary.result != BuildResult.Succeeded)
			{
				throw new InvalidOperationException($"{target} 构建失败：{report.summary.result}");
			}
		}
		finally
		{
			if (standalone) AssetDatabase.DeleteAsset(manifest.Replace('\\', '/'));
		}
	}
}
