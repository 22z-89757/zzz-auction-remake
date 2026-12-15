using System.Linq;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>管理单局界面切换，跨场景的图鉴、规则和返回入口由装配根接入。</summary>
    [DisallowMultipleComponent]
    public sealed class MatchUIManager : MonoBehaviour
    {
        [SerializeField] private AuctionBoardNavigation navigation;
        [SerializeField] private GameObject purchase;
        [SerializeField] private GameObject history;
        [SerializeField] private GameObject transition;
        [SerializeField] private AuctionPhaseTransition phaseTransition;
        [SerializeField] private GameObject bid;
        [SerializeField] private AuctionBidPanel bidPanel;
        [SerializeField] private AuctionFinalResult finalResult;
        [SerializeField] private Text estimate, estimateTitle;
        private AuctionCountdown finalCountdown;
        private readonly CountdownTicks countdownTicks = new();
        [SerializeField] private GameObject settlement;
        [SerializeField] private AuctionBoardPanel settlementBoard;
        [SerializeField] private SettlementItemPricePopup itemPricePopupPrefab;
        [SerializeField] private GameObject settlementPreview;
        [SerializeField] private GameObject reward;
        [SerializeField] private Text phaseLabel;
        [SerializeField] private Text roundLabel;
        [SerializeField] private Text countdownLabel;
        [SerializeField] private Text statusLabel;
        [SerializeField] private Button continueButton;
        [SerializeField] private Text continueLabel;
        [SerializeField] private GameObject sampleCards;
        [SerializeField] private AuctionCluePanel cluePanel;
        [SerializeField] private SkillNotificationPanel skillPanelPrefab;
        [SerializeField] private Button rushButton;
        [SerializeField] private GameObject[] seatPanels;
        [SerializeField] private Text[] seatIndicators;
        [SerializeField] private Text[] nicknameLabels;
        [SerializeField] private Image[] seatPortraits;
        [SerializeField] private RectTransform localMarker;

        private GameUIManager gameUI;
        private AuctionBoardPanel board;
        private BoardDisclosureSync sync;
        private IBoardValueEstimator valueEstimator;
        private Text phaseSummary;
        private AuctionProgress displayed;
        private int shownSeconds = -1;
        private Color continueTextColor;
        private bool playedMatchStart;
        private int announcedRushSeat = -1;
        private bool rushNoticePending;
        private SkillNotificationPanel skillPanel;
        private SettlementItemPricePopup itemPricePopup;
        private int skillMatchId;
        private SeatCharacter[] portraitCharacters;

        /// <summary>每次棋盘场景加载时由装配根注入导航、棋盘面板、同步源与估值器。</summary>
        internal void Initialize(GameUIManager ui, AuctionBoardPanel panel, BoardDisclosureSync source, IBoardValueEstimator estimator)
        {
            gameUI = ui;
            board = panel;
            sync = source;
            valueEstimator = estimator;
            playedMatchStart = false;
            announcedRushSeat = -1;
            rushNoticePending = false;
            phaseTransition.Initialize(transition);
            board.CatalogRequested += HandleBoardCatalogRequested;
            if (settlementBoard != null)
                settlementBoard.TileSelected += HandleSettlementTileSelected;
            settlementPreview.SetActive(false);
            history.SetActive(false);
            gameUI.BindBoardNavigation(navigation);
            cluePanel.Initialize(gameUI.BindButtonClickSounds);
            // 顶部圆形区域也要容纳三个汉字。
            countdownLabel.resizeTextMaxSize = countdownLabel.fontSize;
            countdownLabel.resizeTextMinSize = 12;
            countdownLabel.resizeTextForBestFit = true;
            statusLabel.resizeTextMaxSize = statusLabel.fontSize;
            statusLabel.resizeTextMinSize = 13;
            statusLabel.resizeTextForBestFit = true;
            sampleCards.SetActive(false);
            rushButton.interactable = false;
            bidPanel.Initialize(sync, rushButton);
            BindPortraitButtons();
            gameUI.BindButtonClickSounds(gameObject);
            rushButton.onClick.AddListener(OnRush);
            finalCountdown = new AuctionCountdown(phaseLabel);
            skillPanel = Instantiate(skillPanelPrefab, purchase.transform.parent, false);
            skillPanel.Initialize(gameUI.PlaySkill);
            continueTextColor = continueLabel.color;
            phaseSummary = Instantiate(statusLabel, sampleCards.transform.parent);
            RectTransform area = phaseSummary.rectTransform;
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            area.offsetMin = area.offsetMax = Vector2.zero;
            estimateTitle.text = "已揭示藏品估值";
            estimate.resizeTextForBestFit = true;
            estimate.resizeTextMinSize = 16;
            estimate.resizeTextMaxSize = 32;
            sync.ViewReady += BindEstimate;
            sync.ViewReleased += UnbindEstimate;
            BindEstimate(sync.View);
            sync.ProgressChanged += DisplayProgress;
            sync.RareBidAnnounced += gameUI.PlayRareClueBid;
            sync.FinalBidAnnounced += gameUI.PlayFinalBid;
            DisplayProgress(sync.Progress);
        }

        /// <summary>每个头像只绑定一次，点击时读取该位置当前显示的角色。</summary>
        private void BindPortraitButtons()
        {
            portraitCharacters = new SeatCharacter[seatPortraits.Length];
            for (int i = 0; i < seatPortraits.Length; i++)
            {
                int slot = i;
                var portrait = seatPortraits[i];
                portrait.raycastTarget = true;
                var button = portrait.gameObject.AddComponent<Button>();
                button.targetGraphic = portrait;
                button.navigation = new Navigation { mode = Navigation.Mode.None };
                button.onClick.AddListener(() => gameUI.OpenCharacterSkill(portraitCharacters[slot]));
            }
        }

        /// <summary>同步更新姓名、头像与查看目标，结算重排后仍指向同一席位。</summary>
        private void DisplaySeat(int slot, int seat)
        {
            var character = sync.Clues.characters[seat];
            portraitCharacters[slot] = character;
            nicknameLabels[slot].text = sync.Clues.names[seat];
            var portrait = seatPortraits[slot];
            portrait.sprite = gameUI.Characters.PortraitOf(character.id, character.variant);
            portrait.enabled = portrait.sprite != null;
        }

        /// <summary>随棋盘场景释放地块点击监听。</summary>
        private void OnDestroy()
        {
            if (skillPanel != null) skillPanel.Clear();
            if (itemPricePopup != null) itemPricePopup.Hide(true);
            if (rushButton != null) rushButton.onClick.RemoveListener(OnRush);
            if (board != null) board.CatalogRequested -= HandleBoardCatalogRequested;
            if (settlementBoard != null) settlementBoard.TileSelected -= HandleSettlementTileSelected;
            if (sync != null)
            {
                sync.ProgressChanged -= DisplayProgress;
                sync.RareBidAnnounced -= gameUI.PlayRareClueBid;
                sync.FinalBidAnnounced -= gameUI.PlayFinalBid;
                sync.ViewReady -= BindEstimate;
                sync.ViewReleased -= UnbindEstimate;
                UnbindEstimate(sync.View);
            }
        }

        /// <summary>点击棋盘已揭示地块时播放检索选中音并打开对应筛选图鉴。</summary>
        private void HandleBoardCatalogRequested(AuctionCatalogSearch search)
        {
            gameUI.PlayBoardTileInspect();
            gameUI.OpenCatalog(search);
        }

        /// <summary>点击结算棋盘中的藏品格时，在点击格子上方弹出或切换浮动价格小窗。</summary>
        private void HandleSettlementTileSelected(AuctionBoardItemTile tile)
        {
            if (tile == null || tile.BoundItem == null || !tile.BoundItem.Value.HasValue)
                return;
            if (itemPricePopupPrefab == null || settlement == null)
                return;

            if (itemPricePopup == null)
            {
                Transform host = settlement.transform.Find("Layout") ?? settlement.transform;
                itemPricePopup = Instantiate(itemPricePopupPrefab, host, false);
                itemPricePopup.name = itemPricePopupPrefab.name;
            }

            if (itemPricePopup.ToggleOrShow(tile, settlementBoard != null ? settlementBoard.QualityPalette : null))
                gameUI?.PlayBoardTileInspect();
        }

        /// <summary>替换当前使用的估值器，并在界面已初始化时立即触发估值文本刷新。</summary>
        internal void SetValueEstimator(IBoardValueEstimator estimator)
        {
            valueEstimator = estimator;
            if (sync != null && estimate != null) RefreshEstimate();
        }

        /// <summary>视图到达后按已授权信息更新估值，报价刷新无需重新扫描目录。</summary>
        private void BindEstimate(BoardView view)
        {
            if (view != null) view.Changed += RefreshDisclosure;
            RefreshDisclosure();
        }

        /// <summary>新线索到达时同步刷新估值和正在查看的历史抽屉。</summary>
        private void RefreshDisclosure()
        {
            RefreshEstimate();
            if (history != null && history.activeInHierarchy && sync?.View != null)
                cluePanel.RefreshHistory(sync.View, resetScroll: false);
        }

        /// <summary>释放旧棋盘的估值监听。</summary>
        private void UnbindEstimate(BoardView view)
        {
            if (view != null) view.Changed -= RefreshDisclosure;
        }

        /// <summary>委托装配根注入的估值器计算区间并更新界面文本。</summary>
        private void RefreshEstimate()
        {
            BoardValueEstimate result = valueEstimator != null && sync != null
                ? valueEstimator.Estimate(sync.View)
                : BoardValueEstimate.Empty;
            NumberText.Set(estimate, !result.HasValue ? "—" : result.IsExact ? NumberText.Format(result.Low) :
                $"{NumberText.Format(result.Low)}  ~  {NumberText.Format(result.High)}");
        }

        /// <summary>按服务端快照刷新底层阶段，已打开的线索记录由玩家自行关闭。</summary>
        private void DisplayProgress(AuctionProgress progress)
        {
            bool phaseChanged = displayed.Sequence != progress.Sequence;
            if (phaseChanged) gameUI.CloseCharacters();
            displayed = progress;
            if (!playedMatchStart && progress.Phase != AuctionPhase.Waiting && progress.Phase != AuctionPhase.Settlement)
            {
                playedMatchStart = true;
                gameUI.PlayMatchStart();
            }
            // 结算席位由结算面板按实际名单单独排列。
            if (sync.Clues != null)
            {
                for (int i = 0; i < 2 * BoardDisclosure.SeatCount; i++)
                    DisplaySeat(i, i % BoardDisclosure.SeatCount);
                // 仅在服务端首次确认抢拍时通知全场，后续阶段快照不重复提示。
                if (announcedRushSeat != sync.Clues.rushSeat)
                {
                    announcedRushSeat = sync.Clues.rushSeat;
                    rushNoticePending = announcedRushSeat >= 0;
                    if (rushNoticePending) gameUI.PlayRushTrigger();
                }
            }
            bool bidding = progress.Phase == AuctionPhase.FinalAuction;
            finalCountdown.SetVisible(bidding);
            if (phaseChanged || progress.Phase == AuctionPhase.Waiting)
            {
                bidPanel.SetVisible(bidding);
                if (progress.Phase != AuctionPhase.Transition && progress.Phase != AuctionPhase.Settlement)
                {
                    bid.SetActive(bidding);
                    purchase.SetActive(!bidding);
                }
            }
            bool switching = progress.Phase == AuctionPhase.Transition;
            transition.SetActive(switching);
            if (switching)
            {
                continueButton.interactable = false;
                bidPanel.RefreshRush(sync.Clues, progress.Round, true);
                countdownLabel.text = "–";
                phaseTransition.Show(progress);
                phaseTransition.Render(progress, sync.ServerNow);
                if (phaseChanged) gameUI.PlayPhaseTransition();
                return;
            }
            if (progress.Phase == AuctionPhase.Settlement)
            {
                // 保留拍卖页作为浮窗背景，只让结算棋盘接收全盘揭晓。
                if (sync.Clues.completed)
                    finalResult.Display(sync.Clues, sync.LocalSeat, DisplaySeat);
                if (!phaseChanged) return;
                board.SetUpdatesPaused(true);
                settlementBoard.BindView(sync.View);
                ShowSettlement();
                gameUI.PlaySettleReveal();
                return;
            }
            if (settlementBoard.BoundView != null)
            {
                if (itemPricePopup != null) itemPricePopup.Hide(true);
                settlement.SetActive(false);
                reward.SetActive(false);
                settlementBoard.UnbindView();
                board.SetUpdatesPaused(false);
            }
            bool waiting = progress.Phase == AuctionPhase.Waiting;
            bool canContinue = progress.CanContinue(sync.LocalSeat);
            roundLabel.text = waiting ? "准备中" : $"第 {progress.Round} 回合";
            phaseLabel.text = progress.Phase switch
            {
                AuctionPhase.PersonalClue => "个人线索购买",
                AuctionPhase.ClueReview when sync.Clues?.rushReview == true => "抢拍线索揭晓",
                AuctionPhase.ClueReview => "线索查看",
                AuctionPhase.RareClueAuction => "珍贵线索拍卖",
                AuctionPhase.FinalAuction => "最终拍卖",
                _ => "等待开局"
            };
            RefreshSeats(progress, out int active, out int ready);
            string detail = waiting ? "正在同步棋盘" :
                progress.AllowsContinue ? $"已确认   {ready} / {active}" : "倒计时结束后自动推进";
            phaseSummary.text = $"<color=#FAC74B><size=34>{phaseLabel.text}</size></color>\n\n{detail}";
            statusLabel.text = waiting ? "" :
                $"{sync.Clues.names[sync.LocalSeat]}    ·    线索回合 {progress.Round} / {AuctionFlow.MaxRounds}";
            continueLabel.text = progress.AllowsContinue ? (canContinue ? "继续" : "已确认") : "等待中";
            if (progress.Phase == AuctionPhase.RareClueAuction)
            {
                bool leading = sync.Clues.rareOffers.Any(x => x.state == AuctionLotState.Bidding && x.leader == sync.LocalSeat);
                canContinue = !leading && !sync.Clues.passed;
                continueLabel.text = leading ? "等待成交" : sync.Clues.passed ? "已放弃" : "放弃本轮竞拍";
            }
            continueButton.interactable = canContinue;
            continueLabel.color = continueButton.interactable ? continueTextColor : statusLabel.color;
            bool rushExpired = progress.Phase != AuctionPhase.RareClueAuction && progress.Deadline > 0 && sync.ServerNow >= progress.Deadline;
            bidPanel.RefreshRush(sync.Clues, progress.Round, rushExpired);
            cluePanel.Display(sync, phaseSummary, statusLabel, detail);
            if (bidding) bidPanel.Display(phaseChanged, nicknameLabels);
            shownSeconds = -1;
            RefreshCountdown();
        }

        /// <summary>按固定席号显示在线玩家与确认标记，保留空位并将本地标记移至自己的头像。</summary>
        private void RefreshSeats(AuctionProgress progress, out int active, out int ready)
        {
            active = ready = 0;
            for (int i = 0; i < BoardDisclosure.SeatCount; i++)
            {
                bool online = (progress.ActiveSeats & (1 << i)) != 0;
                seatPanels[i].SetActive(online);
                if (!online) continue;
                active++;
                if (sync.LocalSeat == i && localMarker.parent != seatPanels[i].transform)
                    localMarker.SetParent(seatPanels[i].transform, false);
                bool confirmed = (progress.ReadySeats & (1 << i)) != 0;
                if (confirmed) ready++;
                Text indicator = seatIndicators[i];
                indicator.transform.parent.gameObject.SetActive(progress.AllowsContinue);
                indicator.text = confirmed ? "✓" : "···";
                indicator.color = confirmed ? new Color32(103, 191, 139, 255) : statusLabel.color;
            }
        }

        /// <summary>刷新左上角提示、过渡动画和倒计时，阶段切换以服务端消息为准。</summary>
        private void Update()
        {
            if (sync == null) return;
            int match = sync.View?.RoundId ?? 0;
            if (skillMatchId != match)
            {
                skillPanel.Clear();
                skillMatchId = match;
            }
            if (sync.Clues != null && sync.LocalSeat >= 0) ShowPendingNotices(sync.Clues);
            if (displayed.Phase == AuctionPhase.Transition)
                phaseTransition.Render(displayed, sync.ServerNow);
            else if (displayed.Deadline > 0) RefreshCountdown();
        }

        /// <summary>抢拍优先使用下一个空位，按发起席位取昵称和头像；技能提示仍使用本席头像。</summary>
        private void ShowPendingNotices(ClueSheet sheet)
        {
            if (rushNoticePending && skillPanel.HasRoom)
            {
                var role = sheet.characters[announcedRushSeat];
                string name = sheet.names[announcedRushSeat];
                if (string.IsNullOrWhiteSpace(name)) name = $"玩家 {announcedRushSeat + 1}";
                skillPanel.Show(gameUI.Characters.PortraitOf(role.id, role.variant), $"{name}\n发起抢拍", playSkillSound: false);
                rushNoticePending = false;
            }
            while (skillPanel.HasRoom && sync.TryTakeSkillNotice(out string text))
            {
                var role = sheet.characters[sync.LocalSeat];
                skillPanel.Show(gameUI.Characters.PortraitOf(role.id, role.variant), text);
            }
        }

        /// <summary>使用服务端截止时间向上取整，未计时阶段显示横线。</summary>
        private void RefreshCountdown()
        {
            double now = sync.ServerNow;
            if (countdownTicks.ShouldPlay(displayed, sync.Clues?.rareOffers, now))
                gameUI.PlayCountdownTick();
            if (displayed.Phase == AuctionPhase.FinalAuction)
            {
                finalCountdown.Render(displayed.Deadline, now);
                if (now >= displayed.Deadline) bidPanel.Expire();
                return;
            }
            bool rare = displayed.Phase == AuctionPhase.RareClueAuction;
            if (rare) cluePanel.RefreshTimers(sync.Clues?.rareOffers, now);
            int seconds = (int)System.Math.Ceiling(System.Math.Max(0, displayed.Deadline - now));
            if (seconds == shownSeconds) return;
            shownSeconds = seconds;
            NumberText.Set(countdownLabel, rare && seconds == 0 ? "延时中" : displayed.Deadline > 0 ? seconds.ToString() : "–");
            if (seconds == 0 && displayed.AllowsContinue)
            {
                cluePanel.DisablePurchases();
                bidPanel.RefreshRush(sync.Clues, displayed.Round, true);
                continueButton.interactable = false;
                continueLabel.color = statusLabel.color;
            }
        }

        /// <summary>叠加本局的线索记录（暂不播放展开提示音）。</summary>
        public void OpenHistory()
        {
            history.SetActive(true);
            if (sync != null && sync.View != null) cluePanel.RefreshHistory(sync.View);
        }

        /// <summary>关闭记录并回到已有阶段（暂不播放收起提示音）。</summary>
        public void CloseHistory() => history.SetActive(false);

        /// <summary>向服务端发送当前阶段的抢拍申请，最终是否成功以服务端广播为准。</summary>
        private void OnRush()
        {
            if (sync != null && sync.Clues != null && sync.Clues.canRush)
                sync.RequestRush(displayed.Sequence);
        }

        /// <summary>联机时只发送继续请求，独立预览沿用演示面板。</summary>
        public void OnContinue()
        {
            if (sync == null)
            {
                transition.SetActive(true);
                return;
            }
            if (displayed.Phase == AuctionPhase.RareClueAuction && continueButton.interactable)
                sync.RequestRareBid(displayed.Sequence, -1, 0);
            else if (displayed.CanContinue(sync.LocalSeat))
                sync.RequestContinue(displayed.Sequence);
        }

        /// <summary>结束过渡并显示最终出价面板。</summary>
        public void ShowBid()
        {
            if (sync != null) return;
            transition.SetActive(false);
            purchase.SetActive(false);
            phaseLabel.text = "最终拍卖";
            bid.SetActive(true);
        }

        /// <summary>在当前拍卖界面上叠加结算浮窗。</summary>
        public void ShowSettlement()
        {
            if (sync == null || displayed.Phase == AuctionPhase.Settlement)
                settlement.SetActive(true);
        }

        /// <summary>结算完成后切换到奖励界面。</summary>
        public void ShowReward()
        {
            if (itemPricePopup != null) itemPricePopup.Hide(true);
            settlement.SetActive(false);
            reward.SetActive(true);
        }
    }
}
