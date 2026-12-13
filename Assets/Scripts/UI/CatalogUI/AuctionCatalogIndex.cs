using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using AuctionRemake.Data;
using Unity.Profiling;
using UnityEngine;

namespace AuctionRemake.UI
{
    /// <summary>表示拍卖图鉴占格形状的多选筛选标记，None 表示选择「全部」。</summary>
    [Flags]
    public enum AuctionCatalogShapeFilter
    {
        None = 0,
        Grid1x1 = 1 << 0,
        Grid2x1 = 1 << 1,
        Grid1x2 = 1 << 2,
        Grid2x2 = 1 << 3,
        Grid3x2 = 1 << 4,
        Grid2x3 = 1 << 5,
        Grid3x3 = 1 << 6,
        Grid4x3 = 1 << 7,
        Grid3x4 = 1 << 8
    }

    /// <summary>表示拍卖图鉴品质的多选筛选标记，None 表示选择「全部」。</summary>
    [Flags]
    public enum AuctionCatalogQualityFilter
    {
        None = 0,
        C = 1 << 0,
        B = 1 << 1,
        A = 1 << 2,
        S = 1 << 3,
        Z = 1 << 4
    }

    /// <summary>表示拍卖图鉴品类的多选筛选标记，None 表示选择「全部」。</summary>
    [Flags]
    public enum AuctionCatalogCategoryFilter
    {
        None = 0,
        TacticalEquipment = 1 << 0,
        IndustrialSupplies = 1 << 1,
        Jewelry = 1 << 2,
        Media = 1 << 3,
        Memorabilia = 1 << 4,
        Clothing = 1 << 5
    }

    /// <summary>图鉴入口使用的筛选条件，默认值表示三个维度均选全部。</summary>
    public readonly struct AuctionCatalogSearch
    {
        public int? CollectibleId { get; }
        public AuctionCatalogShapeFilter Shape { get; }
        public AuctionCatalogQualityFilter Quality { get; }
        public AuctionCatalogCategoryFilter Category { get; }

        /// <summary>将已显示的轮廓和可选的品质、品类转成手动筛选使用的标记。</summary>
        public AuctionCatalogSearch(Vector2Int shape, int? quality, int? category, int? collectibleId = null)
        {
            CollectibleId = collectibleId;
            Shape = AuctionCatalogIndex.ShapeFlagFromGridSize(shape);
            Quality = AuctionCatalogIndex.QualityFlagFromValue(quality.GetValueOrDefault());
            Category = AuctionCatalogIndex.CategoryFlagFromValue(category.GetValueOrDefault());
        }
    }

    /// <summary>为拍卖图鉴缓存紧凑位掩码记录，支持三组多选标记的实时筛选与平均价值计算。</summary>
    public sealed class AuctionCatalogIndex
    {
        /// <summary>存放一次多选查询按目录顺序命中的条目下标及其平均价值，由索引内部复用缓冲。</summary>
        public sealed class Result
        {
            /// <summary>以只读列表视图暴露复用缓冲的前 Count 个有效下标。</summary>
            private sealed class IndexSlice : IReadOnlyList<int>
            {
                private readonly int[] buffer;
                private int count;

                public int Count => count;

                public int this[int index]
                {
                    get
                    {
                        if ((uint)index >= (uint)count)
                            throw new ArgumentOutOfRangeException(nameof(index));
                        return buffer[index];
                    }
                }

                /// <summary>绑定底层复用下标数组。</summary>
                public IndexSlice(int[] buffer)
                {
                    this.buffer = buffer;
                }

                /// <summary>更新当前有效条目数量。</summary>
                public void SetCount(int value)
                {
                    count = value;
                }

                /// <summary>按顺序枚举当前有效下标。</summary>
                public IEnumerator<int> GetEnumerator()
                {
                    for (int i = 0; i < count; i++)
                        yield return buffer[i];
                }

                /// <summary>返回非泛型枚举器。</summary>
                IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
            }

            internal readonly int[] Buffer;
            private readonly IndexSlice indices;
            private bool hasCachedAverage;
            private int lastCount;
            private long lastTotal;

            public IReadOnlyList<int> Indices => indices;
            public decimal? Average { get; private set; }
            public string AverageDisplay { get; private set; } = "—";

            /// <summary>按最大可能条目数分配复用下标缓冲。</summary>
            internal Result(int capacity)
            {
                Buffer = capacity > 0 ? new int[capacity] : Array.Empty<int>();
                indices = new IndexSlice(Buffer);
            }

            /// <summary>根据最新命中数量与价值总和刷新结果，均价未变时复用显示文本。</summary>
            internal void Update(int count, long total)
            {
                indices.SetCount(count);
                if (count == 0)
                {
                    Average = null;
                    AverageDisplay = "—";
                    hasCachedAverage = false;
                    return;
                }

                if (hasCachedAverage && lastCount == count && lastTotal == total)
                    return;

                Average = (decimal)total / count;
                AverageDisplay = Average.Value.ToString("N2", CultureInfo.InvariantCulture);
                lastCount = count;
                lastTotal = total;
                hasCachedAverage = true;
            }
        }

        /// <summary>保存单条去重藏品的原始下标、价值和三个维度的筛选位掩码。</summary>
        private readonly struct ItemRecord
        {
            public readonly int Id;
            public readonly int EntryIndex;
            public readonly int Value;
            public readonly AuctionCatalogShapeFilter Shape;
            public readonly AuctionCatalogQualityFilter Quality;
            public readonly AuctionCatalogCategoryFilter Category;

            /// <summary>构建紧凑筛选记录。</summary>
            public ItemRecord(
                int id,
                int entryIndex,
                int value,
                AuctionCatalogShapeFilter shape,
                AuctionCatalogQualityFilter quality,
                AuctionCatalogCategoryFilter category)
            {
                Id = id;
                EntryIndex = entryIndex;
                Value = value;
                Shape = shape;
                Quality = quality;
                Category = category;
            }
        }

        private static readonly ProfilerMarker BuildMarker = new("AuctionCatalog.BuildIndex");
        private static readonly ProfilerMarker FindMarker = new("AuctionCatalog.Find");
        private readonly ItemRecord[] records;
        private readonly Result reusableResult;

        /// <summary>将目录中的占格尺寸映射为对应的多选筛选标记，未定义尺寸返回 None。</summary>
        public static AuctionCatalogShapeFilter ShapeFlagFromGridSize(Vector2Int gridSize) => (gridSize.x, gridSize.y) switch
        {
            (1, 1) => AuctionCatalogShapeFilter.Grid1x1,
            (2, 1) => AuctionCatalogShapeFilter.Grid2x1,
            (1, 2) => AuctionCatalogShapeFilter.Grid1x2,
            (2, 2) => AuctionCatalogShapeFilter.Grid2x2,
            (3, 2) => AuctionCatalogShapeFilter.Grid3x2,
            (2, 3) => AuctionCatalogShapeFilter.Grid2x3,
            (3, 3) => AuctionCatalogShapeFilter.Grid3x3,
            (4, 3) => AuctionCatalogShapeFilter.Grid4x3,
            (3, 4) => AuctionCatalogShapeFilter.Grid3x4,
            _ => AuctionCatalogShapeFilter.None
        };

        /// <summary>将目录中的品质数值映射为对应的多选筛选标记，零值或越界返回 None。</summary>
        public static AuctionCatalogQualityFilter QualityFlagFromValue(int quality) =>
            quality is >= 1 and <= 31
                ? (AuctionCatalogQualityFilter)(1 << (quality - 1))
                : AuctionCatalogQualityFilter.None;

        /// <summary>将目录中的品类编号映射为对应的多选筛选标记，零值或越界返回 None。</summary>
        public static AuctionCatalogCategoryFilter CategoryFlagFromValue(int categoryId) =>
            categoryId is >= 1 and <= 31
                ? (AuctionCatalogCategoryFilter)(1 << (categoryId - 1))
                : AuctionCatalogCategoryFilter.None;

        /// <summary>遍历目录一次并按藏品 ID 去重，按价值从高到低排序后提取紧凑的位掩码筛选表。</summary>
        public AuctionCatalogIndex(IReadOnlyList<AuctionCollectibleCatalog.Entry> entries)
        {
            using var marker = BuildMarker.Auto();
            int count = entries?.Count ?? 0;
            var list = new List<ItemRecord>(count);
            var seen = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                var entry = entries[i];
                if (entry == null || !seen.Add(entry.Id))
                    continue;

                list.Add(new ItemRecord(
                    entry.Id,
                    i,
                    entry.Value,
                    ShapeFlagFromGridSize(entry.GridSize),
                    QualityFlagFromValue(entry.Quality),
                    CategoryFlagFromValue(entry.CategoryId)));
            }

            // 按价值从高到低排序，同价位保持目录原始顺序。
            list.Sort((a, b) =>
            {
                int valueOrder = b.Value.CompareTo(a.Value);
                return valueOrder != 0 ? valueOrder : a.EntryIndex.CompareTo(b.EntryIndex);
            });

            records = list.ToArray();
            reusableResult = new Result(records.Length);
        }

        /// <summary>身份已知时只匹配该目录编号，否则按尺寸、品质和品类筛选。</summary>
        public Result Find(
            AuctionCatalogShapeFilter shape,
            AuctionCatalogQualityFilter quality,
            AuctionCatalogCategoryFilter category,
            int? collectibleId = null)
        {
            using var marker = FindMarker.Auto();
            int hitCount = 0;
            long total = 0;
            var buffer = reusableResult.Buffer;
            for (int i = 0; i < records.Length; i++)
            {
                ref readonly var record = ref records[i];
                if (collectibleId.HasValue)
                {
                    if (record.Id != collectibleId.Value) continue;
                    buffer[hitCount++] = record.EntryIndex;
                    total = record.Value;
                    break;
                }
                if ((shape != AuctionCatalogShapeFilter.None && (record.Shape & shape) == 0) ||
                    (quality != AuctionCatalogQualityFilter.None && (record.Quality & quality) == 0) ||
                    (category != AuctionCatalogCategoryFilter.None && (record.Category & category) == 0))
                {
                    continue;
                }

                buffer[hitCount++] = record.EntryIndex;
                total += record.Value;
            }

            reusableResult.Update(hitCount, total);
            return reusableResult;
        }
    }
}
