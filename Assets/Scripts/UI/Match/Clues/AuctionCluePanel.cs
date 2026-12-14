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
        [SerializeField] private Text[] tableCells;
        private readonly List<AuctionClueTile> current = new();
        private readonly List<AuctionClueTile> history = new();
        private System.Action<GameObject> onTileCreated;

        /// <summary>隐藏头像下的购买标签和场景预览记录，并接入线索按钮音效。</summary>
        public void Initialize(System.Action<GameObject> tileCreatedCallback = null)
        {
            onTileCreated = tileCreatedCallback;
            foreach (var grade in grades)
                if (grade != null) grade.gameObject.SetActive(false);
            foreach (Transform child in records.content) child.gameObject.SetActive(false);
        }

        /// <summary>刷新本席收支和当前阶段可见的线索。</summary>
        public void Display(BoardDisclosureSync sync, Text summary, Text status, string confirmations)
        {
            int visible = sync.Progress.Phase == AuctionPhase.RareClueAuction ? sync.Clues?.rareOffers?.Length ?? 0 : 0;
            for (int i = visible; i < current.Count; i++) current[i].gameObject.SetActive(false);
            var sheet = sync.Clues;
            var progress = sync.Progress;
            summary.gameObject.SetActive(true);
            balance.text = sheet == null ? "—" : sheet.balance.ToString("N0");
            spent.text = sheet == null ? "0" : sheet.spent.ToString("N0");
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
                // 无本批线索的席位保留空栏，确认人数只显示在状态区；有线索时统一从列表顶部排列。
                summary.gameObject.SetActive(false);
                status.text = confirmations;
                int row = 0;
                foreach (var entry in sync.View.History)
                {
                    if (!sheet.reviewIds.Contains(entry.GrantId)) continue;
                    GetListTile(row).Reveal(entry, sync.View);
                    row++;
                }
                if (sheet.rushReview && sheet.rushSeat >= 0)
                {
                    string owner = sheet.names[sheet.rushSeat];
                    status.text = $"{owner} 已发起抢拍  ·  即将进入最终拍卖    ·    {confirmations}";
                    if (row == 0)
                    {
                        summary.gameObject.SetActive(true);
                        summary.text = $"<color=#FAC74B><size=34>{owner} 已发起抢拍</size></color>\n\n即将进入最终拍卖";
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

        /// <summary>从本席历史倒序填充可滚动记录，并汇总已取得品质的逐件信息。</summary>
        public void RefreshHistory(BoardView view)
        {
            foreach (var tile in history) tile.gameObject.SetActive(false);
            var entries = view.History;
            for (int i = 0; i < entries.Count; i++)
                GetTile(history, records.content, i, 24, i).Reveal(entries[entries.Count - 1 - i], view);
            records.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(652, entries.Count * 173 + 16));
            records.verticalNormalizedPosition = 1;
            var items = view.GetVisibleItems().ToList();
            for (int i = 0; i < tableCells.Length / 3; i++)
            {
                var group = items.Where(item => item.Quality == i + 1).ToList();
                int cells = group.Sum(item => item.OccupiedCells ?? item.Outline?.Count ?? 0);
                tableCells[i * 3].text = group.Count.ToString();
                tableCells[i * 3 + 1].text = cells > 0 ? cells.ToString() : "—";
                tableCells[i * 3 + 2].text = group.Any(item => item.Value.HasValue)
                    ? group.Sum(item => (long)(item.Value ?? 0)).ToString("N0") : "—";
            }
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

        /// <summary>历史记录区按手动偏移复用同一个预制体的实例。</summary>
        private AuctionClueTile GetTile(List<AuctionClueTile> pool, RectTransform parent, int index, float left, int row)
        {
            if (index == pool.Count)
            {
                AuctionClueTile created = Instantiate(tilePrefab, parent);
                pool.Add(created);
                onTileCreated?.Invoke(created.gameObject);
            }
            pool[index].Place(row, left);
            return pool[index];
        }
    }
}
