using System;
using System.Linq;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI.Effects;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>复用最终报价面板，各行始终对应固定席位，只移动排名位置。</summary>
    [Serializable]
    public sealed class AuctionBidPanel
    {
        private static readonly Color DraftIncreaseFlash = new Color32(255, 246, 206, 255);
        private static readonly Color DraftDecreaseFlash = new Color32(255, 204, 188, 255);

        [SerializeField] private Text highest, heading, draft, status;
        [SerializeField] private RectTransform[] rows;
        [SerializeField] private Text[] prices;
        [SerializeField] private Button[] adjust;
        [SerializeField] private Button confirm, minimum, historySource;
        [SerializeField] private GameObject rushCost;
        [SerializeField] private RectTransform drawer;
        private BoardDisclosureSync sync;
        private Vector2[] slots;
        private Text[] ranks;
        private Image[] surfaces;
        private AuctionAdjustButtonFeedback[] adjustFeedbacks;
        private UIButtonJuice resetJuice;
        private Color leadingColor, normalColor, draftBaseColor;
        private static readonly string[] RankNames = { "1st", "2nd", "3rd", "4th" };
        private Button reset, history, rush;
        private Text rushLabel, rushCostLabel;
        private Vector2 drawerOrigin, draftOrigin;
        private Tween draftMoveTween, draftColorTween;
        private long amount;
        private int leader = -1;
        private bool expired;

        /// <summary>绑定原有按钮，用已有线索入口替换最终阶段的抢拍占位。</summary>
        public void Initialize(BoardDisclosureSync source, Button rushButton)
        {
            sync = source;
            rush = rushButton;
            rushLabel = rush.GetComponentInChildren<Text>(true);
            rushCostLabel = rushCost != null
                ? rushCost.transform.Find("Surface/Label")?.GetComponent<Text>() ?? rushCost.GetComponentInChildren<Text>(false)
                : null;
            if (rushLabel != null)
            {
                rushLabel.resizeTextForBestFit = true;
                rushLabel.resizeTextMaxSize = rushLabel.fontSize;
                rushLabel.resizeTextMinSize = 14;
            }
            if (rushCostLabel != null)
            {
                rushCostLabel.resizeTextForBestFit = true;
                rushCostLabel.resizeTextMaxSize = rushCostLabel.fontSize;
                rushCostLabel.resizeTextMinSize = 14;
            }
            drawerOrigin = drawer.anchoredPosition;
            history = UnityEngine.Object.Instantiate(historySource, rush.transform.parent);
            ((RectTransform)history.transform).anchoredPosition = new Vector2(432, 0);
            slots = rows.Select(row => row.anchoredPosition).ToArray();
            ranks = rows.Select(row => row.Find("Surface/Label").GetComponent<Text>()).ToArray();
            surfaces = rows.Select(row => row.Find("Surface").GetComponent<Image>()).ToArray();
            leadingColor = surfaces[0].color;
            normalColor = surfaces[1].color;
            status.color = new Color32(27, 23, 21, 255);
            heading.rectTransform.anchoredPosition = new Vector2(55, 0);
            heading.rectTransform.sizeDelta = new Vector2(175, 47);
            highest.rectTransform.sizeDelta = new Vector2(170, 47);
            highest.resizeTextForBestFit = true;
            highest.resizeTextMaxSize = 27;
            highest.resizeTextMinSize = 14;
            // 预览用的确认按钮原来直通结算，联机只发送报价。
            confirm.onClick = new Button.ButtonClickedEvent();
            confirm.onClick.AddListener(() => Submit(amount));
            minimum.onClick.AddListener(() => Submit(sync.Clues.finalOffer.next));
            draft.rectTransform.sizeDelta = new Vector2(432, 47);
            draftOrigin = draft.rectTransform.anchoredPosition;
            draftBaseColor = draft.color;

            // 先从原始调价按钮克隆重置按钮并定好坐标缩放，再挂载 UIButtonJuice，避免克隆体缓存错位。
            reset = UnityEngine.Object.Instantiate(adjust[0], draft.transform.parent);
            var rect = (RectTransform)reset.transform;
            rect.anchoredPosition = new Vector2(450, -349);
            rect.localScale = Vector3.one * 0.7f;
            reset.onClick = new Button.ButtonClickedEvent();
            reset.GetComponentInChildren<Text>(true).text = "重置";
            reset.onClick.AddListener(ResetDraft);
            resetJuice = EnsureComponent<UIButtonJuice>(reset.gameObject);

            adjustFeedbacks = new AuctionAdjustButtonFeedback[adjust.Length];
            for (int i = 0; i < adjust.Length; i++)
            {
                int index = i;
                adjust[i].onClick.AddListener(() => AdjustDraft(index));
                var label = adjust[i].GetComponentInChildren<Text>(true);
                if (label != null)
                {
                    label.resizeTextForBestFit = true;
                    label.resizeTextMaxSize = label.fontSize;
                    label.resizeTextMinSize = 14;
                }
                var juice = EnsureComponent<UIButtonJuice>(adjust[i].gameObject);
                var feedback = EnsureComponent<AuctionAdjustButtonFeedback>(adjust[i].gameObject);
                feedback.Initialize(juice);
                adjustFeedbacks[i] = feedback;
            }
        }

        /// <summary>仅最终竞价时为顶部计时和线索抽屉留出空间。</summary>
        public void SetVisible(bool visible)
        {
            if (!visible) ResetDraftFeedback();
            history.gameObject.SetActive(visible);
            rush.gameObject.SetActive(!visible);
            rushCost.SetActive(!visible);
            drawer.anchoredPosition = drawerOrigin + (visible ? new Vector2(0, -62) : Vector2.zero);
            drawer.localScale = Vector3.one * (visible ? 0.95f : 1f);
        }

        /// <summary>同步抢拍按钮文案、当回合费用与可点击状态，最终拍卖阶段隐藏。</summary>
        public void RefreshRush(ClueSheet sheet, int round, bool expired)
        {
            if (rush == null) return;
            if (sheet == null)
            {
                rush.interactable = false;
                if (rushLabel != null) rushLabel.text = "提前竞拍";
                if (rushCostLabel != null) rushCostLabel.text = "—";
                return;
            }
            if (sheet.rushSeat >= 0)
            {
                rush.interactable = false;
                string owner = sheet.names != null && sheet.rushSeat < sheet.names.Length ? sheet.names[sheet.rushSeat] : "";
                if (rushLabel != null) rushLabel.text = string.IsNullOrEmpty(owner) ? "已抢拍" : $"{owner} 已抢拍";
                if (rushCostLabel != null) rushCostLabel.text = sheet.rushFee > 0 ? sheet.rushFee.ToString("N0") : "—";
                return;
            }
            if (round < 3)
            {
                rush.interactable = false;
                if (rushLabel != null) rushLabel.text = "第3回合开启";
                if (rushCostLabel != null) rushCostLabel.text = "—";
                return;
            }
            rush.interactable = sheet.canRush && !expired;
            if (rushLabel != null) rushLabel.text = "提前竞拍";
            if (rushCostLabel != null) rushCostLabel.text = sheet.rushFee.ToString("N0");
        }

        /// <summary>同步排名和按钮，报价过低时抬至最低价，保留仍有效的手动输入。</summary>
        public void Display(bool entering, Text[] names)
        {
            var sheet = sync.Clues;
            var offer = sheet.finalOffer;
            int seat = sync.LocalSeat;
            expired = sync.ServerNow >= sync.Progress.Deadline;
            bool overtaken = !entering && leader == seat && offer.leader != seat;
            bool changed = !entering && leader != offer.leader;
            leader = offer.leader;
            heading.text = leader < 0 ? "起拍价" : "当前最高价";
            highest.text = (leader < 0 ? offer.next : offer.current).ToString("N0");
            int rank = 0;
            foreach (int i in Enumerable.Range(0, rows.Length).OrderByDescending(i => offer.prices[i]))
            {
                var row = rows[i];
                row.DOKill();
                if (entering) row.anchoredPosition = slots[rank];
                else row.DOAnchorPos(slots[rank], 0.22f).SetEase(Ease.OutCubic).SetLink(row.gameObject);
                ranks[i].text = RankNames[rank++];
                surfaces[i].color = i == leader ? leadingColor : normalColor;
                prices[i].DOKill();
                names[i + rows.Length].text = (i == seat ? "我 · " : "") + sheet.names[i];
                prices[i].text = offer.prices[i] == 0 ? "—" : offer.prices[i].ToString("N0");
                var color = i == leader ? new Color32(250, 199, 75, 255) : new Color32(230, 230, 230, 255);
                ranks[i].color = prices[i].color = color;
                if (i == leader && changed)
                    prices[i].DOColor(Color.white, 0.13f).SetLoops(2, LoopType.Yoyo).SetLink(row.gameObject);
            }
            for (int i = 0; i < adjust.Length; i++)
            {
                long delta = GetAdjustDelta(offer, i);
                adjust[i].GetComponentInChildren<Text>(true).text = delta.ToString("+#,0;-#,0;0");
                adjustFeedbacks?[i]?.ConfigureAccent(delta, IsLargeAdjustStep(offer, i, delta));
            }
            status.text = $"{(overtaken ? "已被超价    " : "")}剩余出价次数    {offer.remaining}";
            if (entering) ResetDraftFeedback();
            Edit(entering ? offer.next : Math.Max(amount, offer.next), entering);
        }

        /// <summary>读取当前最终报价快照中指定按钮的调整值，缺失时按最小加价额回退为 (-1, +1, +5) 倍。</summary>
        private static long GetAdjustDelta(FinalOffer offer, int index)
        {
            if (offer.adjustDeltas != null && index >= 0 && index < offer.adjustDeltas.Length)
                return offer.adjustDeltas[index];
            long step = Math.Max(1L, offer.increment);
            return index switch { 0 => -step, 1 => step, _ => step * 5 };
        }

        /// <summary>判断指定调价按钮是否属于大额加价档位，用于区分点击高亮强度。</summary>
        private static bool IsLargeAdjustStep(FinalOffer offer, int index, long delta)
        {
            if (delta <= 0) return false;
            return index >= 2 || delta > Math.Abs(GetAdjustDelta(offer, 1));
        }

        /// <summary>按服务端同步的负/正调整值增减待提交报价，下限钳制在当前最低有效出价，并播放点击与联动反馈。</summary>
        private void AdjustDraft(int index)
        {
            var offer = sync.Clues.finalOffer;
            long delta = GetAdjustDelta(offer, index);
            long previous = amount;
            long target = delta < 0 ? Math.Max(offer.next, amount + delta) : amount + delta;
            Edit(target);
            adjustFeedbacks?[index]?.PlayClickFeedback(delta, IsLargeAdjustStep(offer, index, delta));
            PlayDraftFeedback(target - previous);
        }

        /// <summary>将待出价金额重置为当前最低有效出价，并同步触发轻度回落反馈。</summary>
        private void ResetDraft()
        {
            long previous = amount;
            long target = sync.Clues.finalOffer.next;
            Edit(target);
            PlayDraftFeedback(target - previous);
        }

        /// <summary>仅调整待提交金额，负向调整不低于最低有效出价，正向调整余额不足时禁用。</summary>
        private void Edit(long price, bool immediateVisual = false)
        {
            var offer = sync.Clues.finalOffer;
            long balance = sync.Clues.balance;
            amount = price;
            string reason = expired ? "已截止" : offer.leader == sync.LocalSeat ? "你正在领先" :
                offer.remaining == 0 ? "次数已用尽" : offer.next > balance ? "余额不足" : null;
            bool enabled = reason == null;
            draft.text = $"待出价    <color=#FAC74B>{amount:N0}</color>";
            confirm.GetComponentInChildren<Text>(true).text = reason ?? "确认出价";
            minimum.GetComponentInChildren<Text>(true).text = $"最低出价  {offer.next:N0}";
            minimum.interactable = enabled;
            confirm.interactable = enabled && amount <= balance;
            reset.interactable = enabled && amount != offer.next;
            resetJuice?.RefreshInteractableState();
            for (int i = 0; i < adjust.Length; i++)
            {
                long delta = GetAdjustDelta(offer, i);
                bool canClick = enabled && (delta < 0 ? amount > offer.next : delta > 0 && balance - amount >= delta);
                adjust[i].interactable = canClick;
                adjustFeedbacks?[i]?.SyncInteractable(canClick, immediateVisual);
            }
        }

        /// <summary>待出价数值变化时按增减方向做轻微上下位移与亮色闪回，强化调价感知。</summary>
        private void PlayDraftFeedback(long appliedDelta)
        {
            if (appliedDelta == 0 || draft == null) return;
            ResetDraftFeedback();
            float offsetY = appliedDelta > 0 ? 5f : -5f;
            draft.rectTransform.anchoredPosition = draftOrigin + new Vector2(0f, offsetY);
            draftMoveTween = draft.rectTransform.DOAnchorPos(draftOrigin, 0.16f)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true)
                .SetLink(draft.gameObject);
            draft.color = appliedDelta > 0 ? DraftIncreaseFlash : DraftDecreaseFlash;
            draftColorTween = draft.DOColor(draftBaseColor, 0.20f)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true)
                .SetLink(draft.gameObject);
        }

        /// <summary>中止待出价文本的联动补间并还原坐标与颜色。</summary>
        private void ResetDraftFeedback()
        {
            draftMoveTween?.Kill();
            draftColorTween?.Kill();
            draftMoveTween = draftColorTween = null;
            if (draft == null) return;
            draft.rectTransform.anchoredPosition = draftOrigin;
            draft.color = draftBaseColor;
        }

        /// <summary>获取或动态添加指定组件，避免重复挂载。</summary>
        private static T EnsureComponent<T>(GameObject target) where T : Component =>
            target.TryGetComponent(out T existing) ? existing : target.AddComponent<T>();

        /// <summary>归零时立即锁定操作，等待服务端确认成交或延时。</summary>
        public void Expire()
        {
            if (expired) return;
            expired = true;
            Edit(amount);
        }

        /// <summary>提交所见金额，服务端处理并发出价。</summary>
        private void Submit(long price)
        {
            if (sync.Progress.Phase == AuctionPhase.FinalAuction && sync.ServerNow < sync.Progress.Deadline)
                sync.RequestFinalBid(sync.Progress.Sequence, price);
        }
    }
}
