using System;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using Death.Run.Core.Systems;
using Death.Run.Systems;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class RevivalSync
    {
        private readonly MultiplayerManager _mp;

        public bool Applying;

        public RevivalSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void Reset()
        {
            Applying = false;
        }

        private static System_Revivals? System()
        {
            System_Revivals revivals;
            return RunSystems.TryGet(out revivals) ? revivals : null;
        }

        public void RegisterAvatar(GameObject avatarObject)
        {
            if (!_mp.IsInSession || !_mp.IsHost) return;
            if (avatarObject == null) return;

            System_Revivals? revivals = System();
            if (revivals == null) return;

            var unit = avatarObject.GetComponent<Behaviour_Unit>();
            if (unit == null) return;

            try
            {
                unit.DeathHandler.Override(
                    (Action<Behaviour_Unit, Behaviour_Unit.DeathData>)((u, d) =>
                    {
                        u.Entity.Team.FudgeStats.Use(FudgeStatId.Revivals);
                        System_Revivals? sys = System();
                        if (sys != null && u != null && u.Entity != null) sys.RevivePlayer(u.Entity);
                    }),
                    3,
                    (Func<bool>)(() =>
                    {
                        System_Revivals? sys = System();
                        return sys != null && unit.Entity.Team.FudgeStats.Get(FudgeStatId.Revivals) > 0;
                    }));

                Debug.Log("[Revival] Avatar registered for revivals.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Revival] Could not register avatar revival: {e.Message}");
            }
        }

        public void Broadcast(Entity revived)
        {
            if (Applying) return;
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (revived == null || revived.Type != EntityType.Player) return;

            uint playerId = _mp.GetPlayerId(revived);
            if (playerId == uint.MaxValue) return;

            var writer = new NetWriter(NetMessageType.PlayerRevived, 8);
            writer.WriteUInt(playerId);
            writer.WriteInt(revived.Team.FudgeStats.Get(FudgeStatId.Revivals));
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

            Debug.Log($"[Revival] Player {playerId} revived; relayed.");
        }

        public void Handle(NetReader reader)
        {
            uint playerId = reader.ReadUInt();
            int remaining = reader.ReadInt();
            if (remaining < 0) return;
            if (!reader.Ok || _mp.IsHost) return;

            Behaviour_Unit? unit = _mp.Hub?.ResolveUnitForPlayer(playerId);
            if (unit == null || unit.Entity == null) return;

            System_Revivals? revivals = System();
            if (revivals == null) return;

            Applying = true;
            try
            {
                var stats = unit.Entity.Team.FudgeStats;
                while (stats.Get(FudgeStatId.Revivals) > remaining) stats.Use(FudgeStatId.Revivals);
                revivals.RevivePlayer(unit.Entity);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Revival] Could not apply revival: {e.Message}");
            }
            finally
            {
                Applying = false;
            }
        }
    }
}
