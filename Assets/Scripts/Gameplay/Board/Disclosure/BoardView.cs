using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>面向界面的单件信息；每个字段只在取得对应权限后有值。</summary>
    public sealed class VisibleBoardItem
    {
        public int InstanceId { get; }
        /// <summary>仅在已揭示身份时提供用于图鉴精确定位的目录编号。</summary>
        public int? CollectibleId { get; }
        public Vector2Int? Position { get; }
        public IReadOnlyList<Vector2Int> Outline { get; }
        public string Name { get; }
        public Sprite Icon { get; }
        public Sprite GridIcon { get; }
        public int? Quality { get; }
        public int? Category { get; }
        public string CategoryName { get; }
        public Sprite CategoryIcon { get; }
        public int? Value { get; }
        public int? OccupiedCells { get; }

        /// <summary>按揭示标记投影目录属性和几何信息。</summary>
        internal VisibleBoardItem(BoardItem item, AuctionCollectibleCatalog.Entry data, Effect fields)
        {
            InstanceId = item.InstanceId;
            // 品质或品类只定位到左上角，实际占格仍由轮廓权限单独控制。
            if ((fields & (Effect.Outline | Effect.Quality | Effect.Category)) != 0)
                Position = item.Position;
            if (fields.HasFlag(Effect.Outline))
                Outline = item.OccupiedCells;
            if (fields.HasFlag(Effect.Identity))
            {
                CollectibleId = item.CollectibleId;
                Name = data.DisplayName;
                Icon = data.OriginalIcon;
                GridIcon = data.GridIcon;
            }
            if (fields.HasFlag(Effect.Quality)) Quality = data.Quality;
            if (fields.HasFlag(Effect.Category))
            {
                Category = data.CategoryId;
                CategoryName = data.CategoryName;
                CategoryIcon = data.CategoryIcon;
            }
            if (fields.HasFlag(Effect.Value)) Value = data.Value;
            if (fields.HasFlag(Effect.OccupiedCells)) OccupiedCells = item.OccupiedCells.Count;
        }
    }

    /// <summary>缓存单席布局、揭示位和历史，在缺包时请求完整恢复。</summary>
    public sealed class BoardView
    {
        private const Effect PositionalFields = Effect.Outline | Effect.Quality | Effect.Category;

        private readonly AuctionCollectibleCatalog catalog;
        private AuctionBoard board;
        private Dictionary<int, Effect> fields = new();
        private List<ClueEntry> history = new();
        private int pendingRound, pendingVersion;
        public int RoundId { get; private set; }
        public int Version { get; private set; }
        public int Width => board?.Width ?? 0;
        public int Height => board?.Height ?? 0;
        /// <summary>完整布局与全部逐件信息到齐后才能展示结算统计，空盘也可正常结算。</summary>
        public bool IsFullyRevealed => board != null && fields.Count == board.BoardItems.Count &&
            fields.Values.All(value => (value & ClueResult.ItemFields) == ClueResult.ItemFields);
        public IReadOnlyList<ClueEntry> History => history.AsReadOnly();
        public event Action SnapshotNeeded;
        public event Action Changed;
        /// <summary>某条线索或技能在本地棋盘生效后触发，传出本次在棋盘上具备可见位置的藏品实例编号。</summary>
        public event Action<IReadOnlyList<int>> ClueApplied;

        /// <summary>使用客户端自己的目录解释布局中的静态属性。</summary>
        public BoardView(AuctionCollectibleCatalog catalog) => this.catalog = catalog;

        /// <summary>读取已经取得字段的实例。</summary>
        public IEnumerable<VisibleBoardItem> GetVisibleItems()
        {
            foreach (var pair in fields)
                if (board.TryGetItem(pair.Key, out var item) && catalog.TryGetById(item.CollectibleId, out var data))
                    yield return new VisibleBoardItem(item, data, pair.Value);
        }

        /// <summary>只在整份快照满足已观察到的版本后原子替换缓存。</summary>
        public void ApplySnapshot(BoardSnapshot snapshot)
        {
            if (snapshot.RoundId < RoundId || snapshot.RoundId == RoundId && snapshot.Version < Version ||
                snapshot.RoundId < pendingRound || snapshot.RoundId == pendingRound && snapshot.Version < pendingVersion)
            {
                if (pendingRound != 0) SnapshotNeeded?.Invoke();
                return;
            }
            if (!ValidIds(snapshot.Board, snapshot.Fields.Keys) ||
                snapshot.History.Any(e => !ValidIds(snapshot.Board, e.Result.ItemIds)))
            {
                NeedSnapshot(snapshot.RoundId, snapshot.Version, true);
                return;
            }
            int previousRound = RoundId;
            int previousHistoryCount = history.Count;
            board = snapshot.Board;
            fields = new Dictionary<int, Effect>(snapshot.Fields);
            history = snapshot.History.ToList();
            RoundId = snapshot.RoundId;
            Version = snapshot.Version;
            pendingRound = pendingVersion = 0;
            Changed?.Invoke();

            // 结算全盘揭晓或中局重连不触发线索闪烁；开局首份快照携带开局技能揭示、或同局缺包补齐新线索时触发对应地块提示。
            if (IsFullyRevealed || history.Count == 0) return;
            List<int> applied = null;
            if (snapshot.RoundId == previousRound && history.Count > previousHistoryCount)
                applied = CollectVisibleClueItems(history.Skip(previousHistoryCount));
            else if (snapshot.RoundId != previousRound && AreOpeningSkillClues(history))
                applied = CollectVisibleClueItems(history);

            if (applied != null && applied.Count > 0)
                ClueApplied?.Invoke(applied);
        }

        /// <summary>将当前局的有效连续增量合并到本地揭示状态和线索历史。版本跳号时触发快照恢复。</summary>
        public void ApplyDelta(BoardDelta delta)
        {
            if (delta.RoundId < RoundId || delta.RoundId == RoundId && delta.Version <= Version) return;
            if (board == null || delta.RoundId != RoundId || delta.Version != Version + 1 || pendingRound != 0 ||
                !ValidIds(board, delta.AddedFields.Keys) || delta.Entry != null && !ValidIds(board, delta.Entry.Result.ItemIds))
            {
                NeedSnapshot(delta.RoundId, delta.Version, false);
                return;
            }
            foreach (var pair in delta.AddedFields)
            {
                fields.TryGetValue(pair.Key, out var previous);
                fields[pair.Key] = previous | pair.Value;
            }
            if (delta.Entry != null) history.Add(delta.Entry);
            Version = delta.Version;
            Changed?.Invoke();

            // 仅在真实线索或技能生效时触发棋盘闪烁，全盘结算（Entry 为空）不闪烁。
            if (delta.Entry == null) return;
            List<int> applied = CollectVisibleClueItems(new[] { delta.Entry });
            if (applied.Count > 0)
                ClueApplied?.Invoke(applied);
        }

        /// <summary>筛选本次线索中在棋盘上已具备可见位置的藏品实例编号并去重，避免泄露未定位藏品。</summary>
        private List<int> CollectVisibleClueItems(IEnumerable<ClueEntry> entries)
        {
            var result = new List<int>();
            var seen = new HashSet<int>();
            foreach (var entry in entries)
            {
                if (entry?.Result == null) continue;
                foreach (int id in entry.Result.ItemIds)
                {
                    if (!seen.Add(id)) continue;
                    if (fields.TryGetValue(id, out var known) && (known & PositionalFields) != 0)
                        result.Add(id);
                }
            }
            return result;
        }

        /// <summary>判断快照历史是否全部为开局技能生成的私密揭示，避免中局重连重放整盘历史闪烁。</summary>
        private static bool AreOpeningSkillClues(IReadOnlyList<ClueEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                string ruleJson = entries[i]?.RuleJson;
                if (string.IsNullOrEmpty(ruleJson)) return false;
                var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(ruleJson);
                if (rule == null || rule.Level != 0 || rule.Channels != AuctionClueChannel.None)
                    return false;
            }
            return true;
        }

        /// <summary>验证所有标记和历史目标均可在布局中解析。</summary>
        private static bool ValidIds(AuctionBoard layout, IEnumerable<int> ids) => ids.All(id => layout.TryGetItem(id, out _));

        /// <summary>等待期间跟踪最新局号与版本，并合并重复请求。</summary>
        private void NeedSnapshot(int round, int version, bool retry)
        {
            bool request = retry || pendingRound == 0;
            if (round > pendingRound)
            {
                pendingRound = round;
                pendingVersion = version;
            }
            else if (round == pendingRound) pendingVersion = Math.Max(version, pendingVersion);
            if (request) SnapshotNeeded?.Invoke();
        }

        /// <summary>会话结束时清空本地数据并通知界面。</summary>
        public void Clear()
        {
            board = null;
            fields.Clear();
            history.Clear();
            RoundId = Version = pendingRound = pendingVersion = 0;
            Changed?.Invoke();
        }
    }
}
