using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using Death.Run.Systems.Spawning;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(System_MonsterManager), "SpawnMonsterImmediateImpl")]
    public static class System_MonsterManager_SpawnMonsterImmediateImpl
    {
        static void Postfix(Behaviour_Monster __result, MonsterData data)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession || !mp.IsHost) return;
            if (__result == null || data == null) return;

            var entity = __result.GetComponent<Entity>();
            if (entity == null) return;

            mp.Monsters?.BroadcastSpawn(entity, data.Code);
        }
    }

}
