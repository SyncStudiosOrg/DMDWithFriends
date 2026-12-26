using System;
using System.Reflection;
using Death.Data;
using Death.Run.Core;
using Death.Run.Core.Boons;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Players;
using Death.Run.Core.Systems;
using Death.Run.Systems;
using HarmonyLib;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class ProgressionSync
    {
        private const float XpInterval = 0.5f;

        private static readonly FieldInfo XpField = AccessTools.Field(typeof(Behaviour_XpTracker), "_xp");
        private static readonly FieldInfo MaxLevelField = AccessTools.Field(typeof(Behaviour_XpTracker), "_maxLevel");

        private readonly MultiplayerManager _mp;
        private float _xpTimer;
        private bool _guestSuppressed;
        private int _applyingRemoteBoon;

        public bool IsApplyingRemoteBoon => _applyingRemoteBoon > 0;

        public void WithRemoteBoonEventsSuppressed(Action apply)
        {
            _applyingRemoteBoon++;
            try { apply(); }
            finally { _applyingRemoteBoon--; }
        }

        public int XpSent { get; private set; }
        public int XpApplied { get; private set; }
        public int BoonsSent { get; private set; }
        public int BoonsApplied { get; private set; }
        public int BoonsFailed { get; private set; }

        public ProgressionSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public static bool FieldsResolved => XpField != null && MaxLevelField != null;

        public void Reset()
        {
            _xpTimer = 0f;
            _guestSuppressed = false;
            XpSent = XpApplied = 0;
            BoonsSent = BoonsApplied = BoonsFailed = 0;
        }

        public void OnSessionEnd()
        {
            if (_guestSuppressed)
            {
                var tracker = LocalTracker();
                if (tracker != null) tracker.VoteXpGainEnabled(true);
            }
            Reset();
        }

        public void OnRunBegin()
        {
            Reset();

            if (!_mp.IsInSession) return;

            if (!FieldsResolved)
            {
                Debug.LogError("[Progression] Behaviour_XpTracker fields not found on this " +
                               "build -- XP cannot be synced.");
            }

            if (!_mp.IsHost) SuppressLocalXpGain();
        }

        private void SuppressLocalXpGain()
        {
            if (_guestSuppressed) return;

            Behaviour_XpTracker? tracker = LocalTracker();
            if (tracker == null) return;

            tracker.VoteXpGainEnabled(false);
            _guestSuppressed = true;
            Debug.Log("[Progression] Guest local XP gain suppressed; host is authoritative.");
        }

        private Behaviour_XpTracker? LocalTracker()
        {
            if (!Player.Exists) return null;
            Behaviour_Player local = Player.Instance;
            return local != null ? local.XpTracker : null;
        }

        public void Tick(float deltaTime)
        {
            if (!_mp.IsInSession || !_mp.HasPeer) return;
            if (!RunSystems.IsInsideRun) return;

            if (!_mp.IsHost)
            {
                if (!_guestSuppressed) SuppressLocalXpGain();
                return;
            }

            _xpTimer += deltaTime;
            if (_xpTimer < XpInterval) return;
            _xpTimer = 0f;

            var hub = _mp.Hub;
            if (hub == null) return;
            SendXpFor(_mp.MyPlayerId, LocalTracker());

            foreach (RemoteAvatar avatar in hub.Avatars)
            {
                if (avatar == null) continue;

                var tracker = avatar.GetComponent<Behaviour_XpTracker>();
                if (tracker == null) continue;

                uint peerId = hub.GetPlayerIdOf(avatar);
                if (peerId == uint.MaxValue) continue;

                SendXpFor(peerId, tracker);
            }
        }

        private void SendXpFor(uint id, Behaviour_XpTracker? tracker)
        {
            if (tracker == null) return;
            var writer = new NetWriter(NetMessageType.PlayerXp, 24);
            writer.WriteUInt(id); writer.WriteFloat(tracker.CurXp); writer.WriteInt(tracker.CurLevel);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelSnapshot, reliable: false);
            XpSent++;
        }

        public void HandleXp(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            float xp = reader.ReadFloat();
            int level = reader.ReadInt();
            if (!reader.Ok || _mp.IsHost) return;
            Behaviour_XpTracker? tracker = playerId == _mp.MyPlayerId ? LocalTracker()
                : _mp.Hub?.GetAvatar(playerId)?.GetComponent<Behaviour_XpTracker>();
            if (tracker == null || XpField == null) return;
            if (level < 1 || level > 10000 || float.IsNaN(xp) || float.IsInfinity(xp) || xp < 0f) return;

            if (playerId != _mp.MyPlayerId)
            {
                if (tracker.CurLevel != level) tracker.DEV_SetLevelNoBoons(level);
                XpField.SetValue(tracker, xp);
                XpApplied++;
                return;
            }

            int behind = level - tracker.CurLevel;
            if (behind > 0)
            {
                Debug.Log($"[Progression] Gaining {behind} level(s) from host authority " +
                          $"({tracker.CurLevel} -> {level})");
                tracker.GainLevels(behind);
            }

            try
            {
                XpField.SetValue(tracker, xp);
                XpApplied++;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Progression] Could not set XP: {e.Message}");
            }
        }

        public void BroadcastBoon(string boonCode, int rarity, int level)
        {
            if (!_mp.IsInSession || !_mp.HasPeer || IsApplyingRemoteBoon || string.IsNullOrEmpty(boonCode)) return;

            var writer = new NetWriter(NetMessageType.BoonGained, 48);
            writer.WriteUInt(_mp.MyPlayerId);
            writer.WriteString(boonCode);
            writer.WriteByte((byte)rarity);
            writer.WriteInt(level);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            BoonsSent++;

            Debug.Log($"[Progression] Sent boon '{boonCode}' rarity={rarity} lvl={level}");
        }

        public void HandleBoon(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            string code = reader.ReadString();
            byte rarity = reader.ReadByte();
            int level = reader.ReadInt();
            if (!reader.Ok || !_mp.IsInSession || !RunSystems.IsInsideRun || level < 0) return;
            if (playerId == _mp.MyPlayerId) return;

            RemoteAvatar? avatar = _mp.Hub?.GetAvatar(playerId);
            if (avatar == null)
            {
                BoonsFailed++;
                Debug.LogWarning($"[Progression] Boon '{code}' from player {playerId} " +
                                 "arrived with no matching avatar");
                return;
            }

            var player = avatar.GetComponent<Behaviour_Player>();
            if (player == null || player.Boons == null)
            {
                BoonsFailed++;
                return;
            }

            BoonData? data = null;
            try
            {
                data = Database.Boons.Get(code, (BoonRarity)rarity);
            }
            catch (Exception) { }

            if (data == null)
            {
                BoonData fallback;
                if (Database.Boons.TryGetWithAnyRarity(code, out fallback) && fallback != null)
                {
                    data = fallback;
                    Debug.LogWarning($"[Progression] Boon '{code}' rarity {rarity} not found; " +
                                     "fell back to any rarity");
                }
            }

            if (data == null)
            {
                BoonsFailed++;
                Debug.LogWarning($"[Progression] Unknown boon code '{code}' (rarity {rarity})");
                return;
            }

            try
            {
                _applyingRemoteBoon++;
                BoonInstance existing;
                if (player.Boons.TryGet(code, out existing) && existing != null)
                {
                    if (existing.Rarity != data.Rarity) player.Boons.UpgradeRarity(data);
                    if (level > existing.UpgradeLevelIndex) player.Boons.UpgradeLevels(data, level);
                }
                else
                {
                    player.Boons.Gain(data, level);
                }
                BoonsApplied++;
                Debug.Log($"[Progression] Applied peer boon '{code}' lvl {level} to avatar");
            }
            catch (Exception e)
            {
                BoonsFailed++;
                Debug.LogWarning($"[Progression] Failed to apply boon '{code}': {e.Message}");
            }
            finally
            {
                _applyingRemoteBoon--;
            }
        }

        public static void InitAvatarTracker(GameObject avatarObject)
        {
            if (avatarObject == null || MaxLevelField == null) return;

            var tracker = avatarObject.GetComponent<Behaviour_XpTracker>();
            if (tracker == null) return;

            try
            {
                int maxLevel = 100;
                if (Player.Exists && Player.Instance != null && Player.Instance.XpTracker != null)
                {
                    object v = MaxLevelField.GetValue(Player.Instance.XpTracker);
                    if (v is int i && i > 0) maxLevel = i;
                }

                tracker.Init(maxLevel, Database.XpPerLevel);
                Debug.Log($"[Progression] Avatar XP tracker initialised (maxLevel={maxLevel})");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Progression] Could not init avatar XP tracker: {e.Message}");
            }
        }
    }
}
