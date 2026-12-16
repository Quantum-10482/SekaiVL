using System;
using System.Collections.Generic;
using UnityEngine;
using G = global::ReSekai.ReSekaiGui;

namespace ReSekai
{
	/// <summary>
	/// Draws the stage map (<see cref="ReSekaiStageMap"/>) over the picture and lets it be dragged. It stays while the
	/// controls fade out or are hidden; like the rest of the HUD it is never part of a recording.
	/// </summary>
	public partial class ReSekaiPlayerHud
	{
		private static readonly int MapHint = "ReSekaiStageMap".GetHashCode();
		private static readonly float[] MapShares = { 0.22f, 0.3f, 0.42f };
		/// <summary>The same on a phone, where the same share of the height is too small to read.</summary>
		private static readonly float[] MapSharesLow = { 0.32f, 0.42f, 0.56f };
		private const float MapPad = 8f;
		/// <summary>The strip that says where the audience is.</summary>
		private const float MapStrip = 19f;
		private const float MapGap = 8f;

		private int mapControlId;
		/// <summary>Where the map is, zero while it is not shown; the camera leaves touches there alone.</summary>
		private Rect mapRect;
		private Vector2 mapGrab;
		/// <summary>Half the stage shown, in metres; grows when a member goes beyond it.</summary>
		private float mapHalfX = 3.75f, mapHalfY = 3f;
		private float mapScale;
		private readonly List<MapMember> mapMembers = new List<MapMember>();
		private static Texture2D mapBeak;

		private class MapMember
		{
			public bool OnStage;
			public Vector2 At;
			/// <summary>Degrees clockwise from facing away from the audience; NaN until known.</summary>
			public float Yaw = float.NaN;
		}

		private bool MapVisible => ReSekaiStageMap.Shown && !editMode && !player.IsRecorderBusy;

		private void ToggleMap()
		{
			ReSekaiStageMap.Shown = !ReSekaiStageMap.Shown;
			Toast(ReSekaiStageMap.Shown ? "走位图：圆点是站位，尖角是面向（P 切换）" : "走位图已关闭", 2f);
		}

		/// <summary>In the 练习 drawer.</summary>
		private void DrawMapSection()
		{
			// The switch as this pass was laid out, so what hangs under it stays the same until the next one.
			bool shown = ReSekaiStageMap.Shown;
			bool on = G.LSwitchRow("走位图", shown, "俯视每人的站位与朝向（P）");
			if (on != shown) ReSekaiStageMap.Shown = on;
			if (!shown) return;
			GUILayout.Space(4f);
			int pick = G.LSegmented(ReSekaiStageMap.SizeNames, ReSekaiStageMap.Size);
			if (pick >= 0 && pick != ReSekaiStageMap.Size) ReSekaiStageMap.Size = pick;
			GUILayout.Space(4f);
			int side = (int)ReSekaiStageMap.AudienceSide;
			pick = G.LSegmented(ReSekaiStageMap.SideNames, side);
			if (pick >= 0 && pick != side) ReSekaiStageMap.AudienceSide = (ReSekaiStageMap.Side)pick;
			G.LCaption((side == 0 ? "自动：镜像时观众在上，否则在下" : side == 1 ? "从台上看台下：圆点向上即向前" : "从台下看台上：圆点向下即向前") + "；走位图可拖动");
		}

		// ------------------------------------------------------------------ map

		/// <summary>Before the controls, which lie over it.</summary>
		private void DrawStageMap(Rect area)
		{
			if (!MapVisible)
			{
				mapRect = Rect.zero;
				return;
			}
			// The map lies on the stage picture: slate, with its words in the slate palette.
			using var onSlate = G.Slate();
			if (Event.current.type != EventType.Repaint) return;
			ReadMapMembers();
			mapRect = LayOutMap(area);
			bool top = ReSekaiStageMap.AudienceAtTop(practice.Mirror);
			Rect view = new Rect(mapRect.x + MapPad, mapRect.y + (top ? MapStrip : MapPad), mapRect.width - MapPad * 2f, mapRect.height - MapPad - MapStrip);
			DrawMapFloor(view, top);
			// The practised member last, over the others.
			for (int i = 0; i < mapMembers.Count; i++)
			{
				if (i != practice.Member) DrawMapMember(i, view.center, top);
			}
			if (practice.Member >= 0 && practice.Member < mapMembers.Count) DrawMapMember(practice.Member, view.center, top);
		}

		private void ReadMapMembers()
		{
			int count = player.CharacterCount;
			while (mapMembers.Count < count) mapMembers.Add(new MapMember());
			if (mapMembers.Count > count) mapMembers.RemoveRange(count, mapMembers.Count - count);
			float follow = 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.07f);
			for (int i = 0; i < count; i++)
			{
				MapMember m = mapMembers[i];
				m.OnStage = ReSekaiStageMap.TryRead(player, i, out m.At, out Vector2 facing);
				if (!m.OnStage) continue;
				mapHalfX = Mathf.Max(mapHalfX, Mathf.Ceil((Mathf.Abs(m.At.x) + 0.35f) * 4f) / 4f);
				mapHalfY = Mathf.Max(mapHalfY, Mathf.Ceil((Mathf.Abs(m.At.y) + 0.35f) * 4f) / 4f);
				if (facing == Vector2.zero) continue;
				float yaw = Mathf.Atan2(facing.x, facing.y) * Mathf.Rad2Deg;
				m.Yaw = float.IsNaN(m.Yaw) ? yaw : Mathf.LerpAngle(m.Yaw, yaw, follow);
			}
		}

		private Rect LayOutMap(Rect area)
		{
			float h = area.height * (area.height < 520f ? MapSharesLow : MapShares)[ReSekaiStageMap.Size];
			mapScale = Mathf.Min((h - MapPad - MapStrip) / (2f * mapHalfY), (area.width * 0.6f - MapPad * 2f) / (2f * mapHalfX));
			h = mapScale * 2f * mapHalfY + MapPad + MapStrip;
			float w = mapScale * 2f * mapHalfX + MapPad * 2f;
			Vector2 place = ReSekaiStageMap.Place;
			Rect room = MapRoom(area, w, h);
			if (place.x >= 0f) return new Rect(room.x + room.width * place.x, room.y + room.height * place.y, w, h);
			// Under the title; on a low screen beside the up and down buttons.
			float y = area.y + BelowTopBar;
			float pad = area.yMax - bottomReserved - 124f;
			return new Rect(Mathf.Min(area.x + Margin + (y + h > pad ? 56f : 0f), room.xMax), Mathf.Min(y, room.yMax), w, h);
		}

		/// <summary>Where the map's top left corner may go.</summary>
		private static Rect MapRoom(Rect area, float w, float h)
		{
			return new Rect(area.x + MapGap, area.y + MapGap, Mathf.Max(0f, area.width - MapGap * 2f - w), Mathf.Max(0f, area.height - MapGap * 2f - h));
		}

		/// <summary>One-metre squares, the centre lines, and the edge the audience is at.</summary>
		private void DrawMapFloor(Rect view, bool top)
		{
			G.Round(mapRect, 16f, G.Alpha(G.SlatePalette.Ground, 0.92f));
			G.RoundOutline(mapRect, 16f, 1.5f, G.OverlayEdge);
			for (int x = -Mathf.FloorToInt(mapHalfX); x <= mapHalfX; x++)
			{
				G.Fill(new Rect(view.center.x + x * mapScale - 0.5f, view.y, 1f, view.height), new Color(1f, 1f, 1f, x == 0 ? 0.32f : 0.09f));
			}
			for (int y = -Mathf.FloorToInt(mapHalfY); y <= mapHalfY; y++)
			{
				G.Fill(new Rect(view.x, view.center.y + y * mapScale - 0.5f, view.width, 1f), new Color(1f, 1f, 1f, y == 0 ? 0.18f : 0.09f));
			}
			G.Round(new Rect(view.x, (top ? view.y : view.yMax) - 1f, view.width, 2f), 1f, G.Accent(0.75f));
			G.Text(new Rect(mapRect.x, top ? mapRect.y : mapRect.yMax - MapStrip, mapRect.width, MapStrip), "观众", 11, G.TextColor, false, TextAnchor.MiddleCenter);
		}

		private void DrawMapMember(int index, Vector2 center, bool top)
		{
			MapMember m = mapMembers[index];
			Sekai.Core.CharacterModel ch = player.GetCharacterAtIndex(index);
			if (!m.OnStage || ch == null) return;
			float flip = top ? -1f : 1f;
			Vector2 at = center + new Vector2(m.At.x, -m.At.y) * (flip * mapScale);
			float dot = Mathf.Clamp(mapScale * 0.3f, 7f, 14f);
			bool chosen = index == practice.Member;
			Color color = ReSekaiStageMap.MemberColor(ch, index);
			bool dimmed = practice.Member >= 0 && !chosen;
			if (dimmed) color = Color.Lerp(color, G.SlatePalette.Ground, 0.4f);
			// The name on the side away from the audience: that is where the beak points least.
			string name = mapScale < 30f ? null : ReSekaiStageMap.MemberName(ch);
			if (name != null)
			{
				int size = Mathf.Clamp(Mathf.RoundToInt(mapScale * 0.32f), 11, 14);
				float w = G.Measure(name, size, chosen) + 8f, h = size + 4f;
				float gap = dot + (chosen ? 6f : 4f);
				Rect label = new Rect(Mathf.Clamp(at.x - w / 2f, mapRect.x + 4f, mapRect.xMax - 4f - w), top ? at.y + gap : at.y - gap - h, w, h);
				G.Round(label, 4f, G.Alpha(G.SlatePalette.Ground, 0.85f));
				G.Text(label, name, size, dimmed ? G.TextDim : G.TextColor, chosen, TextAnchor.MiddleCenter);
			}
			Color rim = chosen ? Color.white : new Color(1f, 1f, 1f, dimmed ? 0.35f : 0.7f);
			if (!float.IsNaN(m.Yaw)) DrawMapBeak(at, m.Yaw + (top ? 180f : 0f), dot, chosen ? Color.white : Color.Lerp(color, Color.white, dimmed ? 0.25f : 0.5f));
			G.Dot(at.x, at.y, dot + (chosen ? 2.5f : 1.2f), G.SlatePalette.Ground);
			G.Dot(at.x, at.y, dot + (chosen ? 2.5f : 1.2f), rim);
			G.Dot(at.x, at.y, dot, color);
			bool light = color.r * 0.299f + color.g * 0.587f + color.b * 0.114f > 0.58f;
			G.Text(new Rect(at.x - dot, at.y - dot, dot * 2f, dot * 2f), (index + 1).ToString(), Mathf.RoundToInt(dot * 1.1f), light ? G.LightPalette.Text : Color.white, true, TextAnchor.MiddleCenter);
		}

		/// <summary>The corner that sticks out of a dot where the body faces; <paramref name="angle"/> clockwise from up.</summary>
		private static void DrawMapBeak(Vector2 at, float angle, float dot, Color color)
		{
			if (mapBeak == null) mapBeak = BeakTexture(64);
			Matrix4x4 matrix = GUI.matrix;
			GUI.matrix = matrix * Matrix4x4.TRS(at, Quaternion.Euler(0f, 0f, angle), Vector3.one);
			GUI.DrawTexture(new Rect(dot * -0.95f, dot * -2.3f, dot * 1.9f, dot * 2.3f), mapBeak, ScaleMode.StretchToFill, true, 0f, G.Tint(color), 0f, 0f);
			GUI.matrix = matrix;
		}

		/// <summary>A triangle standing on its base.</summary>
		private static Texture2D BeakTexture(int size)
		{
			var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
			for (int y = 0; y < size; y++)
			{
				float half = (1f - (y + 0.5f) / size) * size / 2f;
				for (int x = 0; x < size; x++)
				{
					tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(half - Mathf.Abs(x + 0.5f - size / 2f) + 0.5f)));
				}
			}
			tex.Apply();
			return tex;
		}

		/// <summary>Dragging the map, after the controls have had the event.</summary>
		private void StageMapInput(Rect area)
		{
			Event e = Event.current;
			bool held = GUIUtility.hotControl == mapControlId;
			if (mapRect.width <= 0f)
			{
				if (held) GUIUtility.hotControl = 0;
				return;
			}
			switch (e.type)
			{
				case EventType.MouseDown:
					if (!GUI.enabled || e.button != 0 || !mapRect.Contains(e.mousePosition) || OverControls(e.mousePosition)) return;
					GUIUtility.hotControl = mapControlId;
					mapGrab = e.mousePosition - mapRect.position;
					e.Use();
					break;
				case EventType.MouseDrag:
					if (!held) return;
					Rect room = MapRoom(area, mapRect.width, mapRect.height);
					Vector2 to = e.mousePosition - mapGrab;
					ReSekaiStageMap.Place = new Vector2(Mathf.InverseLerp(room.x, room.xMax, to.x), Mathf.InverseLerp(room.y, room.yMax, to.y));
					e.Use();
					break;
				case EventType.MouseUp:
					if (!held) return;
					GUIUtility.hotControl = 0;
					ReSekaiStageMap.SavePlace();
					e.Use();
					break;
			}
		}
	}
}
