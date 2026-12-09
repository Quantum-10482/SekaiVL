using System.IO;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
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

		// Assign the OpenXR loader to the Android build target (XR Plug-in Management). Without this the
		// built APK has NO XR runtime native libs and hangs on the Meta VR-launch animation.
		EnableOpenXRAndroid();

		// Meta Oculus Utilities + OpenXR require Linear color space (build fails otherwise).
		PlayerSettings.colorSpace = ColorSpace.Linear;

		// Use Unity's BUNDLED Android toolchain on D (has build-tools 34 / platform 33-35 / NDK / OpenJDK),
		// NOT the external C:\Users\MrQua\AppData\Local\Android\Sdk — C: is nearly full and the external
		// SDK may lack the needed build-tools.
		const string apx = @"D:/UnityCN/2022.3.62f3c1/Editor/Data/PlaybackEngines/AndroidPlayer";
		AndroidExternalToolsSettings.sdkRootPath = apx + "/SDK";
		AndroidExternalToolsSettings.ndkRootPath = apx + "/NDK";
		AndroidExternalToolsSettings.jdkRootPath = apx + "/OpenJDK";

		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
		PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
		// Quest 3 runs Android 10+ (API 29).
		PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
		PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevel33;
		// Legacy Input Manager (default handler) is all our code uses; not forcing new Input System here.
		// The custom Sekai shaders are GLES3-authored (renderloop.shader header; upstream ReSekaiVR notes
		// "shaders run only on OpenGL"). Force OpenGLES3 so the shaders compile on Quest, not Vulkan.
		PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new UnityEngine.Rendering.GraphicsDeviceType[]
		{
			UnityEngine.Rendering.GraphicsDeviceType.OpenGLES3
		});

		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL"; // MUST be a ReSekaiApp whitelist value (else ReSekaiApp.Current throws every OnGUI frame -> black dashboard)

		AssetDatabase.SaveAssets();
		Debug.Log("[SekaiVR] Android player configured: IL2CPP / arm64 / API29-33 / input=both.");
	}

	private static void EnableOpenXRAndroid()
	{
		try
		{
			var perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
				"Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
			if (perTarget == null) { Debug.LogWarning("[SekaiVR] XRGeneralSettingsPerBuildTarget asset not found"); return; }
			if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
			{
				perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
			}
			var mgr = perTarget.ManagerSettingsForBuildTarget(BuildTargetGroup.Android);
			bool assigned = XRPackageMetadataStore.AssignLoader(mgr, "Unity.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android);

			// Plan A: do NOT auto-start XR at boot -> app runs as a 2D window (dashboard + touch).
			// XR is started at runtime when a live performance begins (XRBootstrapper).
			var genSettings = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
			if (genSettings != null)
			{
				genSettings.InitManagerOnStart = false;
			}

			AssetDatabase.SaveAssets();
			Debug.Log("[SekaiVR] OpenXR loader assigned=" + assigned + ", InitManagerOnStart=false (2D boot)");

			EnableMetaXRFeatureSet();
		}
		catch (System.Exception e)
		{
			Debug.LogError("[SekaiVR] EnableOpenXRAndroid failed: " + e.Message);
		}
	}

	// Enable Meta's OpenXR feature set so OVRGradleGeneration packages Plugins/AndroidOpenXR/OVRPlugin.aar
	// (needed for OVRPassthroughLayer). MetaXRFeatureEnabler only does this on an editor update tick, which
	// batchmode may not fire -> we do it explicitly via reflection (decoupled from Meta editor asm).
	private static void EnableMetaXRFeatureSet()
	{
		try
		{
			System.Type mgrType = FindEditorType("OpenXRFeatureSetManager");
			System.Type metaSetType = FindEditorType("MetaXRFeatureSet");
			if (mgrType == null || metaSetType == null)
			{
				Debug.LogWarning("[SekaiVR] MetaXRFeatureSet / OpenXRFeatureSetManager type not found (Core SDK present?)");
				return;
			}
			string featureSetId = metaSetType.GetField("featureSetId", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as string;
			if (string.IsNullOrEmpty(featureSetId)) { Debug.LogWarning("[SekaiVR] MetaXRFeatureSet.featureSetId empty"); return; }

			var getMethod = mgrType.GetMethod("GetFeatureSetWithId");
			var setMethod = mgrType.GetMethod("SetFeaturesFromEnabledFeatureSets");
			foreach (var group in new[] { BuildTargetGroup.Android, BuildTargetGroup.Standalone })
			{
				object fs = getMethod.Invoke(null, new object[] { group, featureSetId });
				if (fs == null) continue;
				var enabledProp = fs.GetType().GetProperty("isEnabled");
				if (enabledProp != null && !(bool)enabledProp.GetValue(fs))
				{
					enabledProp.SetValue(fs, true);
					Debug.Log("[SekaiVR] MetaXRFeatureSet enabled for " + group);
				}
			}
			if (setMethod != null)
			{
				setMethod.Invoke(null, new object[] { BuildTargetGroup.Android });
				setMethod.Invoke(null, new object[] { BuildTargetGroup.Standalone });
			}
			AssetDatabase.SaveAssets();
		}
		catch (System.Exception e)
		{
			Debug.LogWarning("[SekaiVR] EnableMetaXRFeatureSet: " + e.Message);
		}
	}

	private static System.Type FindEditorType(string simpleName)
	{
		foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
		{
			System.Type[] types;
			try { types = asm.GetTypes(); } catch { continue; }
			foreach (var t in types)
			{
				if (t.Name == simpleName) return t;
			}
		}
		return null;
	}

	[MenuItem("SekaiVR/Configure Windows Player")]
	public static void ConfigureWindowsPlayer()
	{
		// Mono is fine for the PC build and compiles faster than IL2CPP.
		PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
		PlayerSettings.SetArchitecture(BuildTargetGroup.Standalone, 1); // x86_64
		PlayerSettings.companyName = "SekaiVL-VR";
		PlayerSettings.productName = "SekaiVL"; // whitelist value; display/package name can differ but productName must match ReSekaiApp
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
