using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.UI
{
    /// <summary>个人候选、公示和历史共用的线索格，仅展示本席已获授权的信息。</summary>
    public sealed class AuctionClueTile : MonoBehaviour
    {
        [SerializeField] private Text stars;
        [SerializeField] private AuctionQualityPalette palette;
        [SerializeField] private Image ring;
        [SerializeField] private AuctionClueIconMap iconMap;
        [SerializeField] private Image icon;
        [SerializeField] private Text description;
        [SerializeField] private Text price;
        [SerializeField] private GameObject cost;
        [SerializeField] private Button buy;
        [SerializeField] private Text actionLabel;
        [SerializeField] private Text answer;
        [SerializeField] private Text auctionTimer;
        private int shownSeconds;

        /// <summary>按列表位置复用格子，用于手动定位的历史记录容器。</summary>
        public void Place(int index, float left)
        {
            ((RectTransform)transform).anchoredPosition = new Vector2(left, -10 - index * 173);
            ResetForDisplay();
        }

        /// <summary>按顺序复用格子，由父级 VerticalLayoutGroup 从顶部自动排布。</summary>
        public void PlaceInList(int siblingIndex)
        {
            transform.SetSiblingIndex(siblingIndex);
            ResetForDisplay();
        }

        /// <summary>清理上次绑定的按钮监听和临时状态，恢复默认展示区域。</summary>
        private void ResetForDisplay()
        {
            buy.onClick.RemoveAllListeners();
            auctionTimer.gameObject.SetActive(false);
            shownSeconds = -1;
            description.resizeTextForBestFit = true;
            description.rectTransform.sizeDelta = new Vector2(410, 65);
            answer.rectTransform.anchoredPosition = new Vector2(151, -79);
            answer.rectTransform.sizeDelta = new Vector2(410, 76);
            gameObject.SetActive(true);
        }

        /// <summary>一、二星共用 C 级绿，其余依次使用棋盘 B、A、S、Z 级边框色。</summary>
        private void SetIcon(int level, Effect effects)
        {
            int count = Mathf.Clamp(level, 1, 6);
            palette.GetBoardColors(Mathf.Max(1, count - 1), out var tint, out _);
            stars.text = new string('★', count);
            stars.color = ring.color = tint;
            icon.sprite = iconMap != null ? iconMap.GetIcon(effects) : null;
            icon.enabled = icon.sprite != null;
            icon.color = tint;
        }

        /// <summary>在阶段截止时禁用购买按钮。</summary>
        public void DisablePurchase() => buy.interactable = false;

        /// <summary>候选只显示规则、品级、价格和可操作状态。</summary>
        public void Offer(ClueSheet sheet, int index, bool canBuy, UnityAction purchase)
        {
            SetIcon(sheet.levels[index], sheet.effects[index]);
            description.text = sheet.descriptions[index];
            answer.gameObject.SetActive(false);
            bool owned = sheet.purchasedIndices.Contains(index);
            // 免费次数用完后，只给未购买的候选显示新价格。
            cost.SetActive(!owned);
            bool exhausted = sheet.purchasedIndices.Length >= sheet.purchaseLimit;
            price.text = sheet.price == 0 ? "免费" : sheet.price.ToString("N0");
            buy.gameObject.SetActive(true);
            buy.interactable = canBuy && !owned && !exhausted && sheet.balance >= sheet.price;
            actionLabel.text = owned ? "已购买" : exhausted ? "已达上限" :
                !canBuy ? "已结束" : sheet.balance < sheet.price ? "余额不足" : "购买";
            if (buy.interactable) buy.onClick.AddListener(purchase);
        }

        /// <summary>显示公开的规则说明和领先状态，实际目标和统计答案仅在获拍后展示。</summary>
        public void ShowBid(RareOffer offer, int seat, string leaderName, bool locked, bool passed, long balance, UnityAction submit)
        {
            SetIcon(offer.level, offer.effects);
            bool closed = offer.state != AuctionLotState.Bidding;
            // 固定两行正文，避免自动适配优先压缩字号而挤成一行。
            description.resizeTextForBestFit = false;
            description.fontSize = 20;
            description.rectTransform.sizeDelta = new Vector2(305, 61);
            string name = offer.leader == seat ? "你" : leaderName;
            string leader = offer.leader < 0 ? "暂无出价" : closed ? $"{name} 获拍" :
                $"{name} 领先   {offer.current:N0}";
            description.text = string.IsNullOrWhiteSpace(offer.description) ? TypeLabel(offer.effects) : offer.description;
            answer.gameObject.SetActive(true);
            answer.rectTransform.anchoredPosition = new Vector2(151, -72);
            answer.rectTransform.sizeDelta = new Vector2(410, 30);
            answer.text = leader;
            cost.SetActive(true);
            if (closed)
            {
                bool sold = offer.state == AuctionLotState.Sold;
                auctionTimer.gameObject.SetActive(true);
                auctionTimer.text = sold ? "已成交" : "已流拍";
                price.text = sold ? offer.current.ToString("N0") : "—";
                buy.gameObject.SetActive(true);
                buy.interactable = false;
                actionLabel.text = sold && offer.leader == seat ? "已获拍" : "已结束";
                return;
            }
            price.text = (offer.leader == seat ? offer.current : offer.next).ToString("N0");
            buy.gameObject.SetActive(true);
            buy.interactable = !locked && !passed && balance >= offer.next;
            actionLabel.text = passed ? "已放弃" : offer.leader == seat ? "领先中" : locked ? "已锁定" :
                balance < offer.next ? "余额不足" : offer.leader < 0 ? "出价" : "加价";
            if (buy.interactable) buy.onClick.AddListener(submit);
        }

        /// <summary>本地只控制数字和到期禁用，最终结果等待服务端快照。</summary>
        public void RefreshTimer(RareOffer offer, double now)
        {
            if (offer.state != AuctionLotState.Bidding) return;
            double left = offer.deadline - now;
            if (left > offer.extensionSeconds) return;
            int seconds = (int)System.Math.Ceiling(System.Math.Max(0, left));
            if (shownSeconds == seconds) return;
            shownSeconds = seconds;
            auctionTimer.gameObject.SetActive(true);
            auctionTimer.text = $"{seconds} 秒";
            if (seconds > 0) return;
            buy.interactable = false;
            actionLabel.text = "结拍中";
        }

        /// <summary>目录没有填写作用描述时回退到效果名称。</summary>
        private static string TypeLabel(Effect effects)
        {
            if (effects.HasFlag(Effect.FullInformation)) return "完整信息";
            var names = new List<string>();
            if (effects.HasFlag(Effect.Outline)) names.Add("轮廓");
            if (effects.HasFlag(Effect.Quality)) names.Add("品质");
            if (effects.HasFlag(Effect.Category)) names.Add("品类");
            if (effects.HasFlag(Effect.Identity)) names.Add("身份");
            if (effects.HasFlag(Effect.Value)) names.Add("单件价值");
            if (effects.HasFlag(Effect.OccupiedCells)) names.Add("单件占格");
            if (effects.HasFlag(Effect.ItemCount)) names.Add("藏品件数");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) names.Add("总占格数");
            if (effects.HasFlag(Effect.TotalValue)) names.Add("总价值");
            if (effects.HasFlag(Effect.AverageValue)) names.Add("平均价值");
            if (effects.HasFlag(Effect.HighestQuality)) names.Add("最高品质");
            return string.Join(" · ", names);
        }

        /// <summary>显示已获得的线索，统计值使用发放时的结果，逐件信息从本地可见视图读取。</summary>
        public void Reveal(ClueEntry entry, BoardView view)
        {
            var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(entry.RuleJson);
            SetIcon(rule.Level, rule.RevealEffects);
            cost.SetActive(false);
            buy.gameObject.SetActive(false);
            answer.gameObject.SetActive(true);
            string source = entry.AuctionPrice > 0 ? $"珍贵线索 {entry.AuctionPrice:N0}" : entry.Audience == BoardDisclosure.Public ? "公共线索" : "个人线索";
            if (rule.Level == 0 && rule.Channels == AuctionClueChannel.None)
            {
                source = "技能";
                stars.text = "技能";
                palette.GetBoardColors(null, out var tint, out _);
                stars.color = ring.color = icon.color = tint;
            }
            description.text = source + "  ·  " + rule.Text;
            answer.text = FormatResult(entry.Result, view);
        }

        /// <summary>按本条线索的效果掩码组织答案，不混入后来取得的其他字段。</summary>
        private static string FormatResult(ClueResult result, BoardView view)
        {
            var effects = result.Effects;
            var parts = new List<string>();
            if (effects.HasFlag(Effect.ItemCount)) parts.Add($"{result.Count} 件");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) parts.Add($"{result.CellSum} 格");
            if (effects.HasFlag(Effect.TotalValue)) parts.Add($"{result.ValueSum:N0}");
            if (effects.HasFlag(Effect.AverageValue) && result.Count > 0)
                parts.Add($"{(double)result.ValueSum / result.Count:#,0.##}");
            if (effects.HasFlag(Effect.HighestQuality)) parts.Add($"{(AuctionClueQuality)result.HighestQuality} 级");
            if (effects.HasFlag(Effect.Outline)) parts.Add($"棋盘已标出 {result.ItemIds.Count} 件藏品");
            else if (result.ItemIds.Count > 0)
            {
                var items = view.GetVisibleItems().ToDictionary(item => item.InstanceId);
                var details = new List<string>();
                foreach (int id in result.ItemIds)
                {
                    if (!items.TryGetValue(id, out var item)) continue;
                    var labels = new List<string>();
                    if (effects.HasFlag(Effect.Identity)) labels.Add(item.Name);
                    if (effects.HasFlag(Effect.Quality)) labels.Add($"{(AuctionClueQuality)item.Quality.Value}级");
                    if (effects.HasFlag(Effect.Category)) labels.Add(item.CategoryName);
                    if (effects.HasFlag(Effect.Value)) labels.Add($"{item.Value:N0}");
                    if (effects.HasFlag(Effect.OccupiedCells)) labels.Add($"{item.OccupiedCells} 格");
                    details.Add(string.Join(" ", labels));
                }
                parts.AddRange(details.GroupBy(x => x).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ×{g.Count()}"));
            }
            return string.Join("  /  ", parts);
        }
    }
}
