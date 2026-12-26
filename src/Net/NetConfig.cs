namespace DMDWithFriends.Net
{
    public static class NetConfig
    {
        public const int ChannelControl = 0;

        public const int ChannelInput = 1;

        public const int ChannelSnapshot = 2;

        public static readonly int[] AllChannels = { ChannelControl, ChannelInput, ChannelSnapshot };

        public const float SnapshotHz = 20f;

        public const float InputHz = 20f;

        public const float SnapshotInterval = 1f / SnapshotHz;
        public const float InputInterval = 1f / InputHz;

        public const int MaxMessagesPerReceive = 64;

        public const int ProtocolVersion = 5;
    }
}
