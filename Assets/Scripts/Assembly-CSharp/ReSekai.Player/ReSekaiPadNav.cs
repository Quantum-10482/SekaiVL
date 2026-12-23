using UnityEngine;
using G = global::ReSekai.ReSekaiGui;
using Control = ReSekai.ReSekaiGamepad.Control;

namespace ReSekai
{
	/// <summary>
	/// The gamepad moving through the interface (the kit's focus ring, <see cref="ReSekaiGui.NavFeed"/>): D-pad or left stick one
	/// step, held: again after 0.38 s and then every 0.09 s; south confirms. Physical controls, whatever the user's mapping.
	/// Call <see cref="Feed"/> once a frame while the pad drives the interface; going back (east) is the caller's.
	/// </summary>
	public static class ReSekaiPadNav
	{
		private const float StickPush = 0.55f;
		private const float RepeatDelay = 0.38f;
		private const float RepeatEvery = 0.09f;

		private static int heldX, heldY;
		private static float nextRepeat;
		private static int fedFrame = -1;

		public static void Feed()
		{
			if (fedFrame == Time.frameCount) return;
			fedFrame = Time.frameCount;
			Vector2 stick = ReSekaiGamepad.RawStick;
			// A tap can be pressed and let go between two frames: pressed this frame counts as held.
			int x = Held(Control.Right) ? 1 : Held(Control.Left) ? -1 : 0;
			int y = Held(Control.Down) ? 1 : Held(Control.Up) ? -1 : 0;
			if (x == 0 && y == 0 && stick.magnitude >= StickPush)
			{
				// The larger axis only: a stick is never pushed exactly straight.
				if (Mathf.Abs(stick.x) >= Mathf.Abs(stick.y)) x = stick.x > 0f ? 1 : -1;
				else y = stick.y > 0f ? -1 : 1;
			}
			int dx = 0, dy = 0;
			float now = Time.unscaledTime;
			bool tapped = ReSekaiGamepad.RawPressed(Control.Right) || ReSekaiGamepad.RawPressed(Control.Left) || ReSekaiGamepad.RawPressed(Control.Down) || ReSekaiGamepad.RawPressed(Control.Up);
			if (x != 0 || y != 0)
			{
				if (x != heldX || y != heldY || tapped)
				{
					dx = x;
					dy = y;
					nextRepeat = now + RepeatDelay;
				}
				else if (now >= nextRepeat)
				{
					dx = x;
					dy = y;
					nextRepeat = now + RepeatEvery;
				}
			}
			heldX = x;
			heldY = y;
			G.NavFeed(dx, dy, ReSekaiGamepad.RawPressed(Control.South));
		}

		private static bool Held(Control c) => ReSekaiGamepad.RawHeld(c) || ReSekaiGamepad.RawPressed(c);
	}
}
