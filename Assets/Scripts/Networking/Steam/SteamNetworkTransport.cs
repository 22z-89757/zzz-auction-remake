using System;
using Unity.Netcode;
using UnityEngine;
#if !UNITY_ANDROID && !DISABLESTEAMWORKS
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Steamworks;
using static Steamworks.ESteamNetworkingConnectionState;
#endif

namespace AuctionRemake.Networking
{
    /// <summary>将 Steam Networking Sockets 的消息和连接事件转换为 NGO 轮询事件；Android 或禁用 Steam 时保留空壳组件以保持场景引用完整。</summary>
    [DisallowMultipleComponent]
    public sealed class SteamNetworkTransport : NetworkTransport
    {
        // 客户端使用 NGO 约定的服务器编号，房主用已验证的 SteamID 区分远端。
        public override ulong ServerClientId => 0;
        internal Func<ulong, bool> IsMember { get; set; }

#if !UNITY_ANDROID && !DISABLESTEAMWORKS
        private readonly Dictionary<ulong, HSteamNetConnection> peers = new();
        private readonly Queue<(NetworkEvent type, ulong id)> events = new();
        private readonly IntPtr[] message = new IntPtr[1];
        private Callback<SteamNetConnectionStatusChangedCallback_t> callback;
        private HSteamListenSocket listener;
        private ulong host;
        private int port;

        /// <summary>在 NGO 初始化前设置本次启动的目标和虚拟端口。</summary>
        internal void Configure(ulong hostId, int virtualPort)
        {
            host = hostId;
            port = virtualPort;
        }

        /// <summary>注册本轮会话专用的连接回调。</summary>
        public override void Initialize(NetworkManager networkManager = null)
        {
            Shutdown();
            callback = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnection);
        }

        /// <summary>房主在虚拟端口监听 P2P 连接。</summary>
        public override bool StartServer()
        {
            listener = SteamNetworkingSockets.CreateListenSocketP2P(port, 0, null);
            if (listener != HSteamListenSocket.Invalid) return true;
            Shutdown();
            return false;
        }

        /// <summary>客户端直接连接大厅中发布的房主身份。</summary>
        public override bool StartClient()
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID64(host);
            var connection = SteamNetworkingSockets.ConnectP2P(ref identity, port, 0, null);
            if (connection == HSteamNetConnection.Invalid)
            {
                Shutdown();
                return false;
            }
            peers.Add(ServerClientId, connection);
            return true;
        }

        /// <summary>只接收本次监听器上的大厅成员，并忽略旧句柄的迟到事件。</summary>
        private void OnConnection(SteamNetConnectionStatusChangedCallback_t change)
        {
            var info = change.m_info;
            var handle = change.m_hConn;
            bool server = listener != HSteamListenSocket.Invalid;
            ulong id = server ? info.m_identityRemote.GetSteamID64() : ServerClientId;
            if (server && info.m_hListenSocket == listener &&
                info.m_eState == k_ESteamNetworkingConnectionState_Connecting)
            {
                if (id == 0 || id == host || peers.ContainsKey(id) || IsMember?.Invoke(id) != true ||
                    SteamNetworkingSockets.AcceptConnection(handle) != EResult.k_EResultOK)
                {
                    SteamNetworkingSockets.CloseConnection(handle, 0, "Rejected", false);
                    return;
                }
                peers.Add(id, handle);
                return;
            }

            if (!peers.TryGetValue(id, out var expected) || expected != handle) return;
            switch (info.m_eState)
            {
                case k_ESteamNetworkingConnectionState_Connected:
                    events.Enqueue((NetworkEvent.Connect, id));
                    break;
                case k_ESteamNetworkingConnectionState_ClosedByPeer:
                case k_ESteamNetworkingConnectionState_ProblemDetectedLocally:
                    Close(id, false);
                    events.Enqueue((NetworkEvent.Disconnect, id));
                    break;
            }
        }

        /// <summary>按消息边界发送；需要顺序保证的通道统一使用可靠有序传输。</summary>
        public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery)
        {
            if (!peers.TryGetValue(clientId, out var handle)) return;
            bool reliable = networkDelivery != NetworkDelivery.Unreliable;
            int flags = reliable ? Constants.k_nSteamNetworkingSend_ReliableNoNagle :
                Constants.k_nSteamNetworkingSend_UnreliableNoNagle;
            var pinned = GCHandle.Alloc(payload.Array, GCHandleType.Pinned);
            try
            {
                var result = SteamNetworkingSockets.SendMessageToConnection(handle,
                    IntPtr.Add(pinned.AddrOfPinnedObject(), payload.Offset), (uint)payload.Count, flags, out _);
                if (result != EResult.k_EResultOK && reliable)
                {
                    Debug.LogWarning($"Steam 可靠消息发送失败，关闭连接。原因：{result}");
                    Close(clientId, false);
                    events.Enqueue((NetworkEvent.Disconnect, clientId));
                }
            }
            finally { pinned.Free(); }
        }

        /// <summary>优先派发连接变化，再复制单条消息并释放 Steam 持有的原生内存。</summary>
        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            receiveTime = Time.realtimeSinceStartup;
            payload = default;
            if (events.Count > 0)
            {
                var next = events.Dequeue();
                clientId = next.id;
                return next.type;
            }
            foreach (var peer in peers)
            {
                if (SteamNetworkingSockets.ReceiveMessagesOnConnection(peer.Value, message, 1) != 1) continue;
                try
                {
                    var packet = SteamNetworkingMessage_t.FromIntPtr(message[0]);
                    var bytes = new byte[packet.m_cbSize];
                    Marshal.Copy(packet.m_pData, bytes, 0, bytes.Length);
                    payload = new ArraySegment<byte>(bytes);
                    clientId = peer.Key;
                    return NetworkEvent.Data;
                }
                finally { SteamNetworkingMessage_t.Release(message[0]); }
            }
            clientId = 0;
            return NetworkEvent.Nothing;
        }

        /// <summary>主动断开指定远端，允许已排队的审批结果发出。</summary>
        public override void DisconnectRemoteClient(ulong clientId) => Close(clientId, true);

        /// <summary>客户端主动断开房主连接。</summary>
        public override void DisconnectLocalClient() => Close(ServerClientId, false);

        /// <summary>移除句柄映射后关闭连接，避免重复派发断线事件。</summary>
        private void Close(ulong id, bool linger)
        {
            if (peers.Remove(id, out var handle))
                SteamNetworkingSockets.CloseConnection(handle, 0, "Disconnected", linger);
        }

        /// <summary>读取 Steam 估算的往返延时，单位为毫秒。</summary>
        public override ulong GetCurrentRtt(ulong clientId)
        {
            if (!peers.TryGetValue(clientId, out var handle)) return 0;
            var status = new SteamNetConnectionRealTimeStatus_t();
            var lane = new SteamNetConnectionRealTimeLaneStatus_t();
            SteamNetworkingSockets.GetConnectionRealTimeStatus(handle, ref status, 0, ref lane);
            return (ulong)Math.Max(0, status.m_nPing);
        }

        /// <summary>先停止回调，再释放全部连接及监听器，可重复调用。</summary>
        public override void Shutdown()
        {
            callback?.Dispose();
            callback = null;
            foreach (var peer in peers.Values)
                SteamNetworkingSockets.CloseConnection(peer, 0, "Shutdown", false);
            peers.Clear();
            events.Clear();
            if (listener != HSteamListenSocket.Invalid)
                SteamNetworkingSockets.CloseListenSocket(listener);
            listener = HSteamListenSocket.Invalid;
        }
#else
        /// <summary>禁用 Steam 的平台上忽略连接参数配置。</summary>
        internal void Configure(ulong hostId, int virtualPort) { }

        /// <summary>禁用 Steam 的平台上无需初始化传输回调。</summary>
        public override void Initialize(NetworkManager networkManager = null) { }

        /// <summary>禁用 Steam 的平台上拒绝启动服务端监听。</summary>
        public override bool StartServer() => false;

        /// <summary>禁用 Steam 的平台上拒绝启动客户端连接。</summary>
        public override bool StartClient() => false;

        /// <summary>禁用 Steam 的平台上忽略发送请求。</summary>
        public override void Send(ulong clientId, ArraySegment<byte> payload, NetworkDelivery networkDelivery) { }

        /// <summary>禁用 Steam 的平台上始终返回无网络事件。</summary>
        public override NetworkEvent PollEvent(out ulong clientId, out ArraySegment<byte> payload, out float receiveTime)
        {
            clientId = 0;
            payload = default;
            receiveTime = Time.realtimeSinceStartup;
            return NetworkEvent.Nothing;
        }

        /// <summary>禁用 Steam 的平台上无需断开远端。</summary>
        public override void DisconnectRemoteClient(ulong clientId) { }

        /// <summary>禁用 Steam 的平台上无需断开本机。</summary>
        public override void DisconnectLocalClient() { }

        /// <summary>禁用 Steam 的平台上延时恒为 0。</summary>
        public override ulong GetCurrentRtt(ulong clientId) => 0;

        /// <summary>禁用 Steam 的平台上无需释放资源。</summary>
        public override void Shutdown() { }
#endif
    }
}
