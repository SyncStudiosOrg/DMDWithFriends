using Death.TimesRealm;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(Facade_Lobby), "Init")]
    public static class Facade_Lobby_Init
    {
        static void Postfix()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            mp.Hub?.EnterHub();
            mp.RerollGameSeed();
            mp.SetLobbyJoinable(true);
        }
    }

    [HarmonyPatch(typeof(Facade_Lobby), "Cleanup")]
    public static class Facade_Lobby_Cleanup
    {
        static void Prefix()
        {
            MultiplayerManager.Instance?.Hub?.ExitHub();
        }
    }
}
