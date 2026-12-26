using System.Reflection;
using Death.Run.Behaviours.Animations;
using HarmonyLib;
using UnityEngine;

namespace DMDWithFriends.Patches
{
    public static class AnimatorWriteStats
    {
        public static long WalkSkipped;
        public static long CullSkipped;
    }
    
    [HarmonyPatch(typeof(Animations_Unit), "SetIsWalking")]
    public static class Animations_Unit_SetIsWalking
    {
        private static readonly FieldInfo AnimatorField =
            AccessTools.Field(typeof(Animations_Unit), "_animator");
        private static readonly FieldInfo WalkInPlaceField =
            AccessTools.Field(typeof(Animations_Unit), "_walkInPlace");
        private static readonly int BoolIsWalking = Animator.StringToHash("IsWalking");

        public static bool Available => AnimatorField != null && WalkInPlaceField != null;

        static bool Prefix(Animations_Unit __instance, bool value)
        {
            if (!Available) return true;

            var animator = AnimatorField.GetValue(__instance) as Animator;
            if (animator == null) return true;

            bool walkInPlace = (bool)WalkInPlaceField.GetValue(__instance);
            bool target = value || walkInPlace;

            if (animator.GetBool(BoolIsWalking) == target)
            {
                AnimatorWriteStats.WalkSkipped++;
                return false;
            }

            return true;  
        }
    }
    
    [HarmonyPatch(typeof(Animations_Unit), "SetCullingAllowed")]
    public static class Animations_Unit_SetCullingAllowed
    {
        private static readonly FieldInfo AnimatorField =
            AccessTools.Field(typeof(Animations_Unit), "_animator");
        private static readonly FieldInfo DeathAnimField =
            AccessTools.Field(typeof(Animations_Unit), "_isPlayingDeathAnim");
        private static readonly FieldInfo DefaultModeField =
            AccessTools.Field(typeof(Animations_Unit), "_defaultCullingMode");

        public static bool Available =>
            AnimatorField != null && DeathAnimField != null && DefaultModeField != null;

        static bool Prefix(Animations_Unit __instance, bool allowed)
        {
            if (!Available) return true;

            var animator = AnimatorField.GetValue(__instance) as Animator;
            if (animator == null) return true;

            bool playingDeath = (bool)DeathAnimField.GetValue(__instance);
            
            AnimatorCullingMode target = (!allowed || playingDeath)
                ? AnimatorCullingMode.AlwaysAnimate
                : (AnimatorCullingMode)DefaultModeField.GetValue(__instance);

            if (animator.cullingMode == target)
            {
                AnimatorWriteStats.CullSkipped++;
                return false;
            }

            return true;
        }
    }
}
