using BepInEx.Configuration;

namespace DMDWithFriends
{
    public static class ModConfig
    {
        public static ConfigEntry<int> MaxPlayers = null!;
        public static ConfigEntry<bool> ScaleMonsterBudget = null!;
        public static ConfigEntry<bool>? ShowFriendTracker;

        public const int AbsoluteMaxPlayers = 4;

        public static void Init(ConfigFile config)
        {
            ShowFriendTracker = config.Bind(
                "Interface", "ShowFriendTracker", true,
                "Show direction, name and distance for off-screen teammates in the hub and in runs. " +
                "Can also be toggled from the F9 multiplayer panel.");

            MaxPlayers = config.Bind(
                "Session", "MaxPlayers", 4,
                new ConfigDescription(
                    "How many players a lobby you host accepts, including you. " +
                    "Ignored when you join someone else's lobby.",
                    new AcceptableValueRange<int>(2, AbsoluteMaxPlayers)));

            ScaleMonsterBudget = config.Bind(
                "Gameplay", "ScaleMonsterBudget", true,
                "Multiply the concurrent monster cap and per-frame spawn rate by the number " +
                "of players. Off means everyone shares a single-player budget, which thins " +
                "out badly once players separate.");
        }

        public static int EffectiveMaxPlayers
        {
            get
            {
                if (MaxPlayers == null) return 2;
                int v = MaxPlayers.Value;
                return v < 2 ? 2 : (v > AbsoluteMaxPlayers ? AbsoluteMaxPlayers : v);
            }
        }
    }
}
