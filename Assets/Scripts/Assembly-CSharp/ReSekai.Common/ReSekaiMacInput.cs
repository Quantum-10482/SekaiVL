using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ReSekai
{
	/// <summary>
	/// macOS: scrolling in the game's lists at the system's pace. The game's lists move one canvas unit per unit of
	/// <c>Input.mouseScrollDelta</c> (their sensitivity is 1; the game was made for touch). macOS reports a scroll in lines,
	/// one line for every ten points the fingers travel on a trackpad, so the lists crawled. Here the UI's input source
	/// turns lines into the canvas units that cover the same distance on screen: the content follows the fingers, as in
	/// every Mac app, and the system's momentum and scroll direction settings apply by themselves.
	/// </summary>
	public sealed class ReSekaiMacInput : BaseInput
	{
		/// <summary>Points per line of a scroll event (AppKit's convention for line-based deltas).</summary>
		public const float PointsPerLine = 10f;

		private static readonly List<RaycastResult> hits = new List<RaycastResult>();

		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
		private static void Boot()
		{
			if (Application.platform != RuntimePlatform.OSXPlayer) return;
			var holder = new GameObject("ReSekaiMacInput");
			DontDestroyOnLoad(holder);
			holder.AddComponent<ReSekaiMacInput>();
		}

		private void Update()
		{
			// The game makes its EventSystem itself (and again after a scene change): take whichever is current, and leave
			// alone a module that already has another input source (the remote control's).
			EventSystem system = EventSystem.current;
			if (system == null) return;
			if (system.currentInputModule is StandaloneInputModule module && module.inputOverride == null)
			{
				module.inputOverride = this;
				installed = true;
			}
		}

		public override Vector2 mouseScrollDelta
		{
			get
			{
				Vector2 lines = base.mouseScrollDelta;
				if (lines == Vector2.zero) return lines;
				float factor = PointsPerLine * ReSekaiMac.PixelsPerPoint() / CanvasScaleUnderPointer();
				lastFactor = factor;
				return lines * factor;
			}
		}

		private static float lastFactor;
		private static bool installed;

		/// <summary>Whether the UI reads its input through this source, the window's backing scale and the last factor used.</summary>
		public static string Describe()
		{
			EventSystem system = EventSystem.current;
			var module = system != null ? system.currentInputModule as StandaloneInputModule : null;
			return $"installed={installed} current={(module != null && module.inputOverride is ReSekaiMacInput)} module={(system != null && system.currentInputModule != null ? system.currentInputModule.GetType().Name : "none")} pixelsPerPoint={ReSekaiMac.PixelsPerPoint()} lastFactor={lastFactor}";
		}

		/// <summary>Pixels per canvas unit of the canvas under the pointer (1 when there is none).</summary>
		private float CanvasScaleUnderPointer()
		{
			EventSystem system = EventSystem.current;
			if (system == null) return 1f;
			var pointer = new PointerEventData(system) { position = base.mousePosition };
			hits.Clear();
			system.RaycastAll(pointer, hits);
			foreach (RaycastResult hit in hits)
			{
				Canvas canvas = hit.gameObject != null ? hit.gameObject.GetComponentInParent<Canvas>() : null;
				if (canvas != null) return Mathf.Max(0.01f, canvas.rootCanvas.scaleFactor);
			}
			return 1f;
		}
	}
}
