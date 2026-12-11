using AuctionRemake.Data;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>描述单次盲盒棋盘生成所需的网格尺寸、目标占格数与随机种子。</summary>
    public readonly struct BoardGenerationRequest
    {
        public int Columns { get; }
        public int Rows { get; }
        public int TargetCells { get; }
        public int Seed { get; }

        /// <summary>构造一次棋盘生成请求，具体范围校验由生成器实现负责。</summary>
        public BoardGenerationRequest(int columns, int rows, int targetCells, int seed)
        {
            Columns = columns;
            Rows = rows;
            TargetCells = targetCells;
            Seed = seed;
        }
    }

    /// <summary>定义服务端按藏品目录与请求参数生成局内盲盒棋盘的策略接口。</summary>
    public interface IBoardGenerator
    {
        /// <summary>根据请求参数与藏品目录生成一份合法的局内棋盘，结果交由开局流程校验并同步给各席位。</summary>
        AuctionBoard Generate(BoardGenerationRequest request, AuctionCollectibleCatalog catalog);
    }
}
