using System;
using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class BossArenaSync
    {
        private readonly MultiplayerManager _mp;
        private readonly List<Behaviour_Player> _alive = new List<Behaviour_Player>();

        public BossArenaSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void OnArenaCreated()
        {
            if (!_mp.IsInSession || !_mp.IsHost || !_mp.HasPeer) return;
            if (!Player.Exists) return;

            Behaviour_Player local = Player.Instance;
            if (local == null || local.Entity == null) return;

            Vector2 point = local.Entity.Position;

            PlayerRegistry.CollectAlive(_alive, local);
            for (int i = 0; i < _alive.Count; i++)
            {
                Behaviour_Player p = _alive[i];
                if (p == null || p == local) continue;
                Teleport(p, point);
            }

            var writer = new NetWriter(NetMessageType.BossGather, 16);
            writer.WriteFloat(point.x);
            writer.WriteFloat(point.y);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

            Debug.Log($"[BossArena] Boss arena opening; gathering {_alive.Count} player(s) to {point}");
        }

        public void Handle(NetReader reader)
        {
            float x = reader.ReadFloat();
            float y = reader.ReadFloat();
            if (!reader.Ok || _mp.IsHost) return;

            if (!Player.Exists) return;
            Behaviour_Player local = Player.Instance;
            if (local == null) return;

            var point = new Vector2(x, y);
            Teleport(local, point);

            Debug.Log($"[BossArena] Gathered to the boss arena at {point}");
        }

        private static void Teleport(Behaviour_Player player, Vector2 point)
        {
            if (player == null) return;

            try
            {
                Behaviour_Unit unit = player.Unit;
                if (unit != null)
                {
                    unit.SetPosition(point);
                    return;
                }

                Entity entity = player.Entity;
                if (entity != null) entity.Position = point;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[BossArena] Could not teleport a player: {e.Message}");
            }
        }
    }
}
