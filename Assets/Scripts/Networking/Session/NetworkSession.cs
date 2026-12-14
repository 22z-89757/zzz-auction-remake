using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace AuctionRemake.Networking
{
    /// <summary>表示本进程在当前会话中的角色。</summary>
    public enum NetworkSessionRole
    {
        None,
        Host,
        Client,
        Server
    }

    /// <summary>表示会话的启动、连接与关闭进度。</summary>
    public enum NetworkSessionState
    {
        Offline,
        Starting,
        Connecting,
        Active,
        Stopping
    }

    /// <summary>管理 NGO 会话、客户端连接事件和服务器时间。</summary>
    [DisallowMultipleComponent]
    public sealed class NetworkSession : MonoBehaviour
    {
        [SerializeField] private NetworkManager networkManager;

        private static NetworkSession currentSession;
        private readonly HashSet<ulong> connectedClients = new();
        private bool serverStarted;
        private bool localClientConnected;
        private bool shutdownRequested;
        private bool subscribed;

        internal NetworkManager Manager => networkManager;
        public NetworkSessionRole Role { get; private set; }
        public NetworkSessionState State { get; private set; }
        public string LastError { get; private set; }

        public ulong? LocalClientId => State == NetworkSessionState.Active && localClientConnected
            ? networkManager.LocalClientId
            : null;

        public double? ServerTime => State == NetworkSessionState.Active
            ? networkManager.ServerTime.Time
            : null;

        public event Action Changed;
        public event Action<ulong> ClientJoined;
        public event Action<ulong> ClientLeft;

        /// <summary>使用指定连接适配器启动监听服务器。</summary>
        public bool StartHost(NetworkConnectionAdapter adapter)
        {
            return StartSession(NetworkSessionRole.Host, adapter);
        }

        /// <summary>使用指定连接适配器发起客户端连接。</summary>
        public bool Connect(NetworkConnectionAdapter adapter)
        {
            return StartSession(NetworkSessionRole.Client, adapter);
        }

        /// <summary>使用指定连接适配器启动独立服务器。</summary>
        public bool StartServer(NetworkConnectionAdapter adapter)
        {
            return StartSession(NetworkSessionRole.Server, adapter);
        }

        /// <summary>请求结束当前会话，并等待 NGO 完成清理。</summary>
        public void Stop()
        {
            if (State != NetworkSessionState.Offline && State != NetworkSessionState.Stopping)
            {
                SetState(NetworkSessionState.Stopping);
            }
        }

        /// <summary>校验并应用连接配置，再启动指定角色的 NGO 会话。</summary>
        private bool StartSession(NetworkSessionRole role, NetworkConnectionAdapter adapter)
        {
            if (currentSession != null || ManagerBusy(networkManager) || ManagerBusy(NetworkManager.Singleton))
            {
                return RejectStart("已有会话正在启动、运行或关闭。");
            }

            if (!isActiveAndEnabled || networkManager == null || !networkManager.isActiveAndEnabled)
            {
                return RejectStart("请使用已启用的会话组件和 NetworkManager。");
            }

            var transport = adapter?.Transport;
            if (transport == null || networkManager.NetworkConfig == null || transport.gameObject != networkManager.gameObject)
            {
                return RejectStart("请使用当前 NetworkManager 同一对象上的传输组件。");
            }

            string validationError = adapter.GetValidationError(role);
            if (validationError != null)
            {
                return RejectStart(validationError);
            }

            currentSession = this;
            Role = role;
            LastError = null;
            Subscribe();
            SetState(role == NetworkSessionRole.Client ? NetworkSessionState.Connecting : NetworkSessionState.Starting);

            // 状态监听者可能在收到启动通知时取消。
            if (State == NetworkSessionState.Stopping)
            {
                return false;
            }

            bool started;
            try
            {
                // 仅在上次关闭完成并通过参数校验后切换，运行中禁止更换传输。
                networkManager.NetworkConfig.NetworkTransport = transport;
                adapter.Configure(role);
                started = role switch
                {
                    NetworkSessionRole.Host => networkManager.StartHost(),
                    NetworkSessionRole.Client => networkManager.StartClient(),
                    NetworkSessionRole.Server => networkManager.StartServer(),
                    _ => throw new ArgumentOutOfRangeException(nameof(role))
                };
            }
            catch (Exception exception)
            {
                RejectStart($"启动会话失败。{exception.Message}");
                Stop();
                return false;
            }

            if (!started && State != NetworkSessionState.Stopping)
            {
                RejectStart("启动会话失败，请检查连接和传输配置。");
                Stop();
            }

            return started;
        }

        /// <summary>判断管理器是否仍在监听或清理连接。</summary>
        private static bool ManagerBusy(NetworkManager manager)
        {
            return manager != null && (manager.IsListening || manager.ShutdownInProgress);
        }

        /// <summary>记录错误并通知调用方刷新显示。</summary>
        private bool RejectStart(string message)
        {
            LastError = message;
            Changed?.Invoke();
            return false;
        }

        /// <summary>订阅本次会话所需的 NGO 回调。</summary>
        private void Subscribe()
        {
            networkManager.OnServerStarted += OnServerStarted;
            networkManager.OnClientStopped += OnManagerStopped;
            networkManager.OnServerStopped += OnManagerStopped;
            networkManager.OnConnectionEvent += OnConnectionEvent;
            networkManager.OnTransportFailure += OnTransportFailure;
            subscribed = true;
        }

        /// <summary>解除本次会话的 NGO 回调订阅。</summary>
        private void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }

            if (networkManager != null)
            {
                networkManager.OnServerStarted -= OnServerStarted;
                networkManager.OnClientStopped -= OnManagerStopped;
                networkManager.OnServerStopped -= OnManagerStopped;
                networkManager.OnConnectionEvent -= OnConnectionEvent;
                networkManager.OnTransportFailure -= OnTransportFailure;
            }

            subscribed = false;
        }

        /// <summary>记录服务器已开始监听，并检查角色是否就绪。</summary>
        private void OnServerStarted()
        {
            serverStarted = true;
            TryActivate();
        }

        /// <summary>在对应角色的启动条件满足后发布已连接状态。</summary>
        private void TryActivate()
        {
            bool serverReady = State == NetworkSessionState.Starting
                && serverStarted && (Role == NetworkSessionRole.Server || localClientConnected);
            bool clientReady = State == NetworkSessionState.Connecting && localClientConnected;
            if (serverReady || clientReady)
            {
                SetState(NetworkSessionState.Active);
            }
        }

        /// <summary>通知服务端连接变化，并跟踪本地客户端的状态。</summary>
        private void OnConnectionEvent(NetworkManager manager, ConnectionEventData connection)
        {
            bool isLocalClient = Role != NetworkSessionRole.Server && connection.ClientId == manager.LocalClientId;
            if (connection.EventType == ConnectionEvent.ClientConnected && State != NetworkSessionState.Stopping)
            {
                if (isLocalClient)
                {
                    localClientConnected = true;
                    TryActivate();
                }

                if (manager.IsServer && connectedClients.Add(connection.ClientId))
                {
                    ClientJoined?.Invoke(connection.ClientId);
                }
            }
            else if (connection.EventType == ConnectionEvent.ClientDisconnected)
            {
                if (connectedClients.Remove(connection.ClientId))
                {
                    ClientLeft?.Invoke(connection.ClientId);
                }

                if (isLocalClient && State != NetworkSessionState.Stopping)
                {
                    RecordDisconnect();
                    Stop();
                }
            }
        }

        /// <summary>保留断开原因，供关闭完成后显示。</summary>
        private void RecordDisconnect()
        {
            string reason = networkManager.DisconnectReason;
            if (!string.IsNullOrWhiteSpace(reason))
            {
                LastError = reason;
                return;
            }

            LastError = networkManager.DisconnectEvent switch
            {
                NetworkTransport.DisconnectEvents.MaxConnectionAttempts => "连接超时。请检查服务器和连接配置。",
                NetworkTransport.DisconnectEvents.ProtocolTimeout => "与服务器的通信超时。",
                _ when State == NetworkSessionState.Connecting => "连接未建立。服务器无响应或已拒绝连接。",
                _ => "与服务器的连接已断开。"
            };
        }

        /// <summary>在 Transport 失败时记录错误并进入统一关闭流程。</summary>
        private void OnTransportFailure()
        {
            if (State == NetworkSessionState.Stopping)
            {
                return;
            }

            LastError = State == NetworkSessionState.Starting
                ? "无法启动服务端传输，请检查监听配置。"
                : "传输组件发生故障，会话已中断。";
            Stop();
        }

        /// <summary>处理由 NGO 发起的会话关闭。</summary>
        private void OnManagerStopped(bool wasHost)
        {
            // 启动失败由 StartSession 处理，保留更具体的错误。
            if (State == NetworkSessionState.Active || State == NetworkSessionState.Connecting)
            {
                RecordDisconnect();
                Stop();
            }
        }

        /// <summary>在回调结束后请求关闭，并等待管理器释放端口。</summary>
        private void LateUpdate()
        {
            if (State != NetworkSessionState.Stopping)
            {
                return;
            }

            if (ManagerBusy(networkManager))
            {
                if (!shutdownRequested && networkManager.IsListening && !networkManager.ShutdownInProgress)
                {
                    shutdownRequested = true;
                    networkManager.Shutdown();
                }

                return;
            }

            Unsubscribe();
            foreach (ulong clientId in connectedClients)
            {
                ClientLeft?.Invoke(clientId);
            }

            connectedClients.Clear();
            serverStarted = false;
            localClientConnected = false;
            shutdownRequested = false;
            currentSession = null;
            Role = NetworkSessionRole.None;
            SetState(NetworkSessionState.Offline);
        }

        /// <summary>更新会话状态并通知调用方。</summary>
        private void SetState(NetworkSessionState state)
        {
            State = state;
            Changed?.Invoke();
        }

        /// <summary>在场景对象销毁时解除订阅并停止本会话。</summary>
        private void OnDestroy()
        {
            Unsubscribe();
            if (currentSession == this)
            {
                currentSession = null;
                if (networkManager != null && networkManager.IsListening && !networkManager.ShutdownInProgress)
                {
                    networkManager.Shutdown();
                }
            }
        }
    }
}
