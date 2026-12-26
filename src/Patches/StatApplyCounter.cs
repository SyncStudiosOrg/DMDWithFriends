using Death.Run.Core;
using HarmonyLib;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(StatModifier), "Apply")]
    public static class StatModifier_Apply_Counter
    {
        public static long Calls;

        static void Prefix() => Calls++;

        public static void Reset() => Calls = 0;
    }
}
