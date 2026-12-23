#if UNITY_ANDROID
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor.Android;
using UnityEditor.Build;

/// <summary>
/// Makes the APK a VR app on a Quest: started from the headset's library it opens in the room, not as a flat window.
/// Phones ignore all of it (nothing here is required there), so one APK serves both.
/// </summary>
public sealed class ReSekaiQuestManifest : IPostGenerateGradleAndroidProject
{
	private static readonly XNamespace Android = "http://schemas.android.com/apk/res/android";

	public int callbackOrder => 10;

	public void OnPostGenerateGradleAndroidProject(string path)
	{
		string file = Path.Combine(path, "src", "main", "AndroidManifest.xml");
		XDocument document = XDocument.Load(file);
		XElement manifest = document.Root;
		XElement application = manifest?.Element("application");
		XElement start = application?.Elements("activity").Elements("intent-filter")
			.FirstOrDefault(f => f.Elements("action").Any(a => (string)a.Attribute(Android + "name") == "android.intent.action.MAIN"));
		if (start == null) throw new BuildFailedException("AndroidManifest.xml 里没有启动用的 activity");
		const string vr = "com.oculus.intent.category.VR";
		if (start.Elements("category").Any(c => (string)c.Attribute(Android + "name") == vr)) return;

		start.Add(Named("category", vr));
		// The app goes on drawing under the headset's own menu and keyboard.
		start.Parent.Add(Named("meta-data", "com.oculus.vr.focusaware", "value", "true"));
		application.Add(Named("meta-data", "com.oculus.supportedDevices", "value", "quest2|questpro|quest3|quest3s"));
		foreach (string feature in new[] { "android.hardware.vr.headtracking", "com.oculus.feature.PASSTHROUGH", "oculus.software.overlay_keyboard" })
		{
			manifest.Add(Named("uses-feature", feature, "required", "false"));
		}
		// What the Khronos loader's own manifest asks for: to find the headset's OpenXR (Android 11 hides other packages).
		manifest.Add(Named("uses-permission", "org.khronos.openxr.permission.OPENXR"));
		manifest.Add(Named("uses-permission", "org.khronos.openxr.permission.OPENXR_SYSTEM"));
		manifest.Add(new XElement("queries",
			new XElement("provider", new XAttribute(Android + "authorities", "org.khronos.openxr.runtime_broker;org.khronos.openxr.system_runtime_broker")),
			new XElement("intent", Named("action", "org.khronos.openxr.OpenXRRuntimeService")),
			new XElement("intent", Named("action", "org.khronos.openxr.OpenXRApiLayerService"))));
		document.Save(file);
	}

	private static XElement Named(string element, string name) => new XElement(element, new XAttribute(Android + "name", name));

	private static XElement Named(string element, string name, string attribute, string value)
	{
		XElement e = Named(element, name);
		e.Add(new XAttribute(Android + attribute, value));
		return e;
	}
}
#endif
