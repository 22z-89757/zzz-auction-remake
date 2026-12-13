using System;
using AuctionRemake.Data;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>描述单次盲盒棋盘生成所需的网格尺寸、目标占格数与随机种子。</summary>
    public readonly struct BoardGenerationRequest
    {
        private readonly int minTargetCells;
        private readonly int maxTargetCells;

        public int Columns { get; }
        public int Rows { get; }
        public int TargetCells { get; }
        public int Seed { get; }

        /// <summary>指定固定占格数，供精确布局和回归校验使用。</summary>
        public BoardGenerationRequest(int columns, int rows, int targetCells, int seed)
        {
            Columns = columns;
            Rows = rows;
            minTargetCells = targetCells;
            maxTargetCells = targetCells;
            TargetCells = targetCells;
            Seed = seed;
        }

        /// <summary>按本局种子在闭区间内抽取一次占格数，生成和同步共用这次结果。</summary>
        public BoardGenerationRequest(int columns, int rows, int minTargetCells, int maxTargetCells, int seed)
            : this(columns, rows, minTargetCells, seed)
        {
            if (minTargetCells < 0 || minTargetCells > maxTargetCells || maxTargetCells > columns * rows)
                throw new ArgumentException("目标占格区间应满足 0 ≤ 下限 ≤ 上限 ≤ 棋盘容量。");

            this.maxTargetCells = maxTargetCells;
            // 单独抽取占格数，避免改变棋盘布局和藏品的随机序列。
            TargetCells = new Random(seed).Next(minTargetCells, checked(maxTargetCells + 1));
        }

        /// <summary>沿用同一尺寸和区间，以新种子重新抽取目标占格数。</summary>
        public BoardGenerationRequest WithSeed(int seed) =>
            new BoardGenerationRequest(Columns, Rows, minTargetCells, maxTargetCells, seed);
    }

    /// <summary>定义服务端按藏品目录与请求参数生成局内盲盒棋盘的策略接口。</summary>
    public interface IBoardGenerator
    {
        /// <summary>根据请求参数与藏品目录生成一份合法的局内棋盘，结果交由开局流程校验并同步给各席位。</summary>
        AuctionBoard Generate(BoardGenerationRequest request, AuctionCollectibleCatalog catalog);
    }
}
