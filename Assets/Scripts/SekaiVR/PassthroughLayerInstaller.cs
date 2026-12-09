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
			// Meta XR Core SDK v74: OVRPassthroughLayer.overlayType (public field, type
			// OVROverlay.OverlayType { Overlay, Underlay }). Underlay = real world behind content.
			var field = layer.GetType().GetField("overlayType");
			if (field != null && field.FieldType.IsEnum)
			{
				foreach (string name in new[] { "Underlay", "underlay" })
				{
					foreach (object v in Enum.GetValues(field.FieldType))
					{
						if (string.Equals(v.ToString(), name, System.StringComparison.OrdinalIgnoreCase))
						{
							field.SetValue(layer, v);
							return;
						}
					}
				}
			}
			// Older/alt naming (CompositingLayer) fallback.
			foreach (string n in new[] { "CompositingLayer", "compositingLayer" })
			{
				var f2 = layer.GetType().GetField(n);
				if (f2 != null && f2.FieldType.IsEnum)
				{
					Array vals = Enum.GetValues(f2.FieldType);
					if (vals.Length > 0) f2.SetValue(layer, vals.GetValue(0));
					return;
				}
			}
		}
	}
}
