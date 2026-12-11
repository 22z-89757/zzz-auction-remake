using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using Unity.Netcode;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>纯 NGO 棋盘同步桥接组件：维护席位连接映射、转发快照与增量 RPC，并在接收端更新本地棋盘视图。</summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class BoardDisclosureSync : NetworkBehaviour
    {
        [SerializeField] private AuctionCollectibleCatalog catalog;
        private readonly Dictionary<ulong, int> seats = new();
        private readonly ulong?[] clients = new ulong?[BoardDisclosure.SeatCount];

        /// <summary>指示服务端网络对象是否已生成并可发送定向同步消息。</summary>
        public bool IsServerReady => IsSpawned && IsServer;

        /// <summary>获取本地客户端用于解释静态属性的藏品目录。</summary>
        public AuctionCollectibleCatalog Catalog => catalog;

        /// <summary>本地客户端缓存的棋盘可见视图。</summary>
        public BoardView View { get; private set; }

        /// <summary>本地客户端缓存的棋盘可见视图就绪后触发，供装配根绑定棋盘界面。</summary>
        public event Action<BoardView> ViewReady;

        /// <summary>网络对象销毁并清空本地视图后触发，供装配根解绑并重置棋盘界面。</summary>
        public event Action<BoardView> ViewReleased;

        /// <summary>服务端网络对象就绪后触发，供场景装配根挂载服务端业务流程。</summary>
        public event Action ServerReady;

        /// <summary>服务端网络对象销毁前触发，供场景装配根解绑服务端业务流程。</summary>
        public event Action ServerStopped;

        /// <summary>新席位绑定成功或已绑定客户端请求恢复快照时触发，参数为目标席位索引。</summary>
        public event Action<int> SeatResyncRequested;

        /// <summary>在网络对象就绪后建立本地视图并通知界面绑定，并在服务端注册断连监听后通知装配根。</summary>
        public override void OnNetworkSpawn()
        {
            View = new BoardView(catalog);
            View.SnapshotNeeded += RequestSnapshot;
            // 主机本地客户端与纯远程客户端共用同一视图就绪通知路径。
            ViewReady?.Invoke(View);
            if (!IsServer) return;
            NetworkManager.OnClientDisconnectCallback += Unbind;
            ServerReady?.Invoke();
        }

        /// <summary>由服务端上层授权绑定；新连接绑定成功后触发补同步事件以取得本席快照。</summary>
        public bool BindSeat(ulong clientId, int seat)
        {
            if (!IsServerReady || seat < 0 || seat >= clients.Length ||
                !NetworkManager.ConnectedClients.ContainsKey(clientId)) return false;
            if (seats.TryGetValue(clientId, out int bound)) return bound == seat;
            if (clients[seat].HasValue) return false;
            clients[seat] = clientId;
            seats.Add(clientId, seat);
            SeatResyncRequested?.Invoke(seat);
            return true;
        }

        /// <summary>连接离开时释放连接与席位映射，保留本局在服务端流程中的席位状态。</summary>
        private void Unbind(ulong clientId)
        {
            if (!seats.TryGetValue(clientId, out int seat)) return;
            clients[seat] = null;
            seats.Remove(clientId);
        }

        /// <summary>把开局或恢复快照定向发送到对应席位当前已绑定的唯一连接。</summary>
        public void SendSnapshot(int seat, BoardSnapshot snapshot)
        {
            if (!IsServerReady || seat < 0 || seat >= clients.Length) return;
            if (clients[seat] is ulong id)
                SendBoardSnapshotRpc(BoardWire.Encode(snapshot), RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>把本次线索揭示变化定向发送给对应席位。</summary>
        public void SendDelta(int seat, BoardDelta delta)
        {
            if (!IsServerReady || seat < 0 || seat >= clients.Length) return;
            if (clients[seat] is ulong id)
                SendBoardDeltaRpc(BoardWire.Encode(delta), RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>应用服务端定向发送的完整视图。</summary>
        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void SendBoardSnapshotRpc(byte[] bytes, RpcParams rpcParams = default) =>
            View.ApplySnapshot(BoardWire.ReadSnapshot(bytes));

        /// <summary>应用服务端定向发送的一次变化。</summary>
        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void SendBoardDeltaRpc(byte[] bytes, RpcParams rpcParams = default) =>
            View.ApplyDelta(BoardWire.ReadDelta(bytes));

        /// <summary>客户端向服务端请求当前席位的恢复快照。</summary>
        public void RequestSnapshot()
        {
            if (IsSpawned && IsClient) RequestBoardSnapshotRpc();
        }

        /// <summary>根据发起请求的连接查找已绑定席位，并通过事件通知外部服务端流程回发快照。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestBoardSnapshotRpc(RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                SeatResyncRequested?.Invoke(seat);
        }

        /// <summary>解除会话订阅和连接映射，通知装配根停服清理并清空本地玩家缓存。</summary>
        public override void OnNetworkDespawn()
        {
            if (IsServer)
            {
                if (NetworkManager != null)
                    NetworkManager.OnClientDisconnectCallback -= Unbind;
                ServerStopped?.Invoke();
            }

            seats.Clear();
            Array.Clear(clients, 0, clients.Length);
            if (View != null)
            {
                BoardView releasedView = View;
                releasedView.SnapshotNeeded -= RequestSnapshot;
                releasedView.Clear();
                View = null;
                ViewReleased?.Invoke(releasedView);
            }
        }
    }
}
