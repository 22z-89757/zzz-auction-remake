using System;
using System.Linq;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>各席共用的最新报价与本席剩余次数。盲盒价值和收支只在结算公开。</summary>
    [Serializable]
    public sealed class FinalOffer
    {
        public int leader;
        public long current;
        public long next;
        public long increment;
        public int remaining;
        public long[] prices;
        public long value;
        public long[] profits;
    }

    /// <summary>最终拍卖共用一件拍品，由服务端维护出价次数和成交结果。</summary>
    public sealed partial class AuctionFlow
    {
        private AuctionLot finalLot;
        private int finalHall;
        private int finalLimit;
        private long finalValue;
        private readonly long[] finalPrices = new long[BoardDisclosure.SeatCount];
        private readonly int[] finalCounts = new int[BoardDisclosure.SeatCount];

        /// <summary>过渡结束后固定场次价格和延时参数。</summary>
        private void PrepareFinalAuction()
        {
            Array.Clear(finalPrices, 0, finalPrices.Length);
            Array.Clear(finalCounts, 0, finalCounts.Length);
            finalLimit = phaseSettings.FinalBidLimit;
            finalLot = new AuctionLot(phaseSettings.FinalOpeningPrice(finalHall), phaseSettings.FinalIncrement(finalHall),
                Progress.Deadline, phaseSettings.FinalExtensionSeconds);
        }

        /// <summary>只接受当前在线非领先席的合法金额。断线保留已生效的最终报价，避免撤价影响排名。</summary>
        public bool TryFinalBid(int seat, int sequence, long amount, double now)
        {
            if (Progress.Phase != AuctionPhase.FinalAuction || Progress.Sequence != sequence ||
                seat < 0 || seat >= BoardDisclosure.SeatCount || (Progress.ActiveSeats & (1 << seat)) == 0 ||
                finalLot.LeaderSeat == seat || finalCounts[seat] >= finalLimit ||
                amount > openingBalances[seat] - spent[seat] || !finalLot.TryBid(seat, amount, now)) return false;

            finalPrices[seat] = amount;
            finalCounts[seat]++;
            // 延时只更新截止时间，保持阶段序号以保留客户端编辑状态。
            Publish(new AuctionProgress(sequence, Progress.Round, AuctionPhase.FinalAuction, finalLot.Deadline,
                Progress.ActiveSeats, 0));
            return true;
        }

        /// <summary>计时权归拍品，首次到期才汇总真实价值并进入结算过渡。</summary>
        private void TickFinalAuction(double now)
        {
            if (!finalLot.TryClose(now)) return;
            foreach (var item in state.Board.BoardItems)
                if (catalog.TryGetById(item.CollectibleId, out var entry)) finalValue += entry.Value;
            Advance(Progress.ActiveSeats, now);
        }

        /// <summary>从原始余额独立计算收支，重复补发不重复扣款。超额返还按整数向下取整。</summary>
        private long NetProfit(int seat)
        {
            long profit = -spent[seat];
            if (!completed || finalLot?.State != AuctionLotState.Sold) return profit;
            long difference = finalValue - finalLot.CurrentPrice;
            return profit + (seat == finalLot.LeaderSeat ? difference : Math.Max(0L, -difference) / 4);
        }

        /// <summary>复制排名数据，避免后续报价改写旧快照或在过渡中提前泄露价值。</summary>
        private FinalOffer FinalSnapshot(int seat)
        {
            if (finalLot == null) return null;
            return new FinalOffer
            {
                leader = finalLot.LeaderSeat, current = finalLot.CurrentPrice, next = finalLot.NextPrice,
                increment = finalLot.MinimumIncrement, remaining = finalLimit - finalCounts[seat],
                prices = (long[])finalPrices.Clone(), value = completed ? finalValue : 0,
                profits = completed ? Enumerable.Range(0, BoardDisclosure.SeatCount).Select(NetProfit).ToArray()
                    : Array.Empty<long>()
            };
        }
    }
}
