using System.Collections.Generic;
using Death.Run.Behaviours.Players;
using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class PlayerRegistry
    {
        private static readonly List<RemoteAvatar> Remotes = new List<RemoteAvatar>();

        public static void Register(RemoteAvatar avatar)
        {
            if (!avatar || Remotes.Contains(avatar)) return;
            Remotes.Add(avatar);
            Debug.Log($"[PlayerRegistry] Registered remote avatar ({Remotes.Count} remote)");
        }

        public static void Unregister(RemoteAvatar avatar)
        {
            if (!avatar) return;
            if (Remotes.Remove(avatar))
            {
                Debug.Log($"[PlayerRegistry] Unregistered remote avatar ({Remotes.Count} remote)");
            }
        }

        public static int RemoteCount => Remotes.Count;
        
        public static void CollectAlive(List<Behaviour_Player> into, Behaviour_Player? local)
        {
            into.Clear();

            if (IsAlive(local)) into.Add(local!);

            for (int i = Remotes.Count - 1; i >= 0; i--)
            {
                RemoteAvatar avatar = Remotes[i];
                if (avatar == null)
                {
                    Remotes.RemoveAt(i);
                    continue;
                }

                var bp = avatar.GetComponent<Behaviour_Player>();
                if (IsAlive(bp)) into.Add(bp);
            }
        }

        public static bool IsAlive(Behaviour_Player? player)
        {
            if (!player) return false;

            Entity entity = player.Entity;
            if (!entity || entity.IsDead) return false;

            Behaviour_Unit unit = player.Unit;
            return !unit || !unit.IsDead;
        }
        
        public static Behaviour_Player? GetNearest(Vector2 from, Behaviour_Player? local)
        {
            Behaviour_Player? best = null;
            float bestScore = float.MaxValue;

            Consider(local, from, ref best, ref bestScore);

            for (int i = Remotes.Count - 1; i >= 0; i--)
            {
                RemoteAvatar avatar = Remotes[i];
                if (avatar == null)
                {
                    Remotes.RemoveAt(i);
                    continue;
                }

                Consider(avatar.GetComponent<Behaviour_Player>(), from, ref best, ref bestScore);
            }

            return best;
        }

        private static void Consider(Behaviour_Player? candidate, Vector2 from,
                                     ref Behaviour_Player? best, ref float bestScore)
        {
            if (!candidate) return;

            Entity entity = candidate.Entity;
            if (!entity || entity.IsDead || entity.Untargetable) return;

            float sqr = ((Vector2)entity.Position - from).sqrMagnitude;
            float score = sqr / (1f + entity.TauntMultiplier);

            if (score >= bestScore) return;

            bestScore = score;
            best = candidate;
        }
    }
}
