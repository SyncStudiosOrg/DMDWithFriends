using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Players;
using Death.Run.Core.Abilities.Actives;
using HarmonyLib;
using UnityEngine;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(Controller_Player), "PrepareAction")]
    public static class Controller_Player_PrepareAction
    {
        static void Postfix(Controller_Player __instance, ActiveAction action)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession || !mp.HasPeer || action == null) return;
            
            if (!Death.Run.Behaviours.Player.Exists) return;

            var behaviourPlayer = __instance.GetComponent<Behaviour_Player>();
            if (behaviourPlayer == null || behaviourPlayer != Death.Run.Behaviours.Player.Instance) return;

            string? abilityCode = action.Ability?.Code;
            if (string.IsNullOrEmpty(abilityCode)) return;
            
            Vector2 aim = Vector2.zero;
            var unit = __instance.GetComponent<Behaviour_Unit>();
            if (unit != null) aim = unit.AimDirection;

            mp.Hub?.BroadcastAction(abilityCode!, aim);
        }
    }
}
