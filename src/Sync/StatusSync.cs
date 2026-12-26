using System;
using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using Death.Run.Core.Statuses;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class StatusSync
    {
        private static readonly DamageSource StatusSource =
            new DamageSource("DMDWithFriends - Replicated Status", TeamId.Monsters);

        private readonly MultiplayerManager _mp;
        private readonly List<(Entity Entity, string Code, IStatusInstance Status)> _replicated =
            new List<(Entity Entity, string Code, IStatusInstance Status)>();

        public int Sent { get; private set; }
        public int Applied { get; private set; }
        public int Failed { get; private set; }

        public StatusSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void Reset()
        {
            Sent = Applied = Failed = 0;
            _replicated.Clear();
        }

        public void OnStatusLost(Entity entity, IStatusInstance status)
        {
            if (_mp.IsHost)
            {
                Broadcast(entity, status.Code, 0f, false);
                return;
            }

            _replicated.RemoveAll(r => r.Entity == entity && ReferenceEquals(r.Status, status));
        }

        private void RemoveReplicated(Entity entity, string code)
        {
            int index = _replicated.FindIndex(r => r.Entity == entity && r.Code == code);
            if (index < 0) return;

            IStatusInstance status = _replicated[index].Status;
            _replicated.RemoveAt(index);

            if (!(entity.Statuses is StatusManager manager)) return;

            if (entity.IsDead) manager.Remove(status);
            else manager.RemoveInstantly(status);
        }

        public void Broadcast(Entity entity, string code, float duration, bool gained)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (entity == null || string.IsNullOrEmpty(code)) return;
            if (entity.Type != EntityType.Player) return;

            uint playerId = ResolvePlayerId(entity);

            var writer = new NetWriter(NetMessageType.PlayerStatus, 48);
            writer.WriteUInt(playerId);
            writer.WriteString(code);
            writer.WriteFloat(duration);
            writer.WriteByte(gained ? (byte)1 : (byte)0);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            Sent++;
        }

        private uint ResolvePlayerId(Entity entity)
        {
            return _mp.GetPlayerId(entity);
        }

        public void Handle(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            string code = reader.ReadString();
            float duration = reader.ReadFloat();
            bool gained = reader.ReadByte() != 0;
            if (!reader.Ok || _mp.IsHost) return;

            Behaviour_Unit? unit = _mp.Hub?.ResolveUnitForPlayer(playerId);
            if (unit == null || unit.Entity == null)
            {
                Failed++;
                return;
            }

            Entity entity = unit.Entity;

            try
            {
                if (!gained)
                {
                    RemoveReplicated(entity, code);
                    return;
                }

                Team team = entity.Team;
                if (team == null)
                {
                    Failed++;
                    return;
                }

                IStatusInstance status = team.CreateStatus(code, StatusSource);
                if (status == null)
                {
                    Failed++;
                    Debug.LogWarning($"[StatusSync] Could not create status '{code}'");
                    return;
                }

                var manager = entity.Statuses as StatusManager;
                if (manager == null)
                {
                    Failed++;
                    return;
                }

                if (duration > 0f) manager.AddTemporary(status, duration, false);
                else manager.Add(status);

                foreach (IStatusInstance active in manager)
                {
                    if (!ReferenceEquals(active, status)) continue;
                    _replicated.Add((entity, code, status));
                    break;
                }

                Applied++;
            }
            catch (Exception e)
            {
                Failed++;
                Debug.LogWarning($"[StatusSync] Failed to apply '{code}': {e.Message}");
            }
        }
    }
}
