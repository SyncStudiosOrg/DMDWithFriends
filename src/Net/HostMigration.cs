using System.Collections.Generic;

namespace DMDWithFriends.Net
{
    public sealed class HostMigration
    {
        public enum Step { Wait, TakeOver, RequestRoster, GiveUp }

        public const float TimeoutSeconds = 30f;
        public const float RequestInterval = 1f;

        private ulong _candidate;
        private float _waited;
        private float _sinceRequest;

        public bool Active { get; private set; }
        public ulong LostHost { get; private set; }

        public void Begin(ulong lostHost)
        {
            Active = true;
            LostHost = lostHost;
            _candidate = 0;
            _waited = 0f;
        }

        public void Finish()
        {
            Active = false;
            LostHost = 0;
        }

        public Step Tick(float deltaTime, ulong owner, ulong self)
        {
            if (!Active) return Step.Wait;

            _waited += deltaTime;
            _sinceRequest += deltaTime;

            if (owner != 0 && owner != LostHost)
            {
                if (owner == self) return Step.TakeOver;

                if (owner != _candidate)
                {
                    _candidate = owner;
                    _waited = 0f;
                    _sinceRequest = RequestInterval;
                }
            }

            if (_waited >= TimeoutSeconds) return Step.GiveUp;
            if (_candidate == 0 || owner != _candidate || _sinceRequest < RequestInterval) return Step.Wait;

            _sinceRequest = 0f;
            return Step.RequestRoster;
        }

        public static Dictionary<uint, ulong> AssignGuestIds(
            IDictionary<uint, ulong> known, IEnumerable<ulong> guests, uint maxPlayers)
        {
            var present = new List<ulong>(guests);
            var result = new Dictionary<uint, ulong>();

            foreach (var member in known)
            {
                if (member.Key != 0 && member.Key < maxPlayers && present.Remove(member.Value))
                    result[member.Key] = member.Value;
            }

            foreach (ulong guest in present)
            {
                for (uint id = 1; id < maxPlayers; id++)
                {
                    if (result.ContainsKey(id)) continue;
                    result[id] = guest;
                    break;
                }
            }

            return result;
        }
    }
}
