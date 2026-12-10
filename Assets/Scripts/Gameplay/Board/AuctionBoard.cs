using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>保存单个实例的位置与实际占用的绝对格坐标。</summary>
    public sealed class BoardItem
    {
        public int InstanceId { get; }
        public int CollectibleId { get; }
        public Vector2Int Position { get; }
        public IReadOnlyList<Vector2Int> OccupiedCells { get; }

        /// <summary>复制摆放结果，避免外部修改本局布局。</summary>
        public BoardItem(int instanceId, int collectibleId, Vector2Int position, IEnumerable<Vector2Int> occupiedCells)
        {
            InstanceId = instanceId;
            CollectibleId = collectibleId;
            Position = position;
            OccupiedCells = Array.AsReadOnly(occupiedCells.ToArray());
            if (OccupiedCells.Count == 0)
                throw new ArgumentException("藏品必须占用至少一格。", nameof(occupiedCells));
        }
    }

    /// <summary>索引一局固定布局中的实例和占用格。</summary>
    public sealed class AuctionBoard
    {
        private readonly Dictionary<int, BoardItem> byId = new();
        private readonly Dictionary<Vector2Int, BoardItem> byCell = new();
        public int Width { get; }
        public int Height { get; }
        public IReadOnlyList<BoardItem> BoardItems { get; }

        /// <summary>验证实例唯一、位置有效且占格互不重叠。</summary>
        public AuctionBoard(int width, int height, IEnumerable<BoardItem> items)
        {
            if (width <= 0 || height <= 0)
                throw new ArgumentException("棋盘宽高须为正值。");
            Width = width;
            Height = height;
            BoardItems = Array.AsReadOnly(items.ToArray());
            foreach (var item in BoardItems)
            {
                if (item == null || !Contains(item.Position) || !byId.TryAdd(item.InstanceId, item))
                    throw new ArgumentException("藏品位置无效或实例 ID 重复。", nameof(items));
                foreach (var cell in item.OccupiedCells)
                    if (!Contains(cell) || !byCell.TryAdd(cell, item))
                        throw new ArgumentException("占格越界或重叠。", nameof(items));
            }
        }

        /// <summary>判断绝对坐标是否属于棋盘。</summary>
        private bool Contains(Vector2Int cell) =>
            cell.x >= 0 && cell.x < Width && cell.y >= 0 && cell.y < Height;

        /// <summary>按本局实例编号查询藏品。</summary>
        public bool TryGetItem(int instanceId, out BoardItem item) => byId.TryGetValue(instanceId, out item);

        /// <summary>查询指定格上实际摆放的藏品。</summary>
        public bool TryGetAt(Vector2Int cell, out BoardItem item) => byCell.TryGetValue(cell, out item);
    }
}
