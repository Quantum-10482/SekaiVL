using System;
using System.Linq;
using UnityEngine;

namespace Sekai.VR
{
	// Phase-2 passthrough scaffolding. Wires Meta's OVRPassthroughLayer (underlay) onto the XR camera
	// WITHOUT referencing Meta SDK types at compile time (reflection), so this file compiles today and
	// activates only once com.meta.xr.sdk.core is installed. Inert without the SDK / off-device.
	//
	// Requires (at runtime, when the SDK is present):
	//   - OVRManager on the scene with transparentlyDisplaysPassthrough (set by the SDK / this code).
	//   - An OVRCameraRig OR a Unity XROrigin camera. We attach to whatever camera the XR rig uses.
	//   - AndroidManifest: com.oculus.feature.PASSTHROUGH + MANAGE_SESSIONS (Meta SDK injects these).
	public static class PassthroughLayerInstaller
	{
		// Resolve Meta SDK types by SIMPLE name across all loaded assemblies, so namespace/assembly
		// differences between Meta XR SDK versions (v60..v74) don't break the lookup.
		private static Type FindType(string simpleName)
		{
			Type[] all = System.AppDomain.CurrentDomain.GetAssemblies()
				.SelectMany(a => { try { return a.GetTypes(); } catch { return new Type[0]; } });
			foreach (Type t in all)
			{
				if (t.Name == simpleName) return t;
			}
			return null;
		}

		// Attempt to enable a passthrough underlay on the given camera's rig. Returns true if the Meta
		// SDK was found and wiring was applied. Safe to call repeatedly (idempotent).
		public static bool TryAttach(Camera xrCamera)
		{
			if (xrCamera == null) return false;

			Type layerType = FindType("OVRPassthroughLayer");
			if (layerType == null)
			{
				// Meta XR SDK (com.meta.xr.sdk.core) not installed yet -> nothing to attach.
				return false;
			}

			// Set OVRManager.transparentlyDisplaysPassthrough = true on the rig object (or a sibling).
			TryEnableOvrManager(xrCamera);

			GameObject host = xrCamera.gameObject;
			Component existing = host.GetComponent(layerType);
			if (existing != null) return true;

			Component added = host.AddComponent(layerType);
			// CompositingLayer == Background / "underlay" enum: Meta's enum name is CompositingLayerType
			// (Background). Set via reflection to avoid a compile-time dependency; fall back to default.
			TrySetUnderlay(added);

			Debug.Log("[SekaiVR] OVRPassthroughLayer attached (reflection) on " + host.name);
			return true;
		}

		private static void TryEnableOvrManager(Camera cam)
		{
			Type ovr = FindType("OVRManager");
			if (ovr == null) return;

			// transparentlyDisplaysPassthrough exists as a static field or property on OVRManager across
			// SDK versions; set it best-effort via reflection (both shapes), swallow misses.
			try
			{
				var staticField = ovr.GetField("transparentlyDisplaysPassthrough");
				if (staticField != null && staticField.IsStatic) staticField.SetValue(null, true);
			}
			catch { }
			try
			{
				var prop = ovr.GetProperty("transparentlyDisplaysPassthrough");
				if (prop != null && prop.GetGetMethod() != null && prop.GetGetMethod().IsStatic) prop.SetValue(null, true);
			}
			catch { }
		}

		private static void TrySetUnderlay(Component layer)
		{
			// Meta: layer.CompositingLayer = OVRPassthroughLayer.LayerType_Background (underlay).
			string[] names = { "CompositingLayer", "compositingLayer" };
			foreach (string n in names)
			{
				var field = layer.GetType().GetField(n);
				if (field != null && field.FieldType.IsEnum)
				{
					// Background/Underlay is usually enum value 0.
					Array vals = Enum.GetValues(field.FieldType);
					if (vals.Length > 0) field.SetValue(layer, vals.GetValue(0));
					return;
				}
			}
		}
	}
}
