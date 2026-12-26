using System.Reflection;
using Death.Run.Behaviours;
using Death.Run.Behaviours.AI;
using Death.Run.Behaviours.Players;
using DMDWithFriends.Net;
using HarmonyLib;
using UnityEngine;

namespace DMDWithFriends.Patches
{
    public static class AiTargetContext
    {
        private static readonly AccessTools.FieldRef<Behaviour_Player?>? PlayerRef =
            BuildRef<Behaviour_Player?>("gPlayer");
        private static readonly AccessTools.FieldRef<Transform?>? TransformRef =
            BuildRef<Transform?>("gTransform");

        private static AccessTools.FieldRef<T>? BuildRef<T>(string fieldName)
        {
            try
            {
                FieldInfo f = AccessTools.Field(typeof(Player), fieldName);
                return f == null ? null : AccessTools.StaticFieldRefAccess<T>(f);
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        private static int _depth;
        private static Behaviour_Player? _savedPlayer;
        private static Transform? _savedTransform;
        private static bool _swapped;
        
        public static int PushCount;
        public static int Swaps;
        public static int Switched;

        public static bool FieldsResolved => PlayerRef != null && TransformRef != null;

        public static void Push(Controller_Ai instance)
        {
            PushCount++;
            
            if (_depth++ > 0) return;
            if (!FieldsResolved) return;
            if (PlayerRegistry.RemoteCount == 0) return;

            Behaviour_Player? real = PlayerRef!();
            if (real == null) return;

            Vector2 from = instance != null ? (Vector2)instance.transform.position : Vector2.zero;
            Behaviour_Player? nearest = PlayerRegistry.GetNearest(from, real);
            if (nearest == null) return;

            _savedPlayer = real;
            _savedTransform = TransformRef!();
            _swapped = true;
            Swaps++;

            if (nearest == real) return;

            Switched++;
            PlayerRef() = nearest;
            TransformRef() = nearest.transform;
        }

        public static void Pop()
        {
            if (_depth > 0) _depth--;
            if (_depth > 0) return;
            Restore();
        }

        private static void Restore()
        {
            if (!_swapped) return;

            PlayerRef!() = _savedPlayer;
            TransformRef!() = _savedTransform;

            _savedPlayer = null;
            _savedTransform = null;
            _swapped = false;
        }

        public static void Reset()
        {
            Restore();
            _depth = 0;
            PushCount = 0;
            Swaps = 0;
            Switched = 0;
        }
    }
    
    [HarmonyPatch]
    public static class Controller_Ai_Context
    {
        [HarmonyPatch(typeof(Controller_Ai), "UpdateTargetEntity")]
        [HarmonyPrefix]
        static void UpdateTargetEntity_Pre(Controller_Ai __instance) => AiTargetContext.Push(__instance);

        [HarmonyPatch(typeof(Controller_Ai), "UpdateTargetEntity")]
        [HarmonyFinalizer]
        static void UpdateTargetEntity_Fin() => AiTargetContext.Pop();

        [HarmonyPatch(typeof(Controller_Ai), "TrySetTargetToPlayer")]
        [HarmonyPrefix]
        static void TrySetTargetToPlayer_Pre(Controller_Ai __instance) => AiTargetContext.Push(__instance);

        [HarmonyPatch(typeof(Controller_Ai), "TrySetTargetToPlayer")]
        [HarmonyFinalizer]
        static void TrySetTargetToPlayer_Fin() => AiTargetContext.Pop();

        [HarmonyPatch(typeof(Controller_Ai), "GetActionInternal")]
        [HarmonyPrefix]
        static void GetActionInternal_Pre(Controller_Ai __instance) => AiTargetContext.Push(__instance);

        [HarmonyPatch(typeof(Controller_Ai), "GetActionInternal")]
        [HarmonyFinalizer]
        static void GetActionInternal_Fin() => AiTargetContext.Pop();

        [HarmonyPatch(typeof(Controller_Ai), "FixedUpdate")]
        [HarmonyPrefix]
        static void FixedUpdate_Pre(Controller_Ai __instance) => AiTargetContext.Push(__instance);

        [HarmonyPatch(typeof(Controller_Ai), "FixedUpdate")]
        [HarmonyFinalizer]
        static void FixedUpdate_Fin() => AiTargetContext.Pop();
    }
}
