using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public enum PresenceScope
    {
        None,
        Hub,
        Run,
    }

    public class HubSync
    {
        private readonly MultiplayerManager _mp;

        private readonly Dictionary<uint, RemoteAvatar> _avatars = new Dictionary<uint, RemoteAvatar>();
        private readonly Dictionary<uint, string> _avatarCharacters = new Dictionary<uint, string>();
        private float _sendTimer;
        private float _healthTimer;
        private Vector2 _lastSentPos;
        private int _actionFailures;

        private const float HealthInterval = 0.2f;

        public PresenceScope Scope { get; private set; } = PresenceScope.None;

        public bool RunActive { get; private set; }

        public bool RunLoaded { get; private set; }

        public bool HubLoaded { get; private set; }

        public bool Active => Scope != PresenceScope.None;

        public bool SuppressRunStartBroadcast { get; set; }

        public HubSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void MarkRunStarted()
        {
            RunActive = true;
            RunLoaded = false;
        }

        public void MarkLoadingFinished()
        {
            RunLoaded = Scope == PresenceScope.Run;
            HubLoaded = Scope == PresenceScope.Hub;
        }

        public void EnterHub() => Enter(PresenceScope.Hub);

        public void ExitHub() => Exit(PresenceScope.Hub);

        public void EnterRun() => Enter(PresenceScope.Run);

        public void ExitRun()
        {
            RunActive = false;
            RunLoaded = false;
            Exit(PresenceScope.Run);
        }

        private void Enter(PresenceScope scope)
        {
            Scope = scope;
            RunActive = scope == PresenceScope.Run;
            RunLoaded = false;
            HubLoaded = false;
            _sendTimer = 0f;
            DespawnRemote();
            _actionFailures = 0;
            Debug.Log($"[HubSync] Entered {scope}");
        }

        private void Exit(PresenceScope scope)
        {
            if (Scope != scope) return;

            DespawnRemote();
            Scope = PresenceScope.None;
            HubLoaded = false;
            Debug.Log($"[HubSync] Left {scope}");
        }

        public void DespawnRemote(uint playerId)
        {
            RemoteAvatar avatar;
            if (!_avatars.TryGetValue(playerId, out avatar)) return;

            if (avatar != null) RemoteAvatarSpawner.Despawn(avatar);
            _avatars.Remove(playerId);
            _avatarCharacters.Remove(playerId);

            Debug.Log($"[HubSync] Despawned avatar for player {playerId}");
        }

        public void DespawnRemote()
        {
            foreach (var kv in _avatars)
            {
                if (kv.Value != null) RemoteAvatarSpawner.Despawn(kv.Value);
            }
            _avatars.Clear();
            _avatarCharacters.Clear();
        }

        public void Tick(float deltaTime)
        {
            if (!Active || !_mp.IsRosterReady || !_mp.IsInSession || !_mp.HasPeer) return;

            _sendTimer += deltaTime;
            if (_sendTimer >= NetConfig.InputInterval)
            {
                _sendTimer = 0f;
                SendLocalState();
            }

            if (_mp.IsHost)
            {
                _healthTimer += deltaTime;
                if (_healthTimer >= HealthInterval)
                {
                    _healthTimer = 0f;
                    SendHealth();
                }
            }
        }

        private void SendHealth()
        {
            Behaviour_Player? local = Player.Exists ? Player.Instance : null;
            if (local != null) SendHealthFor(_mp.MyPlayerId, local.Unit);

            foreach (var kv in _avatars)
            {
                if (kv.Value == null) continue;
                SendHealthFor(kv.Key, kv.Value.GetComponent<Behaviour_Unit>());
            }
        }

        private void SendHealthFor(uint playerId, Behaviour_Unit unit)
        {
            if (unit == null) return;

            Health? health = HealthAccess.Get(unit);
            if (health == null) return;

            var writer = new NetWriter(NetMessageType.PlayerHealth, 24);
            writer.WriteUInt(playerId);
            writer.WriteFloat(health.Value);
            writer.WriteFloat(health.Max);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelSnapshot, reliable: false);
        }

        public void HandlePlayerHealth(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            float current = reader.ReadFloat();
            float max = reader.ReadFloat();
            if (!reader.Ok || _mp.IsHost) return;

            Behaviour_Unit? unit = ResolveUnitFor(playerId);
            if (unit == null) return;

            Health? health = HealthAccess.Get(unit);
            if (health == null) return;

            if (max > 0f) health.Max = max;
            health.Value = current;
        }

        private void SendLocalState()
        {
            if (!Player.Exists) return;

            Behaviour_Player local = Player.Instance;
            if (local == null) return;

            Entity entity = local.Entity;
            if (entity == null) return;

            Vector2 pos = entity.Position;
            Vector2 heading = entity.Heading;

            bool moving = (pos - _lastSentPos).sqrMagnitude > 0.0001f;
            _lastSentPos = pos;

            string charCode = local.Data != null ? local.Data.Code.ToString() : string.Empty;

            var writer = new NetWriter(NetMessageType.PlayerState, 48);
            writer.WriteUInt(_mp.MyPlayerId);
            writer.WriteString(charCode);
            writer.WriteFloat(pos.x);
            writer.WriteFloat(pos.y);
            writer.WriteFloat(heading.x);
            writer.WriteFloat(heading.y);
            writer.WriteByte(moving ? (byte)1 : (byte)0);

            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelInput, reliable: false);
        }

        public void BroadcastAction(string abilityCode, Vector2 aimDirection)
        {
            if (!Active || !_mp.IsInSession || !_mp.HasPeer) return;
            if (string.IsNullOrEmpty(abilityCode)) return;

            var writer = new NetWriter(NetMessageType.PlayerAction, 32);
            writer.WriteUInt(_mp.MyPlayerId);
            writer.WriteString(abilityCode);
            writer.WriteFloat(aimDirection.x);
            writer.WriteFloat(aimDirection.y);

            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
        }

        public void HandlePlayerAction(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            string abilityCode = reader.ReadString();
            float ax = reader.ReadFloat();
            float ay = reader.ReadFloat();
            if (!reader.Ok || !Active) return;
            if (playerId == _mp.MyPlayerId) return;

            RemoteAvatar? avatar = GetAvatar(playerId);
            if (avatar == null)
            {
                return;
            }

            var unit = avatar.GetComponent<Behaviour_Unit>();
            if (unit == null) return;

            if (!PlayerActionRelay.TryPlay(unit, abilityCode, new Vector2(ax, ay)))
            {
                if (_actionFailures < 5)
                {
                    _actionFailures++;
                    Debug.LogWarning($"[HubSync] Could not play peer action '{abilityCode}' " +
                                     $"({_actionFailures})");
                }
            }
        }

        private string? ResolvePeerName(uint playerId)
        {
            try
            {
                Steamworks.CSteamID peer;
                if (_mp.TryGetPeer(playerId, out peer) && peer.IsValid())
                {
                    string name = Steamworks.SteamFriends.GetFriendPersonaName(peer);
                    if (!string.IsNullOrEmpty(name)) return name;
                }
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"[HubSync] Could not resolve peer name: {e.Message}");
            }

            return null;
        }

        public RemoteAvatar? Remote
        {
            get
            {
                foreach (var kv in _avatars)
                {
                    if (kv.Value != null) return kv.Value;
                }
                return null;
            }
        }

        public IEnumerable<RemoteAvatar> Avatars => _avatars.Values;

        public int AvatarCount => _avatars.Count;

        public uint GetPlayerIdOf(RemoteAvatar? avatar)
        {
            if (avatar == null) return uint.MaxValue;
            foreach (var kv in _avatars)
            {
                if (kv.Value == avatar) return kv.Key;
            }
            return uint.MaxValue;
        }

        public RemoteAvatar? GetAvatar(uint playerId)
        {
            RemoteAvatar avatar;
            return _avatars.TryGetValue(playerId, out avatar) ? avatar : null;
        }

        public void BroadcastPlayerDamage(uint playerId, float preReductionAmount,
                                          int optionFlags, bool lethal)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;

            var writer = new NetWriter(NetMessageType.PlayerDamage, 24);
            writer.WriteUInt(playerId);
            writer.WriteFloat(preReductionAmount);
            writer.WriteByte((byte)(optionFlags & 0xFF));
            writer.WriteByte(lethal ? (byte)1 : (byte)0);

            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
        }

        public void BroadcastPlayerDeath(uint playerId)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;

            var writer = new NetWriter(NetMessageType.PlayerDeath, 8);
            writer.WriteUInt(playerId);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
        }

        public void HandlePlayerDeath(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            if (!reader.Ok || _mp.IsHost) return;

            Behaviour_Unit? unit = ResolveUnitFor(playerId);
            if (unit == null)
            {
                Debug.LogWarning($"[HubSync] Death for player {playerId} but no unit to apply it to");
                return;
            }

            if (unit.IsDead) return;

            Debug.Log($"[HubSync] Applying authoritative death for player {playerId}");

            DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
            try { unit.Die(); }
            finally { DMDWithFriends.Patches.DamageAuthorityGate.Applying = false; }
        }

        public void HandlePlayerDamage(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            float amount = reader.ReadFloat();
            byte flags = reader.ReadByte();
            bool lethal = reader.ReadByte() != 0;
            if (!reader.Ok || _mp.IsHost) return;

            Behaviour_Unit? unit = ResolveUnitFor(playerId);
            if (unit == null || unit.IsDead) return;

            var damage = new Damage(amount, null, (Damage.Options)flags);

            DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
            try
            {
                unit.TakeDamage(ref damage, out float _);
            }
            finally
            {
                DMDWithFriends.Patches.DamageAuthorityGate.Applying = false;
            }

            if (lethal && !unit.IsDead)
            {
                DMDWithFriends.Patches.DamageAuthorityGate.Applying = true;
                try { unit.Die(); }
                finally { DMDWithFriends.Patches.DamageAuthorityGate.Applying = false; }
            }
        }

        public Behaviour_Unit? ResolveUnitForPlayer(uint playerId) => ResolveUnitFor(playerId);

        private Behaviour_Unit? ResolveUnitFor(uint playerId)
        {
            if (playerId == _mp.MyPlayerId)
            {
                if (!Player.Exists) return null;
                var local = Player.Instance;
                return local != null ? local.Unit : null;
            }

            RemoteAvatar? avatar = GetAvatar(playerId);
            return avatar != null ? avatar.GetComponent<Behaviour_Unit>() : null;
        }

        public void HandlePlayerState(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            string charCode = reader.ReadString();
            float x = reader.ReadFloat();
            float y = reader.ReadFloat();
            float hx = reader.ReadFloat();
            float hy = reader.ReadFloat();
            bool moving = reader.ReadByte() != 0;

            if (!reader.Ok) return;
            if (playerId == _mp.MyPlayerId) return;

            if (!Active) return;

            var pos = new Vector2(x, y);

            RemoteAvatar? avatar = GetAvatar(playerId);

            string known;
            if (avatar != null && _avatarCharacters.TryGetValue(playerId, out known) && known != charCode)
            {
                Debug.Log($"[HubSync] Player {playerId} switched character {known} -> {charCode}");
                DespawnRemote(playerId);
                avatar = null;
            }

            if (avatar == null)
            {
                if (string.IsNullOrEmpty(charCode)) return;

                LoadoutSync.Inventory? inventory;
                if (_mp.Loadouts == null || !_mp.Loadouts.TryCreate(playerId, charCode, out inventory)) return;
                avatar = RemoteAvatarSpawner.Spawn(charCode, pos, inventory!, ResolvePeerName(playerId));
                if (avatar == null) return;

                _avatars[playerId] = avatar;
                _avatarCharacters[playerId] = charCode;
                Debug.Log($"[HubSync] Spawned avatar for player {playerId} ({charCode}); " +
                          $"{_avatars.Count} avatar(s) present");
            }

            avatar.ApplyState(pos, new Vector2(hx, hy), moving);
        }
    }
}
