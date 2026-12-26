using UnityEngine;

namespace DMDWithFriends
{
    public class MultiplayerUIManager : MonoBehaviour
    {
        public static MultiplayerUIManager? Instance { get; private set; }

        private bool _showPanel;
        private Rect _windowRect = new Rect(20, 20, 300, 200);
        private readonly Net.FriendTracker _friendTracker = new Net.FriendTracker();

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
            }
            else
            {
                Instance = this;
            }
        }

        public void ShowPanel() => _showPanel = true;

        public void TogglePanel() => _showPanel = !_showPanel;

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F9)) TogglePanel();
        }

        private void OnGUI()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            _friendTracker.Draw(mp);

            DrawWaitBanner(mp);
            DrawSpectatorBanner(mp);

            if (!_showPanel && !mp.IsInSession) return;

            _windowRect = GUI.Window(58231, _windowRect, DrawWindow, "Multiplayer");
        }

        private static void DrawWaitBanner(MultiplayerManager mp)
        {
            if (mp.Gate == null || !mp.Gate.IsWaiting) return;

            const float w = 420f, h = 64f;
            var rect = new Rect((Screen.width - w) / 2f, Screen.height * 0.28f, w, h);

            GUI.Box(rect, GUIContent.none);

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 18,
                wordWrap = true,
            };
            GUI.Label(rect, mp.Gate.StatusText, style);
        }

        private static void DrawSpectatorBanner(MultiplayerManager mp)
        {
            if (mp.Spectator == null || !mp.Spectator.IsSpectating) return;

            const float w = 460f, h = 56f;
            var rect = new Rect((Screen.width - w) / 2f, Screen.height * 0.08f, w, h);

            GUI.Box(rect, GUIContent.none);

            var style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 16,
                wordWrap = true,
            };

            GUI.Label(rect,
                $"You are down -- spectating {mp.Spectator.WatchingName}"
                + System.Environment.NewLine
                + "Press Tab to switch player", style);
        }

        private void DrawWindow(int windowId)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            GUILayout.Space(4);
            GUILayout.Label($"Status: {mp.StatusText}");

            if (mp.IsInSession)
            {
                GUILayout.Label($"Role: {(mp.IsHost ? "Host" : "Guest")}   Player {mp.MyPlayerId}");
                if (mp.Gate != null && mp.Gate.IsWaiting) GUILayout.Label(mp.Gate.StatusText);
                GUILayout.Label(mp.LastRttMs >= 0f
                    ? $"Ping: {mp.LastRttMs:0} ms"
                    : "Ping: --");
                if (ModConfig.ShowFriendTracker != null)
                {
                    bool show = GUILayout.Toggle(ModConfig.ShowFriendTracker.Value, "Track off-screen friends");
                    if (show != ModConfig.ShowFriendTracker.Value) ModConfig.ShowFriendTracker.Value = show;
                }
            }

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();

            if (!mp.IsInSession)
            {
                if (GUILayout.Button("Host")) mp.HostGame();
                if (GUILayout.Button("Quickplay")) mp.QuickPlay();
            }
            else
            {
                if (mp.IsHost && GUILayout.Button("Invite")) mp.OpenInviteDialog();
                if (GUILayout.Button("Leave")) mp.LeaveGame();
            }

            if (GUILayout.Button("Close")) _showPanel = false;

            GUILayout.EndHorizontal();

            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }
    }
}
