using System.Collections.Generic;
using Claw.Core;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Players;
using Death.Run.Core.Systems;
using Death.Run.Core;
using Death.Run.Systems;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class SpectatorController
    {
        private readonly MultiplayerManager _mp;
        private readonly List<Behaviour_Player> _alive = new List<Behaviour_Player>();

        private bool _spectating;
        private int _watchIndex;
        private Behaviour_Player? _watching;
        private bool _endRequested;

        public SpectatorController(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public bool IsSpectating => _spectating;

        public string WatchingName { get; private set; } = string.Empty;

        public void Reset()
        {
            _spectating = false;
            _watchIndex = 0;
            _watching = null;
            _endRequested = false;
            WatchingName = string.Empty;
        }

        public void Tick()
        {
            if (!_mp.IsInSession || !RunSystems.IsInsideRun) return;

            if (_endRequested)
            {
                StopSpectating();
                return;
            }

            Behaviour_Player? local = Player.Exists ? Player.Instance : null;
            PlayerRegistry.CollectAlive(_alive, local);

            if (_alive.Count == 0)
            {
                StopSpectating();
                RequestRunEnd();
                return;
            }

            bool localAlive = PlayerRegistry.IsAlive(local);

            if (localAlive)
            {
                if (_spectating) StopSpectating(restoreToLocal: local);
                return;
            }

            if (!_spectating) StartSpectating();

            if (Input.GetKeyDown(KeyCode.Tab) && _alive.Count > 1)
            {
                _watchIndex++;
                _watching = null;
            }

            EnsureWatching();
        }

        private void StartSpectating()
        {
            _spectating = true;
            _watchIndex = 0;
            _watching = null;
            Debug.Log($"[Spectator] Local player died; {_alive.Count} still alive. Spectating.");
        }

        private void StopSpectating(Behaviour_Player? restoreToLocal = null)
        {
            if (!_spectating) return;

            _spectating = false;
            _watching = null;
            WatchingName = string.Empty;

            if (restoreToLocal != null)
            {
                SetCameraTarget(restoreToLocal);
                Debug.Log("[Spectator] Local player is alive again; camera restored.");
            }
        }

        private void EnsureWatching()
        {
            if (_alive.Count == 0) return;

            if (_watching != null && PlayerRegistry.IsAlive(_watching)) return;

            _watchIndex %= _alive.Count;
            Behaviour_Player target = _alive[_watchIndex];
            if (target == null) return;

            _watching = target;
            WatchingName = ResolveName(target);
            SetCameraTarget(target);

            Debug.Log($"[Spectator] Now watching {WatchingName}");
        }

        private string ResolveName(Behaviour_Player player)
        {
            var avatar = player.GetComponent<RemoteAvatar>();
            if (avatar == null) return "yourself";

            try
            {
                uint playerId = _mp.Hub != null ? _mp.Hub.GetPlayerIdOf(avatar) : uint.MaxValue;

                Steamworks.CSteamID peer;
                if (playerId != uint.MaxValue && _mp.TryGetPeer(playerId, out peer) && peer.IsValid())
                {
                    string n = Steamworks.SteamFriends.GetFriendPersonaName(peer);
                    if (!string.IsNullOrEmpty(n)) return n;
                }
            }
            catch (System.Exception) { }

            return avatar.CharacterCode;
        }

        private static void SetCameraTarget(Behaviour_Player player)
        {
            if (player == null) return;

            RunCamera cam = SingletonBehaviour<RunCamera>.Instance;
            if (cam == null) return;

            cam.SetFollowTarget(player.transform);
        }

        private void RequestRunEnd()
        {
            if (_endRequested) return;

            if (!_mp.IsHost)
            {
                return;
            }

            Debug.Log("[Spectator] All players are dead; ending the run.");
            EndForEveryone(RunOutcome.Defeat);
        }

        public void EndForEveryone(RunOutcome outcome)
        {
            if (_endRequested || !_mp.IsHost) return;
            _endRequested = true;

            _mp.SendRunEnd((byte)outcome);
            EndLocally(outcome);
        }

        public void EndFromHost(RunOutcome outcome)
        {
            if (_endRequested) return;
            _endRequested = true;

            Debug.Log($"[Spectator] Host ended the run ({outcome}).");
            EndLocally(outcome);
        }

        public void EndWithoutHost()
        {
            if (_endRequested) return;
            _endRequested = true;

            Debug.Log("[Spectator] No host for this run; returning to the hub.");
            StopSpectating(restoreToLocal: Player.Exists ? Player.Instance : null);
            EndLocally(null);
        }

        private void EndLocally(RunOutcome? outcome)
        {
            _mp.Gate?.OnRunEnd();

            System_EndGameTracker tracker;
            if (RunSystems.TryGet(out tracker) && tracker != null)
            {
                Patches.EndGameSuppression.AllowEnd = true;
                try
                {
                    if (outcome.HasValue) tracker.EndRun(outcome.Value);
                    else tracker.EndRun();
                }
                finally
                {
                    Patches.EndGameSuppression.AllowEnd = false;
                }
            }
            else
            {
                Debug.LogWarning("[Spectator] Could not find System_EndGameTracker to end the run.");
            }
        }
    }
}
