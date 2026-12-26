using HarmonyLib;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    public static class PauseSuppression
    {
        public static int SuppressedDepth;
        public static bool Bypass;

        public static bool ShouldSuppress()
        {
            if (Bypass) return false;

            var mp = MultiplayerManager.Instance;
            return mp != null && mp.IsInSession;
        }

        public static void Reset()
        {
            SuppressedDepth = 0;
            Bypass = false;
        }
    }

    [HarmonyPatch(typeof(Death.Game), "Pause")]
    public static class Game_Pause
    {
        static bool Prefix()
        {
            if (!PauseSuppression.ShouldSuppress()) return true;

            PauseSuppression.SuppressedDepth++;
            if (PauseSuppression.SuppressedDepth == 1)
            {
                Debug.Log("[Pause] Suppressed pause -- multiplayer session is live.");
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(Death.Game), "Resume")]
    public static class Game_Resume
    {
        static bool Prefix()
        {
            if (PauseSuppression.Bypass) return true;
            
            if (PauseSuppression.SuppressedDepth > 0)
            {
                PauseSuppression.SuppressedDepth--;
                return false;
            }

            return !(MultiplayerManager.Instance?.Gate?.IsWaiting ?? false);
        }
    }

    [HarmonyPatch(typeof(Death.Game), "ExitToMainMenu")]
    public static class Game_ExitToMainMenu
    {
        static void Prefix() => MultiplayerManager.Instance?.OnQuitToMenu();
    }

    [HarmonyPatch(typeof(Death.Game), "ResetResume")]
    public static class Game_ResetResume
    {
        static void Postfix()
        {
            PauseSuppression.SuppressedDepth = 0;
            MultiplayerManager.Instance?.Hub?.MarkLoadingFinished();
            MultiplayerManager.Instance?.Gate?.OnPausesCleared();
        }
    }
}
