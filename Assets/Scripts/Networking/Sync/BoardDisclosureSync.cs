using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using Unity.Netcode;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>维护 NGO 席位路由，转发单局进度、继续请求及棋盘快照与增量。</summary>
    [RequireComponent(typeof(NetworkObject))]
    public sealed class BoardDisclosureSync : NetworkBehaviour
    {
        [SerializeField] private AuctionCollectibleCatalog catalog;
        private readonly Dictionary<ulong, int> seats = new();
        private readonly Queue<(int match, int seat, string text)> skillNotices = new();
        private readonly ulong?[] clients = new ulong?[BoardDisclosure.SeatCount];

        /// <summary>指示服务端网络对象是否已生成并可发送定向同步消息。</summary>
        public bool IsServerReady => IsSpawned && IsServer;

        /// <summary>服务端与客户端共用 NGO 服务端时间轴，界面只据此推算倒计时。</summary>
        public double ServerNow => IsSpawned ? NetworkManager.ServerTime.Time : 0;
        public AuctionProgress Progress { get; private set; }
        public int LocalSeat { get; private set; } = -1;
        public event Action<AuctionProgress> ProgressChanged;
        public ClueSheet Clues { get; private set; }
        public event Action<int, int, int> BuyRequested;
        public event Action<int, int, int, long> RareBidRequested;
        public event Action<int> RareBidAnnounced;
        public event Action FinalBidAnnounced;
        public event Action<int, int, long> FinalBidRequested;
        public event Action<int, int> ContinueRequested;
        public event Action<int, int> RushRequested;
        public event Action<int, double> SeatLeft;
        public event Action<int> SeatBound;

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
            SeatBound?.Invoke(seat);
            SeatResyncRequested?.Invoke(seat);
            return true;
        }

        /// <summary>连接离开时释放连接与席位映射，保留本局在服务端流程中的席位状态。</summary>
        private void Unbind(ulong clientId)
        {
            if (!seats.TryGetValue(clientId, out int seat)) return;
            clients[seat] = null;
            seats.Remove(clientId);
            SeatLeft?.Invoke(seat, ServerNow);
        }

        /// <summary>仅向已绑定的连接发送阶段快照和本地席号，补同步沿用同一条路径。</summary>
        public void SendProgress(int seat, AuctionProgress progress, ClueSheet sheet)
        {
            if (!IsServerReady || seat < 0 || seat >= clients.Length) return;
            if (clients[seat] is ulong id)
                SendProgressRpc(seat, progress.Sequence, progress.Round, progress.Phase, progress.Deadline,
                    progress.ActiveSeats, progress.ReadySeats, progress.NextPhase, progress.TransitionDuration, JsonUtility.ToJson(sheet),
                    RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>缓存最新阶段，允许后绑定的界面立即恢复状态。</summary>
        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void SendProgressRpc(int seat, int sequence, int round, AuctionPhase phase, double deadline,
            int active, int ready, AuctionPhase nextPhase, float transitionDuration, string clues, RpcParams rpcParams = default)
        {
            Clues = JsonUtility.FromJson<ClueSheet>(clues);
            LocalSeat = seat;
            Progress = new AuctionProgress(sequence, round, phase, deadline, active, ready, nextPhase, transitionDuration);
            ProgressChanged?.Invoke(Progress);
        }

        /// <summary>技能提示只发给所属连接。使用独立可靠消息，补同步不会重放。</summary>
        internal void SendSkillNotice(int seat, string text)
        {
            if (!IsServerReady || seat < 0 || seat >= clients.Length || string.IsNullOrEmpty(text)) return;
            if (clients[seat] is ulong id)
                SendSkillNoticeRpc(seat, text, RpcTarget.Single(id, RpcTargetUse.Temp));
        }

        /// <summary>本席快照先于提示到达。界面还未完成装配时先入队，主机同样校验席号。</summary>
        [Rpc(SendTo.SpecifiedInParams, InvokePermission = RpcInvokePermission.Server)]
        private void SendSkillNoticeRpc(int seat, string text, RpcParams rpcParams = default)
        {
            if (seat == LocalSeat && View != null) skillNotices.Enqueue((View.RoundId, seat, text));
        }

        /// <summary>仅消费一次属于当前局、本地席位的提示。</summary>
        internal bool TryTakeSkillNotice(out string text)
        {
            while (skillNotices.Count > 0)
            {
                var notice = skillNotices.Dequeue();
                if (notice.seat != LocalSeat || notice.match != View?.RoundId) continue;
                text = notice.text;
                return true;
            }
            text = null;
            return false;
        }

        /// <summary>提交玩家确认的确切金额，并发时不自动追价。</summary>
        public void RequestFinalBid(int sequence, long amount)
        {
            if (IsSpawned && IsClient) RequestFinalBidRpc(sequence, amount);
        }

        /// <summary>从连接映射解析席位，不接受客户端指定的席号和时间。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestFinalBidRpc(int sequence, long amount, RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                FinalBidRequested?.Invoke(seat, sequence, amount);
        }

        /// <summary>服务端为每笔有效的最终报价单独发送一次提示。</summary>
        internal void BroadcastFinalBid()
        {
            if (IsServerReady) AnnounceFinalBidRpc();
        }

        /// <summary>主机与客户端共用最终拍卖出价提示，包含出价者本人。</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void AnnounceFinalBidRpc() => FinalBidAnnounced?.Invoke();

        /// <summary>服务端单独广播有效出价，不依赖报价快照，避免立即结拍漏播或重连重播。</summary>
        internal void BroadcastRareBid(int index)
        {
            if (IsServerReady) AnnounceRareBidRpc(index);
        }

        /// <summary>主机和客户端通过同一入口接收出价提示。</summary>
        [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
        private void AnnounceRareBidRpc(int index) => RareBidAnnounced?.Invoke(index);

        /// <summary>按玩家所见价格申请报价或放弃本轮。</summary>
        public void RequestRareBid(int sequence, int index, long amount)
        {
            if (IsSpawned && IsClient) RequestRareBidRpc(sequence, index, amount);
        }

        /// <summary>由发件连接确定席位，服务端统一验证拍品及金额。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestRareBidRpc(int sequence, int index, long amount, RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                RareBidRequested?.Invoke(seat, sequence, index, amount);
        }

        /// <summary>购买请求只携带当前阶段序号和候选下标。</summary>
        public void RequestBuy(int sequence, int index)
        {
            if (IsSpawned && IsClient) RequestBuyRpc(sequence, index);
        }

        /// <summary>以发件连接确定购买席位，客户端不能指定价格或线索内容。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestBuyRpc(int sequence, int index, RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                BuyRequested?.Invoke(seat, sequence, index);
        }

        /// <summary>提交界面所显示的阶段序号，不允许客户端指定席位。</summary>
        public void RequestContinue(int sequence)
        {
            if (IsSpawned && IsClient) RequestContinueRpc(sequence);
        }

        /// <summary>用发送连接解析席号，由服务端流程判断能否继续。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestContinueRpc(int sequence, RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                ContinueRequested?.Invoke(seat, sequence);
        }

        /// <summary>向服务端发起当前阶段的抢拍申请，由服务端仲裁唯一归属。</summary>
        public void RequestRush(int sequence)
        {
            if (IsSpawned && IsClient) RequestRushRpc(sequence);
        }

        /// <summary>用发送连接解析发起席位，拒绝客户端伪造席号或费用。</summary>
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        private void RequestRushRpc(int sequence, RpcParams rpcParams = default)
        {
            if (seats.TryGetValue(rpcParams.Receive.SenderClientId, out int seat))
                RushRequested?.Invoke(seat, sequence);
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

            skillNotices.Clear();
            seats.Clear();
            Array.Clear(clients, 0, clients.Length);
            LocalSeat = -1;
            Clues = null;
            Progress = default;
            ProgressChanged?.Invoke(Progress);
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
