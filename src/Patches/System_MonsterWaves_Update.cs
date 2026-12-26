using HarmonyLib;
using Death.Run.Systems.Spawning;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(System_MonsterWaves), "Update")]
    public static class System_MonsterWaves_Update
    {
        static bool Prefix()
        {
            var mpManager = MultiplayerManager.Instance;

            if (mpManager != null && mpManager.IsInSession && !mpManager.IsHost)
            {
                return false;
            }

            return true;
        }
    }
}