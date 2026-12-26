using System;
using System.Collections.Generic;
using System.Reflection;
using Death.Run.Behaviours.Entities;
using Death.Run.Core.Abilities;
using Death.Run.Core.Abilities.Actives;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class PlayerActionRelay
    {
        private static readonly Dictionary<Type, MethodInfo?> Cache = new Dictionary<Type, MethodInfo?>();

        public static bool TryPlay(Behaviour_Unit unit, string abilityCode, Vector2 aimDirection)
        {
            if (!unit || string.IsNullOrEmpty(abilityCode)) return false;

            var manager = unit.AbilityManager;
            if (manager == null) return false;

            if (!manager.TryGetWithCode(abilityCode, out IAbility ability) || ability == null)
            {
                return false;
            }

            MethodInfo? prepare = FindPrepareAction(ability.GetType());
            if (prepare == null) return false;

            if (aimDirection.sqrMagnitude < 0.0001f) aimDirection = Vector2.down;

            object?[] args = BuildArgs(prepare, new Aim_Fixed(aimDirection.normalized));

            try
            {
                if (!(prepare.Invoke(ability, args) is ActiveAction action)) return false;

                unit.ForceAction(action);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[ActionRelay] '{abilityCode}' failed: {e.InnerException?.Message ?? e.Message}");
                return false;
            }
        }

        private static MethodInfo? FindPrepareAction(Type abilityType)
        {
            if (Cache.TryGetValue(abilityType, out MethodInfo? cached)) return cached;

            MethodInfo? found = null;
            foreach (MethodInfo m in abilityType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name != "PrepareAction") continue;
                if (!typeof(ActiveAction).IsAssignableFrom(m.ReturnType)) continue;

                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length == 0) continue;
                if (!typeof(IAim).IsAssignableFrom(ps[0].ParameterType)) continue;

                found = m;
                break;
            }

            if (found == null)
            {
                Debug.LogWarning($"[ActionRelay] No PrepareAction(IAim, ...) on {abilityType.Name}");
            }

            Cache[abilityType] = found;
            return found;
        }

        private static object?[] BuildArgs(MethodInfo method, IAim aim)
        {
            ParameterInfo[] ps = method.GetParameters();
            var args = new object?[ps.Length];
            args[0] = aim;

            for (int i = 1; i < ps.Length; i++)
            {
                ParameterInfo p = ps[i];
                if (p.HasDefaultValue) args[i] = p.DefaultValue;
                else if (p.ParameterType.IsValueType) args[i] = Activator.CreateInstance(p.ParameterType);
                else args[i] = null;
            }

            return args;
        }
    }
}
