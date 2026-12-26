using Death.Run.Behaviours.Entities;
using Death.Run.Core;
using HarmonyLib;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Patches
{
    public static class DamageAuthorityGate
    {
        public static bool Applying;

        public static int BlockedPlayer { get; private set; }
        public static int BlockedMonster { get; private set; }

        public static void NoteBlocked(bool isPlayer)
        {
            if (isPlayer) BlockedPlayer++;
            else BlockedMonster++;

            int total = BlockedPlayer + BlockedMonster;
            if (total == 1 || total % 250 == 0)
            {
                Debug.Log($"[DamageGate] Blocked {total} local damage event(s) " +
                          $"(player={BlockedPlayer} monster={BlockedMonster}) -- " +
                          "host is authoritative.");
            }
        }

        public static void Reset()
        {
            BlockedPlayer = 0;
            BlockedMonster = 0;
        }
    }

    [HarmonyPatch(typeof(Behaviour_Unit), "TakeDamage")]
    public static class Behaviour_Unit_TakeDamage
    {
        static bool Prefix(Behaviour_Unit __instance, ref float excessDmg, ref bool __result)
        {
            var mp = MultiplayerManager.Instance;

            if (mp == null || !mp.IsInSession || mp.IsHost) return true;

            if (DamageAuthorityGate.Applying) return true;

            Entity? entity = __instance != null ? __instance.Entity : null;
            if (entity == null) return true;

            bool isPlayer = entity.Type == EntityType.Player;

            excessDmg = 0f;
            __result = false;
            DamageAuthorityGate.NoteBlocked(isPlayer);
            return false;
        }
    }
}
