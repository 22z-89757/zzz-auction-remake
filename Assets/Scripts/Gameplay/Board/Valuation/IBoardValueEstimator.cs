namespace AuctionRemake.Gameplay.Board
{
    /// <summary>描述当前棋盘基于已知信息推算出的价值估值区间。</summary>
    public readonly struct BoardValueEstimate
    {
        /// <summary>表示当前暂无可展示估值的结果。</summary>
        public static BoardValueEstimate Empty => default;

        public long Low { get; }
        public long High { get; }
        public bool HasValue { get; }
        public bool IsExact => HasValue && Low == High;

        /// <summary>构造有效的估值上下限区间，保证上限不低于下限。</summary>
        public BoardValueEstimate(long low, long high)
        {
            if (high < low) high = low;
            Low = low;
            High = high;
            HasValue = true;
        }
    }

    /// <summary>定义根据本席棋盘可见视图推算盲盒估值区间的策略接口。</summary>
    public interface IBoardValueEstimator
    {
        /// <summary>根据当前棋盘视图中本席已获授权的信息计算估值区间，供界面刷新展示。</summary>
        BoardValueEstimate Estimate(BoardView view);
    }
}
