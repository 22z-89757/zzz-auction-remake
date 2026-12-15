using AuctionRemake.Gameplay;
using AuctionRemake.Data;
using AuctionRemake.Networking;
using AuctionRemake.UI.Effects;
using AuctionRemake.UI.Lobby;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>管理开始页、大厅及跨场景共用弹窗，弹窗仅覆盖当前页面。</summary>
    [DisallowMultipleComponent]
    public sealed class GameUIManager : MonoBehaviour
    {
        [SerializeField] private audiokit.AudioManager audioManager;
        [SerializeField] private AuctionAudioCatalog audioCatalog;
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
        private AuctionLobbyVisualController lobbyController;
        private bool inBoardScene;
        internal CharacterSelectionUIManager Characters => characterSelection;

        /// <summary>通过主场景共用音效通道播放指定片段，由 AudioManager 合并极短时间内的重复触发。</summary>
        private void PlaySound(AudioClip clip, float volume, float minInterval)
        {
            if (audioManager != null && clip != null)
                audioManager.PlaySound(clip, volume: volume, minInterval: minInterval);
        }

        /// <summary>仅当本地技能提示实际显示时播放短音。</summary>
        internal void PlaySkill()
        {
            if (audioCatalog != null) PlaySound(audioCatalog.Skill, audioCatalog.SkillVolume, 0.12f);
        }

        /// <summary>播放大厅场次卡片的指针移入悬停提示音。</summary>
        internal void PlayHallHover()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.HallHover, audioCatalog.HallHoverVolume, 0.05f);
        }

        /// <summary>播放常规按钮点击音。</summary>
        internal void PlayButtonClick()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.ButtonClick, audioCatalog.ButtonClickVolume, 0.04f);
        }

        /// <summary>播放不可点击按钮或锁定场次卡片的 Nope 提示音。</summary>
        internal void PlayNope()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.Nope, audioCatalog.NopeVolume, 0.08f);
        }

        /// <summary>按三条线索的排列顺序提高音高，连续有效报价各播放一次。</summary>
        internal void PlayRareClueBid(int index)
        {
            if (audioManager == null || audioCatalog == null || audioCatalog.RareClueBid == null) return;
            float pitch = index switch { 1 => 1.1892f, 2 => 1.4983f, _ => 1f };
            audioManager.PlaySound(audioCatalog.RareClueBid, volume: audioCatalog.RareClueBidVolume, pitch: pitch);
        }

        /// <summary>最终拍卖每次有效出价都播放提示，连续加价不合并。</summary>
        internal void PlayFinalBid()
        {
            if (audioCatalog != null) PlaySound(audioCatalog.FinalBid, audioCatalog.FinalBidVolume, 0f);
        }

        /// <summary>播放发起抢拍锁定全局的重槌提示音。</summary>
        internal void PlayRushTrigger()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.RushTrigger, audioCatalog.RushTriggerVolume, 0.15f);
        }

        /// <summary>播放本局进入结算揭晓界面时的收官提示音。</summary>
        internal void PlaySettleReveal()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.SettleReveal, audioCatalog.SettleRevealVolume, 0.25f);
        }

        /// <summary>播放弹窗或抽屉展开音。</summary>
        internal void PlayPanelOpen()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.PanelOpen, audioCatalog.PanelOpenVolume, 0.08f);
        }

        /// <summary>播放弹窗或抽屉收起音。</summary>
        internal void PlayPanelClose()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.PanelClose, audioCatalog.PanelCloseVolume, 0.08f);
        }

        /// <summary>播放点击棋盘地块检索图鉴的选中音。</summary>
        internal void PlayBoardTileInspect()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.BoardTileInspect, audioCatalog.BoardTileInspectVolume, 0.06f);
        }

        /// <summary>播放阶段过渡播报条的彗星扫频音。</summary>
        internal void PlayPhaseTransition()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.PhaseTransition, audioCatalog.PhaseTransitionVolume, 0.12f);
        }

        /// <summary>播放对局正式开场的入场提示音。</summary>
        internal void PlayMatchStart()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.MatchStart, audioCatalog.MatchStartVolume, 0.25f);
        }

        /// <summary>通过主场景共用音效通道播放跳秒提示，合并极短时间内的重复延时。</summary>
        internal void PlayCountdownTick()
        {
            if (audioCatalog != null)
                PlaySound(audioCatalog.CountdownTick, audioCatalog.TickVolume, 0.08f);
        }

        /// <summary>为单个按钮挂接点击与不可点击反馈组件，不受 onClick.RemoveAllListeners 影响。</summary>
        internal void BindButtonAudio(Button button, bool suppressDefaultClick = false)
        {
            if (button == null) return;
            if (!button.TryGetComponent(out UIButtonAudioFeedback feedback))
                feedback = button.gameObject.AddComponent<UIButtonAudioFeedback>();
            feedback.Configure(PlayButtonClick, PlayNope, suppressDefaultClick);
        }

        /// <summary>为指定根节点下的所有按钮挂接点击与不可点击音效，忽略重复添加。</summary>
        internal void BindButtonClickSounds(GameObject root)
        {
            if (root == null) return;
            var buttons = root.GetComponentsInChildren<Button>(true);
            for (int i = 0; i < buttons.Length; i++)
                BindButtonAudio(buttons[i]);
        }

        /// <summary>主场景装配根在界面启用前提供会话、房间、大厅和场景入口。</summary>
        internal void Initialize(NetworkSession networkSession, AuctionRoom auctionRoom, AuctionBoardSceneFlow flow,
            PlayerSaveService saveService, AuctionLobbyVisualController lobbyVisual = null)
        {
            saves = saveService;
            session = networkSession;
            room = auctionRoom;
            sceneFlow = flow;
            lobbyController = lobbyVisual;
            characterSelection.Initialize();
            BindButtonClickSounds(gameObject);
        }

        /// <summary>接收本地连接和房间变化，并恢复对应页面。</summary>
        private void OnEnable()
        {
            saves.Changed += RefreshStats;
            RefreshStats();
            startButton.onClick.AddListener(OnStartOrReadyClicked);
            session.Changed += RefreshSession;
            room.Changed += RefreshStartButton;
            if (lobbyController != null)
            {
                lobbyController.HallClicked += PlayButtonClick;
                lobbyController.HallHovered += PlayHallHover;
                lobbyController.HallLockedClicked += PlayNope;
            }
            RefreshSession();
        }

        /// <summary>停用时解除按钮及网络事件监听。</summary>
        private void OnDisable()
        {
            saves.Changed -= RefreshStats;
            startButton.onClick.RemoveListener(OnStartOrReadyClicked);
            session.Changed -= RefreshSession;
            room.Changed -= RefreshStartButton;
            if (lobbyController != null)
            {
                lobbyController.HallClicked -= PlayButtonClick;
                lobbyController.HallHovered -= PlayHallHover;
                lobbyController.HallLockedClicked -= PlayNope;
            }
        }

        /// <summary>大厅只展示客户端存档，得拍率按已完成场次计算；余额变动时同步刷新准备/开局按钮。</summary>
        private void RefreshStats()
        {
            var data = saves.Data;
            NumberText.Set(balanceLabel, NumberText.Format(data.coinBalance));
            double rate = data.totalMatches == 0 ? 0 : 100d * data.totalWins / data.totalMatches;
            NumberText.Set(winRateLabel, $"{rate:F1}%");
            NumberText.Set(profitLabel, NumberText.Format(data.totalNetProfit));
            NumberText.Set(bestLabel, NumberText.Format(data.bestNetProfit));
            if (session != null && room != null && sceneFlow != null)
                RefreshStartButton();
        }

        /// <summary>即使在开始页也提示存档故障，避免误以为进度已写入。</summary>
        private void OnGUI()
        {
            if (string.IsNullOrEmpty(saves?.Notice)) return;
            GUI.Box(new Rect(10, 10, Screen.width - 20, 70), saves.Notice);
        }

        /// <summary>按本地会话身份区分全员回大厅与个人退出房间，避免结算确认误断开连接。</summary>
        internal void BindBoardNavigation(AuctionBoardNavigation navigation)
        {
            navigation.Bind(session.Role == NetworkSessionRole.Host, sceneFlow.ReturnToLobby,
                sceneFlow.ReturnToStart, OpenTutorial, OpenCatalog);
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

        /// <summary>房主点击发起开局，其他成员点击切换自身的准备状态。</summary>
        private void OnStartOrReadyClicked()
        {
            if (session.Role == NetworkSessionRole.Client)
                room.ToggleReady();
            else
                sceneFlow.EnterBoard();
        }

        /// <summary>按连接角色、入场费余额、全员准备进度和场景切换状态刷新大厅主操作按钮。</summary>
        internal void RefreshStartButton()
        {
            bool active = session.State == NetworkSessionState.Active;
            bool isClient = session.Role == NetworkSessionRole.Client;
            if (isClient)
            {
                startButton.interactable = !sceneFlow.IsTransitioning && active && room.CanToggleReady;
                startLabel.text = sceneFlow.IsTransitioning ? "正在切换场景" :
                    !active ? "准备" :
                    !room.IsLocalSynced ? "正在同步" :
                    !room.IsLocalReady && !room.HasEnoughEntryFee ? "余额不足" :
                    room.IsLocalReady ? "取消准备" : "准备";
                return;
            }

            startButton.interactable = !sceneFlow.IsTransitioning && active && room.CanStart;
            startLabel.text = sceneFlow.IsTransitioning ? "正在切换场景" :
                !active ? "开始游戏" :
                !room.IsRoomSynced ? "等待连接" :
                !room.HasEnoughEntryFee ? "余额不足" :
                room.OtherMemberCount > 0 && !room.AllOtherMembersReady
                    ? $"等待准备  {room.ReadyOtherCount}/{room.OtherMemberCount}" :
                $"开始游戏  {room.Count}/4";
        }

        /// <summary>打开大厅角色选择（暂不播放展开提示音）。</summary>
        public void OpenCharacters()
        {
            if (!inBoardScene) characterSelection.Open();
        }

        /// <summary>对局中复用大厅角色弹窗，只查看被点击席位的公开技能。</summary>
        internal void OpenCharacterSkill(SeatCharacter character)
        {
            if (inBoardScene) characterSelection.Inspect(character.id, character.variant);
        }

        /// <summary>关闭角色选择（暂不播放收起提示音）。</summary>
        public void CloseCharacters() => characterSelection.Close();

        /// <summary>从大厅或拍卖界面打开玩法说明（暂不播放展开提示音）。</summary>
        public void OpenTutorial() => tutorial.SetActive(true);

        /// <summary>关闭玩法说明并回到原页面（暂不播放收起提示音）。</summary>
        public void CloseTutorial() => SetOverlayClosed(tutorial, silent: true);

        /// <summary>从普通入口打开无筛选条件的共享图鉴。</summary>
        public void OpenCatalog() => OpenCatalog(default);

        /// <summary>按玩家已知信息打开候选列表，保留底层的拍卖进度（图鉴暂不播放展开音效）。</summary>
        public void OpenCatalog(AuctionCatalogSearch search) => catalog.Open(search);

        /// <summary>收起图鉴及其筛选面板（图鉴暂不播放收起音效）。</summary>
        public void CloseCatalog() => SetOverlayClosed(catalog.gameObject, silent: true);

        /// <summary>按是否静默关闭共用浮窗，仅在玩家主动收起可见弹窗时播放收起音效。</summary>
        private void SetOverlayClosed(GameObject overlay, bool silent)
        {
            if (overlay == null) return;
            bool wasActive = overlay.activeSelf;
            overlay.SetActive(false);
            if (!silent && wasActive) PlayPanelClose();
        }

        /// <summary>切换场景或断线时静默清理可能仍打开的弹窗。</summary>
        private void CloseOverlays()
        {
            CloseCharacters();
            SetOverlayClosed(tutorial, silent: true);
            SetOverlayClosed(catalog.gameObject, silent: true);
        }
    }
}
