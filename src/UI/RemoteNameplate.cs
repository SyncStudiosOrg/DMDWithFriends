using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using UnityEngine;

namespace DMDWithFriends.Net
{
    public class RemoteNameplate : MonoBehaviour
    {
        private const float WorldYOffset = 1.35f;
        private const float BarWidth = 64f;
        private const float BarHeight = 5f;

        private Entity? _entity;
        private Behaviour_Unit? _unit;
        private string _label = "Player";

        public string DisplayName => _label;

        public bool DrawName = true;

        public bool DrawBar = true;

        private static GUIStyle? _nameStyle;
        private static Texture2D? _barBg;
        private static Texture2D? _barFill;

        public void Bind(Entity entity, string label)
        {
            _entity = entity;
            _unit = entity != null ? entity.GetComponent<Behaviour_Unit>() : null;
            if (!string.IsNullOrEmpty(label)) _label = label;
        }

        private static Texture2D SolidTexture(Color c)
        {
            var t = new Texture2D(1, 1);
            t.SetPixel(0, 0, c);
            t.Apply();
            t.hideFlags = HideFlags.HideAndDontSave;
            return t;
        }

        private static void EnsureStyles()
        {
            if (_nameStyle == null)
            {
                _nameStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    wordWrap = false,
                };
                _nameStyle.normal.textColor = Color.white;
            }

            if (_barBg == null) _barBg = SolidTexture(new Color(0f, 0f, 0f, 0.65f));
            if (_barFill == null) _barFill = SolidTexture(new Color(0.35f, 0.78f, 0.35f, 0.95f));
        }

        private Camera? _cam;

        private void OnGUI()
        {
            if (_entity == null) return;

            if (_cam == null) _cam = Camera.main;
            Camera cam = _cam;
            if (cam == null) return;

            Vector3 world = _entity.transform.position + Vector3.up * WorldYOffset;
            Vector3 screen = cam.WorldToScreenPoint(world);

            if (screen.z <= 0f) return;
            if (screen.x < -100f || screen.x > Screen.width + 100f) return;
            if (screen.y < -100f || screen.y > Screen.height + 100f) return;

            EnsureStyles();

            float x = screen.x;
            float y = Screen.height - screen.y;

            if (DrawName)
            {
                var nameRect = new Rect(x - 80f, y - 26f, 160f, 16f);
                GUI.Label(nameRect, _label, _nameStyle);
            }

            if (!DrawBar || _unit == null) return;

            float pct = Mathf.Clamp01(_unit.HealthPercent);
            var bgRect = new Rect(x - BarWidth * 0.5f, y - 9f, BarWidth, BarHeight);

            GUI.DrawTexture(bgRect, _barBg);
            if (pct > 0f)
            {
                var fillRect = new Rect(bgRect.x, bgRect.y, BarWidth * pct, BarHeight);
                GUI.DrawTexture(fillRect, _barFill);
            }
        }
    }
}
