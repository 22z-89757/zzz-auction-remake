using System;
using AuctionRemake.Networking;
using AuctionRemake.UI;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AuctionRemake.Gameplay
{
    /// <summary>常驻大厅，管理单局场景的加载、返回及断线清理。</summary>
    public sealed class AuctionBoardSceneFlow : MonoBehaviour
    {
        public const string SceneName = "AuctionBoardScene";

        private GameUIManager gameUI;
        private NetworkSession session;
        private AuctionRoom room;
        private Func<int, AuctionMatchContext> createMatchContext;
        private NetworkSceneManager networkScenes;
        private AuctionMatchBootstrap match;
        private int seed;
        private PlayerSaveService saves;
        private int savedSequence;

        /// <summary>联机时等待服务端收到场景完成通知，避免提前发放棋盘快照。</summary>
        public bool IsTransitioning { get; private set; }

        /// <summary>主场景装配根在首次启用前提供会话、房间和开局快照的创建入口。</summary>
        internal void Initialize(NetworkSession networkSession, AuctionRoom auctionRoom,
            Func<int, AuctionMatchContext> contextFactory, GameUIManager ui, PlayerSaveService saveService)
        {
            saves = saveService;
            gameUI = ui;
            session = networkSession;
            room = auctionRoom;
            createMatchContext = contextFactory;
        }

        /// <summary>监听本地场景变化，同时覆盖主机操作和客户端被动同步。</summary>
        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            session.Changed += OnSessionChanged;
            OnSessionChanged();
        }

        /// <summary>解除全局场景事件及当前会话的监听。</summary>
        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            session.Changed -= OnSessionChanged;
            DetachNetworkScenes();
        }

        /// <summary>由当前房主发起开局。</summary>
        public void EnterBoard() => EnterBoardWithSeed(UnityEngine.Random.Range(0, int.MaxValue));

        /// <summary>锁定场次，等网络场景同步完成后按种子开局。</summary>
        public void EnterBoardWithSeed(int roundSeed)
        {
            if (IsTransitioning || SceneManager.GetSceneByName(SceneName).IsValid()) return;

            if (session.State != NetworkSessionState.Active || networkScenes == null || !room.CanStart) return;

            seed = roundSeed;
            room.SetInMatch(true);
            BeginNetworkTransition(networkScenes.LoadScene(SceneName, LoadSceneMode.Additive));
            if (!IsTransitioning) room.SetInMatch(false);
        }

        /// <summary>主机带全员返回大厅并保留房间，单独离开的客户端只结束自己的连接。</summary>
        public void ReturnToLobby()
        {
            Scene board = SceneManager.GetSceneByName(SceneName);
            if (IsTransitioning || !board.isLoaded) return;

            if (session.State == NetworkSessionState.Offline)
            {
                UnloadLocalBoard(board);
            }
            else if (session.Role == NetworkSessionRole.Client)
            {
                session.Stop();
            }
            else if (session.State == NetworkSessionState.Active && networkScenes != null)
            {
                BeginNetworkTransition(networkScenes.UnloadScene(board));
                if (IsTransitioning) room.AllowNextMatchSelection();
            }
        }

        /// <summary>从选场次大厅断开当前房间会话并返回开始主界面。</summary>
        public void ReturnToStart()
        {
            if (IsTransitioning) return;

            if (session.State != NetworkSessionState.Offline)
                session.Stop();
        }

        /// <summary>在主机就绪时监听场景同步，关闭会话后清理 NGO 留在本地的棋盘。</summary>
        private void OnSessionChanged()
        {
            if (session.State == NetworkSessionState.Active && session.Role != NetworkSessionRole.Client && networkScenes == null)
            {
                networkScenes = session.Manager.SceneManager;
                networkScenes.OnSceneEvent += OnNetworkSceneEvent;
            }
            else if (session.State == NetworkSessionState.Offline)
            {
                DetachNetworkScenes();
                SetTransitioning(false);
                UnloadLocalBoard(SceneManager.GetSceneByName(SceneName));
            }

        }

        /// <summary>停止监听旧房间，下一次建房时重新获取 NGO 场景管理器。</summary>
        private void DetachNetworkScenes()
        {
            if (networkScenes == null) return;
            networkScenes.OnSceneEvent -= OnNetworkSceneEvent;
            networkScenes = null;
        }

        /// <summary>仅在 NGO 接受请求后锁定入口，失败时保留原界面以便重试。</summary>
        private void BeginNetworkTransition(SceneEventProgressStatus status)
        {
            if (status == SceneEventProgressStatus.Started)
                SetTransitioning(true);
            else
                Debug.LogWarning($"棋盘场景切换失败：{status}");
        }

        /// <summary>等待全员完成加载或卸载后再允许下一次操作。</summary>
        private void OnNetworkSceneEvent(SceneEvent sceneEvent)
        {
            if (sceneEvent.SceneName != SceneName) return;
            if (sceneEvent.SceneEventType == SceneEventType.LoadEventCompleted)
            {
                try
                {
                    if (sceneEvent.ClientsThatTimedOut.Count > 0 || match == null)
                        throw new InvalidOperationException("棋盘未完成同步或缺少单局装配根。");

                    match.Initialize(createMatchContext(seed));
                }
                catch (Exception exception)
                {
                    Debug.LogWarning($"开局失败，返回房间。{exception.Message}");
                    // NGO 场景回调中不能立即发起另一次场景切换。
                    Invoke(nameof(ReturnToLobby), 0f);
                }
                SetTransitioning(false);
            }
            else if (sceneEvent.SceneEventType == SceneEventType.UnloadEventCompleted)
            {
                room.SetInMatch(false);
                SetTransitioning(false);
            }
        }

        /// <summary>棋盘到达本地后连接共用弹窗与返回按钮，断线后才完成的加载直接回收。</summary>
        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (scene.name != SceneName) return;
            if (session.State == NetworkSessionState.Offline)
            {
                UnloadLocalBoard(scene);
                return;
            }

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                gameUI.BindButtonClickSounds(root);
                if (!root.TryGetComponent(out AuctionMatchBootstrap bootstrap)) continue;
                match = bootstrap;
                savedSequence = -1;
                match.DisclosureSync.ProgressChanged += RecordSettlement;
                match.BindUI(gameUI, ReturnToLobby);
                RecordSettlement(match.DisclosureSync.Progress);
            }

            gameUI.SetBoardVisible(true);
        }

        /// <summary>同一场景中的阶段序号单调递增，补发结算快照不能重复记账。</summary>
        private void RecordSettlement(AuctionProgress progress)
        {
            if (progress.Phase != AuctionPhase.Settlement || progress.Sequence <= savedSequence) return;
            var result = match.DisclosureSync.Clues;
            if (result == null || !result.completed) return;
            savedSequence = progress.Sequence;
            if (match.ServerFlow != null)
            {
                for (int seat = 0; seat < AuctionMatchContext.SeatCount; seat++)
                {
                    ulong id = room.Member(seat);
                    if (id != AuctionRoom.Empty) room.SetBalance(id, match.ServerFlow.GetClueSheet(seat).balance);
                }
            }
            saves.RecordMatch(result.balance, result.netProfit, result.won);
        }

        /// <summary>本地场景卸载后恢复大厅，服务端另等网络卸载完成。</summary>
        private void OnSceneUnloaded(Scene scene)
        {
            if (scene.name != SceneName) return;
            if (match != null) match.DisclosureSync.ProgressChanged -= RecordSettlement;
            match = null;
            gameUI.SetBoardVisible(false);
            if (networkScenes == null) SetTransitioning(false);
        }

        /// <summary>离线或断开连接后直接卸载本地场景。</summary>
        private void UnloadLocalBoard(Scene scene)
        {
            if (!scene.isLoaded) return;
            SetTransitioning(true);
            SceneManager.UnloadSceneAsync(scene);
        }

        /// <summary>更新场景切换状态和开始按钮。</summary>
        private void SetTransitioning(bool value)
        {
            IsTransitioning = value;
            gameUI.RefreshStartButton();
        }
    }
}
