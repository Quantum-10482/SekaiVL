using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

// Editor-only build helper. Uses only always-available PlayerSettings/BuildPipeline APIs so it
// compiles even before the XR packages finish importing. The OpenXR provider checkbox and the
// OVRCameraRig / OVRPassthroughLayer / hand-tracking scene wiring are intentionally left to the
// editor (see BUILD.md) because they depend on packages resolved at import time.
public static class VRBuildTool
{
	private const string BootScene = "Assets/Sekai/Scenes/VLBoot.unity";
	private const string CoreScene = "Assets/Sekai/Scenes/Core.unity";

	private const string OutDir = @"D:\QuestBuild\out";
	private const string OutApk = OutDir + @"\SekaiVL-Quest.apk";
	private const string OutPcExe = OutDir + @"\SekaiVL-PC\SekaiVL.exe";

	[MenuItem("SekaiVR/Configure Android Player")]
	public static void ConfigureAndroidPlayer()
	{
		EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);

		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
		PlayerSettings.il2CppCodeGeneration = Il2CppCodeGeneration.OptimizeSize;
		PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
		// Quest 3 runs Android 10+ (API 29).
		PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
		PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel33;
		// Accept both input handlers; LayerPanel uses the legacy Input Manager.
		PlayerSettings.activeInputHandler = (int)ActiveInputHandler.Both;
		// The custom Sekai shaders are GLES3-authored (renderloop.shader header; upstream ReSekaiVR notes
		// "shaders run only on OpenGL"). Force OpenGLES3 so the shaders compile on Quest, not Vulkan.
		PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new UnityEngine.Rendering.GraphicsDeviceType[]
		{
			UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
		});

		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL Quest";

		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Android player configured: IL2CPP / arm64 / API29-33 / input=both.");
	}

	[MenuItem("SekaiVR/Configure Windows Player")]
	public static void ConfigureWindowsPlayer()
	{
		// Mono is fine for the PC build and compiles faster than IL2CPP.
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
		PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone, 1); // x86_64
		PlayerSettings.activeInputHandler = (int)ActiveInputHandler.Both;
		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL PC";
		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Windows player configured: Mono / x86_64 / input=both.");
	}

	[MenuItem("SekaiVR/Register Build Scenes")]
	public static void RegisterScenes()
	{
		EditorBuildSettings.scenes = new[]
		{
			new EditorBuildSettingsScene(BootScene, true),
			new EditorBuildSettingsScene(CoreScene, true),
		};
		Debug.Log("[SekaiVR] Build scenes registered: VLBoot, Core.");
	}

	[MenuItem("SekaiVR/Build Quest APK (Android)")]
	public static void BuildAndroid()
	{
		BuildAndroidCore();
	}

	[MenuItem("SekaiVR/Build PC (Windows)")]
	public static void BuildWindows()
	{
		BuildWindowsCore();
	}

	[MenuItem("SekaiVR/Build BOTH (Quest + PC)")]
	public static void BuildBoth()
	{
		BuildAndroidCore();
		BuildWindowsCore();
	}

	private static void BuildAndroidCore()
	{
		ConfigureAndroidPlayer();
		RegisterScenes();
		EnsureDir(OutApk);

		BuildPlayerOptions opts = new BuildPlayerOptions
		{
			scenes = new[] { BootScene, CoreScene },
			locationPathName = OutApk,
			target = BuildTarget.Android,
			options = BuildOptions.None,
		};
		Report(BuildPipeline.BuildPlayer(opts), OutApk);
	}

	private static void BuildWindowsCore()
	{
		EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64);
		ConfigureWindowsPlayer();
		RegisterScenes();
		EnsureDir(OutPcExe);

		BuildPlayerOptions opts = new BuildPlayerOptions
		{
			scenes = new[] { BootScene, CoreScene },
			locationPathName = OutPcExe,
			target = BuildTarget.StandaloneWindows64,
			options = BuildOptions.None,
		};
		Report(BuildPipeline.BuildPlayer(opts), OutPcExe);
	}

	private static void EnsureDir(string filePath)
	{
		string dir = Path.GetDirectoryName(filePath);
		if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
	}

	private static void Report(BuildReport report, string path)
	{
		BuildSummary s = report.summary;
		if (s.result == BuildResult.Succeeded)
		{
			Debug.Log("[SekaiVR] BUILD OK -> " + path + " (" + s.totalSize + " bytes, " + s.totalTime + "s)");
		}
		else
		{
			Debug.LogError("[SekaiVR] BUILD FAILED: " + s.result + " errors=" + s.totalErrors);
		}
	}
}
