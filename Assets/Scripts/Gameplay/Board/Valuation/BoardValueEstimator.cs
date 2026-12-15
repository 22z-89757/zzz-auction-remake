using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>
    /// 默认棋盘估值器：基于藏品目录、已揭示逐件信息与统计类线索历史，
    /// 推算当前已知信息覆盖范围内的严格价值区间（低值 ~ 高值）。
    /// </summary>
    public sealed class BoardValueEstimator : IBoardValueEstimator
    {
        private const Mode UnsupportedGroupModes =
            Mode.KnownQuality | Mode.MostOccupiedCells | Mode.HighestQuality |
            Mode.HighestValue | Mode.RandomItems | Mode.RandomCategories;

        /// <summary>表示一条全量分组统计线索的筛选维度类型。</summary>
        private enum GroupDimension
        {
            All,
            Category,
            Quality,
            OccupiedCells
        }

        /// <summary>标识同一筛选条件的统计分组键，用于合并总价、均价与件数线索。</summary>
        private readonly struct GroupKey : IEquatable<GroupKey>
        {
            public readonly GroupDimension Dimension;
            public readonly int Key;

            /// <summary>构造统计分组键。</summary>
            public GroupKey(GroupDimension dimension, int key)
            {
                Dimension = dimension;
                Key = key;
            }

            /// <summary>比较两个分组键是否指向同一维度与取值。</summary>
            public bool Equals(GroupKey other) => Dimension == other.Dimension && Key == other.Key;

            /// <summary>重写对象相等判断。</summary>
            public override bool Equals(object obj) => obj is GroupKey other && Equals(other);

            /// <summary>生成分组键哈希值。</summary>
            public override int GetHashCode() => ((int)Dimension * 397) ^ Key;
        }

        /// <summary>缓存单件已揭示藏品解析后的已知属性与基础目录区间。</summary>
        private readonly struct ResolvedItem
        {
            public readonly int? ExactValue;
            public readonly int? Category;
            public readonly int? Quality;
            public readonly int? OccupiedCells;
            public readonly Vector2Int? GridSize;
            public readonly int FullMin;
            public readonly int FullMax;
            public readonly bool HasCatalogMatch;

            /// <summary>保存单件的已知约束与未排除已知组时的严格目录区间。</summary>
            public ResolvedItem(
                int? exactValue,
                int? category,
                int? quality,
                int? occupiedCells,
                Vector2Int? gridSize,
                int fullMin,
                int fullMax,
                bool hasCatalogMatch)
            {
                ExactValue = exactValue;
                Category = category;
                Quality = quality;
                OccupiedCells = occupiedCells;
                GridSize = gridSize;
                FullMin = fullMin;
                FullMax = fullMax;
                HasCatalogMatch = hasCatalogMatch;
            }
        }

        /// <summary>保存归属未知单件在组内最低消耗与组外最低贡献，供剩余预算溢出下界计算。</summary>
        private readonly struct AmbiguousCost
        {
            public readonly long InsideMin;
            public readonly long OutsideMin;

            /// <summary>构造归属未知单件的组内外最小代价。</summary>
            public AmbiguousCost(long insideMin, long outsideMin)
            {
                InsideMin = insideMin;
                OutsideMin = outsideMin;
            }
        }

        /// <summary>汇总本局线索历史中提取出的全量分组总价与已知件数。</summary>
        private sealed class StatisticalKnowledge
        {
            public long? AllTotal;
            public readonly Dictionary<int, long> CategoryTotals = new();
            public readonly Dictionary<int, long> QualityTotals = new();
            public readonly Dictionary<int, long> CellTotals = new();
            public readonly Dictionary<int, int> CategoryCounts = new();
            public readonly Dictionary<int, int> QualityCounts = new();
            public readonly Dictionary<int, int> CellCounts = new();

            /// <summary>指示是否至少存在一条已知分组总价（不含全盘总价）。</summary>
            public bool HasGroupTotals =>
                CategoryTotals.Count > 0 || QualityTotals.Count > 0 || CellTotals.Count > 0;
        }

        private readonly AuctionCollectibleCatalog catalog;
        private readonly AuctionCollectibleCatalog.Entry[] entries;
        private readonly Dictionary<int, AuctionCollectibleCatalog.Entry> entriesById;

        /// <summary>注入本地藏品目录并预处理索引，供每次估值时快速筛选。</summary>
        public BoardValueEstimator(AuctionCollectibleCatalog catalog)
        {
            this.catalog = catalog;
            if (catalog == null || catalog.Entries == null)
            {
                entries = Array.Empty<AuctionCollectibleCatalog.Entry>();
                entriesById = new Dictionary<int, AuctionCollectibleCatalog.Entry>();
                return;
            }

            IReadOnlyList<AuctionCollectibleCatalog.Entry> source = catalog.Entries;
            var list = new List<AuctionCollectibleCatalog.Entry>(source.Count);
            entriesById = new Dictionary<int, AuctionCollectibleCatalog.Entry>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                var entry = source[i];
                if (entry == null) continue;
                list.Add(entry);
                if (!entriesById.ContainsKey(entry.Id))
                    entriesById.Add(entry.Id, entry);
            }
            entries = list.ToArray();
        }

        /// <summary>综合本席已揭示单件与线索历史中的统计分组，计算已知覆盖集合的严格价值区间。</summary>
        public BoardValueEstimate Estimate(BoardView view)
        {
            if (view == null || catalog == null)
                return BoardValueEstimate.Empty;

            StatisticalKnowledge stats = ExtractStatisticalKnowledge(view.History);
            if (stats.AllTotal.HasValue)
                return new BoardValueEstimate(stats.AllTotal.Value, stats.AllTotal.Value);

            List<ResolvedItem> items = ResolveVisibleItems(view);
            if (!stats.HasGroupTotals)
                return EstimateItemsOnly(items);

            return EstimateWithGroups(items, stats);
        }

        /// <summary>在没有任何已知总价分组时，直接累加所有已揭示单件的目录严格上下限。</summary>
        private static BoardValueEstimate EstimateItemsOnly(List<ResolvedItem> items)
        {
            long low = 0, high = 0;
            bool any = false;
            for (int i = 0; i < items.Count; i++)
            {
                ResolvedItem item = items[i];
                if (!item.HasCatalogMatch && !item.ExactValue.HasValue) continue;
                low += item.FullMin;
                high += item.FullMax;
                any = true;
            }

            return !any ? BoardValueEstimate.Empty : new BoardValueEstimate(low, high);
        }

        /// <summary>结合已知总价分组与已揭示单件，按跨维度并集收紧与归属防双算模型计算严格区间。</summary>
        private BoardValueEstimate EstimateWithGroups(List<ResolvedItem> items, StatisticalKnowledge stats)
        {
            var catDefiniteLow = new Dictionary<int, long>();
            var qualDefiniteLow = new Dictionary<int, long>();
            var cellDefiniteLow = new Dictionary<int, long>();
            var catDefiniteCount = new Dictionary<int, int>();
            var qualDefiniteCount = new Dictionary<int, int>();
            var cellDefiniteCount = new Dictionary<int, int>();

            // 记录跨维度交叉区统计所需的精确落格下界。
            var cellPairKnownLow = new Dictionary<(int cat, int qual), long>();
            var rowInsideLow = new Dictionary<int, long>();
            var rowOutsideLow = new Dictionary<int, long>();
            var colInsideLow = new Dictionary<int, long>();
            var colOutsideLow = new Dictionary<int, long>();

            long definiteInsideLowSum = 0;
            long cqOnlyDefiniteLowSum = 0;
            long cellOnlyDefiniteLowSum = 0;
            long cqAndCellDefiniteLowSum = 0;

            var unclassified = new List<ResolvedItem>();

            // 第一轮：找出明确属于任意已知总价分组的单件，扣减对应组预算并统计跨维度交集。
            for (int i = 0; i < items.Count; i++)
            {
                ResolvedItem item = items[i];
                bool inCat = item.Category.HasValue && stats.CategoryTotals.ContainsKey(item.Category.Value);
                bool inQual = item.Quality.HasValue && stats.QualityTotals.ContainsKey(item.Quality.Value);
                bool inCell = item.OccupiedCells.HasValue && stats.CellTotals.ContainsKey(item.OccupiedCells.Value);

                if (!inCat && !inQual && !inCell)
                {
                    unclassified.Add(item);
                    continue;
                }

                long minVal = item.FullMin;
                definiteInsideLowSum += minVal;

                if (inCat)
                {
                    AddLong(catDefiniteLow, item.Category.Value, minVal);
                    AddInt(catDefiniteCount, item.Category.Value, 1);
                }
                if (inQual)
                {
                    AddLong(qualDefiniteLow, item.Quality.Value, minVal);
                    AddInt(qualDefiniteCount, item.Quality.Value, 1);
                }
                if (inCell)
                {
                    AddLong(cellDefiniteLow, item.OccupiedCells.Value, minVal);
                    AddInt(cellDefiniteCount, item.OccupiedCells.Value, 1);
                }

                // 统计品类 × 品质交叉区与非交叉区的确定下限。
                if (stats.CategoryTotals.Count > 0 && stats.QualityTotals.Count > 0)
                {
                    if (item.Category.HasValue && item.Quality.HasValue)
                    {
                        var pair = (item.Category.Value, item.Quality.Value);
                        AddLong(cellPairKnownLow, pair, minVal);
                    }
                    else if (inCat && !item.Quality.HasValue)
                    {
                        CheckQualityMembership(item, stats.QualityTotals, out bool canInQ, out bool canOutQ);
                        if (canInQ && !canOutQ) AddLong(rowInsideLow, item.Category.Value, minVal);
                        else if (!canInQ && canOutQ) AddLong(rowOutsideLow, item.Category.Value, minVal);
                    }
                    else if (inQual && !item.Category.HasValue)
                    {
                        CheckCategoryMembership(item, stats.CategoryTotals, out bool canInC, out bool canOutC);
                        if (canInC && !canOutC) AddLong(colInsideLow, item.Quality.Value, minVal);
                        else if (!canInC && canOutC) AddLong(colOutsideLow, item.Quality.Value, minVal);
                    }
                }

                // 统计占格维度与 (品类∪品质) 维度间的确定归属下限。
                bool inCQ = inCat || inQual;
                if (inCQ && inCell) cqAndCellDefiniteLowSum += minVal;
                else if (inCQ && item.OccupiedCells.HasValue) cqOnlyDefiniteLowSum += minVal;
                else if (inCell && item.Category.HasValue && item.Quality.HasValue) cellOnlyDefiniteLowSum += minVal;
            }

            // 计算已知总价分组并集的严格区间 [unionLow, unionHigh]。
            ComputeUnionBounds(
                stats,
                cellPairKnownLow,
                rowInsideLow,
                rowOutsideLow,
                colInsideLow,
                colOutsideLow,
                cqOnlyDefiniteLowSum,
                cellOnlyDefiniteLowSum,
                cqAndCellDefiniteLowSum,
                out long unionLow,
                out long unionHigh);

            long totalLow = unionLow;
            long totalHigh = unionHigh;

            // 第二轮：处理尚未明确归入已知总价分组的单件，结合各组剩余预算/件数与目录判定归属。
            var ambiguousCosts = new List<AmbiguousCost>();
            long inferredInsideLowSum = 0;
            for (int i = 0; i < unclassified.Count; i++)
            {
                ResolvedItem item = unclassified[i];
                if (!item.HasCatalogMatch && !item.ExactValue.HasValue) continue;

                EvaluateOutsideAndInsideReachability(
                    item,
                    stats,
                    catDefiniteLow,
                    qualDefiniteLow,
                    cellDefiniteLow,
                    catDefiniteCount,
                    qualDefiniteCount,
                    cellDefiniteCount,
                    out bool canBeInside,
                    out long insideMin,
                    out bool canBeOutside,
                    out long outsideMin,
                    out long outsideMax);

                if (!canBeInside && canBeOutside)
                {
                    totalLow += outsideMin;
                    totalHigh += outsideMax;
                }
                else if (canBeInside && canBeOutside)
                {
                    totalHigh += outsideMax;
                    ambiguousCosts.Add(new AmbiguousCost(insideMin, outsideMin));
                }
                else if (canBeInside)
                {
                    // 该单件必然落在已知分组内，不额外加值，但记录其最小预算占用以收紧其余归属未知单件。
                    inferredInsideLowSum += insideMin;
                }
                else if (item.ExactValue.HasValue)
                {
                    totalLow += item.ExactValue.Value;
                    totalHigh += item.ExactValue.Value;
                }
            }

            // 若归属未知单件的总最小消耗超出已知并集剩余预算，超出的最小组外贡献安全计入下界。
            if (ambiguousCosts.Count > 0)
            {
                long unionResidualCap = Math.Max(0L, unionHigh - definiteInsideLowSum - inferredInsideLowSum);
                totalLow += ComputeOverflowLowerBound(ambiguousCosts, unionResidualCap);
            }

            if (totalHigh < totalLow) totalHigh = totalLow;
            return new BoardValueEstimate(totalLow, totalHigh);
        }

        /// <summary>按容斥关系计算品类、品质及占格数已知总价分组并集的严格价值区间。</summary>
        private void ComputeUnionBounds(
            StatisticalKnowledge stats,
            Dictionary<(int cat, int qual), long> cellPairKnownLow,
            Dictionary<int, long> rowInsideLow,
            Dictionary<int, long> rowOutsideLow,
            Dictionary<int, long> colInsideLow,
            Dictionary<int, long> colOutsideLow,
            long cqOnlyDefiniteLowSum,
            long cellOnlyDefiniteLowSum,
            long cqAndCellDefiniteLowSum,
            out long unionLow,
            out long unionHigh)
        {
            long sumC = SumValues(stats.CategoryTotals);
            long sumQ = SumValues(stats.QualityTotals);

            long cqLow, cqHigh;
            if (stats.CategoryTotals.Count == 0 || stats.QualityTotals.Count == 0)
            {
                cqLow = cqHigh = sumC + sumQ;
            }
            else
            {
                long rowInterMinSum = 0;
                long rowInterMaxSum = 0;
                foreach (var pair in stats.CategoryTotals)
                {
                    int cat = pair.Key;
                    long total = pair.Value;

                    long knownIn = GetLong(rowInsideLow, cat);
                    long knownOut = GetLong(rowOutsideLow, cat);
                    foreach (var cell in cellPairKnownLow)
                    {
                        if (cell.Key.cat != cat) continue;
                        if (stats.QualityTotals.ContainsKey(cell.Key.qual)) knownIn += cell.Value;
                        else knownOut += cell.Value;
                    }

                    HasCatalogEntriesForCategory(cat, stats.QualityTotals, out bool hasIn, out bool hasOut);
                    long rMin = !hasOut ? total : Math.Min(total, knownIn);
                    long rMax = !hasIn ? 0L : Math.Max(0L, total - knownOut);
                    if (rMin > rMax) rMin = rMax;

                    rowInterMinSum += rMin;
                    rowInterMaxSum += rMax;
                }

                long colInterMinSum = 0;
                long colInterMaxSum = 0;
                foreach (var pair in stats.QualityTotals)
                {
                    int qual = pair.Key;
                    long total = pair.Value;

                    long knownIn = GetLong(colInsideLow, qual);
                    long knownOut = GetLong(colOutsideLow, qual);
                    foreach (var cell in cellPairKnownLow)
                    {
                        if (cell.Key.qual != qual) continue;
                        if (stats.CategoryTotals.ContainsKey(cell.Key.cat)) knownIn += cell.Value;
                        else knownOut += cell.Value;
                    }

                    HasCatalogEntriesForQuality(qual, stats.CategoryTotals, out bool hasIn, out bool hasOut);
                    long cMin = !hasOut ? total : Math.Min(total, knownIn);
                    long cMax = !hasIn ? 0L : Math.Max(0L, total - knownOut);
                    if (cMin > cMax) cMin = cMax;

                    colInterMinSum += cMin;
                    colInterMaxSum += cMax;
                }

                long interMin = Math.Max(rowInterMinSum, colInterMinSum);
                long interMax = Math.Min(rowInterMaxSum, colInterMaxSum);
                if (interMin > interMax) interMin = interMax;

                cqLow = Math.Max(0L, sumC + sumQ - interMax);
                cqHigh = Math.Max(cqLow, sumC + sumQ - interMin);
            }

            if (stats.CellTotals.Count == 0)
            {
                unionLow = cqLow;
                unionHigh = cqHigh;
                return;
            }

            long sumO = SumValues(stats.CellTotals);
            if (stats.CategoryTotals.Count == 0 && stats.QualityTotals.Count == 0)
            {
                unionLow = unionHigh = sumO;
                return;
            }

            // 将占格数分组与 (品类∪品质) 并集再做一次严格容斥收紧。
            long forcedCellInCQ = 0;
            bool anyCellCanOverlapCQ = false;
            foreach (var pair in stats.CellTotals)
            {
                HasCatalogEntriesForCells(pair.Key, stats.CategoryTotals, stats.QualityTotals, out bool hasIn, out bool hasOut);
                if (hasIn) anyCellCanOverlapCQ = true;
                if (!hasOut) forcedCellInCQ += pair.Value;
            }

            long overlapMin = Math.Max(cqAndCellDefiniteLowSum, forcedCellInCQ);
            long overlapMax = !anyCellCanOverlapCQ
                ? 0L
                : Math.Min(Math.Max(0L, cqHigh - cqOnlyDefiniteLowSum), Math.Max(0L, sumO - cellOnlyDefiniteLowSum));
            if (overlapMin > overlapMax) overlapMin = overlapMax;

            unionLow = Math.Max(0L, cqLow + sumO - overlapMax);
            unionHigh = Math.Max(unionLow, cqHigh + sumO - overlapMin);
        }

        /// <summary>检验归属未知单件在已知组内外的所有合法目录候选，并结合剩余预算与件数裁剪不可达分组。</summary>
        private void EvaluateOutsideAndInsideReachability(
            ResolvedItem item,
            StatisticalKnowledge stats,
            Dictionary<int, long> catDefiniteLow,
            Dictionary<int, long> qualDefiniteLow,
            Dictionary<int, long> cellDefiniteLow,
            Dictionary<int, int> catDefiniteCount,
            Dictionary<int, int> qualDefiniteCount,
            Dictionary<int, int> cellDefiniteCount,
            out bool canBeInside,
            out long insideMin,
            out bool canBeOutside,
            out long outsideMin,
            out long outsideMax)
        {
            canBeInside = false;
            insideMin = long.MaxValue;
            canBeOutside = false;
            outsideMin = long.MaxValue;
            outsideMax = 0;

            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (!MatchesItem(entry, item)) continue;

                bool inCat = stats.CategoryTotals.TryGetValue(entry.CategoryId, out long catTotal);
                bool inQual = stats.QualityTotals.TryGetValue(entry.Quality, out long qualTotal);
                bool inCell = stats.CellTotals.TryGetValue(entry.OccupiedCells, out long cellTotal);

                if (inCat || inQual || inCell)
                {
                    // 该候选条目落入至少一个已知总价组，须同时满足所属每个已知组的剩余预算与件数容量。
                    if (inCat && !GroupCanAccept(entry.Value, catTotal, GetLong(catDefiniteLow, entry.CategoryId),
                        stats.CategoryCounts.TryGetValue(entry.CategoryId, out int cLimit), cLimit, GetInt(catDefiniteCount, entry.CategoryId)))
                        continue;
                    if (inQual && !GroupCanAccept(entry.Value, qualTotal, GetLong(qualDefiniteLow, entry.Quality),
                        stats.QualityCounts.TryGetValue(entry.Quality, out int qLimit), qLimit, GetInt(qualDefiniteCount, entry.Quality)))
                        continue;
                    if (inCell && !GroupCanAccept(entry.Value, cellTotal, GetLong(cellDefiniteLow, entry.OccupiedCells),
                        stats.CellCounts.TryGetValue(entry.OccupiedCells, out int oLimit), oLimit, GetInt(cellDefiniteCount, entry.OccupiedCells)))
                        continue;

                    canBeInside = true;
                    if (entry.Value < insideMin) insideMin = entry.Value;
                }
                else
                {
                    canBeOutside = true;
                    if (entry.Value < outsideMin) outsideMin = entry.Value;
                    if (entry.Value > outsideMax) outsideMax = entry.Value;
                }
            }

            if (!canBeInside) insideMin = 0;
            if (!canBeOutside) outsideMin = outsideMax = 0;
        }

        /// <summary>判断单个已知总价分组在扣除已明确归属单件后，是否仍有预算与件数余量容纳目标条目。</summary>
        private static bool GroupCanAccept(
            int candidateValue,
            long groupTotal,
            long definiteLow,
            bool hasCountLimit,
            int countLimit,
            int definiteCount)
        {
            if (hasCountLimit && definiteCount >= countLimit) return false;
            return candidateValue <= groupTotal - definiteLow;
        }

        /// <summary>用线性松弛计算归属未知单件超出已知并集剩余预算时必然溢出的最小组外下界。</summary>
        private static long ComputeOverflowLowerBound(List<AmbiguousCost> costs, long residualCap)
        {
            long totalOutsideMin = 0;
            long totalInsideMin = 0;
            for (int i = 0; i < costs.Count; i++)
            {
                totalOutsideMin += costs[i].OutsideMin;
                totalInsideMin += costs[i].InsideMin;
            }

            if (totalInsideMin <= residualCap) return 0L;
            if (residualCap <= 0L) return totalOutsideMin;

            // 按单位预算可节省的组外下界（OutsideMin / InsideMin）降序贪心填充容量，松弛上界确保溢出下界严格安全。
            costs.Sort((a, b) =>
            {
                double ra = a.InsideMin <= 0 ? double.PositiveInfinity : (double)a.OutsideMin / a.InsideMin;
                double rb = b.InsideMin <= 0 ? double.PositiveInfinity : (double)b.OutsideMin / b.InsideMin;
                return rb.CompareTo(ra);
            });

            long remaining = residualCap;
            double maxSaved = 0d;
            for (int i = 0; i < costs.Count; i++)
            {
                AmbiguousCost cost = costs[i];
                if (cost.InsideMin <= 0)
                {
                    maxSaved += cost.OutsideMin;
                    continue;
                }
                if (remaining <= 0) break;

                if (cost.InsideMin <= remaining)
                {
                    remaining -= cost.InsideMin;
                    maxSaved += cost.OutsideMin;
                }
                else
                {
                    maxSaved += cost.OutsideMin * ((double)remaining / cost.InsideMin);
                    remaining = 0;
                    break;
                }
            }

            long savedUpperBound = (long)Math.Ceiling(maxSaved);
            return Math.Max(0L, totalOutsideMin - savedUpperBound);
        }

        /// <summary>从线索历史提取全量分组的总价、均价与已知件数，仅在件数已知时将均价换算为总价。</summary>
        private static StatisticalKnowledge ExtractStatisticalKnowledge(IReadOnlyList<ClueEntry> history)
        {
            var stats = new StatisticalKnowledge();
            if (history == null || history.Count == 0) return stats;

            var knownCounts = new Dictionary<GroupKey, int>();
            var directTotals = new Dictionary<GroupKey, long>();
            var averages = new Dictionary<GroupKey, double>();

            for (int i = 0; i < history.Count; i++)
            {
                ClueEntry entry = history[i];
                if (entry?.Result == null || string.IsNullOrEmpty(entry.RuleJson)) continue;

                AuctionClueCatalog.Entry rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(entry.RuleJson);
                if (rule == null || !TryBuildGroupKey(rule, out GroupKey key)) continue;

                ClueResult result = entry.Result;
                Effect effects = result.Effects;

                // 记录显式件数统计或无随机全量逐件揭示得到的准确件数。
                if (effects.HasFlag(Effect.ItemCount))
                {
                    knownCounts[key] = result.Count;
                }
                else if ((effects & ClueResult.ItemFields) != 0)
                {
                    knownCounts[key] = result.ItemIds.Count;
                }

                if (effects.HasFlag(Effect.TotalValue))
                {
                    directTotals[key] = result.ValueSum;
                }
                else if (effects.HasFlag(Effect.AverageValue) && result.Count > 0)
                {
                    // 仅保留单件均值，不直接使用 result.ValueSum/Count 作为总价，防止在件数未知时泄露信息。
                    averages[key] = (double)result.ValueSum / result.Count;
                }
            }

            foreach (var pair in knownCounts)
            {
                switch (pair.Key.Dimension)
                {
                    case GroupDimension.Category: stats.CategoryCounts[pair.Key.Key] = pair.Value; break;
                    case GroupDimension.Quality: stats.QualityCounts[pair.Key.Key] = pair.Value; break;
                    case GroupDimension.OccupiedCells: stats.CellCounts[pair.Key.Key] = pair.Value; break;
                }
            }

            foreach (var pair in directTotals)
                RecordGroupTotal(stats, pair.Key, pair.Value);

            // 仅当同筛选条件的件数已通过合法线索得知时，才将平均单件价值合并换算为分组总价。
            foreach (var pair in averages)
            {
                if (directTotals.ContainsKey(pair.Key)) continue;
                if (!knownCounts.TryGetValue(pair.Key, out int count)) continue;

                long total = count <= 0 ? 0L : (long)Math.Round(pair.Value * count, MidpointRounding.AwayFromZero);
                RecordGroupTotal(stats, pair.Key, total);
            }

            // 已知某分组件数为 0 时，其总价必然为 0。
            foreach (var pair in knownCounts)
            {
                if (pair.Value == 0 && !directTotals.ContainsKey(pair.Key))
                    RecordGroupTotal(stats, pair.Key, 0L);
            }

            return stats;
        }

        /// <summary>识别属于全盘或单一维度的无随机全量筛选规则，其余局部/随机规则不作为全量分组。</summary>
        private static bool TryBuildGroupKey(AuctionClueCatalog.Entry rule, out GroupKey key)
        {
            key = default;
            Mode mode = rule.SelectionMode;
            if ((mode & UnsupportedGroupModes) != 0) return false;

            switch (mode)
            {
                case Mode.None:
                    key = new GroupKey(GroupDimension.All, 0);
                    return true;
                case Mode.ByCategory:
                    if (rule.Category == AuctionClueCategory.None) return false;
                    key = new GroupKey(GroupDimension.Category, (int)rule.Category);
                    return true;
                case Mode.ByQuality:
                    if (rule.Quality == AuctionClueQuality.None) return false;
                    key = new GroupKey(GroupDimension.Quality, (int)rule.Quality);
                    return true;
                case Mode.ByOccupiedCells:
                    if (rule.OccupiedCells <= 0) return false;
                    key = new GroupKey(GroupDimension.OccupiedCells, rule.OccupiedCells);
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>将提取到的分组精确总价写入对应维度的统计表。</summary>
        private static void RecordGroupTotal(StatisticalKnowledge stats, GroupKey key, long total)
        {
            switch (key.Dimension)
            {
                case GroupDimension.All: stats.AllTotal = total; break;
                case GroupDimension.Category: stats.CategoryTotals[key.Key] = total; break;
                case GroupDimension.Quality: stats.QualityTotals[key.Key] = total; break;
                case GroupDimension.OccupiedCells: stats.CellTotals[key.Key] = total; break;
            }
        }

        /// <summary>解析视图中全部已揭示单件，补全已知身份对应的目录属性并按形状/占格计算基础区间。</summary>
        private List<ResolvedItem> ResolveVisibleItems(BoardView view)
        {
            var result = new List<ResolvedItem>();
            foreach (var item in view.GetVisibleItems())
            {
                // 身份已知时可从目录唯一确定全部静态属性，确保跨维度归属判断精确。
                if (item.CollectibleId.HasValue && entriesById.TryGetValue(item.CollectibleId.Value, out var exact))
                {
                    result.Add(new ResolvedItem(
                        exact.Value,
                        exact.CategoryId,
                        exact.Quality,
                        exact.OccupiedCells,
                        exact.GridSize,
                        exact.Value,
                        exact.Value,
                        true));
                    continue;
                }

                Vector2Int? gridSize = ComputeOutlineSize(item.Outline);
                int? cells = item.OccupiedCells ?? item.Outline?.Count;
                int? exactValue = item.Value;

                int min = int.MaxValue, max = 0;
                bool matched = false;
                if (exactValue.HasValue)
                {
                    min = max = exactValue.Value;
                    matched = true;
                }
                else
                {
                    for (int i = 0; i < entries.Length; i++)
                    {
                        var entry = entries[i];
                        if (!MatchesConstraints(entry, null, item.Category, item.Quality, gridSize, cells)) continue;
                        if (entry.Value < min) min = entry.Value;
                        if (entry.Value > max) max = entry.Value;
                        matched = true;
                    }
                    if (!matched) min = max = 0;
                }

                result.Add(new ResolvedItem(exactValue, item.Category, item.Quality, cells, gridSize, min, max, matched));
            }

            return result;
        }

        /// <summary>根据轮廓占格坐标计算矩形外接尺寸（宽 × 高）；无轮廓时返回空。</summary>
        private static Vector2Int? ComputeOutlineSize(IReadOnlyList<Vector2Int> outline)
        {
            if (outline == null || outline.Count == 0) return null;

            int minX = int.MaxValue, minY = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue;
            for (int i = 0; i < outline.Count; i++)
            {
                Vector2Int cell = outline[i];
                if (cell.x < minX) minX = cell.x;
                if (cell.y < minY) minY = cell.y;
                if (cell.x > maxX) maxX = cell.x;
                if (cell.y > maxY) maxY = cell.y;
            }

            return new Vector2Int(maxX - minX + 1, maxY - minY + 1);
        }

        /// <summary>判断目录条目是否满足单件全部已知属性，轮廓已知时按具体宽高匹配，否则按占格数兜底。</summary>
        private static bool MatchesItem(AuctionCollectibleCatalog.Entry entry, ResolvedItem item) =>
            MatchesConstraints(entry, item.ExactValue, item.Category, item.Quality, item.GridSize, item.OccupiedCells);

        /// <summary>统一字段过滤：有精确宽高时匹配 GridSize，无宽高但有占格数时匹配 OccupiedCells。</summary>
        private static bool MatchesConstraints(
            AuctionCollectibleCatalog.Entry entry,
            int? exactValue,
            int? category,
            int? quality,
            Vector2Int? gridSize,
            int? occupiedCells)
        {
            if (exactValue.HasValue && entry.Value != exactValue.Value) return false;
            if (category.HasValue && entry.CategoryId != category.Value) return false;
            if (quality.HasValue && entry.Quality != quality.Value) return false;
            if (gridSize.HasValue)
            {
                if (entry.GridSize != gridSize.Value) return false;
            }
            else if (occupiedCells.HasValue && entry.OccupiedCells != occupiedCells.Value)
            {
                return false;
            }

            return true;
        }

        /// <summary>检查某单件的合法目录候选中，是否分别存在落入与不落入已知品质集合的条目。</summary>
        private void CheckQualityMembership(
            ResolvedItem item, Dictionary<int, long> qualityTotals, out bool canIn, out bool canOut)
        {
            canIn = canOut = false;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (!MatchesItem(entry, item)) continue;
                if (qualityTotals.ContainsKey(entry.Quality)) canIn = true;
                else canOut = true;
                if (canIn && canOut) return;
            }
        }

        /// <summary>检查某单件的合法目录候选中，是否分别存在落入与不落入已知品类集合的条目。</summary>
        private void CheckCategoryMembership(
            ResolvedItem item, Dictionary<int, long> categoryTotals, out bool canIn, out bool canOut)
        {
            canIn = canOut = false;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (!MatchesItem(entry, item)) continue;
                if (categoryTotals.ContainsKey(entry.CategoryId)) canIn = true;
                else canOut = true;
                if (canIn && canOut) return;
            }
        }

        /// <summary>检查目录中指定品类下，是否分别存在落入与不落入已知品质集合的藏品。</summary>
        private void HasCatalogEntriesForCategory(
            int categoryId, Dictionary<int, long> qualityTotals, out bool hasIn, out bool hasOut)
        {
            hasIn = hasOut = false;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.CategoryId != categoryId) continue;
                if (qualityTotals.ContainsKey(entry.Quality)) hasIn = true;
                else hasOut = true;
                if (hasIn && hasOut) return;
            }
        }

        /// <summary>检查目录中指定品质下，是否分别存在落入与不落入已知品类集合的藏品。</summary>
        private void HasCatalogEntriesForQuality(
            int quality, Dictionary<int, long> categoryTotals, out bool hasIn, out bool hasOut)
        {
            hasIn = hasOut = false;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.Quality != quality) continue;
                if (categoryTotals.ContainsKey(entry.CategoryId)) hasIn = true;
                else hasOut = true;
                if (hasIn && hasOut) return;
            }
        }

        /// <summary>检查目录中指定占格数下，是否分别存在落入与不落入 (已知品类 ∪ 已知品质) 的藏品。</summary>
        private void HasCatalogEntriesForCells(
            int occupiedCells,
            Dictionary<int, long> categoryTotals,
            Dictionary<int, long> qualityTotals,
            out bool hasIn,
            out bool hasOut)
        {
            hasIn = hasOut = false;
            for (int i = 0; i < entries.Length; i++)
            {
                var entry = entries[i];
                if (entry.OccupiedCells != occupiedCells) continue;
                if (categoryTotals.ContainsKey(entry.CategoryId) || qualityTotals.ContainsKey(entry.Quality))
                    hasIn = true;
                else
                    hasOut = true;
                if (hasIn && hasOut) return;
            }
        }

        /// <summary>累加字典中的长整型数值。</summary>
        private static void AddLong<TKey>(Dictionary<TKey, long> map, TKey key, long delta)
        {
            map.TryGetValue(key, out long current);
            map[key] = current + delta;
        }

        /// <summary>累加字典中的整型计数。</summary>
        private static void AddInt<TKey>(Dictionary<TKey, int> map, TKey key, int delta)
        {
            map.TryGetValue(key, out int current);
            map[key] = current + delta;
        }

        /// <summary>安全读取字典中的长整型值，缺省返回 0。</summary>
        private static long GetLong<TKey>(Dictionary<TKey, long> map, TKey key) =>
            map.TryGetValue(key, out long value) ? value : 0L;

        /// <summary>安全读取字典中的整型值，缺省返回 0。</summary>
        private static int GetInt<TKey>(Dictionary<TKey, int> map, TKey key) =>
            map.TryGetValue(key, out int value) ? value : 0;

        /// <summary>求字典中全部长整型值之和。</summary>
        private static long SumValues<TKey>(Dictionary<TKey, long> map)
        {
            long sum = 0;
            foreach (var pair in map) sum += pair.Value;
            return sum;
        }
    }
}
