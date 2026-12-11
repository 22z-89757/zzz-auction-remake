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

        private IBoardGenerator boardGenerator;
        private bool syncSubscribed;

        /// <summary>获取当前已装配的服务端棋盘与线索流程；停服或未装配时为空。</summary>
        public AuctionFlow ServerFlow { get; private set; }

        /// <summary>获取当前绑定的 NGO 棋盘同步组件。</summary>
        public BoardDisclosureSync DisclosureSync => disclosureSync;

        /// <summary>获取当前绑定的主棋盘 UI 面板。</summary>
        public AuctionBoardPanel BoardPanel => boardPanel;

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

        /// <summary>在代码或测试中设置藏品目录；用于动态创建装配根时替代 Inspector 序列化引用。</summary>
        public void SetCatalog(AuctionCollectibleCatalog collectibleCatalog)
        {
            catalog = collectibleCatalog;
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

        /// <summary>在服务端就绪时组合生成策略与 AuctionFlow，并将三条同步事件与 BoardDisclosureSync 接通。</summary>
        public AuctionFlow AssembleServer()
        {
            if (disclosureSync == null)
                throw new InvalidOperationException("尚未绑定 BoardDisclosureSync，无法装配服务端流程。");

            AuctionCollectibleCatalog activeCatalog = catalog != null ? catalog : disclosureSync.Catalog;
            if (activeCatalog == null)
                throw new InvalidOperationException("尚未配置 AuctionCollectibleCatalog，无法装配服务端流程。");

            TeardownServer();

            // 仅由唯一装配根决定默认具体实现，AuctionFlow 源码只感知 IBoardGenerator 接口。
            IBoardGenerator activeGenerator = boardGenerator ?? new GaplessBoardGenerator();
            ServerFlow = new AuctionFlow(activeCatalog, new System.Random(), activeGenerator);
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
                ServerFlow.SnapshotReady -= disclosureSync.SendSnapshot;
                ServerFlow.DeltaReady -= disclosureSync.SendDelta;
                disclosureSync.SeatResyncRequested -= ServerFlow.ResyncSeat;
            }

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
