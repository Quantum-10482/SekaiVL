using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// The app's flat screen as a panel in the room: everything the app draws on a phone's screen, copied at the end of the
	/// frame. A controller points at it (a dot shows where), the trigger is a finger on the glass, the stick a mouse's wheel,
	/// the grip carries it. Touches and wheel go through Android like real ones, so lists, sliders and text fields need
	/// nothing of their own.
	/// </summary>
	internal sealed class ReSekaiQuestPanel
	{
		public const int Width = 1600;
		public const int Height = 900;

		private const float Metres = 1.5f; // wide
		private const float Distance = 1.3f;
		private const float BelowEyes = 0.1f;
		private const float PressAt = 0.6f; // of the trigger's and the grip's way
		private const float LetGoAt = 0.4f;
		private const int DotSize = 28;
		private const float ScrollSpeed = 1800f; // the panel's pixels per second, with the stick pushed all the way
		private const float StickRest = 0.2f;

		private const int TouchDown = 0; // MotionEvent's numbers
		private const int TouchUp = 1;
		private const int TouchMove = 2;

		private sealed class Hand
		{
			public bool OnPanel;
			public Vector2 Spot; // 0..1 from the panel's top left corner, also beyond it
			public bool Trigger;
			public bool Pressed; // the trigger went down in this frame
			public bool Grip;
			public bool Scrolls; // its stick is the panel's
			public Vector3 Position;
		}

		private readonly AndroidJavaObject activity;
		private readonly Hand[] hands = { new Hand(), new Hand() };
		private int pointing = 1; // the hand whose trigger was used last
		private int carrying = -1;
		private Vector3 carryOffset;
		private bool touching;
		private Vector2 touched;
		private Vector2 scrolled = new Vector2(0.25f, 0.6f); // where a stick scrolls when no ray is on the panel: the list, at first
		private bool inLive;
		private bool opened;
		private bool placed;
		private RenderTexture shot;
		private RenderTexture picture;
		private uint pictureHandle;
		private Texture2D dot;
		private AndroidJavaClass touch;

		public ReSekaiQuestPanel(AndroidJavaObject activity)
		{
			this.activity = activity;
		}

		public bool Shown => placed && (!inLive || opened);

		public Vector3 Position { get; private set; }

		/// <summary>Its z points away from the viewer.</summary>
		public Quaternion Turn { get; private set; } = Quaternion.identity;

		public Vector2 Size => new Vector2(Metres, Metres * Height / Width);

		/// <summary>Every frame: a live is on or not, the menu button went down. It opens in front of the head.</summary>
		public void Follow(bool live, bool menuPressed, Vector3 head, Quaternion turn)
		{
			bool wasShown = Shown;
			if (live != inLive)
			{
				inLive = live;
				opened = false;
			}
			else if (menuPressed && inLive)
			{
				opened = !opened;
			}
			bool shows = !inLive || opened;
			if (shows && (!wasShown || menuPressed)) Place(head, turn);
			if (!Shown) LetGo();
		}

		private void Place(Vector3 head, Quaternion turn)
		{
			Vector3 ahead = Vector3.ProjectOnPlane(turn * Vector3.forward, Vector3.up);
			// Looking straight up or down: ahead is where the head's top or chin points.
			if (ahead.sqrMagnitude < 1e-4f) ahead = Vector3.ProjectOnPlane(turn * Vector3.down, Vector3.up);
			Position = head + ahead.normalized * Distance + Vector3.down * BelowEyes;
			Turn = Quaternion.LookRotation(ahead.normalized, Vector3.up);
			placed = true;
		}

		/// <summary>One hand's ray, trigger and grip; <paramref name="aimed"/>: the controller is tracked.</summary>
		public void Point(int index, bool aimed, Vector3 position, Quaternion turn, float trigger, float grip, Vector3 head)
		{
			Hand hand = hands[index];
			hand.OnPanel = false;
			if (!aimed || !Shown)
			{
				hand.Trigger = hand.Pressed = hand.Grip = false;
				if (carrying == index) carrying = -1;
				return;
			}
			hand.Position = position;
			Quaternion back = Quaternion.Inverse(Turn);
			Vector3 from = back * (position - Position);
			Vector3 along = back * (turn * Vector3.forward);
			if (from.z < 0f && along.z > 1e-3f)
			{
				Vector3 hit = from - along * (from.z / along.z);
				hand.Spot = new Vector2(hit.x / Size.x + 0.5f, 0.5f - hit.y / Size.y);
				hand.OnPanel = hand.Spot.x >= 0f && hand.Spot.x <= 1f && hand.Spot.y >= 0f && hand.Spot.y <= 1f;
			}
			bool pulled = trigger > (hand.Trigger ? LetGoAt : PressAt);
			hand.Pressed = pulled && !hand.Trigger;
			if (hand.Pressed && !touching) pointing = index;
			hand.Trigger = pulled;

			bool gripped = grip > (hand.Grip ? LetGoAt : PressAt);
			if (gripped && !hand.Grip && hand.OnPanel && carrying < 0)
			{
				carrying = index;
				carryOffset = Position - position;
			}
			else if (!gripped && carrying == index)
			{
				carrying = -1;
			}
			hand.Grip = gripped;
			if (carrying != index) return;
			// Carried, it stays upright and keeps facing the head.
			Position = position + carryOffset;
			Vector3 look = Vector3.ProjectOnPlane(Position - head, Vector3.up);
			if (look.sqrMagnitude > 1e-4f) Turn = Quaternion.LookRotation(look, Vector3.up);
		}

		/// <summary>After both hands: the pointing hand's trigger as a finger. A drag may leave the panel; it stays at its edge.</summary>
		public void Touch()
		{
			Hand hand = hands[pointing];
			if (!touching)
			{
				if (!hand.Pressed || !hand.OnPanel) return;
				touching = true;
				touched = hand.Spot;
				Send(TouchDown);
				return;
			}
			if (!hand.Trigger)
			{
				LetGo();
				return;
			}
			var spot = new Vector2(Mathf.Clamp01(hand.Spot.x), Mathf.Clamp01(hand.Spot.y));
			if (spot == touched) return;
			touched = spot;
			Send(TouchMove);
		}

		/// <summary>
		/// After <see cref="Touch"/>, one hand's stick. True when it is the panel's: always without a live, during one while the
		/// hand points at the panel. That is settled while the stick rests, so a turn that sweeps the ray across goes on.
		/// </summary>
		public bool Scroll(int index, Vector2 stick, float dt)
		{
			Hand hand = hands[index];
			if (stick.magnitude < StickRest) hand.Scrolls = Shown && (!inLive || hand.OnPanel);
			else if (!Shown) hand.Scrolls = false;
			if (!hand.Scrolls || touching) return hand.Scrolls;
			float push = Mathf.Clamp01((Mathf.Abs(stick.y) - StickRest) / (1f - StickRest));
			if (push <= 0f) return true;
			if (hand.OnPanel) scrolled = hand.Spot;
			else if (hands[1 - index].OnPanel) scrolled = hands[1 - index].Spot;
			float lines = Mathf.Sign(stick.y) * push * push * ScrollSpeed * dt / ReSekaiGui.WheelPixelsPerLine;
			Bridge.CallStatic("scroll", activity, scrolled.x, scrolled.y, lines);
			return true;
		}

		public void LetGo()
		{
			carrying = -1;
			if (!touching) return;
			touching = false;
			Send(TouchUp);
		}

		private AndroidJavaClass Bridge => touch ??= new AndroidJavaClass("com.resekai.quest.ReSekaiPanelTouch");

		private void Send(int action)
		{
			Bridge.CallStatic("send", activity, action, touched.x, touched.y);
		}

		/// <summary>Takes the screen as it is now: at the end of the frame, before anything else is rendered (the eyes), or that is what it gets.</summary>
		public void Capture()
		{
			int width = Screen.width, height = Screen.height;
			if (shot == null || shot.width != width || shot.height != height)
			{
				if (shot != null)
				{
					shot.Release();
					Object.Destroy(shot);
				}
				shot = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiQuestScreen" };
				shot.Create();
			}
			ScreenCapture.CaptureScreenshotIntoRenderTexture(shot);
		}

		/// <summary>What <see cref="Capture"/> took, with the dot: an OpenGL texture.</summary>
		public uint Draw()
		{
			if (picture == null)
			{
				picture = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { name = "ReSekaiQuestPanel" };
				picture.Create();
				pictureHandle = (uint)picture.GetNativeTexturePtr(); // asked once: it waits for the render thread
				dot = MakeDot();
			}
			Graphics.Blit(shot, picture);
			Hand hand = hands[pointing].OnPanel ? hands[pointing] : hands[1 - pointing];
			if (hand.OnPanel)
			{
				RenderTexture previous = RenderTexture.active;
				RenderTexture.active = picture;
				GL.PushMatrix();
				GL.LoadPixelMatrix(0f, Width, Height, 0f);
				float size = hand.Trigger ? DotSize * 0.7f : DotSize;
				Graphics.DrawTexture(new Rect(hand.Spot.x * Width - size * 0.5f, hand.Spot.y * Height - size * 0.5f, size, size), dot);
				GL.PopMatrix();
				RenderTexture.active = previous;
			}
			return pictureHandle;
		}

		/// <summary>White with a dark rim, so it shows on light and dark.</summary>
		private static Texture2D MakeDot()
		{
			const int n = 64;
			var texture = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
			for (int y = 0; y < n; y++)
			{
				for (int x = 0; x < n; x++)
				{
					float r = new Vector2(x + 0.5f - n * 0.5f, y + 0.5f - n * 0.5f).magnitude / (n * 0.5f);
					float light = Mathf.Clamp01((0.72f - r) * 16f);
					texture.SetPixel(x, y, new Color(light, light, light, Mathf.Clamp01((0.96f - r) * 16f) * Mathf.Lerp(0.6f, 1f, light)));
				}
			}
			texture.Apply(false, true);
			return texture;
		}
	}
}
