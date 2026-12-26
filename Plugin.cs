using System.Linq;
using BepInEx;
using BepInEx.Unity.Mono;
using HarmonyLib;

namespace DMDWithFriends
{
#pragma warning disable BepInEx002
    [BepInPlugin("com.SyncStudios.DMDWithFriends", "DMD With Friends", "0.1.0")]
    public class Plugin : BaseUnityPlugin
#pragma warning restore BepInEx002
    {
        private readonly Harmony harmony = new Harmony("com.SyncStudios.DMDWithFriends");

        private void Awake()
        {
            DMDWithFriends.ModLog.Init(Logger);
            ModConfig.Init(Config);
            Logger.LogInfo($"Max players when hosting: {ModConfig.EffectiveMaxPlayers} " +
                           $"(monster budget scaling: {ModConfig.ScaleMonsterBudget.Value})");

            Logger.LogInfo("DMD With Friends is loaded!");

            Logger.LogInfo("Verifying patch targets against the installed assemblies...");
            DMDWithFriends.Net.NetDiagnostics.VerifyPatchTargets(
                m => Logger.LogInfo(m), m => Logger.LogError(m));

            try
            {
                harmony.PatchAll();
            }
            catch (System.Exception e)
            {
                Logger.LogError($"PatchAll FAILED -- some patches did not apply: {e}");
            }

            var patched = harmony.GetPatchedMethods().ToList();
            Logger.LogInfo($"Harmony applied {patched.Count} patch target(s):");
            foreach (var m in patched.OrderBy(m => m.DeclaringType?.Name).ThenBy(m => m.Name))
            {
                Logger.LogInfo($"  - {m.DeclaringType?.FullName}::{m.Name}");
            }

            RequirePatch(patched, "SpawnMonsterImmediateImpl");
            RequirePatch(patched, "CleanupEnemiesOutsideBounds");
            RequirePatch(patched, "GetRandomPositionOffscreen");
            RequirePatch(patched, "RevivePlayer");
            RequirePatch(patched, "Awake");
            RequirePatch(patched, "GetNearestEnemyMonster");
            RequirePatch(patched, "GetXNearestEnemyMonsters");
            RequirePatch(patched, "SetIsWalking");
            RequirePatch(patched, "SetCullingAllowed");
            RequirePatch(patched, "Apply");
            RequirePatch(patched, "Begin");
            RequirePatch(patched, "StartRun");
            RequirePatch(patched, "get_RngSeed");
            RequirePatch(patched, "Pause");
            RequirePatch(patched, "Resume");
            RequirePatch(patched, "ResetResume");
            RequirePatch(patched, "ExitToMainMenu");
            RequirePatch(patched, "UpdateTargetEntity");
            RequirePatch(patched, "TakeDamage");
            RequirePatch(patched, "OnPlayerDied");
            RequirePatch(patched, "EndRun");
        }

        private void RequirePatch(System.Collections.Generic.List<System.Reflection.MethodBase> patched,
                                  string methodName)
        {
            if (patched.Any(m => m.Name == methodName)) return;
            Logger.LogError($"EXPECTED PATCH MISSING: {methodName} -- dependent sync will not work.");
        }
    }
}
