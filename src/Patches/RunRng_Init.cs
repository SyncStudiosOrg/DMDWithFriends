using HarmonyLib;
using Death.Run.Core;
using Claw.Core.Chaos;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    [HarmonyPatch(typeof(RunRng), "Init")]
    public class RunRng_Init
    {
        static bool Prefix(ref IRng rng)
        {
            var mpManager = MultiplayerManager.Instance;

            if (mpManager != null && mpManager.IsInSession && mpManager.GameSeed != 0)
            {
                Debug.Log(
                    $"Overriding RunRng with session seed: {mpManager.GameSeed} (host={mpManager.IsHost})");
                rng = new NoiseRng(mpManager.GameSeed);
            }
            return true;
        }
    }
}
