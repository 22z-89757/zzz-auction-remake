using AuctionRemake.Networking;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AuctionRemake.Gameplay
{
    /// <summary>常驻大厅，管理单局场景的加载、返回及断线清理。</summary>
    public sealed class AuctionBoardSceneFlow : MonoBehaviour
    {
        public const string SceneName = "AuctionBoardScene";

        [SerializeField] private NetworkSession session;
        [SerializeField] private GameObject lobby;
        [SerializeField] private GameObject startUI;
        [SerializeField] private GameObject characterSelection;
        [SerializeField] private GameObject tutorial;
        [SerializeField] private GameObject catalog;
        [SerializeField] private Button startButton;

        private NetworkSceneManager networkScenes;
        [SerializeField] private AuctionRoom room;
        [SerializeField] private Text startLabel;
        private AuctionMatchBootstrap match;
        private int seed;

        /// <summary>联机时等待服务端收到场景完成通知，避免提前发放棋盘快照。</summary>
        public bool IsTransitioning { get; private set; }

        /// <summary>监听本地场景变化，同时覆盖主机操作和客户端被动同步。</summary>
        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            session.Changed += OnSessionChanged;
            room.Changed += RefreshStartButton;
            startButton.onClick.AddListener(EnterBoard);
            OnSessionChanged();
        }

        /// <summary>解除全局场景事件及当前会话的监听。</summary>
        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            session.Changed -= OnSessionChanged;
            room.Changed -= RefreshStartButton;
            startButton.onClick.RemoveListener(EnterBoard);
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
            }
        }

        /// <summary>从选场次大厅断开当前房间会话并返回开始主界面。</summary>
        public void ReturnToStart()
        {
            if (IsTransitioning) return;

            if (session.State != NetworkSessionState.Offline)
                session.Stop();
            else
                ShowLobby(false);
        }

        /// <summary>在主机就绪时监听场景同步，关闭会话后清理 NGO 留在本地的棋盘。</summary>
        private void OnSessionChanged()
        {
            if (session.State == NetworkSessionState.Active && session.Role != NetworkSessionRole.Client && networkScenes == null)
            {
                networkScenes = session.GetComponent<NetworkManager>().SceneManager;
                networkScenes.OnSceneEvent += OnNetworkSceneEvent;
            }
            else if (session.State == NetworkSessionState.Offline)
            {
                DetachNetworkScenes();
                SetTransitioning(false);
                UnloadLocalBoard(SceneManager.GetSceneByName(SceneName));
            }

            if (session.State == NetworkSessionState.Active && startUI.activeSelf)
                ShowLobby(true);
            else if (session.State == NetworkSessionState.Offline)
                ShowLobby(false);
            RefreshStartButton();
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
                SetTransitioning(false);
                if (sceneEvent.ClientsThatTimedOut.Count > 0 || match == null || match.ServerFlow == null)
                {
                    Debug.LogWarning("棋盘未完成同步，返回房间。");
                    Invoke(nameof(ReturnToLobby), 0f);
                    return;
                }

                room.BindSeats(match.DisclosureSync);
                match.ServerFlow.StartRound(new BoardGenerationRequest(12, 10, 101, seed));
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
                if (root.TryGetComponent(out AuctionMatchBootstrap bootstrap)) match = bootstrap;
                if (root.TryGetComponent(out AuctionBoardNavigation navigation))
                    navigation.Bind(ReturnToLobby, tutorial, catalog);
            }

            characterSelection.SetActive(false);
            ShowLobby(false);
        }

        /// <summary>本地场景卸载后恢复大厅，服务端另等网络卸载完成。</summary>
        private void OnSceneUnloaded(Scene scene)
        {
            if (scene.name != SceneName) return;
            match = null;
            ShowLobby(true);
            if (networkScenes == null) SetTransitioning(false);
        }

        /// <summary>离线或断开连接后直接卸载本地场景。</summary>
        private void UnloadLocalBoard(Scene scene)
        {
            if (!scene.isLoaded) return;
            SetTransitioning(true);
            SceneManager.UnloadSceneAsync(scene);
        }

        /// <summary>切换大厅可见性并收起上一界面打开的共用弹窗。</summary>
        private void ShowLobby(bool visible)
        {
            tutorial.SetActive(false);
            catalog.SetActive(false);
            bool offline = session.State == NetworkSessionState.Offline;
            startUI.SetActive(offline);
            lobby.SetActive(visible && !offline);
            if (offline) characterSelection.SetActive(false);
        }

        /// <summary>更新场景切换状态和开始按钮。</summary>
        private void SetTransitioning(bool value)
        {
            IsTransitioning = value;
            RefreshStartButton();
        }

        /// <summary>客户端在大厅等待主机开局，加载期间防止重复点击。</summary>
        private void RefreshStartButton()
        {
            bool offline = session.State == NetworkSessionState.Offline;
            startButton.interactable = !IsTransitioning && (offline ||
                (session.State == NetworkSessionState.Active && room.CanStart));
            startLabel.text = IsTransitioning ? "正在切换场景" :
                offline ? "开始游戏" :
                session.Role == NetworkSessionRole.Client ? "等待房主开始" :
                room.CanStart ? $"开始游戏  {room.Count}/4" : "等待连接";
        }
    }
}
