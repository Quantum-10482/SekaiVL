using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ReSekai
{
	/// <summary>
	/// The stage seen from above, for learning a formation: where each member stands and which way the body faces
	/// (the head mostly keeps to the audience, so it would hide the turns). The HUD draws it (ReSekaiStageMapHud.cs).
	/// Stage coordinates here are the audience's: x to their right, y away from them, in metres.
	/// </summary>
	public static class ReSekaiStageMap
	{
		/// <summary>Where the audience is on the map.</summary>
		public enum Side { Auto, Top, Bottom }

		public static readonly string[] SizeNames = { "小", "中", "大" };
		public static readonly string[] SideNames = { "自动", "观众在上", "观众在下" };

		/// <summary>Farther out than this a member is parked off the stage, or on another set.</summary>
		public const float MaxHalfX = 9f, MaxHalfY = 7f;
		/// <summary>The main stage's own members stay within this much of its middle (the nearest other set seen is 10 m away, 662).</summary>
		private const float MainHalfX = 6f;

		private const string ShownPref = "PRACTICE_MAP";
		private const string SizePref = "PRACTICE_MAP_SIZE";
		private const string SidePref = "PRACTICE_MAP_SIDE";
		private const string CameraPref = "PRACTICE_MAP_CAMERA";
		private const string PlaceXPref = "PRACTICE_MAP_X";
		private const string PlaceYPref = "PRACTICE_MAP_Y";

		private static bool loaded;
		private static bool shown;
		private static bool camera;
		private static int size;
		private static Side side;
		private static Vector2 place;

		private static void Load()
		{
			if (loaded) return;
			loaded = true;
			shown = PlayerPrefs.GetInt(ShownPref, 0) != 0;
			camera = PlayerPrefs.GetInt(CameraPref, 1) != 0;
			size = Mathf.Clamp(PlayerPrefs.GetInt(SizePref, 1), 0, SizeNames.Length - 1);
			side = (Side)Mathf.Clamp(PlayerPrefs.GetInt(SidePref, 0), 0, SideNames.Length - 1);
			place = new Vector2(PlayerPrefs.GetFloat(PlaceXPref, -1f), PlayerPrefs.GetFloat(PlaceYPref, -1f));
		}

		public static bool Shown
		{
			get { Load(); return shown; }
			set { Load(); shown = value; PlayerPrefs.SetInt(ShownPref, value ? 1 : 0); }
		}

		/// <summary>The camera and what it sees, drawn on the map.</summary>
		public static bool CameraShown
		{
			get { Load(); return camera; }
			set { Load(); camera = value; PlayerPrefs.SetInt(CameraPref, value ? 1 : 0); }
		}

		/// <summary>Index into <see cref="SizeNames"/>.</summary>
		public static int Size
		{
			get { Load(); return size; }
			set { Load(); size = Mathf.Clamp(value, 0, SizeNames.Length - 1); PlayerPrefs.SetInt(SizePref, size); }
		}

		public static Side AudienceSide
		{
			get { Load(); return side; }
			set { Load(); side = value; PlayerPrefs.SetInt(SidePref, (int)value); }
		}

		/// <summary>Where the map was dragged to, 0..1 of the room it has each way; negative: where it starts out.</summary>
		public static Vector2 Place
		{
			get { Load(); return place; }
			set { Load(); place = value; }
		}

		public static void SavePlace()
		{
			PlayerPrefs.SetFloat(PlaceXPref, place.x);
			PlayerPrefs.SetFloat(PlaceYPref, place.y);
		}

		/// <summary>
		/// On its own the map keeps left and right as they are on screen: the plain picture is the audience's view (they
		/// are at the bottom), the mirrored one the dancer's (they are at the top).
		/// </summary>
		public static bool AudienceAtTop(bool mirrored) => AudienceSide == Side.Auto ? mirrored : AudienceSide == Side.Top;

		private static Vector2 ToStage(Vector3 world)
		{
			Vector3 p = Quaternion.Euler(0f, -ReSekaiPlayerApp.FrontYaw, 0f) * world;
			return new Vector2(p.x, p.z);
		}

		/// <summary>
		/// Drawn at all: an MV takes members off the stage by switching their renderers off, not by moving them away
		/// (虚無さん starts with one of five). 只看一人 hides in another way (Renderer.forceRenderingOff) and does not count.
		/// </summary>
		public static bool IsShown(Sekai.Core.CharacterModel ch)
		{
			if (ch == null || !ch.gameObject.activeInHierarchy || ch.DitherAlpha <= 0.01f) return false;
			Renderer body = ch.BodyRenderer, face = ch.FaceRenderer;
			return (body == null && face == null) || (body != null && body.enabled) || (face != null && face.enabled);
		}

		/// <summary>
		/// The middle of the map: the main stage's, or that of another set while the picture shows that one (630 and 662
		/// have some 10 to 50 m away, with members of their own). Places on the map are from here.
		/// </summary>
		public static Vector2 Centre { get; private set; }

		/// <summary>Goes by the members in the picture; with none there, by the one nearest to the camera.</summary>
		public static void FindCentre(IReSekaiPlayer player)
		{
			bool seen = TryReadCamera(player, out View camera);
			Vector2 sum = Vector2.zero, nearest = Vector2.zero;
			float least = float.MaxValue;
			int count = 0;
			for (int i = 0; i < player.CharacterCount; i++)
			{
				if (!TryPlace(player.GetShownCharacterAtIndex(i), out Vector2 at)) continue;
				float away = seen ? (at - camera.At).sqrMagnitude : at.sqrMagnitude;
				if (away < least)
				{
					least = away;
					nearest = at;
				}
				if (!seen || !InPicture(camera, at.x, at.y)) continue;
				sum += at;
				count++;
			}
			if (least == float.MaxValue) return;
			Vector2 focus = count > 0 ? sum / count : nearest;
			if (Mathf.Abs(focus.x) <= MainHalfX && Mathf.Abs(focus.y) <= MaxHalfY) Centre = Vector2.zero;
			else if (Mathf.Abs(focus.x - Centre.x) > MaxHalfX || Mathf.Abs(focus.y - Centre.y) > MaxHalfY)
			{
				// The middle of everyone there, not only of who is in the picture; it stays while the picture stays on that set,
				// so the map does not move with the members.
				sum = Vector2.zero;
				count = 0;
				for (int i = 0; i < player.CharacterCount; i++)
				{
					if (!TryPlace(player.GetShownCharacterAtIndex(i), out Vector2 at) || Mathf.Abs(at.x - focus.x) > MaxHalfX || Mathf.Abs(at.y - focus.y) > MaxHalfY) continue;
					sum += at;
					count++;
				}
				if (count > 0) focus = sum / count;
				Centre = new Vector2(Mathf.Round(focus.x), Mathf.Round(focus.y));
			}
		}

		/// <summary>From the middle of the main stage.</summary>
		public static bool TryPlace(Sekai.Core.CharacterModel ch, out Vector2 at)
		{
			at = Vector2.zero;
			if (!IsShown(ch)) return false;
			at = ToStage((ch.Hip != null ? ch.Hip.transform : ch.transform).position);
			return true;
		}

		/// <summary>
		/// A member's place and the way the body faces (zero while it points at the floor or the ceiling). False when the
		/// member is not on the stage, or not to be seen there.
		/// </summary>
		public static bool TryRead(IReSekaiPlayer player, int index, out Vector2 at, out Vector2 facing)
		{
			at = facing = Vector2.zero;
			Sekai.Core.CharacterModel ch = player.GetShownCharacterAtIndex(index);
			if (!TryPlace(ch, out at)) return false;
			at -= Centre;
			Vector2 f = ToStage((ch.Hip != null ? ch.Hip.transform : ch.transform).forward);
			if (f.sqrMagnitude > 0.06f) facing = f.normalized;
			return Mathf.Abs(at.x) <= MaxHalfX && Mathf.Abs(at.y) <= MaxHalfY;
		}

		/// <summary>Where the picture is taken from, and the sides of what it shows, in metres from the middle of the main stage.</summary>
		public struct View
		{
			public Vector2 At;
			public float Height;
			/// <summary>Degrees clockwise from looking away from the audience.</summary>
			public float Yaw;
			/// <summary>Degrees below the horizon.</summary>
			public float Pitch;
			public float FieldOfView;
			/// <summary>The four sides of the picture as planes through the camera: normal (x, y, height) inwards, and offset.</summary>
			public Vector4 Left, Right, Low, High;
		}

		/// <summary>Straighter down than this the camera has no side it looks to.</summary>
		public const float SteepPitch = 72f;

		public static bool TryReadCamera(IReSekaiPlayer player, out View view)
		{
			view = default;
			Camera cam = player.MainCamera;
			if (cam == null || cam.orthographic) return false;
			Transform t = cam.transform;
			Vector3 forward = t.forward;
			view.At = ToStage(t.position);
			view.Height = t.position.y;
			view.Pitch = Mathf.Asin(Mathf.Clamp(-forward.y, -1f, 1f)) * Mathf.Rad2Deg;
			// Looking straight down, the top of the picture says which way it is turned.
			Vector2 ahead = ToStage(Mathf.Abs(forward.y) < 0.99f ? forward : t.up * Mathf.Sign(-forward.y));
			view.Yaw = Mathf.Atan2(ahead.x, ahead.y) * Mathf.Rad2Deg;
			view.FieldOfView = cam.fieldOfView;
			float v = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad), h = v * cam.aspect;
			view.Left = SideOf(t.right + forward * h);
			view.Right = SideOf(-t.right + forward * h);
			view.Low = SideOf(t.up + forward * v);
			view.High = SideOf(-t.up + forward * v);
			return true;

			Vector4 SideOf(Vector3 inward)
			{
				inward.Normalize();
				Vector2 flat = ToStage(inward);
				return new Vector4(flat.x, flat.y, inward.y, -Vector3.Dot(inward, t.position));
			}
		}

		/// <summary>The most sides the lit area can have.</summary>
		public const int MaxSides = 9;
		private const float Head = 1.7f;
		private static readonly Vector4[] conditions = new Vector4[6];
		private static readonly Vector3[] ownSides = new Vector3[MaxSides];

		/// <summary>
		/// Where a person, from the floor to the head, is in the picture: the straight sides of that area, each as the
		/// direction inwards (x, y) and an offset, in metres. Returns how many; -1 when there is no such place.
		/// A spot is in when one height between 0 and the head lies within all four sides of the picture. Taking the height out
		/// of these six conditions (each that sets a least height against each that sets a greatest) leaves conditions on
		/// the spot alone, so the area is exact however narrow the shot is.
		/// </summary>
		public static int Lit(in View view, Vector3[] sides)
		{
			conditions[0] = view.Left;
			conditions[1] = view.Right;
			conditions[2] = view.Low;
			conditions[3] = view.High;
			conditions[4] = new Vector4(0f, 0f, 1f, 0f);
			conditions[5] = new Vector4(0f, 0f, -1f, Head);
			int count = 0;
			bool none = false;
			for (int i = 0; i < conditions.Length; i++)
			{
				Vector4 least = conditions[i];
				if (Mathf.Abs(least.z) < 1e-5f)
				{
					Add(least.x, least.y, least.w);
					continue;
				}
				if (least.z < 0f) continue;
				for (int j = 0; j < conditions.Length; j++)
				{
					Vector4 most = conditions[j];
					if (most.z <= -1e-5f) Add(most.x * least.z - least.x * most.z, most.y * least.z - least.y * most.z, most.w * least.z - least.w * most.z);
				}
			}
			return none ? -1 : count;

			void Add(float x, float y, float offset)
			{
				float length = Mathf.Sqrt(x * x + y * y);
				// The same everywhere on the floor: always so, or never.
				if (length < 1e-5f) none |= offset < 0f;
				else if (count < sides.Length) sides[count++] = new Vector3(x, y, offset) / length;
			}
		}

		/// <summary>A person standing there is in the picture.</summary>
		public static bool InPicture(in View view, float x, float y)
		{
			int count = Lit(view, ownSides);
			if (count < 0) return false;
			for (int i = 0; i < count; i++)
			{
				if (ownSides[i].x * x + ownSides[i].y * y + ownSides[i].z <= 0f) return false;
			}
			return true;
		}

		// ------------------------------------------------------------------ looks

		private static readonly Dictionary<int, Color> colors = new Dictionary<int, Color>();
		private static readonly Dictionary<int, string> names = new Dictionary<int, string>();
		/// <summary>For members without a colour in the game's tables.</summary>
		private static readonly Color[] spare =
			{ ReSekaiGui.Hex(0x4E9BFF), ReSekaiGui.Hex(0xFF8A4E), ReSekaiGui.Hex(0x6FD66B), ReSekaiGui.Hex(0xE86BC4), ReSekaiGui.Hex(0xF2D04A), ReSekaiGui.Hex(0xA98BFF) };

		private static Sekai.MasterDataManager Master => CP.SingletonMonoBehaviour<Sekai.MasterDataManager>.Instance;

		/// <summary>The character's own colour in the game.</summary>
		public static Color MemberColor(Sekai.Core.CharacterModel ch, int index)
		{
			if (colors.TryGetValue(ch.CharacterDataId, out Color known)) return known;
			Color color = spare[index % spare.Length];
			try
			{
				Sekai.MasterGameCharacterUnit unit = Master?.GetAllMasterGameCharacterUnit()
					?.FirstOrDefault(u => u.gameCharacterId == ch.CharacterDataId && !string.IsNullOrEmpty(u.colorCode));
				if (unit == null) return color;
				color = ReSekaiGui.Alpha(unit.Color, 1f);
			}
			catch (Exception)
			{
				return color;
			}
			return colors[ch.CharacterDataId] = color;
		}

		/// <summary>The given name (咲希), short enough for a dot; null when the game's table is not loaded.</summary>
		public static string MemberName(Sekai.Core.CharacterModel ch) => MemberName(ch.CharacterDataId);

		public static string MemberName(int characterDataId)
		{
			if (characterDataId <= 0) return null;
			if (names.TryGetValue(characterDataId, out string known)) return known;
			try
			{
				Sekai.MasterGameCharacter m = Master?.GetMasterGameCharacter(characterDataId);
				string name = m == null ? null : !string.IsNullOrEmpty(m.givenName) ? m.givenName : m.firstName;
				if (string.IsNullOrEmpty(name)) return null;
				return names[characterDataId] = name;
			}
			catch (Exception)
			{
				return null;
			}
		}
	}
}
