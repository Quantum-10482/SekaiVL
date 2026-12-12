// C7b: the ONE place that orients world-space panels. uGUI canvases are readable from their -forward side, so
// "facing the user" means forward points AWAY from the head. Every world panel (layer menu, probe-less v1 home,
// future panels) must go through here; a [PANEL] assertion log fires if the orientation is ever wrong.
using System.Collections.Generic;
using UnityEngine;

namespace XRSandbox
{
    public static class PanelSpawner
    {
        private static readonly HashSet<string> _logged = new HashSet<string>();
        private static readonly Dictionary<string, float> _lastErr = new Dictionary<string, float>();

        /// <summary>C8g: upright panels never pitch/roll: forward only yaw-turns to face the head horizontally.</summary>
        public static void FaceUserUpright(Transform panel, Vector3 headPos)
        {
            if (panel == null) return;
            Vector3 d = headPos - panel.position; d.y = 0f;
            if (d.sqrMagnitude < 1e-6f) d = Vector3.back;
            Vector3 visibleNormal = -d.normalized;
            panel.rotation = Quaternion.LookRotation(visibleNormal, Vector3.up);
            float dot = Vector3.Dot(panel.forward, visibleNormal);
            if (dot < 0.5f)
            {
                float now = Time.unscaledTime; float last;
                _lastErr.TryGetValue(panel.name, out last);
                if (now - last > 2f) { _lastErr[panel.name] = now; Debug.LogError("[PANEL] upright facing FAILED panel=" + panel.name + " dot=" + dot.ToString("F2")); }
            }
            else if (_logged.Add(panel.name + "#upright")) Debug.Log("[PANEL] upright facing ok panel=" + panel.name + " dot=" + dot.ToString("F2"));
        }

        /// <summary>Orient a panel so its readable side faces the head. Call after setting its position.</summary>
        public static void FaceUser(Transform panel, Vector3 headPos)
        {
            if (panel == null) return;
            Vector3 toHead = headPos - panel.position;
            if (toHead.sqrMagnitude < 1e-6f) toHead = Vector3.back;
            Vector3 visibleNormal = -toHead.normalized;          // the side that reads toward the viewer
            panel.rotation = Quaternion.LookRotation(visibleNormal, Vector3.up);
            float dot = Vector3.Dot(panel.forward, visibleNormal);
            if (dot < 0.5f)
            {
                string n = panel.name;
                float now = Time.unscaledTime; float last;
                _lastErr.TryGetValue(n, out last);
                if (now - last > 2f) { _lastErr[n] = now; Debug.LogError("[PANEL] facing assertion FAILED panel=" + n + " dot=" + dot.ToString("F2")); }
            }
            else if (_logged.Add(panel.name))
            {
                Debug.Log("[PANEL] facing ok panel=" + panel.name + " dot=" + dot.ToString("F2"));
            }
        }
    }
}
