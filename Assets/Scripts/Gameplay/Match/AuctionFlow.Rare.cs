using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>广播给所有席位的线索作用说明和竞价信息，不含实际目标与答案。</summary>
    [Serializable]
    public sealed class RareOffer
    {
        public int level;
        public string description;
        public AuctionClueRevealEffects effects;
        public int leader;
        public long current;
        public long next;
        public double deadline;
        public double extensionSeconds;
        public AuctionLotState state;
    }

    /// <summary>服务端统一维护三条珍贵线索的有效报价，结拍后只向获拍席位发放。</summary>
    public sealed partial class AuctionFlow
    {
        /// <summary>保留开拍时抽到的结果和价格配置，后续报价不再抽取。</summary>
        private sealed class RareLot
        {
            public readonly ClueEntry Clue;
            public readonly AuctionLot Auction;
            private readonly AuctionClueCatalog.Entry rule;

            /// <summary>绑定固定线索和本场独立竞拍参数。</summary>
            public RareLot(ClueEntry clue, AuctionPhaseSettings settings, int hall, double deadline)
            {
                Clue = clue;
                rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(clue.RuleJson);
                Auction = new AuctionLot(settings.RareOpeningPriceForHall(hall), settings.RareIncrementForHall(hall),
                    deadline, settings.RareExtensionSeconds);
            }

            /// <summary>只发送报价、时间和公开属性，不包含线索答案。</summary>
            public RareOffer Quote() => new RareOffer
            {
                level = rule.Level, description = rule.Text, effects = rule.RevealEffects,
                leader = Auction.LeaderSeat,
                current = Auction.CurrentPrice, next = Auction.NextPrice, deadline = Auction.Deadline,
                extensionSeconds = Auction.ExtensionSeconds, state = Auction.State
            };
        }

        private readonly List<RareLot> lots = new();
        private int passedSeats;
        private string lastAuction = "";
        private bool settling;

        /// <summary>每次有效出价仅通知一次拍品下标，放弃和状态补发不触发。</summary>
        public event Action<int> RareBidAccepted;

        /// <summary>用公共已知字段筛选全场共用的拍品，开拍前不提交任何揭示。</summary>
        private void OpenRareAuction()
        {
            lots.Clear();
            passedSeats = 0;
            lastAuction = "";
            foreach (var clue in Draw(AuctionClueChannel.Bid, BoardDisclosure.Public, new HashSet<string>()).Take(3))
                lots.Add(new RareLot(clue, phaseSettings, finalHall, Progress.Deadline));
        }

        /// <summary>核对客户端看到的确切报价，避免并发时按更高的价格自动代拍。下标 -1 表示放弃本轮。</summary>
        public bool TryRareBid(int seat, int sequence, int index, long amount, double now)
        {
            if (settling || Progress.Phase != AuctionPhase.RareClueAuction || sequence != Progress.Sequence ||
                seat < 0 || seat >= BoardDisclosure.SeatCount) return false;
            // RPC 可能先于本帧 Tick 到达，先提交到期成交并刷新余额和领先资格。
            TickRareAuction(now);
            if (Progress.Sequence != sequence || !CanBid(seat)) return false;
            if (index == -1 && amount == 0)
                passedSeats |= 1 << seat;
            else
            {
                if (index < 0 || index >= lots.Count) return false;
                var auction = lots[index].Auction;
                int previous = auction.LeaderSeat;
                if (amount != auction.NextPrice || amount > openingBalances[seat] - spent[seat] ||
                    !auction.TryBid(seat, amount, now)) return false;
                Trigger(SkillHook.BidAccepted, seat);
                if (previous >= 0) Trigger(SkillHook.Outbid, previous);
                RareBidAccepted?.Invoke(index);
            }
            if (!CheckAuctionEnd(now)) Publish(Progress);
            return true;
        }

        /// <summary>已成交记录不再占用席位的领先资格。</summary>
        private bool CanBid(int seat) => (Progress.ActiveSeats & ~passedSeats & (1 << seat)) != 0 &&
            !lots.Any(lot => !lot.Auction.IsClosed && lot.Auction.LeaderSeat == seat);

        /// <summary>仅在拍品结拍时推送变化，同一帧到期的拍品合并发布。</summary>
        private void TickRareAuction(double now)
        {
            if (settling) return;
            if (SettleRareLots(now, false) && !CheckAuctionEnd(now)) Publish(Progress);
        }

        /// <summary>先结算全部到期项，结算期间禁止再次提交报价。</summary>
        private bool SettleRareLots(double now, bool force)
        {
            bool changed = false;
            settling = true;
            try
            {
                foreach (var lot in lots)
                {
                    var auction = lot.Auction;
                    if (!(force ? auction.Close() : auction.TryClose(now))) continue;
                    changed = true;
                    if (auction.State == AuctionLotState.Sold) SettleRareLot(lot);
                    if (auction.State == AuctionLotState.Sold) Trigger(SkillHook.LotSold, auction.LeaderSeat);
                    else Trigger(SkillHook.LotUnsold);
                }
            }
            finally
            {
                settling = false;
            }
            return changed;
        }

        /// <summary>独立结拍时立即扣款，全部结拍后才统一揭示本批私密线索。</summary>
        private void SettleRareLot(RareLot lot)
        {
            var clue = lot.Clue;
            var auction = lot.Auction;
            if (ReserveClue(new ClueEntry(clue.GrantId, auction.LeaderSeat, clue.RuleJson,
                clue.Result, auction.CurrentPrice)))
                spent[auction.LeaderSeat] += auction.CurrentPrice;
            else
                auction.CancelSale();
        }

        /// <summary>仅在全部结束或没有席位能够继续出价时推进。</summary>
        private bool CheckAuctionEnd(double now)
        {
            for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++)
            {
                if ((Progress.ActiveSeats & ~passedSeats & (1 << seat)) == 0) continue;
                long balance = openingBalances[seat] - spent[seat];
                // 领先者可能先成交，随后用剩余余额竞拍截止更晚的线索。
                var leading = lots.Find(x => !x.Auction.IsClosed && x.Auction.LeaderSeat == seat)?.Auction;
                foreach (var lot in lots)
                {
                    var target = lot.Auction;
                    if (target.IsClosed || target == leading) continue;
                    if (leading != null && leading.Deadline >= target.Deadline) continue;
                    if (target.NextPrice <= balance - (leading?.CurrentPrice ?? 0)) return false;
                }
            }
            SettleRareLots(now, true);
            Advance(Progress.ActiveSeats, now);
            return true;
        }

        /// <summary>按开拍顺序汇总结果，阶段切换前保留稳定的拍品下标。</summary>
        private void FinishRareAuction()
        {
            lastAuction = string.Join("  /  ", lots.Select(lot => lot.Auction.State == AuctionLotState.Sold
                ? $"{playerNames[lot.Auction.LeaderSeat]} {lot.Auction.CurrentPrice.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)}" : "流拍"));
            lots.Clear();
        }
    }
}
