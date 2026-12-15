using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>管理阶段卡片、交易金额和本席的历史抽屉。</summary>
    public sealed class AuctionCluePanel : MonoBehaviour
    {
        [SerializeField] private AuctionClueTile tilePrefab;
        [SerializeField] private RectTransform cards;
        [SerializeField] private Text balance;
        [SerializeField] private Text spent;
        [SerializeField] private Text[] grades;
        [SerializeField] private ScrollRect records;
        [SerializeField] private Text historyText;
        [SerializeField] private Text[] tableCells;
        private AuctionClueTable summaryTable;
        private Button recordsTab;
        private Button tableTab;
        private readonly List<AuctionClueTile> current = new();
        private System.Action<GameObject> onTileCreated;

        /// <summary>清空预览记录，绑定历史页签和线索按钮音效。</summary>
        public void Initialize(System.Action<GameObject> tileCreatedCallback = null)
        {
            onTileCreated = tileCreatedCallback;
            foreach (var grade in grades)
                if (grade != null) grade.gameObject.SetActive(false);
            historyText.text = string.Empty;
            var surface = (RectTransform)records.transform.parent.Find("Summary Table/Surface");
            summaryTable ??= new AuctionClueTable(surface, tableCells[0].font);
            var tabs = records.transform.parent.Find("Tabs");
            recordsTab = tabs.Find("记录").GetComponent<Button>();
            tableTab = tabs.Find("表格").GetComponent<Button>();
            // 场景的持久事件先切换内容，再由运行时监听同步颜色。
            recordsTab.onClick.AddListener(RefreshTabColors);
            tableTab.onClick.AddListener(RefreshTabColors);
            RefreshTabColors();
        }

        /// <summary>按页面自身的激活状态高亮，关闭抽屉时仍保留当前页。</summary>
        private void RefreshTabColors()
        {
            bool showRecords = records.gameObject.activeSelf;
            SetTabColors(recordsTab, showRecords);
            SetTabColors(tableTab, !showRecords);
        }

        /// <summary>同时更新页签边框、底色和文字，选中页使用黄底深字。</summary>
        private static void SetTabColors(Button tab, bool selected)
        {
            Color32 gold = new(250, 199, 75, 255);
            Color32 dark = new(15, 15, 17, 255);
            tab.GetComponent<Image>().color = selected ? gold : new Color32(94, 88, 79, 255);
            tab.targetGraphic.color = selected ? gold : dark;
            tab.GetComponentInChildren<Text>(true).color = selected ? dark : new Color32(245, 242, 233, 255);
        }

        /// <summary>刷新本席收支和当前阶段可见的线索。</summary>
        public void Display(BoardDisclosureSync sync, Text summary, Text status, string confirmations)
        {
            int visible = sync.Progress.Phase == AuctionPhase.RareClueAuction ? sync.Clues?.rareOffers?.Length ?? 0 : 0;
            for (int i = visible; i < current.Count; i++) current[i].gameObject.SetActive(false);
            var sheet = sync.Clues;
            var progress = sync.Progress;
            summary.gameObject.SetActive(true);
            NumberText.Set(balance, sheet == null ? "—" : NumberText.Format(sheet.balance));
            NumberText.Set(spent, sheet == null ? "0" : NumberText.Format(sheet.spent));
            if (sheet == null) return;
            if (progress.Phase == AuctionPhase.RareClueAuction)
            {
                summary.gameObject.SetActive(sheet.rareOffers.Length == 0);
                if (sheet.rareOffers.Length == 0) summary.text = "暂无符合条件的拍品";
                bool locked = sheet.rareOffers.Any(x => x.state == AuctionLotState.Bidding && x.leader == sync.LocalSeat);
                for (int i = 0; i < sheet.rareOffers.Length; i++)
                {
                    int index = i;
                    var offer = sheet.rareOffers[i];
                    GetListTile(index).ShowBid(offer, sync.LocalSeat, offer.leader < 0 ? "" : sheet.names[offer.leader], locked,
                        sheet.passed, sheet.balance, () => sync.RequestRareBid(progress.Sequence, index, offer.next));
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(cards);
                status.text = sheet.passed ? "已放弃本轮竞拍" : locked ? "正在领先，遭超价后可重新选择" :
                    "点击按标价出价，成交后扣费";
                if (sheet.rushSeat >= 0) status.text += $"  ·  {sheet.names[sheet.rushSeat]} 已抢拍";
                return;
            }
            if (progress.Phase == AuctionPhase.ClueReview)
            {
                summary.gameObject.SetActive(sheet.waitingForPurchasedClues || sheet.waitingForRareClues);
                if (sheet.waitingForPurchasedClues)
                    summary.text = "<color=#FAC74B><size=32>其他玩家正在查看购买的线索</size></color>";
                else if (sheet.waitingForRareClues)
                    summary.text = "<color=#FAC74B><size=32>其他玩家正在查看拍得的线索</size></color>";
                status.text = confirmations;
                int row = 0;
                var items = sync.View.GetVisibleItems().ToDictionary(item => item.InstanceId);
                foreach (var entry in sync.View.History)
                {
                    if (!sheet.reviewIds.Contains(entry.GrantId)) continue;
                    GetListTile(row).Reveal(entry, items);
                    row++;
                }
                if (sheet.rushReview && sheet.rushSeat >= 0)
                {
                    string owner = sheet.names[sheet.rushSeat];
                    if (string.IsNullOrWhiteSpace(owner)) owner = "抢拍者";
                    status.text = $"{owner} 已发起抢拍  ·  即将进入最终拍卖    ·    {confirmations}";
                    if (row == 0)
                    {
                        string message = sync.LocalSeat == sheet.rushSeat ? $"{owner} 已发起抢拍" : $"{owner} 正在查看线索";
                        summary.gameObject.SetActive(true);
                        summary.text = $"<color=#FAC74B><size=34>{message}</size></color>\n\n即将进入最终拍卖";
                    }
                }
                else if (sheet.rushSeat >= 0)
                {
                    status.text = $"{sheet.names[sheet.rushSeat]} 已抢拍    ·    {confirmations}";
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate(cards);
                return;
            }
            if (progress.Phase != AuctionPhase.PersonalClue)
            {
                if (progress.Phase == AuctionPhase.FinalAuction && !string.IsNullOrEmpty(sheet.auctionSummary))
                    status.text = $"上轮竞拍   {sheet.auctionSummary}";
                return;
            }
            int count = sheet.levels.Length;
            summary.gameObject.SetActive(count == 0);
            if (count == 0) summary.text = "暂无符合条件的线索";
            for (int i = 0; i < count; i++)
            {
                int index = i;
                var tile = GetListTile(i);
                tile.Offer(sheet, index, progress.CanContinue(sync.LocalSeat) && sync.ServerNow < progress.Deadline,
                    () => sync.RequestBuy(progress.Sequence, index));
            }
            LayoutRebuilder.ForceRebuildLayoutImmediate(cards);
            string hint = $"本轮已购 {sheet.purchasedIndices.Length} / {sheet.purchaseLimit}";
            if (sheet.freeRemaining > 0) hint += $"  ·  剩余免费 {sheet.freeRemaining} 次";
            if (sheet.rushSeat >= 0) hint += $"  ·  {sheet.names[sheet.rushSeat]} 已抢拍";
            status.text = $"{hint}     ·     {confirmations}";
        }

        /// <summary>倒序填充本席历史，并按品质、品类和单件占格合并统计。</summary>
        public void RefreshHistory(BoardView view, bool resetScroll = true)
        {
            var history = view.History;
            summaryTable.Display(new AuctionClueSummary(history), resetScroll);
            // 只有记录页的逐件描述需要查询可见藏品。
            var items = view.GetVisibleItems().ToDictionary(item => item.InstanceId);
            historyText.text = AuctionClueText.FormatHistory(history, items);
            // 文本上下留白由场景控制，滚动范围跟随实际折行高度。
            float height = Mathf.Max(records.viewport.rect.height, historyText.preferredHeight - historyText.rectTransform.sizeDelta.y);
            float offset = records.content.anchoredPosition.y;
            // 新记录从顶部插入。向下翻阅时保持当前文字位置，停在顶部时直接显示新记录。
            float addedHeight = height - records.content.rect.height;
            records.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            if (resetScroll) records.StopMovement();
            float y = resetScroll || offset <= 0 ? 0 : Mathf.Clamp(offset + addedHeight, 0, height - records.viewport.rect.height);
            records.content.anchoredPosition = new Vector2(0, y);
        }

        /// <summary>沿用当前公开快照，逐格计算剩余时间。</summary>
        public void RefreshTimers(RareOffer[] offers, double now)
        {
            if (offers == null) return;
            for (int i = 0; i < offers.Length && i < current.Count; i++)
                current[i].RefreshTimer(offers[i], now);
        }

        /// <summary>倒计时归零立即禁用仍显示的购买按钮。</summary>
        public void DisablePurchases()
        {
            foreach (var tile in current) tile.DisablePurchase();
        }

        /// <summary>线索发放区复用预制体实例，由列表布局从顶部自动顺序排列。</summary>
        private AuctionClueTile GetListTile(int index)
        {
            if (index == current.Count)
            {
                AuctionClueTile created = Instantiate(tilePrefab, cards);
                current.Add(created);
                onTileCreated?.Invoke(created.gameObject);
            }
            current[index].PlaceInList(index);
            return current[index];
        }
    }
}
