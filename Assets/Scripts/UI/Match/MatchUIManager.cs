using System.Linq;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.Events;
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
        [SerializeField] private Button rushButton;
        [SerializeField] private GameObject[] seatPanels;
        [SerializeField] private Text[] seatIndicators;
        [SerializeField] private Text[] nicknameLabels;
        [SerializeField] private Image[] seatPortraits;
        [SerializeField] private RectTransform localMarker;

        private GameUIManager gameUI;
        private AuctionBoardPanel board;
        private BoardDisclosureSync sync;
        private Text phaseSummary;
        private AuctionProgress displayed;
        private int shownSeconds = -1;
        private Color continueTextColor;
        private bool playedMatchStart;

        /// <summary>每次棋盘场景加载时绑定导航和当前玩家的地块检索入口。</summary>
        internal void Initialize(GameUIManager ui, AuctionBoardPanel panel, UnityAction returnToLobby, BoardDisclosureSync source)
        {
            gameUI = ui;
            board = panel;
            sync = source;
            playedMatchStart = false;
            phaseTransition.Initialize(transition);
            board.CatalogRequested += HandleBoardCatalogRequested;
            settlementPreview.SetActive(false);
            navigation.Bind(returnToLobby, gameUI.OpenTutorial, gameUI.OpenCatalog);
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
            gameUI.BindButtonClickSounds(gameObject);
            gameUI.BindButtonAudio(rushButton, suppressDefaultClick: true);
            rushButton.onClick.AddListener(gameUI.PlayRushTrigger);
            finalCountdown = new AuctionCountdown(phaseLabel);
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
            DisplayProgress(sync.Progress);
        }

        /// <summary>随棋盘场景释放地块点击监听。</summary>
        private void OnDestroy()
        {
            if (rushButton != null && gameUI != null) rushButton.onClick.RemoveListener(gameUI.PlayRushTrigger);
            if (board != null) board.CatalogRequested -= HandleBoardCatalogRequested;
            if (sync != null)
            {
                sync.ProgressChanged -= DisplayProgress;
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

        /// <summary>视图到达后按已授权信息更新估值，报价刷新无需重新扫描目录。</summary>
        private void BindEstimate(BoardView view)
        {
            if (view != null) view.Changed += RefreshEstimate;
            RefreshEstimate();
        }

        /// <summary>释放旧棋盘的估值监听。</summary>
        private void UnbindEstimate(BoardView view)
        {
            if (view != null) view.Changed -= RefreshEstimate;
        }

        /// <summary>仅统计已揭示单件，以可见字段筛选目录上下限，不把未知藏品当成已知价值。</summary>
        private void RefreshEstimate()
        {
            long low = 0, high = 0;
            if (sync.View != null)
            {
                foreach (var item in sync.View.GetVisibleItems())
                {
                    if (item.Value.HasValue)
                    {
                        low += item.Value.Value;
                        high += item.Value.Value;
                        continue;
                    }
                    int? cells = item.OccupiedCells ?? item.Outline?.Count;
                    int min = int.MaxValue, max = 0;
                    foreach (var entry in sync.Catalog.Entries)
                    {
                        if ((item.CollectibleId.HasValue && item.CollectibleId != entry.Id) ||
                            (item.Quality.HasValue && item.Quality != entry.Quality) ||
                            (item.Category.HasValue && item.Category != entry.CategoryId) ||
                            (cells.HasValue && cells != entry.OccupiedCells)) continue;
                        min = Mathf.Min(min, entry.Value);
                        max = Mathf.Max(max, entry.Value);
                    }
                    if (min == int.MaxValue) continue;
                    low += min;
                    high += max;
                }
            }
            estimate.text = high == 0 ? "—" : low == high ? $"{low:N0}" : $"{low:N0}  ~  {high:N0}";
        }

        /// <summary>仅接收服务端阶段快照，确认人数变化不重置倒计时或关闭线索记录。</summary>
        private void DisplayProgress(AuctionProgress progress)
        {
            bool phaseChanged = displayed.Sequence != progress.Sequence;
            if (phaseChanged) history.SetActive(false);
            displayed = progress;
            if (!playedMatchStart && progress.Phase != AuctionPhase.Waiting && progress.Phase != AuctionPhase.Settlement)
            {
                playedMatchStart = true;
                gameUI.PlayMatchStart();
            }
            // 主界面、竞价和结算的四席标签均使用开局时的昵称。
            if (sync.Clues != null)
            {
                for (int i = 0; i < nicknameLabels.Length; i++)
                {
                    int seat = i % BoardDisclosure.SeatCount;
                    nicknameLabels[i].text = sync.Clues.names[seat];
                    var character = sync.Clues.characters[seat];
                    var portrait = seatPortraits[i];
                    portrait.sprite = gameUI.Characters.PortraitOf(character.id, character.variant);
                    portrait.enabled = portrait.sprite != null;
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
                    finalResult.Display(sync.Clues, sync.LocalSeat, nicknameLabels, seatPortraits);
                if (!phaseChanged) return;
                board.SetUpdatesPaused(true);
                settlementBoard.BindView(sync.View);
                ShowSettlement();
                return;
            }
            if (settlementBoard.BoundView != null)
            {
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

        /// <summary>本地只刷新过渡动画或倒计时，阶段切换以服务端消息为准。</summary>
        private void Update()
        {
            if (sync == null) return;
            if (displayed.Phase == AuctionPhase.Transition)
                phaseTransition.Render(displayed, sync.ServerNow);
            else if (displayed.Deadline > 0) RefreshCountdown();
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
            countdownLabel.text = rare && seconds == 0 ? "延时中" : displayed.Deadline > 0 ? seconds.ToString() : "–";
            if (seconds == 0 && displayed.AllowsContinue)
            {
                cluePanel.DisablePurchases();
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
            settlement.SetActive(false);
            reward.SetActive(true);
        }
    }
}
