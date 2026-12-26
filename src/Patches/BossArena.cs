using Death.Run.Behaviours;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(BossArena), "Awake")]
    public static class BossArena_Awake
    {
        static void Postfix()
        {
            MultiplayerManager.Instance?.BossArenas?.OnArenaCreated();
        }
    }
}
