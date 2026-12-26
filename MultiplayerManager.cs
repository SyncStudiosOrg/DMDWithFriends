using System;
using System.Collections.Generic;
using System.Diagnostics;
using Claw.Core;
using Death.TimesRealm;
using DMDWithFriends.Net;
using Steamworks;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

public class MultiplayerManager : MonoBehaviour
{
    public const uint PlayerIdHost = 0;
    public const uint PlayerIdGuest = 1;

    private static MultiplayerManager? _instance;
    public static MultiplayerManager? Instance => _instance;

    public bool IsInSession { get; private set; }
    public bool IsHost { get; private set; }
    public bool IsRosterReady { get; private set; }
    public bool AllBuildsReady
    {
        get
        {
            if (Hub == null) return false;
            foreach (var member in _peersById) if (Hub.GetAvatar(member.Key) == null) return false;
            return true;
        }
    }

    public uint MyPlayerId { get; private set; }

    public uint GameSeed { get; private set; }
    public uint RunEpoch { get; private set; }

    private readonly Dictionary<uint, CSteamID> _peersById = new Dictionary<uint, CSteamID>();
    private readonly List<CSteamID> _peerList = new List<CSteamID>();

    public IReadOnlyList<CSteamID> Peers => _peerList;

    public int PeerCount => _peerList.Count;

    public bool HasPeer => _peerList.Count > 0;

    public CSteamID RemotePeer => _peerList.Count > 0 ? _peerList[0] : CSteamID.Nil;

    public uint GetPlayerId(CSteamID peer)
    {
        foreach (var kv in _peersById)
        {
            if (kv.Value == peer) return kv.Key;
        }
        return uint.MaxValue;
    }

    public bool TryGetPeer(uint playerId, out CSteamID peer) => _peersById.TryGetValue(playerId, out peer);

    public uint GetPlayerId(Death.Run.Core.Entity entity)
    {
        if (entity == null) return uint.MaxValue;
        var avatar = entity.GetComponent<RemoteAvatar>();
        if (avatar != null) return Hub != null ? Hub.GetPlayerIdOf(avatar) : uint.MaxValue;
        return entity.GetComponent<Death.Run.Behaviours.Players.Behaviour_Player>() != null ? MyPlayerId : uint.MaxValue;
    }

    public float LastRttMs { get; private set; } = -1f;

    public string StatusText { get; private set; } = "Offline";

    public HubSync Hub { get; private set; } = null!;

    public MonsterSync Monsters { get; private set; } = null!;

    public RunGate Gate { get; private set; } = null!;

    public GameEventBridge Events { get; private set; } = null!;

    public SpectatorController Spectator { get; private set; } = null!;

    public ProgressionSync Progression { get; private set; } = null!;

    public StatusSync Statuses { get; private set; } = null!;

    public TimeSync Time_ { get; private set; } = null!;

    public RevivalSync Revivals { get; private set; } = null!;

    public BossArenaSync BossArenas { get; private set; } = null!;
    public LoadoutSync Loadouts { get; private set; } = null!;
    public PickupSync Pickups { get; private set; } = null!;

    public event System.Action? OnSessionReady;

    private SteamTransport? _transport;
    private SteamLobby? _lobby;
    private readonly HostMigration _migration = new HostMigration();
    private bool _returnToHub;
    private bool _followRun;
    private Death.Run.Core.RunOutcome? _pendingRunEnd;

    private static readonly System.Random SeedSource = new System.Random();

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private uint _pingSeq;
    private float _pingTimer;
    private const float PingInterval = 2f;

    private void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(gameObject);
            return;
        }
        _instance = this;
        DontDestroyOnLoad(gameObject);

        if (!SteamTransport.SteamReady)
        {
            Debug.LogError("[MP] Steam is not initialised -- multiplayer disabled. " +
                           "The game normally initialises Steam via Death.Platforms.");
            StatusText = "Steam unavailable";
            enabled = false;
            return;
        }

        _transport = new SteamTransport();
        _transport.OnMessage += HandleMessage;
        _transport.OnSessionFailed += HandleSessionFailed;

        Hub = new HubSync(this);
        Monsters = new MonsterSync(this);
        Gate = new RunGate(this);
        Events = new GameEventBridge(this);
        Spectator = new SpectatorController(this);
        Progression = new ProgressionSync(this);
        Statuses = new StatusSync(this);
        Time_ = new TimeSync(this);
        Revivals = new RevivalSync(this);
        BossArenas = new BossArenaSync(this);
        Loadouts = new LoadoutSync(this);
        Pickups = new PickupSync(this);

        _lobby = new SteamLobby(_transport);
        _lobby.OnLobbyReady += HandleLobbyReady;
        _lobby.OnPeerJoined += HandlePeerJoined;
        _lobby.OnPeerLeft += HandlePeerLeft;
        _lobby.OnError += HandleLobbyError;
        _lobby.OnJoinBlocked += HandleJoinBlocked;
        _lobby.IsInRun = () => Hub != null && Hub.RunActive;

        Debug.Log($"[MP] Ready as {SteamTransport.LocalSteamId}");
        StatusText = "Ready";

        _lobby.JoinFromLaunch(System.Environment.GetCommandLineArgs());
    }

    private void Update()
    {
        _transport?.Pump();
        TickHostMigration();
        TickReturnToHub();
        TickPendingRunEnd();
        TickFollowRun();

        Loadouts?.Tick(Time.unscaledDeltaTime);
        Hub?.Tick(Time.unscaledDeltaTime);
        Pickups?.Tick(Time.unscaledDeltaTime);
        Monsters?.Tick(Time.deltaTime);

        Gate?.Tick(Time.unscaledDeltaTime);
        Spectator?.Tick();
        Progression?.Tick(Time.deltaTime);
        Time_?.Tick(Time.deltaTime);
        NetDiagnostics.Tick(this, Time.unscaledDeltaTime);

        if (IsInSession && HasPeer)
        {
            _pingTimer += Time.unscaledDeltaTime;
            if (_pingTimer >= PingInterval)
            {
                _pingTimer = 0f;
                SendPing();
            }
        }
    }

    private void OnDestroy()
    {
        if (_instance != this) return;

        _lobby?.Dispose();
        _lobby = null;
        _transport?.Dispose();
        _transport = null;
        _instance = null;
    }

    public void HostGame()
    {
        if (IsInSession)
        {
            if (IsHost)
            {
                Debug.Log("[MP] Already hosting -- re-opening the invite dialog.");
                OpenInviteDialog();
            }
            else
            {
                Debug.LogWarning("[MP] Already joined a session as guest; leave first to host.");
            }
            return;
        }

        if (_lobby == null || _lobby.IsBusy) return;

        StatusText = "Creating lobby...";
        _lobby?.Host();
    }

    public void QuickPlay()
    {
        if (IsInSession)
        {
            Debug.LogWarning("[MP] Already in a session.");
            return;
        }

        if (_lobby == null || _lobby.IsBusy) return;

        StatusText = "Searching for a game...";
        _lobby?.QuickPlay();
    }

    public void OpenInviteDialog()
    {
        bool overlay;
        try { overlay = SteamUtils.IsOverlayEnabled(); }
        catch (Exception) { overlay = false; }

        if (!overlay)
        {
            Debug.LogWarning("[MP] Steam overlay is not available, so the invite dialog " +
                             "cannot open. Enable the overlay in Steam settings, or have " +
                             "your friend invite you / join from your Steam profile.");
            StatusText = "Hosting -- overlay off, invite from Steam";
            return;
        }

        _lobby?.OpenInviteDialog();
    }

    public void LeaveGame()
    {
        if (IsInSession && !IsHost && Hub != null && Hub.RunActive) _returnToHub = true;

        _lobby?.Leave();
        ClearSession();
    }

    public void OnQuitToMenu()
    {
        if (IsInSession && Hub != null && Hub.RunActive)
        {
            Debug.Log("[MP] Quit to the main menu during a run; leaving the session.");
            LeaveGame();
        }

        _returnToHub = false;
    }

    public void SendRaw(byte[] payload, int channel, bool reliable)
    {
        if (payload == null) return;
        SendRaw(payload, payload.Length, channel, reliable);
    }

    public void SendRaw(byte[] payload, int length, int channel, bool reliable)
    {
        if (!IsInSession || payload == null || length <= 0) return;
        if (_transport == null) return;

        for (int i = 0; i < _peerList.Count; i++)
        {
            _transport.Send(_peerList[i], payload, length, channel, reliable);
        }
    }

    public void SendRawTo(CSteamID peer, byte[] payload, int channel, bool reliable)
    {
        if (!IsInSession || payload == null || payload.Length == 0) return;
        _transport?.Send(peer, payload, payload.Length, channel, reliable);
    }

    public bool CanStartRun => !IsInSession || IsHost || (Hub != null && Hub.SuppressRunStartBroadcast);

    public void NotifyHostStartsRun()
    {
        Debug.Log("[MP] Blocked a guest from starting a run alone.");
        StatusText = "Only the host can start a run";
    }

    public void RerollGameSeed()
    {
        if (!IsInSession || !IsHost) return;

        uint previous = GameSeed;
        while (GameSeed == 0 || GameSeed == previous)
            GameSeed = (uint)SeedSource.Next(1, int.MaxValue);

        Debug.Log($"[MP] New run seed: {GameSeed}");
    }

    public void SendRunStart()
    {
        if (!IsInSession || !HasPeer || !IsHost) return;

        var writer = new NetWriter(NetMessageType.RunStart, 16);
        writer.WriteUInt(GameSeed);
        writer.WriteUInt(++RunEpoch);
        SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

        Debug.Log("[MP] Sent RunStart to peer");
    }

    public int LobbySize => _lobby?.MemberLimit ?? 0;

    public void SetLobbyJoinable(bool joinable) => _lobby?.SetJoinable(joinable);

    public void SendRunEnd(byte outcome)
    {
        if (!IsInSession || !HasPeer || !IsHost) return;

        var writer = new NetWriter(NetMessageType.RunEnd, 8);
        writer.WriteByte(outcome);
        SendRaw(writer.ToArray(), NetConfig.ChannelControl, reliable: true);

        Debug.Log($"[MP] Sent RunEnd (outcome={outcome})");
    }

    public void SendPing()
    {
        if (!HasPeer) return;

        var writer = new NetWriter(NetMessageType.Ping, 16);
        writer.WriteUInt(++_pingSeq);
        writer.WriteLong(_clock.ElapsedMilliseconds);
        _transport?.Send(RemotePeer, writer.ToArray(), NetConfig.ChannelControl, true);
    }

    private void HandleLobbyReady(bool isHost)
    {
        IsHost = isHost;
        IsRosterReady = isHost;
        MyPlayerId = isHost ? PlayerIdHost : PlayerIdGuest;
        IsInSession = true;

        if (isHost)
        {
            RerollGameSeed();

            StatusText = "Hosting -- invite a friend";
            Debug.Log($"[MP] Hosting. seed={GameSeed}");

            if (Hub != null && Hub.RunActive)
                SetLobbyJoinable(false);
            else if (_lobby != null && _lobby.IsFriendsOnly)
                _lobby.OpenInviteDialog();
        }
        else
        {
            CSteamID host = _lobby != null ? _lobby.HostId : CSteamID.Nil;
            if (host.IsValid())
            {
                if (!_peerList.Contains(host)) _peerList.Add(host);
                _peersById[PlayerIdHost] = host;
            }

            StatusText = "Joined -- waiting for host";
            Debug.Log($"[MP] Joined lobby. Host is {host}");
        }

        OnSessionReady?.Invoke();
    }

    private void HandlePeerJoined(CSteamID peer)
    {
        if (_peerList.Contains(peer)) return;

        _peerList.Add(peer);

        if (IsHost)
        {
            uint assigned = NextFreePlayerId();
            if (assigned == uint.MaxValue)
            {
                _peerList.Remove(peer); _transport?.ForgetPeer(peer);
                Debug.LogWarning("[MP] Ignored peer because every player id is occupied");
                return;
            }
            _peersById[assigned] = peer;

            Debug.Log($"[MP] Peer joined: {peer} -> player {assigned} " +
                      $"({_peerList.Count + 1}/{LobbySize} players)");

            BroadcastRoster();
            SendPing();
        }
        else
        {
            Debug.Log($"[MP] Peer joined: {peer} ({_peerList.Count} peers)");
        }

        StatusText = $"Connected ({_peerList.Count + 1} players)";
    }

    private uint NextFreePlayerId()
    {
        for (uint id = PlayerIdGuest; id < DMDWithFriends.ModConfig.AbsoluteMaxPlayers; id++)
        {
            if (!_peersById.ContainsKey(id)) return id;
        }
        return uint.MaxValue;
    }

    private void HandlePeerLeft(CSteamID peer)
    {
        bool lostHost = !IsHost && GetPlayerId(peer) == PlayerIdHost;
        if (!_peerList.Remove(peer)) return;

        uint id = GetPlayerId(peer);
        if (id != uint.MaxValue) _peersById.Remove(id);

        Debug.Log($"[MP] Peer left: {peer} (player {id}); {_peerList.Count} peer(s) remain");

        Hub?.DespawnRemote(id);
        Loadouts?.Forget(id);
        if (IsHost) BroadcastRoster();

        if (_peerList.Count == 0) LastRttMs = -1f;
        StatusText = _peerList.Count > 0
            ? $"Connected ({_peerList.Count + 1} players)"
            : (IsHost ? "Hosting -- no peers" : "Disconnected");

        if (IsHost || _migration.Active) return;

        if (lostHost && Hub != null)
        {
            _followRun = false;
            _pendingRunEnd = null;
            _returnToHub = Hub.RunActive;
            _migration.Begin(peer.m_SteamID);
            StatusText = _returnToHub
                ? "Host left -- returning to the hub..."
                : "Host left -- choosing a new host...";
            Debug.Log($"[MP] Host {peer} left (in run: {_returnToHub}); waiting for Steam to pick a new one");
        }
        else if (lostHost || !HasPeer) LeaveGame();
    }

    private void TickReturnToHub()
    {
        if (!_returnToHub) return;

        if (Hub == null || !Hub.RunActive)
        {
            _returnToHub = false;
            return;
        }

        if (!Hub.RunLoaded) return;

        _returnToHub = false;
        Spectator.EndWithoutHost();
    }

    private void TickHostMigration()
    {
        if (!_migration.Active || _lobby == null) return;

        CSteamID owner = _lobby.Owner;
        switch (_migration.Tick(Time.unscaledDeltaTime, owner.m_SteamID, SteamTransport.LocalSteamId.m_SteamID))
        {
            case HostMigration.Step.TakeOver:
                BecomeHost();
                break;

            case HostMigration.Step.RequestRoster:
                SendRawTo(owner, new NetWriter(NetMessageType.RosterRequest).ToArray(),
                    NetConfig.ChannelControl, true);
                break;

            case HostMigration.Step.GiveUp:
                Debug.LogWarning("[MP] No new host took over in time; leaving the session.");
                LeaveGame();
                break;
        }
    }

    private void BecomeHost()
    {
        var known = new Dictionary<uint, ulong>();
        foreach (var member in _peersById) known[member.Key] = member.Value.m_SteamID;

        var guests = new List<ulong>();
        foreach (CSteamID member in _lobby!.GetMembers())
        {
            if (member != SteamTransport.LocalSteamId && member.m_SteamID != _migration.LostHost)
                guests.Add(member.m_SteamID);
        }

        _migration.Finish();
        _lobby.AdoptOwner();

        _peersById.Clear();
        _peerList.Clear();
        foreach (var guest in HostMigration.AssignGuestIds(
                     known, guests, DMDWithFriends.ModConfig.AbsoluteMaxPlayers))
        {
            var steamId = new CSteamID(guest.Value);
            _peersById[guest.Key] = steamId;
            _peerList.Add(steamId);
            _transport?.ExpectPeer(steamId);
        }

        MyPlayerId = PlayerIdHost;
        IsHost = true;
        IsRosterReady = true;
        Progression?.Reset();

        if (GameSeed == 0 || Hub == null || !Hub.RunActive) RerollGameSeed();

        SetLobbyJoinable(Hub == null || !Hub.RunActive);
        BroadcastRoster();

        StatusText = "Host left -- you are now the host";
        Debug.Log($"[MP] Took over as host with {_peerList.Count} guest(s)");
    }

    private void HandleRosterRequest(CSteamID sender)
    {
        if (!IsHost || _lobby == null || !_lobby.IsMember(sender)) return;

        uint id = GetPlayerId(sender);
        if (id == uint.MaxValue) HandlePeerJoined(sender);
        else SendSessionInfo(sender, id);
    }

    private void HandleLobbyError(string message)
    {
        Debug.LogError($"[MP] Lobby error: {message}");
        StatusText = message;
    }

    private void HandleJoinBlocked()
    {
        StatusText = "Finish your current run before joining a game";
        DMDWithFriends.MultiplayerUIManager.Instance?.ShowPanel();
    }

    private void HandleSessionFailed(CSteamID peer, string reason)
    {
        if (!IsInSession || !_peerList.Contains(peer)) return;
        Debug.LogError($"[MP] Session with {peer} failed: {reason}");
        StatusText = $"Connection failed: {reason}";
        HandlePeerLeft(peer);
    }

    private void SendSessionInfo(CSteamID peer, uint assignedId)
    {
        var writer = new NetWriter(NetMessageType.SessionInfo, 32);
        writer.WriteUInt(NetConfig.ProtocolVersion);
        writer.WriteUInt(GameSeed);
        writer.WriteUInt(assignedId);
        writer.WriteByte((byte)(_peersById.Count + 1));
        writer.WriteUInt(MyPlayerId);
        writer.WriteLong(unchecked((long)SteamTransport.LocalSteamId.m_SteamID));
        foreach (var member in _peersById)
        {
            writer.WriteUInt(member.Key);
            writer.WriteLong(unchecked((long)member.Value.m_SteamID));
        }
        _transport?.Send(peer, writer.ToArray(), NetConfig.ChannelControl, true);

        Debug.Log($"[MP] Sent SessionInfo to {peer} (player {assignedId})");
    }

    private void BroadcastRoster()
    {
        if (!IsInSession || !IsHost) return;
        foreach (var member in _peersById) SendSessionInfo(member.Value, member.Key);
        Loadouts?.ForceBroadcast();
    }

    private void HandleMessage(SteamTransport.Received msg)
    {
        if (!IsInSession) return;
        var reader = new NetReader(msg.Data);
        if (reader.Type == NetMessageType.SessionInfo)
        {
            if (IsHost || _lobby == null) return;
            if (msg.Sender != _lobby.HostId)
            {
                if (msg.Sender != _lobby.Owner || Hub == null) return;
                if (Hub.RunActive && !_migration.Active) return;
                _lobby.AdoptOwner();
            }
            HandleSessionInfo(msg.Sender, reader);
            return;
        }
        if (reader.Type == NetMessageType.RosterRequest)
        {
            HandleRosterRequest(msg.Sender);
            return;
        }
        if (!IsRosterReady || !_peerList.Contains(msg.Sender))
        {
            Debug.LogWarning($"[MP] Ignoring message from unexpected sender {msg.Sender}");
            return;
        }

        if (reader.Type == NetMessageType.PlayerState || reader.Type == NetMessageType.PlayerAction ||
            reader.Type == NetMessageType.BoonGained || reader.Type == NetMessageType.PlayerLoadout)
        {
            var identityReader = new NetReader(msg.Data);
            uint claimed = identityReader.ReadUInt();
            if (!identityReader.Ok || claimed != GetPlayerId(msg.Sender)) return;
        }
        else if (reader.Type != NetMessageType.Ping && reader.Type != NetMessageType.Pong &&
                 reader.Type != NetMessageType.RunReady && reader.Type != NetMessageType.PickupClaim &&
                 reader.Type != NetMessageType.PickupReceipt && reader.Type != NetMessageType.ItemDropRequest &&
                 reader.Type != NetMessageType.LoadoutRequest &&
                 GetPlayerId(msg.Sender) != PlayerIdHost) return;

        switch (reader.Type)
        {
            case NetMessageType.Ping:
                HandlePing(msg.Sender, reader);
                break;

            case NetMessageType.Pong:
                HandlePong(reader);
                break;

            case NetMessageType.SessionInfo:
                HandleSessionInfo(msg.Sender, reader);
                break;

            case NetMessageType.PlayerState:
                Hub?.HandlePlayerState(reader);
                break;

            case NetMessageType.PlayerLoadout:
                Loadouts?.Handle(reader);
                break;

            case NetMessageType.LoadoutRequest:
                Loadouts?.ForceBroadcast();
                break;

            case NetMessageType.PickupSpawn:
            case NetMessageType.PickupClaim:
            case NetMessageType.PickupAward:
            case NetMessageType.PickupRemove:
            case NetMessageType.PickupReceipt:
            case NetMessageType.ItemDropRequest:
                Pickups?.Handle(reader.Type, reader, msg.Sender);
                break;

            case NetMessageType.PickupEffect:
                Pickups?.HandleEffect(reader);
                break;

            case NetMessageType.PlayerAction:
                Hub?.HandlePlayerAction(reader);
                break;

            case NetMessageType.RunStart:
                HandleRunStart(reader);
                break;

            case NetMessageType.MonsterSpawn:
                Monsters?.HandleSpawn(reader);
                break;

            case NetMessageType.MonsterPositions:
                Monsters?.HandlePositions(reader);
                break;

            case NetMessageType.MonsterDespawn:
                Monsters?.HandleDespawn(reader);
                break;

            case NetMessageType.MonsterDeath:
                Monsters?.HandleDeath(reader);
                break;

            case NetMessageType.MonsterTeam:
                Monsters?.HandleTeamChange(reader);
                break;

            case NetMessageType.RunTime:
                Time_?.Handle(reader);
                break;

            case NetMessageType.BossGather:
                BossArenas?.Handle(reader);
                break;

            case NetMessageType.RunReady:
                if (reader.ReadUInt() != RunEpoch || !reader.Ok) break;
                Debug.Log("[MP] Peer reports run ready");
                Gate?.OnPeerReady(msg.Sender.m_SteamID);
                Monsters?.HandleRunReady();
                Pickups?.Replay(msg.Sender);
                break;

            case NetMessageType.RunGo:
                if (reader.ReadUInt() != RunEpoch || !reader.Ok) break;
                Gate?.OnGo();
                break;

            case NetMessageType.MonsterDamage:
                Monsters?.HandleDamage(reader);
                break;

            case NetMessageType.PlayerDamage:
                Hub?.HandlePlayerDamage(reader);
                break;

            case NetMessageType.PlayerDeath:
                Hub?.HandlePlayerDeath(reader);
                break;

            case NetMessageType.PlayerHealth:
                Hub?.HandlePlayerHealth(reader);
                break;

            case NetMessageType.PlayerXp:
                Progression?.HandleXp(reader);
                break;

            case NetMessageType.BoonGained:
                Progression?.HandleBoon(reader);
                break;

            case NetMessageType.PlayerStatus:
                Statuses?.Handle(reader);
                break;

            case NetMessageType.PlayerRevived:
                Revivals?.Handle(reader);
                break;

            case NetMessageType.RunEnd:
                HandleRunEnd(reader);
                break;

            default:
                Debug.LogWarning($"[MP] Unhandled message type {reader.Type} from {msg.Sender}");
                break;
        }
    }

    private void HandlePing(CSteamID sender, NetReader reader)
    {
        uint seq = reader.ReadUInt();
        long sentAt = reader.ReadLong();
        if (!reader.Ok) return;

        var writer = new NetWriter(NetMessageType.Pong, 16);
        writer.WriteUInt(seq);
        writer.WriteLong(sentAt);
        _transport?.Send(sender, writer.ToArray(), NetConfig.ChannelControl, true);
    }

    private void HandlePong(NetReader reader)
    {
        reader.ReadUInt();
        long sentAt = reader.ReadLong();
        if (!reader.Ok) return;

        LastRttMs = _clock.ElapsedMilliseconds - sentAt;
    }

    private void HandleSessionInfo(CSteamID sender, NetReader reader)
    {
        uint version = reader.ReadUInt();
        uint gameSeed = reader.ReadUInt();
        uint assignedId = reader.ReadUInt();
        int count = reader.ReadByte();
        if (count < 1 || count > DMDWithFriends.ModConfig.AbsoluteMaxPlayers) return;
        var roster = new Dictionary<uint, CSteamID>();
        var steamIds = new HashSet<ulong>();
        for (int i = 0; i < count; i++)
        {
            uint id = reader.ReadUInt();
            var steamId = new CSteamID(unchecked((ulong)reader.ReadLong()));
            if (id >= DMDWithFriends.ModConfig.AbsoluteMaxPlayers || !steamId.IsValid() ||
                roster.ContainsKey(id) || !steamIds.Add(steamId.m_SteamID)) return;
            roster.Add(id, steamId);
        }
        if (!reader.Ok) return;

        if (version != NetConfig.ProtocolVersion)
        {
            Debug.LogError($"[MP] Protocol mismatch: host={version} local={NetConfig.ProtocolVersion}");
            StatusText = "Version mismatch";
            LeaveGame();
            return;
        }

        CSteamID hostId, ownId;
        if (!roster.TryGetValue(PlayerIdHost, out hostId) || hostId != sender ||
            !roster.TryGetValue(assignedId, out ownId) || ownId != SteamTransport.LocalSteamId) return;
        foreach (var old in _peersById)
        {
            if (roster.ContainsKey(old.Key) && roster[old.Key] == old.Value) continue;
            Hub?.DespawnRemote(old.Key);
            Loadouts?.Forget(old.Key);
        }
        _peerList.Clear();
        _peersById.Clear();
        foreach (var member in roster)
        {
            if (member.Key == assignedId) continue;
            _peersById.Add(member.Key, member.Value);
            _peerList.Add(member.Value);
            _transport?.ExpectPeer(member.Value);
        }

        GameSeed = gameSeed;
        MyPlayerId = assignedId;
        IsRosterReady = true;
        _migration.Finish();
        Loadouts?.ForceBroadcast();
        StatusText = $"Connected to {SteamFriends.GetFriendPersonaName(sender)}";
        SendRaw(new NetWriter(NetMessageType.LoadoutRequest).ToArray(), NetConfig.ChannelControl, true);

        Debug.Log($"[MP] SessionInfo: playerId={MyPlayerId} seed={GameSeed}");
    }

    private void HandleRunStart(NetReader reader)
    {
        uint seed = reader.ReadUInt();
        uint epoch = reader.ReadUInt();
        if (!reader.Ok) return;

        if (IsHost)
        {
            Debug.LogWarning("[MP] Ignoring RunStart from a guest -- the host decides.");
            return;
        }

        GameSeed = seed;
        RunEpoch = epoch;
        _followRun = true;
        TickFollowRun();

        if (!_followRun) return;
        StatusText = "Host started a run -- you will join from the hub";
        Debug.Log($"[MP] Host started a run (seed {seed}); following once the hub is loaded.");
    }

    private void TickFollowRun()
    {
        if (!_followRun || Hub == null || Hub.RunActive || !Hub.HubLoaded || Death.Game.IsLoadingState) return;

        var lobby = SingletonBehaviour<Facade_Lobby>.Instance;
        if (lobby == null) return;

        _followRun = false;
        Debug.Log($"[MP] Following the host into a run (seed {GameSeed}).");

        if (Hub != null) Hub.SuppressRunStartBroadcast = true;
        try { lobby.StartRun(); }
        finally { if (Hub != null) Hub.SuppressRunStartBroadcast = false; }
    }

    private void HandleRunEnd(NetReader reader)
    {
        byte outcome = reader.ReadByte();
        if (!reader.Ok || IsHost) return;

        _followRun = false;
        _pendingRunEnd = (Death.Run.Core.RunOutcome)outcome;
        TickPendingRunEnd();
    }

    private void TickPendingRunEnd()
    {
        if (!_pendingRunEnd.HasValue) return;

        if (Hub == null || !Hub.RunActive)
        {
            _pendingRunEnd = null;
            return;
        }

        if (!Hub.RunLoaded) return;

        var outcome = _pendingRunEnd.Value;
        _pendingRunEnd = null;
        Spectator?.EndFromHost(outcome);
    }

    private void ClearSession()
    {
        _migration.Finish();
        _followRun = false;
        _pendingRunEnd = null;
        Gate?.OnSessionEnd();
        Progression?.OnSessionEnd();
        Hub?.DespawnRemote();
        Loadouts?.Reset();
        Pickups?.Reset();
        Monsters?.Reset();
        IsInSession = false;
        DMDWithFriends.Patches.PauseSuppression.Reset();
        IsHost = false;
        IsRosterReady = false;
        MyPlayerId = 0;
        GameSeed = 0;
        RunEpoch = 0;
        _peerList.Clear();
        _peersById.Clear();
        LastRttMs = -1f;
        _pingTimer = 0f;
        StatusText = "Offline";
    }
}
