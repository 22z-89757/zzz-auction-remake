using System;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>拍品的公开竞拍状态。</summary>
    public enum AuctionLotState : byte { Bidding, Sold, Unsold }

    /// <summary>用调用方提供的绝对时间维护单个拍品的有效报价与截止时间。</summary>
    public sealed class AuctionLot
    {
        public long OpeningPrice { get; }
        public long MinimumIncrement { get; }
        public long CurrentPrice { get; private set; }
        public int LeaderSeat { get; private set; } = -1;
        public double Deadline { get; private set; }
        public double ExtensionSeconds { get; }
        public AuctionLotState State { get; private set; }
        public bool IsClosed => State != AuctionLotState.Bidding;
        public long NextPrice => LeaderSeat < 0 ? OpeningPrice :
            CurrentPrice > long.MaxValue - MinimumIncrement ? long.MaxValue : CurrentPrice + MinimumIncrement;

        /// <summary>固定开拍参数，延时为零时保持原截止时间。</summary>
        public AuctionLot(long openingPrice, long minimumIncrement, double deadline, double extensionSeconds)
        {
            if (openingPrice < 0) throw new ArgumentOutOfRangeException(nameof(openingPrice));
            if (minimumIncrement <= 0) throw new ArgumentOutOfRangeException(nameof(minimumIncrement));
            if (!double.IsFinite(deadline)) throw new ArgumentOutOfRangeException(nameof(deadline));
            if (!double.IsFinite(extensionSeconds) || extensionSeconds < 0)
                throw new ArgumentOutOfRangeException(nameof(extensionSeconds));
            OpeningPrice = openingPrice;
            MinimumIncrement = minimumIncrement;
            Deadline = deadline;
            ExtensionSeconds = extensionSeconds;
        }

        /// <summary>接受达到最低价的报价，仅在延时窗口内重置时间。</summary>
        public bool TryBid(int seat, long amount, double now)
        {
            if (IsClosed || !(now < Deadline) || seat < 0 || amount < NextPrice ||
                (LeaderSeat >= 0 && amount - CurrentPrice < MinimumIncrement)) return false;
            LeaderSeat = seat;
            CurrentPrice = amount;
            if (IsInExtensionWindow(now)) Deadline = now + ExtensionSeconds;
            return true;
        }

        /// <summary>仅撤销尚未到期的领先报价，不回滚截止时间。</summary>
        public bool TryWithdraw(int seat, double now)
        {
            if (IsClosed || !(now < Deadline) || seat < 0 || LeaderSeat != seat) return false;
            LeaderSeat = -1;
            CurrentPrice = 0;
            return true;
        }

        /// <summary>首次到期时按有无报价确定结果。</summary>
        public bool TryClose(double now) => now >= Deadline && Close();

        /// <summary>业务层确认无人能够继续竞价时可提前结束。</summary>
        internal bool Close()
        {
            if (IsClosed) return false;
            State = LeaderSeat >= 0 ? AuctionLotState.Sold : AuctionLotState.Unsold;
            return true;
        }

        /// <summary>交付失败时作废成交，保持拍品关闭。</summary>
        internal void CancelSale()
        {
            if (State != AuctionLotState.Sold) return;
            LeaderSeat = -1;
            CurrentPrice = 0;
            State = AuctionLotState.Unsold;
        }

        /// <summary>返回未结束的剩余秒数。</summary>
        public double GetRemainingTime(double now) => IsClosed ? 0 : Math.Max(0, Deadline - now);

        /// <summary>到期瞬间不再允许延时。</summary>
        public bool IsInExtensionWindow(double now) => !IsClosed && now < Deadline && Deadline - now <= ExtensionSeconds;
    }
}
