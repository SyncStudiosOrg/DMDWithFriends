using Death.Run.Behaviours.Events;
using Death.Run.Behaviours;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class GameEventBridge
    {
        private readonly MultiplayerManager _mp;
        private bool _registered;

        private readonly Death.EventListener<Event_UnitTookDamage> _onDamage;
        private readonly Death.EventListener<Event_MonsterDied> _onMonsterDied;
        private readonly Death.EventListener<Event_UnitDied> _onUnitDied;
        private readonly Death.EventListener<Event_BoonGained> _onBoonGained;
        private readonly Death.EventListener<Event_BoonLevelUp> _onBoonLevelUp;
        private readonly Death.EventListener<Event_BoonRarityUp> _onBoonRarityUp;
        private readonly Death.EventListener<Event_StatusGained> _onStatusGained;
        private readonly Death.EventListener<Event_StatusLost> _onStatusLost;
        private readonly Death.EventListener<Event_SwitchTeams> _onSwitchTeams;

        public GameEventBridge(MultiplayerManager mp)
        {
            _mp = mp;
            _onDamage = HandleUnitTookDamage;
            _onMonsterDied = HandleMonsterDied;
            _onUnitDied = HandleUnitDied;
            _onBoonGained = HandleBoonGained;
            _onBoonLevelUp = ev => BroadcastLocalBoon(ev?.Boon?.Code);
            _onBoonRarityUp = ev => BroadcastLocalBoon(ev?.Boon?.Code);
            _onStatusGained = HandleStatusGained;
            _onStatusLost = HandleStatusLost;
            _onSwitchTeams = HandleSwitchTeams;
        }

        public void Register()
        {
            if (_registered) return;

            if (!Death.Event.HasEventManager)
            {
                Debug.LogWarning("[EventBridge] No event manager yet -- listeners would be " +
                                 "silently dropped. Skipping registration.");
                return;
            }

            Death.Event.AddListener(_onDamage);
            Death.Event.AddListener(_onMonsterDied);
            Death.Event.AddListener(_onUnitDied);
            Death.Event.AddListener(_onBoonGained);
            Death.Event.AddListener(_onBoonLevelUp);
            Death.Event.AddListener(_onBoonRarityUp);
            Death.Event.AddListener(_onStatusGained);
            Death.Event.AddListener(_onStatusLost);
            Death.Event.AddListener(_onSwitchTeams);
            _registered = true;

            Debug.Log("[EventBridge] Registered game event listeners");
        }

        public void Unregister()
        {
            if (!_registered) return;

            Death.Event.RemoveListener(_onDamage);
            Death.Event.RemoveListener(_onMonsterDied);
            Death.Event.RemoveListener(_onUnitDied);
            Death.Event.RemoveListener(_onBoonGained);
            Death.Event.RemoveListener(_onBoonLevelUp);
            Death.Event.RemoveListener(_onBoonRarityUp);
            Death.Event.RemoveListener(_onStatusGained);
            Death.Event.RemoveListener(_onStatusLost);
            Death.Event.RemoveListener(_onSwitchTeams);
            _registered = false;

            Debug.Log("[EventBridge] Unregistered game event listeners");
        }

        private void HandleUnitTookDamage(Event_UnitTookDamage ev)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Unit == null) return;

            var entity = ev.Entity;
            if (entity == null) return;

            float amount = ev.DamagePreReductions.Amount;
            int flags = (int)ev.DamagePreReductions.OptionFlags;
            bool lethal = ev.IsLethal;

            if (entity.Type == Death.Run.Core.EntityType.Player)
            {
                uint playerId = ResolvePlayerId(entity);
                _mp.Hub?.BroadcastPlayerDamage(playerId, amount, flags, lethal);
                return;
            }

            _mp.Monsters?.BroadcastDamage(entity, amount, flags, lethal);
        }

        private uint ResolvePlayerId(Death.Run.Core.Entity entity)
        {
            return _mp.GetPlayerId(entity);
        }

        private void HandleSwitchTeams(Event_SwitchTeams ev)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Entity == null) return;
            if (ev.Entity.Type != Death.Run.Core.EntityType.Monster) return;

            _mp.Monsters?.BroadcastTeamChange(ev.Entity, ev.NewTeam);
        }

        private void HandleStatusGained(Event_StatusGained ev)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Entity == null || ev.Status == null) return;

            _mp.Statuses?.Broadcast(ev.Entity, ev.Status.Code, ev.Status.Duration, true);
        }

        private void HandleStatusLost(Event_StatusLost ev)
        {
            if (!_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Entity == null || ev.Status == null) return;

            _mp.Statuses?.OnStatusLost(ev.Entity, ev.Status);
        }

        private void HandleBoonGained(Event_BoonGained ev)
        {
            BroadcastLocalBoon(ev?.Boon?.Code);
        }

        private void BroadcastLocalBoon(string? code)
        {
            if (!_mp.IsInSession || !_mp.HasPeer || _mp.Progression == null ||
                _mp.Progression.IsApplyingRemoteBoon || string.IsNullOrEmpty(code) || !Player.Exists) return;

            var boons = Player.Instance?.Boons;
            Death.Run.Core.Boons.BoonInstance inst;
            if (boons == null || !boons.TryGet(code, out inst) || inst == null) return;

            _mp.Progression.BroadcastBoon(code!, (int)inst.Rarity, inst.UpgradeLevelIndex);
        }

        private void HandleUnitDied(Event_UnitDied ev)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Unit == null) return;

            var entity = ev.Unit.Entity;
            if (entity == null || entity.Type != Death.Run.Core.EntityType.Player) return;

            uint playerId = ResolvePlayerId(entity);
            Debug.Log($"[EventBridge] Player {playerId} died; relaying.");
            _mp.Hub?.BroadcastPlayerDeath(playerId);
        }

        private void HandleMonsterDied(Event_MonsterDied ev)
        {
            if (!_mp.IsHost || !_mp.IsInSession || !_mp.HasPeer) return;
            if (ev?.Monster == null) return;

            var entity = ev.Monster.GetComponent<Death.Run.Core.Entity>();
            if (entity == null) return;

            _mp.Monsters?.NoteHostDeath(entity.InstanceId);
        }
    }
}
