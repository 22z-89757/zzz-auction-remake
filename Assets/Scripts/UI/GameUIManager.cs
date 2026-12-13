using AuctionRemake.Gameplay;
using AuctionRemake.Data;
using AuctionRemake.Networking;
using AuctionRemake.UI.Lobby;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>管理开始页、大厅及跨场景共用弹窗，弹窗仅覆盖当前页面。</summary>
    [DisallowMultipleComponent]
    public sealed class GameUIManager : MonoBehaviour
    {
        [SerializeField] private GameObject startLayout;
        [SerializeField] private GameObject lobby;
        [SerializeField] private CharacterSelectionUIManager characterSelection;
        [SerializeField] private GameObject tutorial;
        [SerializeField] private AuctionCatalogPanel catalog;
        [SerializeField] private Button startButton;
        [SerializeField] private Text startLabel;

        [SerializeField] private Text balanceLabel;
        [SerializeField] private Text winRateLabel;
        [SerializeField] private Text profitLabel;
        [SerializeField] private Text bestLabel;
        private PlayerSaveService saves;
        private NetworkSession session;
        private AuctionRoom room;
        private AuctionBoardSceneFlow sceneFlow;
        private bool inBoardScene;
        internal CharacterSelectionUIManager Characters => characterSelection;

        /// <summary>主场景装配根在界面启用前提供会话、房间和场景入口。</summary>
        internal void Initialize(NetworkSession networkSession, AuctionRoom auctionRoom, AuctionBoardSceneFlow flow, PlayerSaveService saveService)
        {
            saves = saveService;
            session = networkSession;
            room = auctionRoom;
            sceneFlow = flow;
            characterSelection.Initialize();
        }

        /// <summary>接收本地连接和房间变化，并恢复对应页面。</summary>
        private void OnEnable()
        {
            saves.Changed += RefreshStats;
            RefreshStats();
            startButton.onClick.AddListener(sceneFlow.EnterBoard);
            session.Changed += RefreshSession;
            room.Changed += RefreshStartButton;
            RefreshSession();
        }

        /// <summary>停用时解除按钮及网络事件监听。</summary>
        private void OnDisable()
        {
            saves.Changed -= RefreshStats;
            startButton.onClick.RemoveListener(sceneFlow.EnterBoard);
            session.Changed -= RefreshSession;
            room.Changed -= RefreshStartButton;
        }

        /// <summary>大厅只展示客户端存档，得拍率按已完成场次计算。</summary>
        private void RefreshStats()
        {
            var data = saves.Data;
            balanceLabel.text = data.coinBalance.ToString("N0");
            double rate = data.totalMatches == 0 ? 0 : 100d * data.totalWins / data.totalMatches;
            winRateLabel.text = $"{rate:F1}%";
            profitLabel.text = data.totalNetProfit.ToString("N0");
            bestLabel.text = data.bestNetProfit.ToString("N0");
        }

        /// <summary>即使在开始页也提示存档故障，避免误以为进度已写入。</summary>
        private void OnGUI()
        {
            if (string.IsNullOrEmpty(saves?.Notice)) return;
            GUI.Box(new Rect(10, 10, Screen.width - 20, 70), saves.Notice);
        }

        /// <summary>只在棋盘场景实际加载或卸载时切换底层页面。</summary>
        internal void SetBoardVisible(bool visible)
        {
            inBoardScene = visible;
            CloseOverlays();
            RefreshSession();
        }

        /// <summary>连接过程中保留输入框，连接完成后切到大厅，断开后恢复开始菜单。</summary>
        private void RefreshSession()
        {
            if (session.State == NetworkSessionState.Offline)
            {
                CloseOverlays();
                lobby.SetActive(false);
                startLayout.SetActive(true);
            }
            else if (session.State == NetworkSessionState.Active)
            {
                startLayout.SetActive(false);
                lobby.SetActive(!inBoardScene);
            }
            RefreshStartButton();
        }

        /// <summary>按连接角色、房间就绪情况和场景切换进度刷新开局按钮。</summary>
        internal void RefreshStartButton()
        {
            bool active = session.State == NetworkSessionState.Active;
            startButton.interactable = !sceneFlow.IsTransitioning && active && room.CanStart;
            startLabel.text = sceneFlow.IsTransitioning ? "正在切换场景" :
                !active ? "开始游戏" :
                session.Role == NetworkSessionRole.Client ? "等待房主开始" :
                room.CanStart ? $"开始游戏  {room.Count}/4" : "等待连接";
        }

        /// <summary>打开大厅角色选择。</summary>
        public void OpenCharacters() => characterSelection.Open();

        /// <summary>关闭角色选择。</summary>
        public void CloseCharacters() => characterSelection.gameObject.SetActive(false);

        /// <summary>从大厅或拍卖界面打开玩法说明。</summary>
        public void OpenTutorial() => tutorial.SetActive(true);

        /// <summary>关闭玩法说明并回到原页面。</summary>
        public void CloseTutorial() => tutorial.SetActive(false);

        /// <summary>从普通入口打开无筛选条件的共享图鉴。</summary>
        public void OpenCatalog() => OpenCatalog(default);

        /// <summary>按玩家已知信息打开候选列表，保留底层的拍卖进度。</summary>
        public void OpenCatalog(AuctionCatalogSearch search) => catalog.Open(search);

        /// <summary>收起图鉴及其筛选面板。</summary>
        public void CloseCatalog() => catalog.gameObject.SetActive(false);

        /// <summary>切换场景或断线时清理可能仍打开的弹窗。</summary>
        private void CloseOverlays()
        {
            CloseCharacters();
            CloseTutorial();
            CloseCatalog();
        }
    }
}
