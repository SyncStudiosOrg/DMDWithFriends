using Death.Run.Behaviours.Entities;
using Death.Run.Core.Talents;
using DMDWithFriends.Net;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(TalentManager), "OnTalentsChanged")]
    public static class RemoteTalents
    {
        static bool Prefix(Behaviour_Unit ____player) =>
            ____player == null || ____player.GetComponent<RemoteAvatar>() == null;
    }
}
