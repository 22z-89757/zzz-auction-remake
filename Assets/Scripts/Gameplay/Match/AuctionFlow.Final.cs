using System;
using System.Linq;
using AuctionRemake.Data;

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
        public long[] adjustDeltas;
        public int remaining;
        public long[] prices;
        public long value;
        public long[] profits;
        public int participantSeats;

        /// <summary>区分本局参拍者和空位，零收益或暂时离线仍是参拍者。</summary>
        public bool HasParticipant(int seat) => (participantSeats & (1 << seat)) != 0;
    }

    /// <summary>最终拍卖共用一件拍品，由服务端维护出价次数和成交结果。</summary>
    public sealed partial class AuctionFlow
    {
        private AuctionLot finalLot;
        private long[] finalAdjustDeltas;
        private int finalHall;
        private int finalLimit;
        private long finalValue;
        private readonly long[] finalPrices = new long[BoardDisclosure.SeatCount];
        private readonly int[] finalCounts = new int[BoardDisclosure.SeatCount];

        /// <summary>最终拍卖每接受一笔有效报价通知一次，补发快照不触发。</summary>
        public event Action FinalBidAccepted;

        /// <summary>最终拍卖从无人报价开始，抢拍者也保留全部出价次数。</summary>
        private void PrepareFinalAuction()
        {
            Array.Clear(finalPrices, 0, finalPrices.Length);
            Array.Clear(finalCounts, 0, finalCounts.Length);
            finalLimit = phaseSettings.FinalBidLimit;
            finalAdjustDeltas = phaseSettings.FinalAdjustDeltas(finalHall);
            finalLot = new AuctionLot(phaseSettings.FinalOpeningPrice(finalHall), phaseSettings.FinalIncrement(finalHall),
                Progress.Deadline, phaseSettings.FinalExtensionSeconds);
        }

        /// <summary>只接受当前在线非领先席的合法金额。断线保留已生效的最终报价，避免撤价影响排名。</summary>
        public bool TryFinalBid(int seat, int sequence, long amount, double now)
        {
            int previous = finalLot?.LeaderSeat ?? -1;
            if (Progress.Phase != AuctionPhase.FinalAuction || Progress.Sequence != sequence ||
                seat < 0 || seat >= BoardDisclosure.SeatCount || (Progress.ActiveSeats & (1 << seat)) == 0 ||
                finalLot.LeaderSeat == seat || finalCounts[seat] >= finalLimit + modifiers[seat].ExtraBids ||
                amount > openingBalances[seat] - spent[seat] || !finalLot.TryBid(seat, amount, now)) return false;

            finalPrices[seat] = amount;
            finalCounts[seat]++;
            Trigger(SkillHook.BidAccepted, seat);
            if (previous >= 0) Trigger(SkillHook.Outbid, previous);
            FinalBidAccepted?.Invoke();
            // 延时只更新截止时间，保持阶段序号以保留客户端编辑状态。
            Publish(new AuctionProgress(sequence, Progress.Round, AuctionPhase.FinalAuction, finalLot.Deadline,
                Progress.ActiveSeats, 0));
            return true;
        }

        /// <summary>计时权归拍品，首次到期才汇总真实价值并直接进入结算。</summary>
        private void TickFinalAuction(double now)
        {
            if (!finalLot.TryClose(now)) return;
            foreach (var item in state.Board.BoardItems)
                if (catalog.TryGetById(item.CollectibleId, out var entry)) finalValue += entry.Value;
            if (finalLot.State == AuctionLotState.Sold) Trigger(SkillHook.LotSold, finalLot.LeaderSeat);
            else Trigger(SkillHook.LotUnsold);
            Advance(Progress.ActiveSeats, now);
        }

        /// <summary>获拍者承担成交价和自身投入，其余参拍者各得净亏损的四分之一，再扣各自投入。</summary>
        private long NetProfit(int seat)
        {
            if ((participantSeats & (1 << seat)) == 0) return 0;
            if (!completed || finalLot?.State != AuctionLotState.Sold) return -spent[seat];
            int winner = finalLot.LeaderSeat;
            long winnerProfit = finalValue - finalLot.CurrentPrice - spent[winner];
            if (seat == winner) return winnerProfit;
            // 固定除以四并舍去余数，空位不分配，也不把空位份额摊给其他人。
            long refund = Math.Max(0L, -winnerProfit) / 4;
            return refund - spent[seat];
        }

        /// <summary>复制排名数据，避免后续报价改写旧快照或在过渡中提前泄露价值。</summary>
        private FinalOffer FinalSnapshot(int seat)
        {
            if (finalLot == null) return null;
            return new FinalOffer
            {
                participantSeats = this.participantSeats,
                leader = finalLot.LeaderSeat, current = finalLot.CurrentPrice, next = finalLot.NextPrice,
                increment = finalLot.MinimumIncrement,
                adjustDeltas = (long[])(finalAdjustDeltas ?? phaseSettings.FinalAdjustDeltas(finalHall)).Clone(),
                remaining = finalLimit + modifiers[seat].ExtraBids - finalCounts[seat],
                prices = (long[])finalPrices.Clone(), value = completed ? finalValue : 0,
                profits = completed ? Enumerable.Range(0, BoardDisclosure.SeatCount).Select(NetProfit).ToArray()
                    : Array.Empty<long>()
            };
        }
    }
}
