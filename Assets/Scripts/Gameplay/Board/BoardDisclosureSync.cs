using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using Unity.Netcode;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>将服务端棋盘快照和增量发给对应席位的连接，并在接收端更新本地棋盘视图。</summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class BoardDisclosureSync : NetworkBehaviour
    {
        [SerializeField] private AuctionCollectibleCatalog catalog;
        private readonly Dictionary<ulong, int> seats = new();
        private readonly ulong?[] clients = new ulong?[BoardDisclosure.SeatCount];
        public AuctionFlow ServerFlow { get; private set; }
        public BoardView View { get; private set; }

        /// <summary>在网络对象就绪后建立本地视图和服务端事件路由。</summary>
        public override void OnNetworkSpawn()
        {
            View = new BoardView(catalog);
            View.SnapshotNeeded += RequestSnapshot;
            if (!IsServer) return;
            ServerFlow = new AuctionFlow(catalog, new System.Random());
            ServerFlow.SnapshotReady += SendSnapshot;
            ServerFlow.DeltaReady += SendDelta;
            NetworkManager.OnClientDisconnectCallback += Unbind;
        }

        /// <summary>由服务端上层授权绑定；新连接只有绑定成功后才可取得本席快照。</summary>
        public bool BindSeat(ulong clientId, int seat)
        {
            if (!IsSpawned || !IsServer || seat < 0 || seat >= clients.Length ||
                !NetworkManager.ConnectedClients.ContainsKey(clientId)) return false;
            if (seats.TryGetValue(clientId, out int bound)) return bound == seat;
            if (clients[seat].HasValue) return false;
            clients[seat] = clientId;
            seats.Add(clientId, seat);
            ServerFlow.ResyncSeat(seat);
            return true;
        }

        /// <summary>连接离开时释放映射，保留本局席位记录。</summary>
        private void Unbind(ulong clientId)
        {
            if (!seats.TryGetValue(clientId, out int seat)) return;
            clients[seat] = null;
            seats.Remove(clientId);
        }

        /// <summary>把开局或恢复快照发送到已绑定的唯一连接。</summary>
        private void SendSnapshot(int seat, BoardSnapshot snapshot)
        {
            if (clients[seat] is ulong id)
                SendBoardSnapshotRpc(BoardWire.Encode(snapshot), RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>把本次变化发送给对应席位。</summary>
        private void SendDelta(int seat, BoardDelta delta)
        {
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

        /// <summary>客户端请求当前席位的恢复快照。</summary>
        public void RequestSnapshot()
        {
            if (IsSpawned && IsClient) RequestBoardSnapshotRpc();
        }

        /// <summary>根据发起请求的连接查找已绑定席位，并向该连接回发本席的恢复快照。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestBoardSnapshotRpc(RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat)) ServerFlow.ResyncSeat(seat);
        }

        /// <summary>解除会话订阅和连接映射，清空本地玩家缓存。</summary>
        public override void OnNetworkDespawn()
        {
            if (ServerFlow != null)
            {
                NetworkManager.OnClientDisconnectCallback -= Unbind;
                ServerFlow.SnapshotReady -= SendSnapshot;
                ServerFlow.DeltaReady -= SendDelta;
                ServerFlow = null;
            }
            seats.Clear();
            Array.Clear(clients, 0, clients.Length);
            View.SnapshotNeeded -= RequestSnapshot;
            View.Clear();
        }
    }
}
