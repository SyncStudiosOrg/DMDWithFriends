using Death.Run.Core.Systems;
using Death.Run.Systems;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class TimeSync
    {
        private const float SendInterval = 2f;

        private const float CorrectionThreshold = 0.5f;

        private readonly MultiplayerManager _mp;
        private float _sendTimer;

        public int Sent { get; private set; }
        public int Corrections { get; private set; }
        public float LastDrift { get; private set; }

        public TimeSync(MultiplayerManager mp)
        {
            _mp = mp;
        }

        public void Reset()
        {
            _sendTimer = 0f;
            Sent = 0;
            Corrections = 0;
            LastDrift = 0f;
        }

        private static System_TimeTracker? Tracker()
        {
            System_TimeTracker tracker;
            return RunSystems.TryGet(out tracker) ? tracker : null;
        }

        public void Tick(float deltaTime)
        {
            if (!_mp.IsInSession || !_mp.HasPeer || !_mp.IsHost) return;
            if (!RunSystems.IsInsideRun) return;

            _sendTimer += deltaTime;
            if (_sendTimer < SendInterval) return;
            _sendTimer = 0f;

            System_TimeTracker? tracker = Tracker();
            if (tracker == null) return;

            var writer = new NetWriter(NetMessageType.RunTime, 16);
            writer.WriteFloat(tracker.RunTimeSec);
            _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);
            Sent++;
        }

        public void Handle(NetReader reader)
        {
            float hostTime = reader.ReadFloat();
            if (!reader.Ok || _mp.IsHost) return;

            System_TimeTracker? tracker = Tracker();
            if (tracker == null) return;

            LastDrift = tracker.RunTimeSec - hostTime;

            if (Mathf.Abs(LastDrift) < CorrectionThreshold) return;

            if (tracker.IsInOvertime) return;

            tracker.SetRunTimeSec(hostTime);
            Corrections++;

            Debug.Log($"[TimeSync] Corrected run clock by {LastDrift:0.00}s " +
                      $"(local -> {hostTime:0.0}s)");
        }
    }
}
