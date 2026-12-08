using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;

// Editor-only helper for the Quest build. Uses only always-available PlayerSettings/BuildPipeline
// APIs so it compiles even before the XR packages finish importing. The OpenXR provider checkbox
// and the OVRCameraRig / OVRPassthroughLayer scene wiring are intentionally left to the editor
// (see BUILD.md) because they depend on packages resolved at import time.
public static class VRBuildTool
{
	private const string BootScene = "Assets/Sekai/Scenes/VLBoot.unity";
	private const string CoreScene = "Assets/Sekai/Scenes/Core.unity";
	private const string OutApk = @"D:\QuestBuild\out\SekaiVL-Quest.apk";

	[MenuItem("SekaiVR/Configure Android Player")]
	public static void ConfigurePlayer()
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

		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL Quest";

		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Android player configured: IL2CPP / arm64 / API29-33 / input=both.");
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

	[MenuItem("SekaiVR/Build Quest APK")]
	public static void BuildApk()
	{
		ConfigurePlayer();
		RegisterScenes();

		string dir = Path.GetDirectoryName(OutApk);
		if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

		BuildPlayerOptions opts = new BuildPlayerOptions
		{
			scenes = new[] { BootScene, CoreScene },
			locationPathName = OutApk,
			target = BuildTarget.Android,
			options = BuildOptions.None,
		};

		BuildReport report = BuildPipeline.BuildPlayer(opts);
		BuildSummary summary = report.summary;
		if (summary.result == BuildResult.Succeeded)
		{
			Debug.Log("[SekaiVR] BUILD OK -> " + OutApk + " (" + summary.totalSize + " bytes, " + summary.totalTime + "s)");
		}
		else
		{
			Debug.LogError("[SekaiVR] BUILD FAILED: " + summary.result + " errors=" + summary.totalErrors);
		}
	}
}
