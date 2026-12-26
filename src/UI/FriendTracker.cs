using System.Collections.Generic;
using Claw.Core;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Players;
using UnityEngine;

namespace DMDWithFriends.Net
{
    public sealed class FriendTracker
    {
        private readonly List<Rect> _labels = new List<Rect>();
        private GUIStyle? _style;

        public void Draw(MultiplayerManager mp)
        {
            if (Event.current.type != EventType.Repaint || !mp.IsInSession ||
                mp.Hub == null || !mp.Hub.Active ||
                (ModConfig.ShowFriendTracker != null && !ModConfig.ShowFriendTracker.Value)) return;

            var local = Player.Exists ? Player.Instance : null;
            var runCamera = SingletonBehaviour<RunCamera>.Instance;
            if (local == null || local.Entity == null || runCamera == null) return;
            Camera camera = runCamera.Camera;
            if (camera == null || !camera.isActiveAndEnabled) return;

            Rect pixels = camera.pixelRect;
            var view = new Rect(pixels.x, Screen.height - pixels.yMax, pixels.width, pixels.height);
            if (view.width < 240f || view.height < 160f) return;

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontSize = 13,
                    fontStyle = FontStyle.Bold,
                    richText = false,
                    wordWrap = false,
                    clipping = TextClipping.Clip,
                };
                _style.normal.textColor = Color.white;
            }

            _labels.Clear();
            foreach (RemoteAvatar avatar in mp.Hub.Avatars)
            {
                if (avatar == null || !avatar.gameObject.activeInHierarchy) continue;
                uint id = mp.Hub.GetPlayerIdOf(avatar);
                Steamworks.CSteamID peer;
                if (id == uint.MaxValue || !mp.TryGetPeer(id, out peer)) continue;
                var player = avatar.GetComponent<Behaviour_Player>();
                if (player == null || player.Entity == null) continue;

                Vector3 projected = camera.WorldToScreenPoint(player.Entity.transform.position);
                Vector2 point = new Vector2(projected.x, Screen.height - projected.y);
                if (projected.z > 0f && view.Contains(point)) continue;

                Vector2 direction = point - view.center;
                if (projected.z <= 0f) direction = -direction;
                if (direction.sqrMagnitude < 0.001f) direction = Vector2.up;
                direction.Normalize();

                float inset = 26f + (id % ModConfig.AbsoluteMaxPlayers) * 12f;
                Vector2 half = view.size * 0.5f - Vector2.one * inset;
                float edge = Mathf.Min(half.x / Mathf.Max(Mathf.Abs(direction.x), 0.0001f),
                                       half.y / Mathf.Max(Mathf.Abs(direction.y), 0.0001f));
                Vector2 anchor = view.center + direction * edge;

                bool down = !PlayerRegistry.IsAlive(player);
                Color color = down ? new Color(1f, 0.45f, 0.4f) : PlayerColor(id);
                DrawArrow(anchor, direction, color);

                var plate = avatar.GetComponent<RemoteNameplate>();
                string name = plate != null ? plate.DisplayName : avatar.CharacterCode;
                float distance = Vector2.Distance(local.Entity.Position, player.Entity.Position);
                string label = $"{name}\n{(down ? "DOWN - " : "")}{distance:0} units";
                Vector2 labelCenter = anchor - direction * 80f;
                Rect rect = PlaceLabel(labelCenter, view);
                _labels.Add(rect);

                Color oldColor = GUI.color;
                try
                {
                    GUI.color = new Color(0f, 0f, 0f, 0.8f);
                    GUI.DrawTexture(rect, Texture2D.whiteTexture);
                    GUI.color = color;
                    GUI.Label(rect, label, _style);
                }
                finally { GUI.color = oldColor; }
            }
        }

        private Rect PlaceLabel(Vector2 center, Rect view)
        {
            var original = new Rect(
                Mathf.Clamp(center.x - 85f, view.xMin + 8f, view.xMax - 178f),
                Mathf.Clamp(center.y - 22f, view.yMin + 8f, view.yMax - 52f), 170f, 44f);
            for (int attempt = 0; attempt < 7; attempt++)
            {
                Rect candidate = original;
                int row = (attempt + 1) / 2;
                candidate.y = Mathf.Clamp(original.y + row * 48f * (attempt % 2 == 0 ? -1 : 1),
                                          view.yMin + 8f, view.yMax - 52f);
                bool overlaps = false;
                foreach (Rect used in _labels)
                    if (candidate.Overlaps(used)) { overlaps = true; break; }
                if (!overlaps) return candidate;
            }
            return original;
        }

        private static Color PlayerColor(uint id)
        {
            switch (id % ModConfig.AbsoluteMaxPlayers)
            {
                case 0: return new Color(0.4f, 0.85f, 1f);
                case 1: return new Color(0.55f, 1f, 0.55f);
                case 2: return new Color(1f, 0.8f, 0.35f);
                default: return new Color(0.9f, 0.6f, 1f);
            }
        }

        private static void DrawArrow(Vector2 point, Vector2 direction, Color color)
        {
            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColor = GUI.color;
            try
            {
                GUI.color = color;
                GUIUtility.RotateAroundPivot(Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg, point);
                GUI.DrawTexture(new Rect(point.x - 20f, point.y - 2f, 20f, 4f), Texture2D.whiteTexture);
                GUIUtility.RotateAroundPivot(40f, point);
                GUI.DrawTexture(new Rect(point.x - 12f, point.y - 2f, 12f, 4f), Texture2D.whiteTexture);
                GUIUtility.RotateAroundPivot(-80f, point);
                GUI.DrawTexture(new Rect(point.x - 12f, point.y - 2f, 12f, 4f), Texture2D.whiteTexture);
            }
            finally
            {
                GUI.matrix = oldMatrix;
                GUI.color = oldColor;
            }
        }
    }
}
