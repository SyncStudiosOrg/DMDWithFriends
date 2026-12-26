using UnityEngine;
using System.Collections.Generic;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class RunGate
    {
        private const float WaitTimeoutSeconds = 45f;

        private readonly MultiplayerManager _mp;

        private bool _paused;
        private bool _selfReady;
        private bool _released;
        private float _waited;
        private uint _goEpoch;

        private readonly HashSet<ulong> _readyPeers = new HashSet<ulong>();

        public RunGate(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public bool IsWaiting => _paused && !_released;

        public string StatusText
        {
            get
            {
                if (!IsWaiting) return string.Empty;
                if (_mp.IsHost && ReadyCount == _mp.Peers.Count && !_mp.AllBuildsReady)
                    return "Waiting for player loadouts...";
                return _mp.IsHost
                    ? $"Waiting for players to load ({ReadyCount}/{_mp.Peers.Count})..."
                    : "Waiting for the host to start...";
            }
        }

        public void OnRunBegin()
        {
            _paused = false;
            _selfReady = false;
            _released = false;
            _waited = 0f;

            if (!_mp.IsInSession || !_mp.HasPeer)
            {
                return;
            }

            _selfReady = true;

            bool alreadyStarted = !_mp.IsHost && _goEpoch != 0 && _goEpoch == _mp.RunEpoch;
            if (alreadyStarted)
            {
                _released = true;
            }
            else
            {
                PauseGame();
                _paused = true;
            }

            Debug.Log($"[RunGate] Run loaded, {(alreadyStarted ? "already started" : "holding")}. host={_mp.IsHost} ready={ReadyCount}/{_mp.Peers.Count}");

            var writer = new NetWriter(NetMessageType.RunReady, 8);
            writer.WriteUInt(_mp.RunEpoch);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

            TryRelease();
        }

        public void OnPausesCleared()
        {
            if (!IsWaiting) return;

            PauseGame();
            Debug.Log("[RunGate] Loading finished; still holding for other players.");
        }

        private static void PauseGame()
        {
            DMDWithFriends.Patches.PauseSuppression.Bypass = true;
            try { Death.Game.Pause(); }
            finally { DMDWithFriends.Patches.PauseSuppression.Bypass = false; }
        }

        public void OnPeerReady(ulong steamId)
        {
            if (!_mp.IsHost) return;
            bool known = false;
            foreach (var peer in _mp.Peers) if (peer.m_SteamID == steamId) { known = true; break; }
            if (!known) return;
            _readyPeers.Add(steamId);
            Debug.Log($"[RunGate] Peer reported ready ({ReadyCount}/{_mp.Peers.Count}, self={_selfReady})");
            TryRelease();
        }

        private int ReadyCount
        {
            get
            {
                int count = 0;
                foreach (var peer in _mp.Peers) if (_readyPeers.Contains(peer.m_SteamID)) count++;
                return count;
            }
        }

        public void OnGo()
        {
            Debug.Log("[RunGate] Host signalled go");
            _goEpoch = _mp.RunEpoch;
            Release("host signalled go");
        }

        private void TryRelease()
        {
            if (!_mp.IsHost) return;
            if (_released) return;
            if (!_selfReady || ReadyCount != _mp.Peers.Count || !_mp.AllBuildsReady) return;

            var writer = new NetWriter(NetMessageType.RunGo, 8);
            writer.WriteUInt(_mp.RunEpoch);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

            Release("all players ready");
        }

        public void Tick(float unscaledDeltaTime)
        {
            if (!IsWaiting) return;
            TryRelease();
            if (!IsWaiting) return;

            _waited += unscaledDeltaTime;
            if (_waited < WaitTimeoutSeconds) return;

            Debug.LogWarning($"[RunGate] Timed out after {WaitTimeoutSeconds:0}s waiting for " +
                             $"players (self={_selfReady} ready={ReadyCount}/{_mp.Peers.Count}); starting anyway.");

            if (_mp.IsHost)
            {
                var writer = new NetWriter(NetMessageType.RunGo, 8);
                writer.WriteUInt(_mp.RunEpoch);
                _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            }

            Release("timeout");
        }

        private void Release(string reason)
        {
            if (_released || !_paused) return;

            DMDWithFriends.Patches.PauseSuppression.Bypass = true;
            try { Death.Game.Resume(); }
            finally { DMDWithFriends.Patches.PauseSuppression.Bypass = false; }

            _released = true;
            _paused = false;

            Debug.Log($"[RunGate] Released ({reason})");
        }

        public void OnRunEnd()
        {
            if (_paused && !_released)
            {
                Debug.LogWarning("[RunGate] Run ended while still gated; resuming to " +
                                 "balance the pause stack.");
                DMDWithFriends.Patches.PauseSuppression.Bypass = true;
                try { Death.Game.Resume(); }
                finally { DMDWithFriends.Patches.PauseSuppression.Bypass = false; }
            }

            Reset();
        }

        public void OnSessionEnd()
        {
            OnRunEnd();
            _goEpoch = 0;
        }

        private void Reset()
        {
            _paused = false;
            _selfReady = false;
            _readyPeers.Clear();
            _released = false;
            _waited = 0f;
        }
    }
}
