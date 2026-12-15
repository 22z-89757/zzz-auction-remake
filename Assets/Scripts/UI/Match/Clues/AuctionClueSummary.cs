using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.UI
{
    /// <summary>仅按已获得的分组统计线索填表，不读取棋盘或逐件揭示结果。</summary>
    internal sealed class AuctionClueSummary
    {
        private const Effect Statistics = Effect.ItemCount | Effect.TotalOccupiedCells | Effect.AverageValue | Effect.TotalValue;

        /// <summary>同一组的统计线索互补，只有件数明确时才在均价和总价之间换算。</summary>
        internal sealed class Row
        {
            public readonly string Name;
            public int? Count { get; private set; }
            public int? Cells { get; private set; }
            public decimal? Average { get; private set; }
            public long? Total { get; private set; }

            /// <summary>记录分组在表格中的名称。</summary>
            public Row(string name) => Name = name;

            /// <summary>只取线索声明的字段，均价计算用的分母不代表获得了件数线索。</summary>
            public void Merge(ClueResult result)
            {
                var effects = result.Effects;
                if (effects.HasFlag(Effect.ItemCount)) Count = result.Count;
                if (effects.HasFlag(Effect.TotalOccupiedCells)) Cells = result.CellSum;
                if (effects.HasFlag(Effect.TotalValue)) Total = result.ValueSum;
                if (effects.HasFlag(Effect.AverageValue) && result.Count > 0)
                    Average = (decimal)result.ValueSum / result.Count;

                if (Count == 0) Total = 0;
                if (Count.GetValueOrDefault() <= 0) return;
                if (Average.HasValue) Total ??= (long)Math.Round(Average.Value * Count.Value);
                if (Total.HasValue) Average ??= (decimal)Total.Value / Count.Value;
            }
        }

        public readonly Row[] Qualities = { new("C"), new("B"), new("A"), new("S"), new("Z") };
        public readonly Row[] Categories =
        {
            new("战术装备"), new("工业物资"), new("珠宝饰品"), new("音像文件"), new("收藏纪念"), new("日用服饰")
        };
        public readonly SortedDictionary<int, Row> Sizes = new();

        /// <summary>按统计线索的明确筛选范围归组，随机抽取和复合筛选不代表整组。</summary>
        public AuctionClueSummary(IReadOnlyList<ClueEntry> history)
        {
            foreach (var entry in history)
            {
                if ((entry.Result.Effects & Statistics) == 0) continue;
                var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(entry.RuleJson);
                switch (rule.SelectionMode)
                {
                    case Mode.ByQuality:
                        Qualities[(int)rule.Quality - 1].Merge(entry.Result);
                        break;
                    case Mode.ByCategory:
                        Categories[(int)rule.Category - 1].Merge(entry.Result);
                        break;
                    case Mode.ByOccupiedCells:
                        int size = rule.OccupiedCells;
                        if (!Sizes.TryGetValue(size, out var row)) Sizes[size] = row = new Row($"{size} 格");
                        row.Merge(entry.Result);
                        break;
                }
            }
        }
    }
}
