using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>
    /// 按行优先锁定前 TargetCells 格的无空洞矩形棋盘生成器。
    /// 复用预览工具的目录尺寸权重与确定性 Mulberry32 算法，保证空格仅留在棋盘末尾。
    /// </summary>
    public sealed class GaplessBoardGenerator : IBoardGenerator
    {
        public const int MinDimension = 1;
        public const int MaxDimension = 30;
        private const int EntryRngSalt = 0x517cc1b7;

        /// <summary>汇总同一固定朝向矩形尺寸对应的全部目录条目。</summary>
        private sealed class SizeBucket
        {
            public int Width { get; }
            public int Height { get; }
            public List<AuctionCollectibleCatalog.Entry> Entries { get; }

            /// <summary>创建指定矩形尺寸的候选桶。</summary>
            public SizeBucket(int width, int height)
            {
                Width = width;
                Height = height;
                Entries = new List<AuctionCollectibleCatalog.Entry>();
            }
        }

        /// <summary>与浏览器预览工具逐位一致的 32 位种子混合 + Mulberry32 确定性伪随机数发生器。</summary>
        private struct SeededRng
        {
            private uint state;

            /// <summary>使用与预览工具一致的 32 位哈希混合初始化随机状态。</summary>
            public SeededRng(int seed)
            {
                state = NormalizeSeed(seed);
            }

            /// <summary>返回 [0, 1) 区间的双精度浮点数。</summary>
            public double NextDouble()
            {
                unchecked
                {
                    state += 0x6d2b79f5u;
                    uint t = (state ^ (state >> 15)) * (1u | state);
                    t = (t + ((t ^ (t >> 7)) * (61u | t))) ^ t;
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            }

            /// <summary>返回 [0, maxExclusive) 区间的均匀随机整数。</summary>
            public int NextInt(int maxExclusive)
            {
                int index = (int)(NextDouble() * maxExclusive);
                return index >= maxExclusive ? maxExclusive - 1 : index;
            }

            /// <summary>将整型种子均匀混合为 32 位无符号初始状态，避免相邻种子序列高度相关。</summary>
            private static uint NormalizeSeed(int seed)
            {
                unchecked
                {
                    uint h = (uint)seed ^ 0x9e3779b9u;
                    h = (h ^ (h >> 16)) * 0x85ebca6bu;
                    h = (h ^ (h >> 13)) * 0xc2b2ae35u;
                    return h ^ (h >> 16);
                }
            }
        }

        /// <summary>校验参数与目录后，从左上角按行优先无空洞填充前 TargetCells 格并构建局内棋盘。</summary>
        public AuctionBoard Generate(BoardGenerationRequest request, AuctionCollectibleCatalog catalog)
        {
            if (catalog == null)
                throw new ArgumentNullException(nameof(catalog));
            if (request.Columns < MinDimension || request.Columns > MaxDimension)
                throw new ArgumentOutOfRangeException(nameof(request), $"列数必须在 {MinDimension} 到 {MaxDimension} 之间。");
            if (request.Rows < MinDimension || request.Rows > MaxDimension)
                throw new ArgumentOutOfRangeException(nameof(request), $"行数必须在 {MinDimension} 到 {MaxDimension} 之间。");

            int capacity = request.Columns * request.Rows;
            if (request.TargetCells < 0 || request.TargetCells > capacity)
                throw new ArgumentOutOfRangeException(nameof(request), $"目标占格数必须在 0 到棋盘容量（{capacity}）之间。");

            List<SizeBucket> buckets = BuildSizeBuckets(catalog, out bool hasSingleCell);
            if (request.TargetCells == 0)
                return new AuctionBoard(request.Columns, request.Rows, Array.Empty<BoardItem>());
            if (!hasSingleCell)
                throw new ArgumentException("藏品目录缺少 1×1 单格藏品，无法保证无空洞填满目标区域。", nameof(catalog));

            // 拆成两条确定性随机流：layoutRng 仅驱动矩形尺寸抽样以与 HTML 预览逐格对齐，entryRng 驱动同尺寸内选具体藏品。
            var layoutRng = new SeededRng(request.Seed);
            var entryRng = new SeededRng(unchecked(request.Seed ^ EntryRngSalt));
            var occupied = new bool[capacity];
            var eligible = new List<SizeBucket>(buckets.Count);
            var items = new List<BoardItem>();
            int nextInstanceId = 1;
            int cursor = 0;

            while (cursor < request.TargetCells)
            {
                while (cursor < request.TargetCells && occupied[cursor])
                    cursor++;
                if (cursor >= request.TargetCells)
                    break;

                int x = cursor % request.Columns;
                int y = cursor / request.Columns;
                eligible.Clear();

                for (int i = 0; i < buckets.Count; i++)
                {
                    SizeBucket bucket = buckets[i];
                    if (CanPlaceAt(x, y, bucket.Width, bucket.Height, request.Columns, request.Rows, request.TargetCells, occupied))
                        eligible.Add(bucket);
                }

                SizeBucket chosen = PickWeightedBucket(eligible, ref layoutRng);
                AuctionCollectibleCatalog.Entry entry = chosen.Entries[entryRng.NextInt(chosen.Entries.Count)];

                var cells = new Vector2Int[chosen.Width * chosen.Height];
                int cellWriteIndex = 0;
                for (int dy = 0; dy < chosen.Height; dy++)
                {
                    int rowStart = (y + dy) * request.Columns + x;
                    for (int dx = 0; dx < chosen.Width; dx++)
                    {
                        occupied[rowStart + dx] = true;
                        cells[cellWriteIndex++] = new Vector2Int(x + dx, y + dy);
                    }
                }

                items.Add(new BoardItem(nextInstanceId++, entry.Id, new Vector2Int(x, y), cells));
                cursor++;
            }

            return new AuctionBoard(request.Columns, request.Rows, items);
        }

        /// <summary>校验目录中的矩形条目并按固定朝向 (Width, Height) 升序分桶，以各桶条目数作为相对权重。</summary>
        private static List<SizeBucket> BuildSizeBuckets(AuctionCollectibleCatalog catalog, out bool hasSingleCell)
        {
            var map = new Dictionary<Vector2Int, SizeBucket>();
            hasSingleCell = false;

            IReadOnlyList<AuctionCollectibleCatalog.Entry> entries = catalog.Entries;
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    AuctionCollectibleCatalog.Entry entry = entries[i];
                    if (entry == null)
                        throw new ArgumentException("藏品目录包含空条目。", nameof(catalog));

                    int width = entry.GridSize.x;
                    int height = entry.GridSize.y;
                    if (width <= 0 || height <= 0 || width * height != entry.OccupiedCells)
                        throw new ArgumentException(
                            $"藏品条目（ID={entry.Id}）的网格尺寸 {width}×{height} 与占格数 {entry.OccupiedCells} 不匹配。",
                            nameof(catalog));

                    var key = new Vector2Int(width, height);
                    if (!map.TryGetValue(key, out SizeBucket bucket))
                    {
                        bucket = new SizeBucket(width, height);
                        map.Add(key, bucket);
                    }

                    bucket.Entries.Add(entry);
                    if (width == 1 && height == 1)
                        hasSingleCell = true;
                }
            }

            var buckets = new List<SizeBucket>(map.Values);
            // 与 HTML 预览工具保持相同的 (width, height) 升序排列，确保加权抽取顺序一致。
            buckets.Sort((a, b) =>
            {
                int cmp = a.Width.CompareTo(b.Width);
                return cmp != 0 ? cmp : a.Height.CompareTo(b.Height);
            });
            return buckets;
        }

        /// <summary>判断 width × height 矩形以 (x, y) 为左上角时是否完全落在前 targetCells 格内且未重叠。</summary>
        private static bool CanPlaceAt(
            int x,
            int y,
            int width,
            int height,
            int columns,
            int rows,
            int targetCells,
            bool[] occupied)
        {
            if (x + width > columns || y + height > rows)
                return false;

            for (int dy = 0; dy < height; dy++)
            {
                int rowStart = (y + dy) * columns + x;
                // 同一行内最右格索引必须小于 targetCells，保证不越出前 N 格目标区域。
                if (rowStart + width - 1 >= targetCells)
                    return false;

                for (int dx = 0; dx < width; dx++)
                {
                    if (occupied[rowStart + dx])
                        return false;
                }
            }

            return true;
        }

        /// <summary>在当前步合法尺寸桶中，按各桶目录条目数作为权重随机抽取一个尺寸。</summary>
        private static SizeBucket PickWeightedBucket(List<SizeBucket> candidates, ref SeededRng rng)
        {
            int totalWeight = 0;
            for (int i = 0; i < candidates.Count; i++)
                totalWeight += candidates[i].Entries.Count;

            double threshold = rng.NextDouble() * totalWeight;
            for (int i = 0; i < candidates.Count; i++)
            {
                threshold -= candidates[i].Entries.Count;
                if (threshold < 0.0)
                    return candidates[i];
            }

            return candidates[candidates.Count - 1];
        }
    }
}
