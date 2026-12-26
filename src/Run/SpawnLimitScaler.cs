using System;
using System.Reflection;
using Death.Run.Core.Systems;
using Death.Run.Systems.Spawning;
using HarmonyLib;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public static class SpawnLimitScaler
    {
        private static readonly FieldInfo GlobalLimitField =
            AccessTools.Field(typeof(System_MonsterManager), "_globalSpawnLimit");
        private static readonly FieldInfo PerFrameField =
            AccessTools.Field(typeof(System_MonsterManager), "_maxSpawnPerFrame");

        public static int AppliedLimit { get; private set; }
        public static int AppliedPerFrame { get; private set; }

        public static bool FieldsResolved => GlobalLimitField != null && PerFrameField != null;

        public static void Reset()
        {
            AppliedLimit = 0;
            AppliedPerFrame = 0;
        }

        public static void Apply(int playerCount)
        {
            Reset();

            if (playerCount <= 1) return;

            if (!FieldsResolved)
            {
                Debug.LogError("[SpawnLimit] System_MonsterManager spawn-limit fields not " +
                               "found on this build; monster budget stays single-player.");
                return;
            }

            System_MonsterManager manager;
            if (!RunSystems.TryGet(out manager) || manager == null)
            {
                Debug.LogWarning("[SpawnLimit] No System_MonsterManager yet; budget unchanged.");
                return;
            }

            try
            {
                int baseLimit = (int)GlobalLimitField.GetValue(manager);
                int basePerFrame = (int)PerFrameField.GetValue(manager);

                AppliedLimit = baseLimit * playerCount;
                AppliedPerFrame = basePerFrame * playerCount;

                GlobalLimitField.SetValue(manager, AppliedLimit);
                PerFrameField.SetValue(manager, AppliedPerFrame);

                Debug.Log($"[SpawnLimit] Scaled for {playerCount} players: " +
                          $"globalSpawnLimit {baseLimit} -> {AppliedLimit}, " +
                          $"maxSpawnPerFrame {basePerFrame} -> {AppliedPerFrame}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[SpawnLimit] Could not scale spawn budget: {e.Message}");
            }
        }
    }
}
