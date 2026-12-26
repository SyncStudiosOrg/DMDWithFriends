using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Claw.Core;
using Death.Data;
using Death.Items;
using Death.ResourceManagement;
using Death.Run.Behaviours;
using Death.Run.Behaviours.Entities;
using Death.Run.Behaviours.Events;
using Death.Run.Behaviours.Instants;
using Death.Run.Behaviours.Objects;
using Death.Run.Behaviours.Players;
using Death.Run.Core;
using Death.Run.Core.Boons;
using Death.Run.Core.Events;
using Death.Run.Core.Systems;
using Death.Run.Systems;
using Death.Run.Systems.Rewards;
using Death.UserInterface;
using HarmonyLib;
using Steamworks;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public enum PickupKind { Gold, Item, PowerUp, TalentPoint, Chest }

    public sealed class PickupSync
    {
        [Serializable]
        public sealed class Packet
        {
            public uint Epoch, Id, Target;
            public PickupKind Kind;
            public float X, Y;
            public int Amount;
            public string? Code;
            public ItemSaveData? Item;
            public bool Success;
        }
        [Serializable]
        public sealed class Effect
        {
            public uint Epoch, Id, Target;
            public string Kind = null!, Code = null!;
            public int Level, Rarity;
            public bool Temporary;
            public float Duration;
        }

        private readonly MultiplayerManager _mp;
        private readonly PickupClaims _claims = new PickupClaims();
        private readonly Dictionary<uint, NetworkPickup> _live = new Dictionary<uint, NetworkPickup>();
        private readonly Dictionary<uint, Packet> _spawns = new Dictionary<uint, Packet>();
        private readonly Dictionary<uint, Packet> _awards = new Dictionary<uint, Packet>();
        private readonly Dictionary<uint, Effect> _effects = new Dictionary<uint, Effect>();
        private readonly HashSet<uint> _applied = new HashSet<uint>();
        private readonly HashSet<uint> _removed = new HashSet<uint>();
        private readonly HashSet<uint> _appliedEffects = new HashSet<uint>();
        private readonly Dictionary<IInstantSource, uint> _powerUpOwners = new Dictionary<IInstantSource, uint>();
        private readonly Dictionary<uint, uint> _dropRequests = new Dictionary<uint, uint>();
        private readonly HashSet<uint> _dodgedGifts = new HashSet<uint>();
        private uint _nextId, _nextEffect, _dropSeq;
        private bool _registered;
        public bool Applying { get; private set; }
        public bool ReplayingGift { get; private set; }
        public int LiveCount => _live.Count;
        public int PendingClaims => _claims.PendingCount;
        public int SpawnsSent { get; private set; }
        public int SpawnsApplied { get; private set; }
        public int AwardsApplied { get; private set; }
        public bool Active => _mp.IsInSession && RunSystems.IsInsideRun;
        public bool CanSpawn => !Active || _mp.IsHost || Applying;

        private readonly Death.EventListener<Event_GoldCollected> _gold;
        private readonly Death.EventListener<Event_InstantPerformed> _instant;
        private readonly Death.EventListener<Event_NegativeStatusDodged> _giftDodge;
        public PickupSync(MultiplayerManager mp)
        {
            _mp = mp;
            _gold = ev => OnGold(ev?.Gold);
            _instant = OnInstant;
            _giftDodge = ev =>
            {
                if (ev?.Entity != null && ev.Type == Event_NegativeStatusDodged.DodgeType.Gift)
                    _dodgedGifts.Add(_mp.GetPlayerId(ev.Entity));
            };
        }

        public void OnRunBegin()
        {
            if (_registered || !_mp.IsInSession) return;
            Death.Event.AddListener(_gold); Death.Event.AddListener(_instant); Death.Event.AddListener(_giftDodge); _registered = true;
        }

        public void Reset()
        {
            if (_registered) { Death.Event.RemoveListener(_gold); Death.Event.RemoveListener(_instant); Death.Event.RemoveListener(_giftDodge); }
            _registered = false; Applying = false;
            _live.Clear(); _spawns.Clear(); _awards.Clear(); _effects.Clear();
            _claims.Clear(); _applied.Clear(); _removed.Clear(); _appliedEffects.Clear();
            _powerUpOwners.Clear(); _dropRequests.Clear();
            _dodgedGifts.Clear(); ReplayingGift = false;
            SpawnsSent = SpawnsApplied = AwardsApplied = 0;
        }

        public void Register(Component component, PickupKind kind, int amount = 1, string? code = null, Item? item = null)
        {
            if (!Active || Applying) return;
            if (!_mp.IsHost)
            {
                component.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(component.gameObject);
                return;
            }
            var tag = component.GetComponent<NetworkPickup>() ?? component.gameObject.AddComponent<NetworkPickup>();
            if (tag.Owner == this && _live.ContainsKey(tag.Data.Id)) return;
            Vector2 pos = component.transform.position;
            tag.Owner = this;
            tag.Data = new Packet { Epoch = _mp.RunEpoch, Id = ++_nextId, Kind = kind, Amount = amount,
                Code = code, Item = item == null ? null : ItemSaveLoad.GenerateSaveData(item), X = pos.x, Y = pos.y };
            _live[tag.Data.Id] = tag; _claims.Register(tag.Data.Id);
            Send(NetMessageType.PickupSpawn, tag.Data);
            SpawnsSent++;
        }

        private void Send(NetMessageType type, object data, CSteamID? peer = null)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(data));
            var writer = new NetWriter(type, bytes.Length + 1); writer.WriteBytes(bytes);
            if (peer.HasValue) _mp.SendRawTo(peer.Value, writer.ToArray(), NetConfig.ChannelControl, true);
            else _mp.SendRaw(writer.ToArray(), NetConfig.ChannelControl, true);
        }

        public void Replay(CSteamID peer)
        {
            if (!_mp.IsHost) return;
            foreach (var tag in _live.Values) if (tag != null) Send(NetMessageType.PickupSpawn, tag.Data, peer);
        }

        public void Handle(NetMessageType type, NetReader reader, CSteamID sender)
        {
            if (!reader.Ok || reader.Remaining > 64 * 1024) return;
            try
            {
                var packet = JsonUtility.FromJson<Packet>(Encoding.UTF8.GetString(reader.ReadRemaining()));
                if (packet == null || packet.Epoch != _mp.RunEpoch || packet.Id == 0 ||
                    !Finite(packet.X) || !Finite(packet.Y) || !Enum.IsDefined(typeof(PickupKind), packet.Kind)) return;
                uint senderId = _mp.GetPlayerId(sender);
                if (type == NetMessageType.PickupClaim)
                {
                    if (_mp.IsHost && senderId != uint.MaxValue) Claim(packet.Id, senderId);
                }
                else if (type == NetMessageType.PickupReceipt)
                {
                    if (_mp.IsHost) Receipt(packet.Id, senderId, packet.Success);
                }
                else if (type == NetMessageType.PickupSpawn && !_mp.IsHost)
                {
                    if (!_removed.Contains(packet.Id) && !_live.ContainsKey(packet.Id)) _spawns[packet.Id] = packet;
                }
                else if (type == NetMessageType.PickupRemove && !_mp.IsHost) RemoveLocal(packet.Id);
                else if (type == NetMessageType.PickupAward && !_mp.IsHost) _awards[packet.Id] = packet;
                else if (type == NetMessageType.ItemDropRequest && _mp.IsHost) AcceptDrop(packet, senderId);
            }
            catch (Exception e) { Debug.LogWarning($"[Pickups] Rejected {type}: {e.Message}"); }
        }

        private static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);

        public void Tick(float dt)
        {
            if (!Active || _mp.Hub == null || _mp.Hub.Scope != PresenceScope.Run) return;
            if (_spawns.Count > 0) foreach (var packet in new List<Packet>(_spawns.Values))
            {
                try { Spawn(packet); _spawns.Remove(packet.Id); }
                catch (Exception e) { _spawns.Remove(packet.Id); Debug.LogWarning($"[Pickups] Spawn {packet.Id} failed: {e.Message}"); }
            }
            if (_awards.Count > 0) foreach (var packet in new List<Packet>(_awards.Values))
                if (ApplyAward(packet)) _awards.Remove(packet.Id);
            if (_effects.Count > 0) foreach (var effect in new List<Effect>(_effects.Values))
            {
                try { if (ApplyEffect(effect)) _effects.Remove(effect.Id); }
                catch (Exception e) { _effects.Remove(effect.Id); Debug.LogWarning($"[Pickups] Effect {effect.Id} failed: {e.Message}"); }
            }
        }

        private void Spawn(Packet p)
        {
            if (_live.ContainsKey(p.Id) || _removed.Contains(p.Id)) return;
            Vector2 pos = new Vector2(p.X, p.Y);
            Component? created = null;
            Applying = true;
            try
            {
                if (p.Kind == PickupKind.Gold)
                {
                    if (p.Amount <= 0 || p.Amount > 10000000) throw new ArgumentException("Invalid gold amount");
                    var spawner = SingletonBehaviour<GoldSpawner>.Instance;
                    var gold = (Gold)AccessTools.Method(typeof(GoldSpawner), "GetGoldFor").Invoke(spawner, new object[] { p.Amount });
                    gold.Amount = p.Amount; gold.SetPosition(pos); created = gold;
                }
                else if (p.Kind == PickupKind.Item)
                {
                    Item? item = LoadoutSync.LoadItem(p.Item);
                    if (item == null) throw new ArgumentException("Missing item");
                    created = SingletonBehaviour<ItemSpawner>.Instance.DropItem(pos, item);
                }
                else if (p.Kind == PickupKind.PowerUp)
                {
                    var data = Database.PowerUps.Get(p.Code);
                    var power = UnityEngine.Object.Instantiate(ResourceManager.Load<PowerUp>(data.ResourcePath));
                    power.Init(pos, data); created = power;
                }
                else if (p.Kind == PickupKind.TalentPoint)
                {
                    System_TalentPointDropper system;
                    if (!RunSystems.TryGet(out system)) throw new InvalidOperationException("Talent dropper missing");
                    var prefab = (TalentPointPickUp)AccessTools.Field(typeof(System_TalentPointDropper), "_pickUpFab").GetValue(system);
                    var point = UnityEngine.Object.Instantiate(prefab);
                    point.Init(pos, ConfigManager.Get<UIConfig>().MapIcon_TalentPoint, null); created = point;
                }
                else if (p.Kind == PickupKind.Chest)
                {
                    System_XpDropper system;
                    if (!RunSystems.TryGet(out system)) throw new InvalidOperationException("Chest dropper missing");
                    var prefab = (LevelPickUp)AccessTools.Field(typeof(System_XpDropper), "_freeLevelPickUpFab").GetValue(system);
                    var chest = UnityEngine.Object.Instantiate(prefab);
                    chest.Init(pos, ConfigManager.Get<UIConfig>().MapIcon_Chest, null); created = chest;
                }
                if (created == null) throw new InvalidOperationException("No pickup created");
                created.transform.position = pos;
                var tag = created.GetComponent<NetworkPickup>() ?? created.gameObject.AddComponent<NetworkPickup>();
                tag.Owner = this; tag.Data = p; _live[p.Id] = tag;
                SpawnsApplied++;
            }
            finally { Applying = false; }
        }

        public bool Interact(Interactable interactable, Behaviour_Player player)
        {
            if (!Active || Applying) return true;
            var tag = interactable.GetComponent<NetworkPickup>();
            if (tag == null || tag.Data == null) return true;
            uint id = _mp.GetPlayerId(player.Entity);
            if (id == uint.MaxValue) return false;
            if (_mp.IsHost) Claim(tag.Data.Id, id);
            else Send(NetMessageType.PickupClaim, tag.Data);
            return false;
        }

        public bool Consume(PowerUp power, Behaviour_Player player)
        {
            if (!Active || Applying) return true;
            var tag = power.GetComponent<NetworkPickup>();
            if (tag != null && _mp.IsHost) Claim(tag.Data.Id, _mp.GetPlayerId(player.Entity));
            return false;
        }

        private Behaviour_Player? PlayerFor(uint id) => id == _mp.MyPlayerId
            ? (Player.Exists ? Player.Instance : null) : _mp.Hub?.GetAvatar(id)?.GetComponent<Behaviour_Player>();

        private void Claim(uint id, uint target)
        {
            NetworkPickup tag;
            if (!Active || !_mp.IsHost || !_live.TryGetValue(id, out tag) || tag == null) return;
            var player = PlayerFor(target);
            if (!PlayerRegistry.IsAlive(player) || Vector2.Distance(player!.Entity.Position, tag.transform.position) > 5f) return;
            if (tag.Data.Kind == PickupKind.PowerUp)
            {
                var data = Database.PowerUps.Get(tag.Data.Code);
                if (data.Instant is Instant_Heal && Mathf.Approximately(player.Entity.CurHealthPercent, 1f)) return;
            }
            if (!_claims.Reserve(id, target)) return;
            tag.Data.Target = target;
            if (tag.Data.Kind == PickupKind.Item && target != _mp.MyPlayerId)
            {
                CSteamID peer;
                if (_mp.TryGetPeer(target, out peer)) Send(NetMessageType.PickupAward, tag.Data, peer);
                else _claims.Release(id, target);
                return;
            }
            if (tag.Data.Kind == PickupKind.Item && !TakeItem(tag)) { _claims.Release(id, target); return; }
            if (tag.Data.Kind == PickupKind.PowerUp)
            {
                var power = tag.GetComponent<PowerUp>();
                _powerUpOwners[power] = target;
                Applying = true;
                try { _mp.Progression.WithRemoteBoonEventsSuppressed(() => power.Consume(player)); }
                finally { Applying = false; }
            }
            var packet = tag.Data;
            if (packet.Kind == PickupKind.Gold || packet.Kind == PickupKind.TalentPoint) packet.Target = uint.MaxValue;
            if (packet.Kind != PickupKind.Item) { ApplyAward(packet); Send(NetMessageType.PickupAward, packet); }
            Commit(tag.Data.Id, target);
        }

        private void OnGold(Gold? gold)
        {
            if (!Active || !_mp.IsHost || gold == null) return;
            var tag = gold.GetComponent<NetworkPickup>();
            if (tag == null || tag.Data == null || !_claims.Reserve(tag.Data.Id, _mp.MyPlayerId)) return;
            tag.Data.Target = uint.MaxValue;
            ApplyAward(tag.Data); Send(NetMessageType.PickupAward, tag.Data);
            if (_claims.Commit(tag.Data.Id, _mp.MyPlayerId))
            {
                Send(NetMessageType.PickupRemove, new Packet { Epoch = _mp.RunEpoch, Id = tag.Data.Id });
                _removed.Add(tag.Data.Id); _live.Remove(tag.Data.Id);
            }
        }

        private bool TakeItem(NetworkPickup tag)
        {
            if (!Player.Exists || tag == null) return false;
            var pickup = tag.GetComponent<ItemPickUp>();
            if (pickup == null) return false;
            Item item = pickup.Item;
            Applying = true;
            try { pickup.Interactable.Interact(Player.Instance); }
            finally { Applying = false; }
            return Death.Game.ActiveProfile.Backpack.Contains(item);
        }

        private bool ApplyAward(Packet p)
        {
            if (_applied.Contains(p.Id))
            {
                if (p.Kind == PickupKind.Item) SendReceipt(p, true);
                return true;
            }
            if (p.Target != uint.MaxValue && p.Target != _mp.MyPlayerId) return true;
            bool success = true;
            if (p.Kind == PickupKind.Gold)
            {
                if (p.Amount <= 0 || p.Amount > 10000000) return true;
                Death.Game.ActiveProfile.Gold += p.Amount;
            }
            else if (p.Kind == PickupKind.TalentPoint)
            {
                var profile = Death.Game.ActiveProfile;
                var character = Player.Instance.Data.Code;
                if (profile.TalentsState.GetTotalPoints(character) < 36) profile.TalentsState.AddPoints(character, 1);
            }
            else if (p.Kind == PickupKind.Chest)
            {
                System_Rewards system;
                if (!RunSystems.TryGet(out system)) return false;
                system.GiveFreeLevels(1);
            }
            else if (p.Kind == PickupKind.Item)
            {
                NetworkPickup tag;
                if (!_live.TryGetValue(p.Id, out tag) || tag == null) return false;
                success = TakeItem(tag); SendReceipt(p, success);
            }
            if (success) { _applied.Add(p.Id); AwardsApplied++; }
            return true;
        }

        private void SendReceipt(Packet p, bool success)
        {
            var reply = new Packet { Epoch = p.Epoch, Id = p.Id, Success = success };
            CSteamID host;
            if (_mp.TryGetPeer(0, out host)) Send(NetMessageType.PickupReceipt, reply, host);
        }

        private void Receipt(uint id, uint sender, bool success)
        {
            NetworkPickup tag;
            if (!_live.TryGetValue(id, out tag) || tag == null || tag.Data.Kind != PickupKind.Item || tag.Data.Target != sender) return;
            if (success) Commit(id, sender);
            else _claims.Release(id, sender);
        }

        private void Commit(uint id, uint owner)
        {
            if (!_claims.Commit(id, owner)) return;
            Send(NetMessageType.PickupRemove, new Packet { Epoch = _mp.RunEpoch, Id = id });
            RemoveLocal(id);
        }

        private void RemoveLocal(uint id)
        {
            _removed.Add(id); _spawns.Remove(id);
            NetworkPickup tag;
            if (!_live.TryGetValue(id, out tag)) return;
            _live.Remove(id);
            if (tag == null) return;
            var gold = tag.GetComponent<Gold>();
            if (gold != null) gold.Reclaim();
            else UnityEngine.Object.Destroy(tag.gameObject);
        }

        public void Removed(NetworkPickup tag)
        {
            if (tag.Data == null || !_live.ContainsKey(tag.Data.Id)) return;
            if (_mp.IsHost && !_claims.IsPending(tag.Data.Id))
            {
                _claims.Remove(tag.Data.Id);
                Send(NetMessageType.PickupRemove, new Packet { Epoch = tag.Data.Epoch, Id = tag.Data.Id });
                _live.Remove(tag.Data.Id);
            }
        }

        public void RequestDrop(Item item, Vector2 position)
        {
            if (!Active || _mp.IsHost || Applying || !item.WasOwnedByPlayer) return;
            Send(NetMessageType.ItemDropRequest, new Packet { Epoch = _mp.RunEpoch, Id = ++_dropSeq,
                Item = ItemSaveLoad.GenerateSaveData(item), X = position.x, Y = position.y });
        }

        private void AcceptDrop(Packet p, uint sender)
        {
            uint last;
            if (sender == uint.MaxValue || (_dropRequests.TryGetValue(sender, out last) && p.Id <= last)) return;
            var player = PlayerFor(sender);
            if (player == null || p.Item == null || !p.Item.WasOwnedByPlayer) return;
            Item? dropped = LoadoutSync.LoadItem(p.Item);
            if (dropped == null) return;
            var inventory = _mp.Loadouts.GetInventory(sender);
            string json = JsonUtility.ToJson(p.Item);
            if (inventory != null) foreach (var slot in inventory.Backpack.Concat(inventory.Equipment))
            {
                if (slot.Item == null || JsonUtility.ToJson(ItemSaveLoad.GenerateSaveData(slot.Item)) != json) continue;
                slot.Clear(); break;
            }
            _dropRequests[sender] = p.Id;
            SingletonBehaviour<ItemSpawner>.Instance.DropItem(player.Entity.Position, dropped);
        }

        public bool RouteGlobalInstant(IInstantSource source, Behaviour_Player player, string kind, int amount)
        {
            uint target;
            if (!Active || !_mp.IsHost || source == null || !_powerUpOwners.TryGetValue(source, out target)) return false;
            var effect = new Effect { Epoch = _mp.RunEpoch, Id = ++_nextEffect, Target = target, Kind = kind, Level = amount };
            ApplyEffect(effect); Send(NetMessageType.PickupEffect, effect);
            return true;
        }

        public void BeginGiftAttempt(IInstantSource source)
        {
            uint target;
            if (source != null && _powerUpOwners.TryGetValue(source, out target)) _dodgedGifts.Remove(target);
        }

        private void OnInstant(Event_InstantPerformed ev)
        {
            uint target;
            if (!Active || !_mp.IsHost || ev?.Source == null || !_powerUpOwners.TryGetValue(ev.Source, out target)) return;
            var effect = new Effect { Epoch = _mp.RunEpoch, Id = ++_nextEffect, Target = target };
            if (ev.Instant is Instant_GainBoon boon)
            {
                effect.Kind = "Boon"; effect.Code = boon.BoonCode; effect.Level = boon.BoonLevel;
                effect.Rarity = (int)boon.BoonRarity; effect.Temporary = boon.Duration.Enabled;
                effect.Duration = effect.Temporary ? boon.Duration.Value : 0f;
            }
            else if (ev.Instant is Instant_GainGift gift)
            {
                if (_dodgedGifts.Remove(target)) return;
                effect.Kind = "Gift"; effect.Code = gift.GiftCode; effect.Level = gift.Level;
                effect.Temporary = gift.Duration.Enabled; effect.Duration = effect.Temporary ? gift.Duration.Value : 0f;
            }
            else return;
            Send(NetMessageType.PickupEffect, effect);
        }

        public void HandleEffect(NetReader reader)
        {
            if (_mp.IsHost || reader.Remaining > 4096) return;
            try
            {
                var effect = JsonUtility.FromJson<Effect>(Encoding.UTF8.GetString(reader.ReadRemaining()));
                if (effect != null && effect.Epoch == _mp.RunEpoch && effect.Id != 0 &&
                    effect.Target < ModConfig.AbsoluteMaxPlayers && Finite(effect.Duration)) _effects[effect.Id] = effect;
            }
            catch (Exception e) { Debug.LogWarning($"[Pickups] Rejected effect: {e.Message}"); }
        }

        private bool ApplyEffect(Effect e)
        {
            if (_appliedEffects.Contains(e.Id)) return true;
            var player = PlayerFor(e.Target);
            if (player == null) return false;
            if (e.Kind == "Levels" || e.Kind == "Gold")
            {
                if (e.Target == _mp.MyPlayerId)
                {
                    if (e.Kind == "Gold") Death.Game.ActiveProfile.Gold += e.Level;
                    else
                    {
                        System_Rewards rewards;
                        if (!RunSystems.TryGet(out rewards)) return false;
                        rewards.GiveFreeLevels(e.Level);
                    }
                }
            }
            else if (e.Kind == "Boon")
            {
                if (!player.Boons.Has(e.Code))
                {
                    var data = Database.Boons.Get(e.Code, (BoonRarity)e.Rarity);
                    _mp.Progression.WithRemoteBoonEventsSuppressed(() =>
                    {
                        if (e.Temporary) player.Boons.GainTemporary(data, e.Level, e.Duration);
                        else player.Boons.Gain(data, e.Level);
                    });
                }
            }
            else if (e.Kind == "Gift")
            {
                var data = Database.Gifts.Get(e.Code);
                ReplayingGift = true;
                try
                {
                    if (e.Temporary) player.Gifts.GainTemporary(data, e.Level, e.Duration);
                    else player.Gifts.Gain(data, e.Level);
                }
                finally { ReplayingGift = false; }
            }
            _appliedEffects.Add(e.Id); return true;
        }
    }

    public sealed class NetworkPickup : MonoBehaviour
    {
        public PickupSync Owner = null!;
        public PickupSync.Packet Data = null!;
        private void OnDisable() { Owner?.Removed(this); }
        private void OnDestroy() { Owner?.Removed(this); }
    }
}
