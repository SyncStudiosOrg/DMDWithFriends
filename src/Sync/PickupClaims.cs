using System.Collections.Generic;

namespace DMDWithFriends.Net
{
    public sealed class PickupClaims
    {
        private readonly HashSet<uint> _available = new HashSet<uint>();
        private readonly Dictionary<uint, uint> _pending = new Dictionary<uint, uint>();
        public int PendingCount => _pending.Count;
        public void Register(uint id) { _available.Add(id); }
        public bool Reserve(uint id, uint player)
        {
            if (!_available.Contains(id) || _pending.ContainsKey(id)) return false;
            _pending.Add(id, player); return true;
        }
        public bool Commit(uint id, uint player)
        {
            uint owner;
            if (!_pending.TryGetValue(id, out owner) || owner != player) return false;
            Remove(id); return true;
        }
        public bool Release(uint id, uint player)
        {
            uint owner;
            if (!_pending.TryGetValue(id, out owner) || owner != player) return false;
            _pending.Remove(id); return true;
        }
        public bool IsPending(uint id) => _pending.ContainsKey(id);
        public void Remove(uint id) { _available.Remove(id); _pending.Remove(id); }
        public void Clear() { _available.Clear(); _pending.Clear(); }
    }
}
