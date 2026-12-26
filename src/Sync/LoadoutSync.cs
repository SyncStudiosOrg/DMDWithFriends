using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Death.Data;
using Death.Items;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Players;
using Death.Run.Core.Talents;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public sealed class LoadoutSync
    {
        private readonly MultiplayerManager _mp;
        private readonly Dictionary<uint, Snapshot> _snapshots = new Dictionary<uint, Snapshot>();
        private readonly Dictionary<uint, Inventory> _inventories = new Dictionary<uint, Inventory>();
        private string? _lastJson;
        private float _timer;
        private int _lastPeerCount = -1;
        public int SnapshotCount => _snapshots.Count;

        [Serializable]
        public sealed class Talent { public string Code = null!; public int Level; }
        [Serializable]
        public sealed class Snapshot
        {
            public string Character = null!;
            public ItemSaveData?[] Equipment = null!, Backpack = null!;
            public int Width, Height;
            public Talent[] Talents = null!;
        }
        public sealed class Inventory
        {
            public Equipment Equipment = null!;
            public ItemGrid Backpack = null!;
            public TalentLoadout Talents = null!;
        }
        public LoadoutSync(MultiplayerManager mp) { _mp = mp; }
        public void Reset()
        {
            _snapshots.Clear(); _inventories.Clear(); _lastJson = null; _lastPeerCount = -1; _timer = 0f;
        }
        public void Forget(uint id) { _snapshots.Remove(id); _inventories.Remove(id); }
        public Inventory? GetInventory(uint id) => _inventories.TryGetValue(id, out var inventory) ? inventory : null;
        public void ForceBroadcast() { _lastJson = null; _timer = 1f; }

        public void Tick(float dt)
        {
            if (!_mp.IsInSession || !_mp.IsRosterReady || !Player.Exists || Player.Instance == null) return;
            _timer += dt;
            if (_timer < 0.5f) return;
            _timer = 0f;
            try
            {
                var player = Player.Instance;
                if (player.Data == null || player.EquipmentTracker?.Equipment == null) return;
                var backpack = Death.Game.ActiveProfile.Backpack;
                var snapshot = new Snapshot
                {
                    Character = player.Data.Code.ToString(),
                    Equipment = player.EquipmentTracker.Equipment.Select(SaveSlot).ToArray(),
                    Backpack = backpack.Select(SaveSlot).ToArray(),
                    Width = backpack.Width, Height = backpack.Height,
                    Talents = Death.Game.ActiveProfile.TalentsState.GetForCharacter(player.Data.Code)
                        .Where(t => t.Value > 0)
                        .Select(t => new Talent { Code = t.Key, Level = t.Value }).ToArray(),
                };
                string json = JsonUtility.ToJson(snapshot);
                if (json == _lastJson && _lastPeerCount == _mp.PeerCount) return;
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                if (bytes.Length > 128 * 1024) throw new InvalidOperationException("Loadout exceeds 128 KiB");
                var writer = new NetWriter(NetMessageType.PlayerLoadout, bytes.Length + 5);
                writer.WriteUInt(_mp.MyPlayerId); writer.WriteBytes(bytes);
                _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, true);
                _lastJson = json; _lastPeerCount = _mp.PeerCount;
                Debug.Log($"[Loadout] Sent {snapshot.Character}: {bytes.Length} bytes");
            }
            catch (Exception e) { Debug.LogWarning($"[Loadout] Could not capture local build: {e.Message}"); }
        }

        private static ItemSaveData? SaveSlot(ItemSlot slot) => slot.Item == null ? null : ItemSaveLoad.GenerateSaveData(slot.Item);

        public void Handle(NetReader reader)
        {
            uint id = reader.ReadUInt();
            if (!reader.Ok || id == _mp.MyPlayerId || reader.Remaining > 128 * 1024) return;
            try
            {
                var snapshot = JsonUtility.FromJson<Snapshot>(Encoding.UTF8.GetString(reader.ReadRemaining()));
                Inventory inventory = Build(snapshot);
                var avatar = _mp.Hub?.GetAvatar(id);
                if (avatar != null && avatar.CharacterCode == snapshot.Character)
                {
                    var player = avatar.GetComponent<Behaviour_Player>();
                    Inventory current;
                    if (player != null && _inventories.TryGetValue(id, out current))
                    {
                        if (current.Backpack.Width != snapshot.Width || current.Backpack.Height != snapshot.Height)
                            throw new InvalidOperationException("Backpack dimensions changed during a character's lifetime");
                        var equipmentItems = inventory.Equipment.Select(s => s.Item).ToArray();
                        int slot = 0;
                        foreach (var destination in current.Equipment)
                        {
                            if (JsonUtility.ToJson(SaveSlot(destination)) != JsonUtility.ToJson(snapshot.Equipment[slot]))
                                destination.Set(equipmentItems[slot]);
                            slot++;
                        }
                        var backpackItems = inventory.Backpack.Select(s => s.Item).ToArray();
                        slot = 0;
                        foreach (var destination in current.Backpack) destination.Set(backpackItems[slot++]);
                        Snapshot previous;
                        if (!_snapshots.TryGetValue(id, out previous) || previous.Talents.Length != snapshot.Talents.Length ||
                            previous.Talents.Any(t => !snapshot.Talents.Any(n => n.Code == t.Code && n.Level == t.Level)))
                        {
                            player.Talents.Dispose(); player.Talents.Init(inventory.Talents);
                            current.Talents = inventory.Talents;
                        }
                    }
                }
                _snapshots[id] = snapshot;
                Debug.Log($"[Loadout] Received player {id}: {snapshot.Character}");
            }
            catch (Exception e) { Debug.LogWarning($"[Loadout] Rejected player {id} build: {e.Message}"); }
        }

        public bool TryCreate(uint id, string character, out Inventory? inventory)
        {
            inventory = null;
            Snapshot snapshot;
            if (!_snapshots.TryGetValue(id, out snapshot) || snapshot.Character != character) return false;
            try { inventory = Build(snapshot); _inventories[id] = inventory; return true; }
            catch (Exception e) { Debug.LogWarning($"[Loadout] Cannot build avatar {id}: {e.Message}"); return false; }
        }

        private static Inventory Build(Snapshot s)
        {
            if (s == null || string.IsNullOrEmpty(s.Character) || !Database.Characters.Contains(s.Character) ||
                s.Equipment == null || s.Equipment.Length != 11 || s.Width < 1 || s.Width > 32 ||
                s.Height < 1 || s.Height > 32 || s.Backpack == null || s.Backpack.Length != s.Width * s.Height ||
                s.Backpack.Length > 256 || s.Talents == null || s.Talents.Length > 100)
                throw new ArgumentException("Invalid loadout shape");
            var repository = new ItemRepository();
            var result = new Inventory
            {
                Equipment = new Equipment(repository, Database.Characters.Get(s.Character).Code, ItemCollection.Equipment),
                Backpack = new ItemGrid(repository, ItemCollection.Backpack, s.Width, s.Height),
                Talents = new TalentLoadout(),
            };
            int i = 0;
            foreach (ItemSlot slot in result.Equipment)
            {
                Item? item = LoadItem(s.Equipment[i]);
                if (item != null && (int)item.Type != i) throw new ArgumentException("Wrong equipment slot");
                slot.Set(item); i++;
            }
            i = 0;
            foreach (ItemSlot slot in result.Backpack) slot.Set(LoadItem(s.Backpack[i++]));
            var talents = new HashSet<string>();
            foreach (var talent in s.Talents)
            {
                TalentData data;
                if (talent == null || string.IsNullOrEmpty(talent.Code) || !talents.Add(talent.Code) ||
                    !Database.Talents.TryGet(talent.Code, out data) || data.CharacterCode != s.Character ||
                    talent.Level < 1 || talent.Level > data.MaxLevel) throw new ArgumentException("Invalid talent");
                result.Talents.SetLevel(talent.Code, talent.Level);
            }
            return result;
        }

        public static Item? LoadItem(ItemSaveData? data)
        {
            if (data == null || string.IsNullOrEmpty(data.Code)) return null;
            if (data.Affixes != null && data.Affixes.Count > 64) throw new ArgumentException("Too many item affixes");
            Item item;
            if (ItemSaveLoad.TryLoadFrom(data, out item) != ItemSaveLoad.LoadResult.Success || item == null)
                throw new ArgumentException($"Cannot load item {data.Code}");
            return item;
        }
    }
}
