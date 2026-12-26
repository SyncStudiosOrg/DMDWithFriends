using System;
using System.Reflection;
using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using HarmonyLib;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class HealthAccess
    {
        private static readonly FieldInfo HealthField = AccessTools.Field(typeof(Behaviour_Unit), "_health");
        private static bool _warned;

        public static Health? Get(Behaviour_Unit? unit)
        {
            if (unit == null) return null;

            if (HealthField == null)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogError("[HealthAccess] Behaviour_Unit._health not found on this " +
                                   "build -- remote health bars cannot be synced.");
                }
                return null;
            }

            try
            {
                return HealthField.GetValue(unit) as Health;
            }
            catch (Exception e)
            {
                if (!_warned)
                {
                    _warned = true;
                    Debug.LogError($"[HealthAccess] Could not read _health: {e.Message}");
                }
                return null;
            }
        }
    }
}
