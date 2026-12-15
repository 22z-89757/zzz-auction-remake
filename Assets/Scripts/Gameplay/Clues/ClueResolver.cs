using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using JsonUtility = UnityEngine.JsonUtility;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>记录一次已结算的逐件标记和汇总结果，只保存线索允许披露的数据。</summary>
    public sealed class ClueResult
    {
        public const Effect ItemFields = Effect.FullInformation | Effect.OccupiedCells;
        public IReadOnlyList<int> ItemIds { get; }
        public Effect Effects { get; }
        public int Count { get; }
        public long ValueSum { get; }
        public int CellSum { get; }
        public int HighestQuality { get; }

        /// <summary>保存抽取结果，平均价值与总价值复用同一份分子。</summary>
        internal ClueResult(Effect effects, int[] ids, int count, long valueSum, int cellSum, int highestQuality)
        {
            Effects = effects;
            ItemIds = Array.AsReadOnly(ids);
            Count = count;
            ValueSum = valueSum;
            CellSum = cellSum;
            HighestQuality = highestQuality;
        }
    }

    /// <summary>从固定棋盘筛选一次目标，再结算该线索的全部效果。</summary>
    public sealed class ClueResolver
    {
        private readonly AuctionCollectibleCatalog catalog;
        private readonly Random random;

        /// <summary>注入藏品目录与本局可控随机源。</summary>
        public ClueResolver(AuctionCollectibleCatalog catalog, Random random)
        {
            this.catalog = catalog;
            this.random = random ?? throw new ArgumentNullException(nameof(random));
        }

        /// <summary>按实际买家复核预抽结果，仅在随机目标已无法提供新字段时重新抽取。</summary>
        internal bool TryConfirmTargets(BoardDisclosure state, ClueEntry clue, out ClueEntry confirmed)
        {
            confirmed = clue;
            var fields = clue.Result.Effects & ClueResult.ItemFields;
            if (fields == Effect.None || clue.Audience == BoardDisclosure.Public) return true;
            var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(clue.RuleJson);
            if ((rule.SelectionMode & (Mode.RandomItems | Mode.RandomCategories)) == 0) return true;

            // 按品类抽取时只需每个品类仍有新信息，不能因组内个别藏品已知而重抽。
            var categories = rule.SelectionMode.HasFlag(Mode.RandomCategories) ? new HashSet<int>() : null;
            int available = 0;
            foreach (int id in clue.Result.ItemIds)
            {
                if ((fields & ~state.GetTargetedFields(clue.Audience, id)) == 0) continue;
                if (categories == null) available++;
                else if (state.Board.TryGetItem(id, out var item) && catalog.TryGetById(item.CollectibleId, out var entry))
                    categories.Add(entry.CategoryId);
            }
            if ((categories?.Count ?? available) == rule.Count) return true;
            if (!TryResolve(state, clue.Audience, rule, out var result)) return false;
            confirmed = new ClueEntry(clue.GrantId, clue.Audience, clue.RuleJson, result, clue.AuctionPrice);
            return true;
        }

        /// <summary>已知品质只看当前可见内容，随机去重还计入待揭晓的线索。</summary>
        internal bool TryResolve(BoardDisclosure state, int audience, AuctionClueCatalog.Entry clue, out ClueResult result) =>
            TryResolve(state.Board, clue, id => state.GetKnownFields(audience, id), out result,
                id => state.GetTargetedFields(audience, id));

        /// <summary>未预留线索时，仅按已知信息对随机目标去重。</summary>
        public bool TryResolve(AuctionBoard board, AuctionClueCatalog.Entry clue,
            Func<int, Effect> knownFields, out ClueResult result) =>
            TryResolve(board, clue, knownFields, out result, knownFields);

        /// <summary>按授予范围内的已知信息筛选，目标不足时拒绝整条规则。</summary>
        private bool TryResolve(AuctionBoard board, AuctionClueCatalog.Entry clue,
            Func<int, Effect> knownFields, out ClueResult result, Func<int, Effect> targetedFields)
        {
            result = null;
            if (clue == null || !clue.HasValidRule || catalog == null) return false;
            var mode = clue.SelectionMode;
            var effects = clue.RevealEffects;
            const Effect statistics = Effect.ItemCount | Effect.TotalOccupiedCells | Effect.TotalValue |
                Effect.AverageValue | Effect.HighestQuality;
            const Mode supported = Mode.ByCategory | Mode.ByQuality | Mode.ByOccupiedCells | Mode.KnownQuality |
                Mode.MostOccupiedCells | Mode.HighestQuality | Mode.HighestValue | Mode.RandomItems | Mode.RandomCategories;
            if ((mode & ~supported) != 0 || (effects & ~(ClueResult.ItemFields | statistics)) != 0 ||
                mode.HasFlag(Mode.ByCategory) && !Enum.IsDefined(typeof(AuctionClueCategory), clue.Category) ||
                mode.HasFlag(Mode.ByQuality) && !Enum.IsDefined(typeof(AuctionClueQuality), clue.Quality)) return false;

            var candidates = new List<(BoardItem item, AuctionCollectibleCatalog.Entry entry)>();
            foreach (var item in board.BoardItems)
            {
                if (!catalog.TryGetById(item.CollectibleId, out var entry)) return false;
                if (mode.HasFlag(Mode.ByCategory) && entry.CategoryId != (int)clue.Category ||
                    mode.HasFlag(Mode.ByQuality) && entry.Quality != (int)clue.Quality ||
                    mode.HasFlag(Mode.ByOccupiedCells) && item.OccupiedCells.Count != clue.OccupiedCells ||
                    mode.HasFlag(Mode.KnownQuality) && !knownFields(item.InstanceId).HasFlag(Effect.Quality))
                    continue;
                candidates.Add((item, entry));
            }

            if (candidates.Count > 0)
            {
                // 极值先在同一候选集上计算，再求交集。
                int largest = candidates.Max(c => c.item.OccupiedCells.Count);
                int best = candidates.Max(c => c.entry.Quality);
                int dearest = candidates.Max(c => c.entry.Value);
                candidates.RemoveAll(c => mode.HasFlag(Mode.MostOccupiedCells) && c.item.OccupiedCells.Count != largest ||
                    mode.HasFlag(Mode.HighestQuality) && c.entry.Quality != best ||
                    mode.HasFlag(Mode.HighestValue) && c.entry.Value != dearest);
            }

            // 极值的含义由原候选集决定。只在抽样前排除无法补充任何逐件字段的目标。
            var fields = effects & ClueResult.ItemFields;
            if (mode.HasFlag(Mode.RandomItems))
            {
                if (fields != Effect.None)
                    candidates.RemoveAll(c => (fields & ~targetedFields(c.item.InstanceId)) == 0);
                if (!TrySample(candidates, clue.Count)) return false;
            }
            if (mode.HasFlag(Mode.RandomCategories))
            {
                // 每个抽中的品类至少有一件能补充信息，结算仍保留该品类的全部目标。
                var categories = candidates.Where(c => fields == Effect.None || (fields & ~targetedFields(c.item.InstanceId)) != 0)
                    .Select(c => c.entry.CategoryId).Distinct().ToList();
                if (!TrySample(categories, clue.Count)) return false;
                candidates.RemoveAll(c => !categories.Contains(c.entry.CategoryId));
            }

            return TryBuildResult(candidates, effects, out result);
        }

        /// <summary>技能和普通线索共用字段裁剪与统计逻辑，纯统计不得携带实例编号。</summary>
        internal static bool TryBuildResult(List<(BoardItem item, AuctionCollectibleCatalog.Entry entry)> candidates,
            Effect effects, out ClueResult result)
        {
            result = null;
            bool perItem = (effects & ClueResult.ItemFields) != 0;
            if (candidates.Count == 0 && (perItem || (effects & (Effect.AverageValue | Effect.HighestQuality)) != 0))
                return false;
            result = new ClueResult(effects,
                perItem ? candidates.Select(c => c.item.InstanceId).ToArray() : Array.Empty<int>(),
                (effects & (Effect.ItemCount | Effect.AverageValue)) != 0 ? candidates.Count : 0,
                (effects & (Effect.TotalValue | Effect.AverageValue)) != 0 ? candidates.Sum(c => (long)c.entry.Value) : 0,
                effects.HasFlag(Effect.TotalOccupiedCells) ? candidates.Sum(c => c.item.OccupiedCells.Count) : 0,
                effects.HasFlag(Effect.HighestQuality) ? candidates.Max(c => c.entry.Quality) : 0);
            return true;
        }

        /// <summary>部分洗牌后截取前若干项，实现不放回抽取。</summary>
        internal bool TrySample<T>(List<T> values, int count)
        {
            if (values.Count < count) return false;
            for (int i = 0; i < count; i++)
            {
                int pick = random.Next(i, values.Count);
                (values[i], values[pick]) = (values[pick], values[i]);
            }
            values.RemoveRange(count, values.Count - count);
            return true;
        }
    }
}
