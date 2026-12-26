using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using Death.Run.Systems.Spawning;
using DMDWithFriends.Net;
using HarmonyLib;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    public static class SpawnDistribution
    {
        public static int TowardLocal;
        public static int TowardPeer;

        public static void Reset()
        {
            TowardLocal = 0;
            TowardPeer = 0;
        }

        private static readonly List<Behaviour_Player> Candidates = new List<Behaviour_Player>();
        
        public static bool TryGetSpawnOffset(out Vector2 offset)
        {
            offset = Vector2.zero;

            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession || !mp.IsHost || !mp.HasPeer) return false;
            if (!Player.Exists) return false;

            Behaviour_Player local = Player.Instance;
            Entity? localEntity = local?.Entity;
            if (localEntity == null) return false;

            PlayerRegistry.CollectAlive(Candidates, local);
            if (Candidates.Count <= 1) return false;

            Behaviour_Player chosen = Candidates[UnityEngine.Random.Range(0, Candidates.Count)];
            if (chosen == null || chosen == local) return false;

            Entity chosenEntity = chosen.Entity;
            if (chosenEntity == null) return false;

            offset = chosenEntity.Position - localEntity.Position;
            return true;
        }
        
        public static bool AnyPlayerSeparated(float threshold)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession || !mp.HasPeer) return false;
            if (!Player.Exists) return false;

            Behaviour_Player local = Player.Instance;
            Entity? localEntity = local?.Entity;
            if (localEntity == null) return false;

            PlayerRegistry.CollectAlive(Candidates, local);

            float sqr = threshold * threshold;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Behaviour_Player p = Candidates[i];
                if (p == null || p == local || p.Entity == null) continue;

                if ((p.Entity.Position - localEntity.Position).sqrMagnitude >= sqr) return true;
            }

            return false;
        }
    }

    [HarmonyPatch(typeof(SpawnPositionRandomizer), "GetRandomPositionOffscreen")]
    public static class SpawnPositionRandomizer_GetRandomPositionOffscreen
    {
        static void Postfix(ref Vector2 __result)
        {
            Vector2 offset;
            if (!SpawnDistribution.TryGetSpawnOffset(out offset))
            {
                SpawnDistribution.TowardLocal++;
                return;
            }

            __result += offset;
            SpawnDistribution.TowardPeer++;

            if (SpawnDistribution.TowardPeer == 1)
            {
                Debug.Log($"[SpawnDist] First spawn redirected toward a peer (offset {offset}).");
            }
        }
    }
    
    [HarmonyPatch(typeof(System_MonsterManager), "CleanupEnemiesOutsideBounds")]
    public static class System_MonsterManager_Cleanup_MultiPlayer
    {
        private const float SeparationThreshold = 12f;
        private static bool _loggedSkip;

        static bool Prefix()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession) return true;
            if (!mp.IsHost) return false;

            if (!SpawnDistribution.AnyPlayerSeparated(SeparationThreshold)) return true;

            if (!_loggedSkip)
            {
                _loggedSkip = true;
                Debug.Log("[SpawnDist] Players separated; offscreen monster culling paused so " +
                          "the peer's monsters are not recycled mid-fight.");
            }

            return false;
        }

        public static void ResetLog() => _loggedSkip = false;
    }
}
