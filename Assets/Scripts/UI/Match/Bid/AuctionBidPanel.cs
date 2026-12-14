using System;
using System.Linq;
using AuctionRemake.Gameplay.Board;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>复用最终报价面板，各行始终对应固定席位，只移动排名位置。</summary>
    [Serializable]
    public sealed class AuctionBidPanel
    {
        [SerializeField] private Text highest, heading, draft, status;
        [SerializeField] private RectTransform[] rows;
        [SerializeField] private Text[] prices;
        [SerializeField] private Button[] adjust;
        [SerializeField] private Button confirm, minimum, historySource;
        [SerializeField] private GameObject rushCost;
        [SerializeField] private RectTransform drawer;
        private readonly int[] multiples = { 1, 5, 10 };
        private BoardDisclosureSync sync;
        private Vector2[] slots;
        private Text[] ranks;
        private Image[] surfaces;
        private Color leadingColor, normalColor;
        private static readonly string[] RankNames = { "1st", "2nd", "3rd", "4th" };
        private Button reset, history, rush;
        private Text rushLabel, rushCostLabel;
        private Vector2 drawerOrigin;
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
            for (int i = 0; i < adjust.Length; i++)
            {
                int step = multiples[i];
                adjust[i].onClick.AddListener(() => Edit(amount + sync.Clues.finalOffer.increment * step));
            }
            draft.rectTransform.sizeDelta = new Vector2(432, 47);
            reset = UnityEngine.Object.Instantiate(adjust[0], draft.transform.parent);
            var rect = (RectTransform)reset.transform;
            rect.anchoredPosition = new Vector2(450, -349);
            rect.localScale = Vector3.one * 0.7f;
            reset.onClick = new Button.ButtonClickedEvent();
            reset.GetComponentInChildren<Text>(true).text = "重置";
            reset.onClick.AddListener(() => Edit(sync.Clues.finalOffer.next));
        }

        /// <summary>仅最终竞价时为顶部计时和线索抽屉留出空间。</summary>
        public void SetVisible(bool visible)
        {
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
                adjust[i].GetComponentInChildren<Text>(true).text = $"+{offer.increment * multiples[i]:N0}";
            status.text = $"{(overtaken ? "已被超价    " : "")}剩余出价次数    {offer.remaining}";
            Edit(entering ? offer.next : Math.Max(amount, offer.next));
        }

        /// <summary>仅调整待提交金额，余额不足时阻止继续累加。</summary>
        private void Edit(long price)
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
            for (int i = 0; i < adjust.Length; i++)
                adjust[i].interactable = enabled && balance - amount >= offer.increment * multiples[i];
        }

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
