using Claw.Core;
using Death.Run.Systems;
using Death.TimesRealm;
using DMDWithFriends.Net;
using HarmonyLib;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(Facade_Run), "Begin")]
    public static class Facade_Run_Begin
    {
        static void Postfix()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            mp.Spectator?.Reset();
            mp.Progression?.OnRunBegin();
            mp.Statuses?.Reset();
            mp.Time_?.Reset();
            mp.Revivals?.Reset();
            SpawnDistribution.Reset();
            
            SpawnLimitScaler.Apply(
                DMDWithFriends.ModConfig.ScaleMonsterBudget.Value ? mp.PeerCount + 1 : 1);
            System_MonsterManager_Cleanup_MultiPlayer.ResetLog();
            mp.Monsters?.OnRunBegin();
            mp.Hub?.EnterRun();
            mp.Loadouts?.ForceBroadcast();
            mp.Loadouts?.Tick(1f);
            mp.Pickups?.OnRunBegin();
            mp.Events?.Register();
            mp.Gate?.OnRunBegin();
        }
    }

    [HarmonyPatch(typeof(Facade_Run), "Cleanup")]
    public static class Facade_Run_Cleanup
    {
        static void Prefix()
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            mp.Events?.Unregister();
            mp.Pickups?.Reset();
            mp.Spectator?.Reset();
            AiTargetContext.Reset();
            DamageAuthorityGate.Reset();
            mp.Gate?.OnRunEnd();
            mp.Hub?.ExitRun();
            mp.Monsters?.Reset();
        }
    }
    
    [HarmonyPatch(typeof(Facade_Lobby), "StartRun")]
    public static class Facade_Lobby_StartRun
    {
        static bool Prefix(out bool __state)
        {
            var mp = MultiplayerManager.Instance;
            __state = mp == null || mp.CanStartRun;
            if (!__state) mp!.NotifyHostStartsRun();
            return __state;
        }

        static void Postfix(bool __state)
        {
            if (!__state) return;

            var mp = MultiplayerManager.Instance;
            if (mp == null) return;

            mp.Hub?.MarkRunStarted();
            if (!mp.IsInSession) return;
            mp.SetLobbyJoinable(false);
            if (!mp.HasPeer) return;

            HubSync? hub = mp.Hub;
            if (hub == null) return;

            if (hub.SuppressRunStartBroadcast)
            {
                hub.SuppressRunStartBroadcast = false;
                return;
            }

            if (!mp.IsHost) return;

            mp.SendRunStart();
        }
    }

    [HarmonyPatch(typeof(Death.App.GameState_Run), "RngSeed", MethodType.Getter)]
    public static class GameState_Run_RngSeed
    {
        static bool Prefix(ref uint __result)
        {
            var mp = MultiplayerManager.Instance;
            if (mp == null || !mp.IsInSession || mp.GameSeed == 0) return true;
            
            __result = mp.GameSeed;
            Debug.Log($"[MP] RngSeed overridden with session seed {__result}");
            return false;
        }
    }
}
