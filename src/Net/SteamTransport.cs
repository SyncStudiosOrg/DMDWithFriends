using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;
using UnityEngine;
using Debug = DMDWithFriends.ModLog;

namespace DMDWithFriends.Net
{
    public class SteamTransport : IDisposable
    {
        public readonly struct Received
        {
            public readonly CSteamID Sender;
            public readonly byte[] Data;

            public Received(CSteamID sender, byte[] data)
            {
                Sender = sender;
                Data = data;
            }
        }

        private Callback<SteamNetworkingMessagesSessionRequest_t>? _sessionRequest;
        private Callback<SteamNetworkingMessagesSessionFailed_t>? _sessionFailed;

        private readonly IntPtr[] _receiveBuffer = new IntPtr[NetConfig.MaxMessagesPerReceive];
        private readonly HashSet<ulong> _acceptedPeers = new HashSet<ulong>();
        private bool _disposed;

        private readonly HashSet<ulong> _expectedPeers = new HashSet<ulong>();

        public Func<CSteamID, bool>? IsPeerInLobby { get; set; }

        public event Action<Received>? OnMessage;

        public event Action<CSteamID, string>? OnSessionFailed;

        public SteamTransport()
        {
            _sessionRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(HandleSessionRequest);
            _sessionFailed = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(HandleSessionFailed);
        }

        public static bool SteamReady => SteamManagerIsUp();

        private static bool SteamManagerIsUp()
        {
            try
            {
                return SteamUser.GetSteamID().IsValid();
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static CSteamID LocalSteamId
        {
            get
            {
                try { return SteamUser.GetSteamID(); }
                catch (Exception) { return CSteamID.Nil; }
            }
        }

        public void ExpectPeer(CSteamID peer)
        {
            _expectedPeers.Add(peer.m_SteamID);
        }

        public void ForgetPeer(CSteamID peer)
        {
            _expectedPeers.Remove(peer.m_SteamID);
            _acceptedPeers.Remove(peer.m_SteamID);
            CloseSession(peer);
        }

        public bool Send(CSteamID peer, byte[] data, int channel, bool reliable)
        {
            return Send(peer, data, data != null ? data.Length : 0, channel, reliable);
        }

        public bool Send(CSteamID peer, byte[] data, int length, int channel, bool reliable)
        {
            if (_disposed || data == null || length <= 0) return false;

            int flags = reliable
                ? Constants.k_nSteamNetworkingSend_Reliable
                : Constants.k_nSteamNetworkingSend_UnreliableNoNagle;

            IntPtr buffer = RentNative(length);
            try
            {
                Marshal.Copy(data, 0, buffer, length);

                SteamNetworkingIdentity identity = default;
                identity.SetSteamID(peer);

                EResult result = SteamNetworkingMessages.SendMessageToUser(
                    ref identity, buffer, (uint)length, flags, channel);

                if (result != EResult.k_EResultOK)
                {
                    Debug.LogError($"[SteamTransport] Send to {peer} on ch{channel} failed: {result}");
                    return false;
                }

                return true;
            }
            finally
            {
            }
        }

        private IntPtr _nativeBuffer = IntPtr.Zero;
        private int _nativeCapacity;

        private IntPtr RentNative(int size)
        {
            if (_nativeBuffer != IntPtr.Zero && _nativeCapacity >= size) return _nativeBuffer;

            if (_nativeBuffer != IntPtr.Zero) Marshal.FreeHGlobal(_nativeBuffer);

            _nativeCapacity = Mathf.NextPowerOfTwo(Mathf.Max(size, 256));
            _nativeBuffer = Marshal.AllocHGlobal(_nativeCapacity);
            return _nativeBuffer;
        }

        public void Pump()
        {
            if (_disposed) return;

            for (int c = 0; c < NetConfig.AllChannels.Length; c++)
            {
                DrainChannel(NetConfig.AllChannels[c]);
            }
        }

        private void DrainChannel(int channel)
        {
            int count = SteamNetworkingMessages.ReceiveMessagesOnChannel(
                channel, _receiveBuffer, _receiveBuffer.Length);

            for (int i = 0; i < count; i++)
            {
                IntPtr ptr = _receiveBuffer[i];
                if (ptr == IntPtr.Zero) continue;

                byte[]? data = null;
                CSteamID sender = default;

                try
                {
                    var msg = Marshal.PtrToStructure<SteamNetworkingMessage_t>(ptr);

                    if (msg.m_cbSize > 0 && msg.m_pData != IntPtr.Zero)
                    {
                        data = new byte[msg.m_cbSize];
                        Marshal.Copy(msg.m_pData, data, 0, msg.m_cbSize);
                        sender = msg.m_identityPeer.GetSteamID();
                    }
                }
                catch (Exception e)
                {
                    Debug.LogError($"[SteamTransport] Failed to READ message on ch{channel}: {e}");
                }
                finally
                {
                    SteamNetworkingMessage_t.Release(ptr);
                }

                if (data == null) continue;

                try
                {
                    OnMessage?.Invoke(new Received(sender, data));
                }
                catch (Exception e)
                {
                    Debug.LogError($"[SteamTransport] HANDLER threw on ch{channel} " +
                                   $"(type=0x{data[0]:X2}, {data.Length}B, from {sender}): {e}");
                }
            }
        }

        private void HandleSessionRequest(SteamNetworkingMessagesSessionRequest_t request)
        {
            CSteamID peer = request.m_identityRemote.GetSteamID();

            bool expected = _expectedPeers.Contains(peer.m_SteamID);
            if (!expected && IsPeerInLobby != null && IsPeerInLobby(peer))
            {
                _expectedPeers.Add(peer.m_SteamID);
                expected = true;
            }

            if (!expected)
            {
                Debug.LogWarning($"[SteamTransport] Rejecting unexpected session from {peer}");
                return;
            }

            SteamNetworkingIdentity identity = default;
            identity.SetSteamID(peer);

            if (SteamNetworkingMessages.AcceptSessionWithUser(ref identity))
            {
                _acceptedPeers.Add(peer.m_SteamID);
                Debug.Log($"[SteamTransport] Accepted session from {peer}");
            }
            else
            {
                Debug.LogError($"[SteamTransport] AcceptSessionWithUser failed for {peer}");
            }
        }

        private void HandleSessionFailed(SteamNetworkingMessagesSessionFailed_t failed)
        {
            CSteamID peer = failed.m_info.m_identityRemote.GetSteamID();
            if (!_expectedPeers.Contains(peer.m_SteamID) && !_acceptedPeers.Contains(peer.m_SteamID)) return;
            string reason = failed.m_info.m_eEndReason.ToString();
            Debug.LogError($"[SteamTransport] Session with {peer} failed: {reason}");
            _acceptedPeers.Remove(peer.m_SteamID);
            OnSessionFailed?.Invoke(peer, reason);
        }

        private void CloseSession(CSteamID peer)
        {
            try
            {
                SteamNetworkingIdentity identity = default;
                identity.SetSteamID(peer);
                SteamNetworkingMessages.CloseSessionWithUser(ref identity);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SteamTransport] CloseSessionWithUser({peer}) threw: {e.Message}");
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (ulong peer in _acceptedPeers)
            {
                CloseSession(new CSteamID(peer));
            }
            _acceptedPeers.Clear();
            _expectedPeers.Clear();

            _sessionRequest?.Dispose();
            _sessionRequest = null;
            _sessionFailed?.Dispose();
            _sessionFailed = null;

            OnMessage = null;
            OnSessionFailed = null;

            if (_nativeBuffer != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(_nativeBuffer);
                _nativeBuffer = IntPtr.Zero;
                _nativeCapacity = 0;
            }
        }
    }
}
