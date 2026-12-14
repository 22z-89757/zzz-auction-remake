using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>管理每局唯一一次抢拍，待当前阶段及其线索揭晓结束后单独揭晓抢拍奖励。</summary>
    public sealed partial class AuctionFlow
    {
        private int rushSeat = -1;
        private bool rushRevealed;
        private bool rushing;
        private readonly List<ClueEntry> rushClues = new();

        /// <summary>开局清空抢拍归属和待揭晓的抢拍私密线索。</summary>
        private void ResetRush()
        {
            rushSeat = -1;
            rushRevealed = false;
            rushing = false;
            rushClues.Clear();
        }

        /// <summary>读取当前回合和场次对应的抢拍费用；前两回合或非线索回合返回 0。</summary>
        private int CurrentRushFee() => Progress.Round >= 3 && Progress.Round <= MaxRounds
            ? phaseSettings.RushFee(Progress.Round, finalHall) : 0;

        /// <summary>计算席位在当前珍贵拍卖中已被未结拍领先报价冻结的金额。</summary>
        private long LeadingRareCommitment(int seat)
        {
            if (Progress.Phase != AuctionPhase.RareClueAuction) return 0;
            var leading = lots.Find(lot => !lot.Auction.IsClosed && lot.Auction.LeaderSeat == seat)?.Auction;
            return leading?.CurrentPrice ?? 0;
        }

        /// <summary>判断当前阶段是否允许接收抢拍请求。</summary>
        private bool IsRushPhase() =>
            Progress.Phase == AuctionPhase.PersonalClue ||
            Progress.Phase == AuctionPhase.ClueReview ||
            Progress.Phase == AuctionPhase.RareClueAuction;

        /// <summary>校验指定席位当前是否具备发起抢拍的资格和足够余额，前两回合禁止抢拍。</summary>
        private bool CanRushSeat(int seat, double now, bool checkTime)
        {
            if (state == null || rushSeat >= 0 || !IsRushPhase() ||
                Progress.Round < 3 || Progress.Round > MaxRounds ||
                seat < 0 || seat >= BoardDisclosure.SeatCount ||
                (Progress.ActiveSeats & (1 << seat)) == 0) return false;
            if (checkTime)
            {
                if (Progress.Phase == AuctionPhase.RareClueAuction)
                {
                    if (settling || !lots.Any(lot => !lot.Auction.IsClosed)) return false;
                }
                else if (now >= Progress.Deadline) return false;
            }
            long available = openingBalances[seat] - spent[seat] - LeadingRareCommitment(seat);
            // 抢拍只收取抢拍费，最终报价由玩家自行决定。
            return available >= CurrentRushFee();
        }

        /// <summary>首位合法发起者立即扣费并锁定抢拍，当前阶段仍可正常交易和揭晓。</summary>
        public bool TryRush(int seat, int sequence, double now)
        {
            if (Progress.Phase == AuctionPhase.RareClueAuction && generator != null)
                TickRareAuction(now);
            if (sequence != Progress.Sequence || !CanRushSeat(seat, now, true)) return false;

            int fee = CurrentRushFee();
            rushSeat = seat;
            spent[seat] += fee;
            ReserveRushClues(seat, 1);

            rushing = true;
            try { Trigger(SkillHook.RushTriggered, seat); }
            finally { rushing = false; }

            // 扣完抢拍费后可能已无人能继续加价，检查珍贵拍卖是否提前结拍。
            if (Progress.Phase == AuctionPhase.RareClueAuction && generator != null)
            {
                if (!CheckAuctionEnd(now)) Publish(Progress);
            }
            else
            {
                Publish(Progress);
            }
            return true;
        }

        /// <summary>从个人线索池抽取仅发起者可见的私密线索，先预留，等 8 秒抢拍揭晓阶段统一揭示。</summary>
        private int ReserveRushClues(int seat, int count)
        {
            int added = 0;
            if (count <= 0) return 0;
            var reserved = new HashSet<string>();
            // 当前阶段尚可成交，抢拍奖励不能占用已展示的候选或拍品。
            if (Progress.Phase == AuctionPhase.PersonalClue)
                reserved.UnionWith(offers.SelectMany(list => list).Select(clue => clue.RuleJson));
            else if (Progress.Phase == AuctionPhase.RareClueAuction)
                reserved.UnionWith(lots.Select(lot => lot.Clue.RuleJson));
            foreach (var clue in Draw(AuctionClueChannel.Buy, seat, reserved))
            {
                if (usedRules.Contains(clue.RuleJson) || !state.TryReserve(clue)) continue;
                usedRules.Add(clue.RuleJson);
                rushClues.Add(clue);
                if (++added >= count) break;
            }
            return added;
        }

        /// <summary>当前批次揭晓完毕后单独揭晓抢拍线索，随后进入最终拍卖过渡。</summary>
        private bool TryInterceptAdvance(int active, double now)
        {
            // 购买或拍卖有待揭晓线索时，先由 Advance 进入常规查看，查看结束后再接管。
            if (rushSeat < 0 || !IsRushPhase() || reviewBatch.Count > 0) return false;

            if (!rushRevealed)
            {
                rushRevealed = true;
                reviewBatch.AddRange(rushClues);
                rushClues.Clear();
                EnterReview(AuctionClueChannel.None, active, now);
                return true;
            }

            Trigger(SkillHook.RoundEnd, active: active);
            float duration = phaseSettings.Transition;
            Publish(new AuctionProgress(Progress.Sequence + 1, Progress.Round, AuctionPhase.Transition,
                now + duration, active, 0, AuctionPhase.FinalAuction, duration));
            return true;
        }
    }
}
