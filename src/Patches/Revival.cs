using Death.Run.Core;
using Death.Run.Systems;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(System_Revivals), "RevivePlayer")]
    public static class System_Revivals_RevivePlayer
    {
        static void Postfix(Entity player)
        {
            MultiplayerManager.Instance?.Revivals?.Broadcast(player);
        }
    }
}
