using System;
using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Core;
using Death.Run.Core.Entities;
using HarmonyLib;
using UnityEngine;

namespace DMDWithFriends.Patches
{
    public static class EntityQueryBuffers
    {
        public static readonly List<Entity> Scratch = new List<Entity>();
        public static bool InUse;

        public static long NearestCalls;
        public static long XNearestCalls;
    }

    [HarmonyPatch(typeof(EntityQueries), "GetNearestEnemyMonster",
        new Type[] { typeof(TeamId), typeof(Vector2), typeof(Predicate<Entity>), typeof(float) })]
    public static class EntityQueries_GetNearestEnemyMonster
    {
        static bool Prefix(TeamId team, Vector2 pos, Predicate<Entity> filter, float maxDistance,
                           ref Entity __result)
        {
            EntityQueryBuffers.NearestCalls++;

            IReadOnlyList<Entity> monsters = EntityManager.Monsters;

            float maxSqr = Mathf.Approximately(float.MaxValue, maxDistance)
                ? float.MaxValue
                : maxDistance * maxDistance;

            float bestSqr = float.MaxValue;
            Entity? best = null;
            
            int enemyIndex = 0;

            for (int i = 0; i < monsters.Count; i++)
            {
                Entity e = monsters[i];
                if (e == null) continue;
                if (!e.Team.IsEnemy(team)) continue;

                if (!e.IsDead && (filter == null || filter(e)))
                {
                    float sqr = ((Vector2)e.transform.position - pos).sqrMagnitude;
                    if (sqr < maxSqr && sqr < bestSqr)
                    {
                        bestSqr = sqr;
                        best = e;
                    }
                    
                    if (enemyIndex == 100)
                    {
                        __result = best!;
                        return false;
                    }
                }

                enemyIndex++;
            }

            __result = best!;
            return false;
        }
    }

    [HarmonyPatch(typeof(EntityQueries), "GetXNearestEnemyMonsters")]
    public static class EntityQueries_GetXNearestEnemyMonsters
    {
        static bool Prefix(TeamId team, Vector2 pos, Entity[] results, int resultLimit,
                           float maxDistance, Predicate<Entity> filter, ref int __result)
        {
            if (EntityQueryBuffers.InUse) return true; 
            if (results == null) { __result = 0; return false; }

            EntityQueryBuffers.XNearestCalls++;
            EntityQueryBuffers.InUse = true;

            try
            {
                List<Entity> buf = EntityQueryBuffers.Scratch;
                buf.Clear();

                IReadOnlyList<Entity> monsters = EntityManager.Monsters;
                
                for (int i = 0; i < monsters.Count; i++)
                {
                    Entity e = monsters[i];
                    if (e == null) continue;
                    if (!e.Team.IsEnemy(team)) continue;
                    if (e.IsDead) continue;
                    if (filter != null && !filter(e)) continue;

                    buf.Add(e);
                }

                buf.Sort((lhs, rhs) =>
                    ((Vector2)lhs.transform.position - pos).sqrMagnitude
                        .CompareTo(((Vector2)rhs.transform.position - pos).sqrMagnitude));

                int limit = Mathf.Min(resultLimit, results.Length);
                int count = 0;

                for (int i = 0; i < buf.Count && count < limit; i++)
                {
                    if (Vector2.Distance(pos, (Vector2)buf[i].transform.position) <= maxDistance)
                        results[count++] = buf[i];
                    else
                        break;
                }

                __result = count;
                return false;
            }
            finally
            {
                EntityQueryBuffers.InUse = false;
                EntityQueryBuffers.Scratch.Clear();
            }
        }
    }
}
