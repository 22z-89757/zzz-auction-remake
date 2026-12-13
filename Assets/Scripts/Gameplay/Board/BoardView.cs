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
            board = snapshot.Board;
            fields = new Dictionary<int, Effect>(snapshot.Fields);
            history = snapshot.History.ToList();
            RoundId = snapshot.RoundId;
            Version = snapshot.Version;
            pendingRound = pendingVersion = 0;
            Changed?.Invoke();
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
