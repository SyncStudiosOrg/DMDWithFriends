using System;
using System.Collections.Generic;
using Steamworks;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class SteamLobby : IDisposable
    {
        private const string LobbyKeyHost = "dmdwithfriends_host";
        private const string LobbyKeyVersion = "dmdwithfriends_version";

        private const string LobbyKeyTag = "dmdwithfriends";
        private const string LobbyTagValue = "1";

        private readonly SteamTransport _transport;

        private Callback<GameLobbyJoinRequested_t>? _joinRequested;
        private Callback<LobbyChatUpdate_t>? _chatUpdate;
        private CallResult<LobbyCreated_t>? _lobbyCreated;
        private CallResult<LobbyEnter_t>? _lobbyEntered;
        private CallResult<LobbyMatchList_t>? _lobbyList;

        private bool _quickPlayPending;

        private bool _disposed;

        public CSteamID LobbyId { get; private set; } = CSteamID.Nil;
        public CSteamID HostId { get; private set; } = CSteamID.Nil;
        public bool InLobby => LobbyId.IsValid();
        public bool IsHost => InLobby && HostId == SteamTransport.LocalSteamId;

        public CSteamID Owner => InLobby ? SteamMatchmaking.GetLobbyOwner(LobbyId) : CSteamID.Nil;

        public int MemberLimit => InLobby ? SteamMatchmaking.GetLobbyMemberLimit(LobbyId) : 0;

        public bool IsFriendsOnly { get; private set; } = true;

        public bool IsBusy { get; private set; }

        public Func<bool>? IsInRun { get; set; }

        public event Action<bool>? OnLobbyReady;

        public event Action? OnJoinBlocked;

        public event Action<CSteamID>? OnPeerJoined;
        public event Action<CSteamID>? OnPeerLeft;
        public event Action<string>? OnError;

        public SteamLobby(SteamTransport transport)
        {
            _transport = transport;

            _transport.IsPeerInLobby = IsMember;

            _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(HandleJoinRequested);
            _chatUpdate = Callback<LobbyChatUpdate_t>.Create(HandleChatUpdate);
            _lobbyCreated = CallResult<LobbyCreated_t>.Create(HandleLobbyCreated);
            _lobbyEntered = CallResult<LobbyEnter_t>.Create(HandleLobbyEntered);
            _lobbyList = CallResult<LobbyMatchList_t>.Create(HandleLobbyList);
        }

        public void Host()
        {
            if (IsBusy) return;
            Create(ELobbyType.k_ELobbyTypeFriendsOnly);
        }

        private void Create(ELobbyType type)
        {
            if (InLobby)
            {
                OnError?.Invoke("Already in a lobby.");
                return;
            }

            IsFriendsOnly = type == ELobbyType.k_ELobbyTypeFriendsOnly;

            SteamAPICall_t call = SteamMatchmaking.CreateLobby(type, DMDWithFriends.ModConfig.EffectiveMaxPlayers);
            _lobbyCreated?.Set(call);
            IsBusy = true;
            Debug.Log($"[SteamLobby] Creating {type} lobby...");
        }

        public void QuickPlay()
        {
            if (IsBusy || BlockedByRun()) return;

            if (InLobby)
            {
                OnError?.Invoke("Already in a lobby.");
                return;
            }

            _quickPlayPending = true;
            IsBusy = true;

            SteamMatchmaking.AddRequestLobbyListStringFilter(
                LobbyKeyTag, LobbyTagValue, ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListStringFilter(
                LobbyKeyVersion, NetConfig.ProtocolVersion.ToString(),
                ELobbyComparison.k_ELobbyComparisonEqual);
            SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);

            SteamAPICall_t call = SteamMatchmaking.RequestLobbyList();
            _lobbyList?.Set(call);

            Debug.Log("[SteamLobby] Quickplay: searching for a public lobby...");
        }

        private void HandleLobbyList(LobbyMatchList_t result, bool ioFailure)
        {
            if (!_quickPlayPending) return;
            IsBusy = false;

            if (BlockedByRun())
            {
                _quickPlayPending = false;
                return;
            }

            if (ioFailure)
            {
                Debug.LogWarning("[SteamLobby] Lobby search failed; hosting a public lobby instead.");
                _quickPlayPending = false;
                Create(ELobbyType.k_ELobbyTypePublic);
                return;
            }

            int count = (int)result.m_nLobbiesMatching;
            Debug.Log($"[SteamLobby] Quickplay found {count} public lobby(ies).");

            if (count > 0)
            {
                _quickPlayPending = false;
                CSteamID lobby = SteamMatchmaking.GetLobbyByIndex(0);
                Join(lobby);
                return;
            }

            _quickPlayPending = false;
            Create(ELobbyType.k_ELobbyTypePublic);
        }

        private bool BlockedByRun()
        {
            if (InLobby || IsInRun == null || !IsInRun()) return false;

            Debug.LogWarning("[SteamLobby] Not joining a lobby during a run.");
            OnJoinBlocked?.Invoke();
            return true;
        }

        public void Join(CSteamID lobbyId)
        {
            if (BlockedByRun()) return;

            if (InLobby)
            {
                OnError?.Invoke("Already in a lobby.");
                return;
            }

            if (IsBusy)
            {
                OnError?.Invoke("Still connecting to another lobby. Try again in a moment.");
                return;
            }

            SteamAPICall_t call = SteamMatchmaking.JoinLobby(lobbyId);
            _lobbyEntered?.Set(call);
            IsBusy = true;
            Debug.Log($"[SteamLobby] Joining lobby {lobbyId}...");
        }

        public void OpenInviteDialog()
        {
            if (!InLobby)
            {
                OnError?.Invoke("Cannot invite: not in a lobby.");
                return;
            }

            SteamFriends.ActivateGameOverlayInviteDialog(LobbyId);
        }

        public void AdoptOwner()
        {
            CSteamID owner = Owner;
            if (!owner.IsValid()) return;

            HostId = owner;
            if (IsHost) SteamMatchmaking.SetLobbyData(LobbyId, LobbyKeyHost, HostId.m_SteamID.ToString());
            else _transport.ExpectPeer(HostId);

            Debug.Log($"[SteamLobby] Host is now {HostId}");
        }

        public void SetJoinable(bool joinable)
        {
            if (!IsHost) return;

            if (SteamMatchmaking.SetLobbyJoinable(LobbyId, joinable))
                Debug.Log($"[SteamLobby] Lobby {(joinable ? "open" : "closed")} to new players");
            else
                Debug.LogWarning($"[SteamLobby] Could not {(joinable ? "open" : "close")} the lobby");
        }

        public void Leave()
        {
            if (!InLobby) return;

            foreach (CSteamID member in GetMembers())
            {
                if (member != SteamTransport.LocalSteamId)
                {
                    _transport.ForgetPeer(member);
                }
            }

            SteamMatchmaking.LeaveLobby(LobbyId);
            Debug.Log($"[SteamLobby] Left lobby {LobbyId}");

            LobbyId = CSteamID.Nil;
            HostId = CSteamID.Nil;
        }

        public List<CSteamID> GetMembers()
        {
            var members = new List<CSteamID>();
            if (!InLobby) return members;

            int count = SteamMatchmaking.GetNumLobbyMembers(LobbyId);
            for (int i = 0; i < count; i++)
            {
                members.Add(SteamMatchmaking.GetLobbyMemberByIndex(LobbyId, i));
            }
            return members;
        }

        public bool IsMember(CSteamID id)
        {
            if (!InLobby) return false;
            foreach (CSteamID member in GetMembers())
            {
                if (member == id) return true;
            }
            return false;
        }

        private void HandleLobbyCreated(LobbyCreated_t result, bool ioFailure)
        {
            IsBusy = false;

            if (ioFailure || result.m_eResult != EResult.k_EResultOK)
            {
                string reason = ioFailure ? "IO failure" : result.m_eResult.ToString();
                Debug.LogError($"[SteamLobby] CreateLobby failed: {reason}");
                OnError?.Invoke($"Failed to create lobby: {reason}");
                return;
            }

            LobbyId = new CSteamID(result.m_ulSteamIDLobby);
            HostId = SteamTransport.LocalSteamId;

            SteamMatchmaking.SetLobbyData(LobbyId, LobbyKeyHost, HostId.m_SteamID.ToString());
            SteamMatchmaking.SetLobbyData(LobbyId, LobbyKeyVersion, NetConfig.ProtocolVersion.ToString());
            SteamMatchmaking.SetLobbyData(LobbyId, LobbyKeyTag, LobbyTagValue);

            Debug.Log($"[SteamLobby] Hosting lobby {LobbyId}");
            OnLobbyReady?.Invoke(true);
        }

        private void HandleLobbyEntered(LobbyEnter_t result, bool ioFailure)
        {
            IsBusy = false;

            if (ioFailure || result.m_EChatRoomEnterResponse !=
                (uint)EChatRoomEnterResponse.k_EChatRoomEnterResponseSuccess)
            {
                string reason = ioFailure ? "IO failure" : result.m_EChatRoomEnterResponse.ToString();
                Debug.LogError($"[SteamLobby] JoinLobby failed: {reason}");
                OnError?.Invoke($"Failed to join lobby: {reason}");
                return;
            }

            if (BlockedByRun())
            {
                SteamMatchmaking.LeaveLobby(new CSteamID(result.m_ulSteamIDLobby));
                return;
            }

            LobbyId = new CSteamID(result.m_ulSteamIDLobby);
            HostId = SteamMatchmaking.GetLobbyOwner(LobbyId);

            string remoteVersion = SteamMatchmaking.GetLobbyData(LobbyId, LobbyKeyVersion);
            if (remoteVersion != NetConfig.ProtocolVersion.ToString())
            {
                Debug.LogError($"[SteamLobby] Protocol mismatch: host={remoteVersion} " +
                               $"local={NetConfig.ProtocolVersion}");
                OnError?.Invoke($"Version mismatch (host protocol {remoteVersion}, " +
                                $"yours {NetConfig.ProtocolVersion}).");
                Leave();
                return;
            }

            AdoptOwner();

            Debug.Log($"[SteamLobby] Entered lobby {LobbyId}, host is {HostId}");
            OnLobbyReady?.Invoke(IsHost);
        }

        public void JoinFromLaunch(string[] args)
        {
            int index = Array.IndexOf(args, "+connect_lobby");
            if (index < 0 || index + 1 >= args.Length) return;

            if (!ulong.TryParse(args[index + 1], out ulong id) || !new CSteamID(id).IsLobby())
            {
                Debug.LogWarning("[SteamLobby] Ignoring an invalid lobby in the launch command.");
                return;
            }

            Debug.Log($"[SteamLobby] Game was launched from an invite to lobby {id}");
            Join(new CSteamID(id));
        }

        private void HandleJoinRequested(GameLobbyJoinRequested_t request)
        {
            Debug.Log($"[SteamLobby] Join requested for lobby {request.m_steamIDLobby}");
            Join(request.m_steamIDLobby);
        }

        private void HandleChatUpdate(LobbyChatUpdate_t update)
        {
            if (!InLobby || update.m_ulSteamIDLobby != LobbyId.m_SteamID) return;

            var changed = new CSteamID(update.m_ulSteamIDUserChanged);
            var stateChange = (EChatMemberStateChange)update.m_rgfChatMemberStateChange;

            if (stateChange == EChatMemberStateChange.k_EChatMemberStateChangeEntered)
            {
                if (changed == SteamTransport.LocalSteamId) return;

                _transport.ExpectPeer(changed);
                Debug.Log($"[SteamLobby] Peer joined: {changed}");
                OnPeerJoined?.Invoke(changed);
            }
            else
            {
                _transport.ForgetPeer(changed);
                Debug.Log($"[SteamLobby] Peer left: {changed} ({stateChange})");
                OnPeerLeft?.Invoke(changed);
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            Leave();

            _joinRequested?.Dispose();
            _joinRequested = null;
            _chatUpdate?.Dispose();
            _chatUpdate = null;
            _lobbyCreated?.Dispose();
            _lobbyCreated = null;
            _lobbyEntered?.Dispose();
            _lobbyEntered = null;
            _lobbyList?.Dispose();
            _lobbyList = null;

            OnLobbyReady = null;
            OnPeerJoined = null;
            OnPeerLeft = null;
            OnError = null;
            OnJoinBlocked = null;
        }
    }
}
