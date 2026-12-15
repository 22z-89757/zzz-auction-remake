using System;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using UnityEngine;

namespace AuctionRemake.Gameplay
{
    /// <summary>
    /// 单局场景唯一的纯装配根（Composition Root）。
    /// 负责在服务端就绪时组合棋盘生成策略、构造 AuctionFlow 并与 BoardDisclosureSync 完成事件接线与停服清理，
    /// 同时在本地客户端视图就绪时将其绑定至主棋盘界面。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AuctionMatchBootstrap : MonoBehaviour
    {
        [SerializeField] private BoardDisclosureSync disclosureSync;
        [SerializeField] private AuctionCollectibleCatalog catalog;
        [SerializeField] private AuctionBoardPanel boardPanel;
        [SerializeField] private MatchUIManager matchUI;
        [SerializeField] private AuctionClueCatalog clueCatalog;
        [SerializeField] private ClueDrawSettings clueDrawSettings;
        [SerializeField] private CharacterSkillDefinition[] characterSkills;
        [SerializeField] private AuctionPhaseSettings phaseSettings;

        private IBoardGenerator boardGenerator;
        private IBoardValueEstimator valueEstimator;
        private bool syncSubscribed;

        /// <summary>获取当前已装配的服务端棋盘与线索流程；停服或未装配时为空。</summary>
        public AuctionFlow ServerFlow { get; private set; }

        /// <summary>当前服务端成功开局时的快照，随单局装配一起释放。</summary>
        public AuctionMatchContext Context { get; private set; }

        /// <summary>获取当前绑定的 NGO 棋盘同步组件。</summary>
        public BoardDisclosureSync DisclosureSync => disclosureSync;

        /// <summary>获取当前绑定的主棋盘 UI 面板。</summary>
        public AuctionBoardPanel BoardPanel => boardPanel;

        /// <summary>获取当前单局使用的棋盘估值器；未装配或未注入时为空。</summary>
        public IBoardValueEstimator ValueEstimator => valueEstimator;

        /// <summary>主机与客户端在本地场景加载后接入共享界面，独立于服务端开局时机。</summary>
        internal void BindUI(GameUIManager gameUI)
        {
            matchUI.Initialize(gameUI, boardPanel, disclosureSync, ResolveValueEstimator());
        }

        /// <summary>全员加载后先建立席位路由，再由服务端流程生成棋盘并推送首批快照。</summary>
        public void Initialize(AuctionMatchContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (ServerFlow == null || disclosureSync == null || !disclosureSync.IsServerReady)
                throw new InvalidOperationException("单局服务端尚未就绪。");
            if (Context != null)
                throw new InvalidOperationException("本局已经初始化。");

            int activeSeats = 0;
            for (int seat = 0; seat < context.Seats.Count; seat++)
            {
                if (!(context.Seats[seat] is ulong id)) continue;
                if (!disclosureSync.BindSeat(id, seat))
                    throw new InvalidOperationException($"席位 {seat + 1} 绑定失败。");
                activeSeats |= 1 << seat;
            }

            ServerFlow.SetPlayers(context.Names, context.Characters);
            ServerFlow.StartMatch(context.BoardRequest, activeSeats, disclosureSync.ServerNow, context.Balances, context.HallIndex);
            Context = context;
        }

        /// <summary>为已开局的服务端流程提供网络时间，客户端不推进阶段。</summary>
        private void Update()
        {
            if (Context != null && disclosureSync.IsServerReady)
                ServerFlow.Tick(disclosureSync.ServerNow);
        }

        /// <summary>将当前阶段和对应席位的线索、资金一起发送。</summary>
        private void SendProgress(int seat, AuctionProgress progress)
        {
            disclosureSync.SendProgress(seat, progress, ServerFlow.GetClueSheet(seat));
        }

        /// <summary>拒绝时只回发请求席的最新状态，成功时由流程统一广播。</summary>
        private void HandleFinalBid(int seat, int sequence, long amount)
        {
            if (!ServerFlow.TryFinalBid(seat, sequence, amount, disclosureSync.ServerNow) && Context != null)
                SendProgress(seat, ServerFlow.Progress);
        }

        /// <summary>竞价沿用服务端时钟，过期或冲突时回发当前报价。</summary>
        private void HandleRareBid(int seat, int sequence, int index, long amount)
        {
            if (!ServerFlow.TryRareBid(seat, sequence, index, amount, disclosureSync.ServerNow) && Context != null)
                SendProgress(seat, ServerFlow.Progress);
        }

        /// <summary>用服务端接收时间验证购买请求。</summary>
        private void HandleBuy(int seat, int sequence, int index)
        {
            ServerFlow.TryBuy(seat, sequence, index, disclosureSync.ServerNow);
        }

        /// <summary>将已核实席位的继续请求按服务端接收时间交给单局流程。</summary>
        private void HandleContinue(int seat, int sequence)
        {
            ServerFlow.TryContinue(seat, sequence, disclosureSync.ServerNow);
        }

        /// <summary>处理抢拍申请，失败时回发请求席最新状态以同步按钮与余额。</summary>
        private void HandleRush(int seat, int sequence)
        {
            if (!ServerFlow.TryRush(seat, sequence, disclosureSync.ServerNow) && Context != null)
                SendProgress(seat, ServerFlow.Progress);
        }

        /// <summary>在当前场景中按新种子重开，生成成功后再更新本局的实际占格数和种子。</summary>
        public AuctionBoard RestartRound(int seed)
        {
            if (Context == null)
                throw new InvalidOperationException("本局尚未初始化。");

            BoardGenerationRequest request = Context.BoardRequest.WithSeed(seed);
            AuctionBoard board = ServerFlow.StartMatch(request, ServerFlow.Progress.ActiveSeats, disclosureSync.ServerNow, Context.Balances, Context.HallIndex);
            Context = new AuctionMatchContext(Context.HallIndex, request, Context.Seats, Context.Balances,
                Context.Names, Context.Characters);
            return board;
        }

        /// <summary>设置或替换棋盘生成策略；传入 null 时恢复默认无空洞生成器。若已装配服务端流程则立即重建接线。</summary>
        public void SetBoardGenerator(IBoardGenerator generator)
        {
            boardGenerator = generator;
            if (ServerFlow != null)
            {
                TeardownServer();
                AssembleServer();
            }
        }

        /// <summary>设置或替换棋盘估值策略；传入 null 时恢复默认估值器，并同步通知已绑定的对局界面刷新。</summary>
        public void SetValueEstimator(IBoardValueEstimator estimator)
        {
            valueEstimator = estimator;
            if (matchUI != null)
                matchUI.SetValueEstimator(ResolveValueEstimator());
        }

        /// <summary>按当前藏品目录解析估值器实例；未外部指定时创建默认估值器。</summary>
        private IBoardValueEstimator ResolveValueEstimator()
        {
            if (valueEstimator != null) return valueEstimator;
            AuctionCollectibleCatalog activeCatalog = catalog != null ? catalog
                : disclosureSync != null ? disclosureSync.Catalog : null;
            valueEstimator = new BoardValueEstimator(activeCatalog);
            return valueEstimator;
        }

        /// <summary>在代码或测试中设置藏品目录；用于动态创建装配根时替代 Inspector 序列化引用。</summary>
        public void SetCatalog(AuctionCollectibleCatalog collectibleCatalog)
        {
            catalog = collectibleCatalog;
        }

        /// <summary>供动态创建的装配根在装配前指定阶段时长配置。</summary>
        public void SetPhaseSettings(AuctionPhaseSettings settings)
        {
            phaseSettings = settings;
        }

        /// <summary>绑定或切换主棋盘 UI 面板，并在同步视图已就绪时立即完成视图对接。</summary>
        public void AttachBoardPanel(AuctionBoardPanel panel)
        {
            if (ReferenceEquals(boardPanel, panel))
            {
                if (isActiveAndEnabled && boardPanel != null && disclosureSync != null && disclosureSync.View != null)
                    boardPanel.BindView(disclosureSync.View);
                return;
            }

            if (boardPanel != null)
                boardPanel.UnbindView();

            boardPanel = panel;

            if (isActiveAndEnabled && boardPanel != null && disclosureSync != null && disclosureSync.View != null)
                boardPanel.BindView(disclosureSync.View);
        }

        /// <summary>绑定或切换 NGO 棋盘同步组件，兼容场景预置物体与运行时动态 Spawn 的预制体。</summary>
        public void AttachSync(BoardDisclosureSync sync)
        {
            if (ReferenceEquals(disclosureSync, sync))
            {
                if (isActiveAndEnabled && disclosureSync != null)
                {
                    SubscribeSync();
                    if (disclosureSync.View != null && boardPanel != null)
                        boardPanel.BindView(disclosureSync.View);
                    if (disclosureSync.IsServerReady && ServerFlow == null)
                        AssembleServer();
                }

                return;
            }

            TeardownServer();
            if (boardPanel != null)
                boardPanel.UnbindView();
            UnsubscribeSync();
            disclosureSync = sync;

            if (isActiveAndEnabled && disclosureSync != null)
            {
                SubscribeSync();
                if (disclosureSync.View != null && boardPanel != null)
                    boardPanel.BindView(disclosureSync.View);
                if (disclosureSync.IsServerReady)
                    AssembleServer();
            }
        }

        /// <summary>启用时监听同步组件的服务端与本地视图生命周期；已就绪时立即完成两端装配。</summary>
        private void OnEnable()
        {
            if (disclosureSync == null) return;
            SubscribeSync();
            if (disclosureSync.View != null && boardPanel != null)
                boardPanel.BindView(disclosureSync.View);
            if (disclosureSync.IsServerReady && ServerFlow == null)
                AssembleServer();
        }

        /// <summary>停用时成对反订阅全部事件、解绑棋盘 UI 并释放当前服务端流程。</summary>
        private void OnDisable()
        {
            TeardownServer();
            // 使用 Unity 重载判空避免场景卸载或退出 Play Mode 时访问已被先销毁的 UI 面板。
            if (boardPanel != null)
                boardPanel.UnbindView();
            UnsubscribeSync();
        }

        /// <summary>服务端就绪后接通棋盘、阶段进度及玩家操作。</summary>
        public AuctionFlow AssembleServer()
        {
            if (disclosureSync == null)
                throw new InvalidOperationException("尚未绑定 BoardDisclosureSync，无法装配服务端流程。");

            AuctionCollectibleCatalog activeCatalog = catalog != null ? catalog : disclosureSync.Catalog;
            if (activeCatalog == null)
                throw new InvalidOperationException("尚未配置 AuctionCollectibleCatalog，无法装配服务端流程。");
            if (phaseSettings == null)
                throw new InvalidOperationException("单局装配根缺少阶段时长配置 AuctionPhaseSettings。");

            TeardownServer();

            // 仅由唯一装配根决定默认具体实现，AuctionFlow 源码只感知 IBoardGenerator 接口。
            IBoardGenerator activeGenerator = boardGenerator ?? new GaplessBoardGenerator();
            ServerFlow = new AuctionFlow(activeCatalog, new System.Random(), activeGenerator, phaseSettings, clueCatalog, clueDrawSettings, characterSkills);
            ServerFlow.ProgressReady += SendProgress;
            ServerFlow.SkillNoticeReady += disclosureSync.SendSkillNotice;
            ServerFlow.RareBidAccepted += disclosureSync.BroadcastRareBid;
            ServerFlow.FinalBidAccepted += disclosureSync.BroadcastFinalBid;
            disclosureSync.BuyRequested += HandleBuy;
            disclosureSync.RareBidRequested += HandleRareBid;
            disclosureSync.FinalBidRequested += HandleFinalBid;
            disclosureSync.ContinueRequested += HandleContinue;
            disclosureSync.RushRequested += HandleRush;
            disclosureSync.SeatLeft += ServerFlow.RemoveSeat;
            disclosureSync.SeatBound += ServerFlow.RestoreSeat;
            ServerFlow.SnapshotReady += disclosureSync.SendSnapshot;
            ServerFlow.DeltaReady += disclosureSync.SendDelta;
            disclosureSync.SeatResyncRequested += ServerFlow.ResyncSeat;
            return ServerFlow;
        }

        /// <summary>断开 AuctionFlow 与 BoardDisclosureSync 的事件连线并清空服务端流程引用。</summary>
        public void TeardownServer()
        {
            if (ServerFlow == null) return;

            if (disclosureSync != null)
            {
                ServerFlow.ProgressReady -= SendProgress;
                ServerFlow.SkillNoticeReady -= disclosureSync.SendSkillNotice;
                ServerFlow.RareBidAccepted -= disclosureSync.BroadcastRareBid;
                ServerFlow.FinalBidAccepted -= disclosureSync.BroadcastFinalBid;
                disclosureSync.BuyRequested -= HandleBuy;
                disclosureSync.RareBidRequested -= HandleRareBid;
                disclosureSync.FinalBidRequested -= HandleFinalBid;
                disclosureSync.ContinueRequested -= HandleContinue;
                disclosureSync.RushRequested -= HandleRush;
                disclosureSync.SeatLeft -= ServerFlow.RemoveSeat;
                disclosureSync.SeatBound -= ServerFlow.RestoreSeat;
                ServerFlow.SnapshotReady -= disclosureSync.SendSnapshot;
                ServerFlow.DeltaReady -= disclosureSync.SendDelta;
                disclosureSync.SeatResyncRequested -= ServerFlow.ResyncSeat;
            }

            Context = null;
            ServerFlow = null;
        }

        /// <summary>订阅同步组件的服务端与本地视图生命周期通知。</summary>
        private void SubscribeSync()
        {
            if (syncSubscribed || disclosureSync == null) return;
            disclosureSync.ServerReady += HandleServerReady;
            disclosureSync.ServerStopped += TeardownServer;
            disclosureSync.ViewReady += HandleViewReady;
            disclosureSync.ViewReleased += HandleViewReleased;
            syncSubscribed = true;
        }

        /// <summary>取消同步组件的服务端与本地视图生命周期订阅。</summary>
        private void UnsubscribeSync()
        {
            if (!syncSubscribed) return;
            if (disclosureSync != null)
            {
                disclosureSync.ServerReady -= HandleServerReady;
                disclosureSync.ServerStopped -= TeardownServer;
                disclosureSync.ViewReady -= HandleViewReady;
                disclosureSync.ViewReleased -= HandleViewReleased;
            }

            syncSubscribed = false;
        }

        /// <summary>响应同步组件的服务端就绪事件并执行装配。</summary>
        private void HandleServerReady()
        {
            AssembleServer();
        }

        /// <summary>响应本地客户端视图就绪事件并绑定至主棋盘面板。</summary>
        private void HandleViewReady(BoardView view)
        {
            if (boardPanel != null)
                boardPanel.BindView(view);
        }

        /// <summary>响应本地客户端视图释放事件并解绑主棋盘面板。</summary>
        private void HandleViewReleased(BoardView view)
        {
            if (boardPanel != null)
                boardPanel.UnbindView();
        }
    }
}
