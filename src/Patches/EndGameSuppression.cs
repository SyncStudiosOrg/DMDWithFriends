using System.Collections.Generic;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using Death.Run.Systems;
using DMDWithFriends.Net;
using HarmonyLib;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    public static class EndGameSuppression
    {
        public static bool AllowEnd;

        private static readonly List<Behaviour_Player> Alive = new List<Behaviour_Player>();

        public static bool AnyoneAlive()
        {
            Behaviour_Player? local = Player.Exists ? Player.Instance : null;
            PlayerRegistry.CollectAlive(Alive, local);
            return Alive.Count > 0;
        }
    }

    [HarmonyPatch(typeof(System_EndGameTracker), "OnPlayerDied")]
    public static class System_EndGameTracker_OnPlayerDied
    {
        static bool Prefix()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession) return true;  
            if (EndGameSuppression.AllowEnd) return true;

            if (EndGameSuppression.AnyoneAlive())
            {
                Debug.Log("[EndGame] A player died but others are still alive; run continues.");
                return false;
            }

            return true;
        }
    }
    
    [HarmonyPatch(typeof(System_EndGameTracker), "EndRun", new System.Type[0])]
    public static class System_EndGameTracker_EndRunFromMenu
    {
        static bool Prefix(bool ____objectiveCompleted)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession) return true;
            if (EndGameSuppression.AllowEnd) return true;

            if (mp.IsHost)
            {
                Debug.Log("[EndGame] Host ended the run for everyone.");
                mp.Spectator.EndForEveryone(____objectiveCompleted ? RunOutcome.Victory : RunOutcome.Defeat);
                return false;
            }

            if (!____objectiveCompleted)
            {
                Debug.Log("[EndGame] Guest ended their run; leaving the session.");
                mp.LeaveGame();
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(System_EndGameTracker), "EndRun", new System.Type[] { typeof(RunOutcome) })]
    public static class System_EndGameTracker_EndRun
    {
        static bool Prefix(RunOutcome outcome)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession) return true;
            if (EndGameSuppression.AllowEnd) return true;
            if (outcome != RunOutcome.Defeat) return true;

            if (EndGameSuppression.AnyoneAlive())
            {
                Debug.Log("[EndGame] Defeat suppressed; a player is still alive.");
                return false;
            }

            return true;
        }
    }
}
