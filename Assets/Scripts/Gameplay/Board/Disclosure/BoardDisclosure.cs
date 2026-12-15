using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>保存原授予指令与实际结算结果，供重复发放和历史回看。</summary>
    public sealed class ClueEntry
    {
        public int GrantId { get; }
        public int Audience { get; }
        public long AuctionPrice { get; }
        public string RuleJson { get; }
        public ClueResult Result { get; }

        /// <summary>关联发放编号、规则快照和授予范围。</summary>
        public ClueEntry(int grantId, int audience, string ruleJson, ClueResult result, long auctionPrice = 0)
        {
            AuctionPrice = auctionPrice;
            GrantId = grantId;
            Audience = audience;
            RuleJson = ruleJson;
            Result = result;
        }
    }

    /// <summary>保存开局或恢复所需的完整布局及单席有效状态。</summary>
    public sealed class BoardSnapshot
    {
        public int RoundId { get; }
        public int Version { get; }
        public AuctionBoard Board { get; }
        public IReadOnlyDictionary<int, Effect> Fields { get; }
        public IReadOnlyList<ClueEntry> History { get; }

        /// <summary>封存本席快照以供可靠传输。</summary>
        internal BoardSnapshot(int round, int version, AuctionBoard board, Dictionary<int, Effect> fields, ClueEntry[] history)
        {
            RoundId = round;
            Version = version;
            Board = board;
            Fields = new ReadOnlyDictionary<int, Effect>(fields);
            History = Array.AsReadOnly(history);
        }
    }

    /// <summary>保存一次提交对本席新增的字段和可选历史记录。</summary>
    public sealed class BoardDelta
    {
        public int RoundId { get; }
        public int Version { get; }
        public IReadOnlyDictionary<int, Effect> AddedFields { get; }
        public ClueEntry Entry { get; }

        /// <summary>封存局号、席位版本和本次变化。</summary>
        internal BoardDelta(int round, int version, Dictionary<int, Effect> added, ClueEntry entry)
        {
            RoundId = round;
            Version = version;
            AddedFields = new ReadOnlyDictionary<int, Effect>(added);
            Entry = entry;
        }
    }

    /// <summary>管理一局的公共和四席私密披露，在提交时生成各席自己的增量。</summary>
    public sealed class BoardDisclosure
    {
        public const int Public = -1;
        public const int SeatCount = AuctionMatchContext.SeatCount;
        public AuctionBoard Board { get; }
        public int RoundId { get; }
        private readonly Dictionary<int, Effect> publicFields = new();
        private readonly Dictionary<int, Effect>[] privateFields = Enumerable.Range(0, SeatCount)
            .Select(_ => new Dictionary<int, Effect>()).ToArray();
        private readonly Dictionary<int, ClueEntry> byGrant = new();
        private readonly List<ClueEntry> pending = new();
        private readonly List<ClueEntry> history = new();
        private readonly int[] versions = new int[SeatCount];
        private readonly long[] reservedBytes = new long[SeatCount];
        private bool fullyRevealed;

        /// <summary>为新局建立空记录。</summary>
        public BoardDisclosure(int roundId, AuctionBoard board)
        {
            RoundId = roundId;
            Board = board ?? throw new ArgumentNullException(nameof(board));
            long reserve = BoardWire.SnapshotReserve(board);
            if (reserve > BoardWire.MaxBytes) throw new ArgumentException("布局超出单条恢复快照容量。", nameof(board));
            Array.Fill(reservedBytes, reserve);
        }

        /// <summary>服务端查找已预留或已揭示的发放指令，防止编号冲突。</summary>
        public bool TryGetGrant(int id, out ClueEntry entry) => byGrant.TryGetValue(id, out entry);

        /// <summary>按目标范围合并该席私密和公共字段。</summary>
        public Effect GetKnownFields(int audience, int id)
        {
            publicFields.TryGetValue(id, out var known);
            if (audience == Public) return known;
            privateFields[audience].TryGetValue(id, out var own);
            return own | known;
        }

        /// <summary>随机抽取时避开同一接收范围已锁定的字段，不提前写入可见状态。</summary>
        internal Effect GetTargetedFields(int audience, int id)
        {
            var fields = GetKnownFields(audience, id);
            foreach (var clue in pending)
                if ((clue.Audience == Public || clue.Audience == audience) && clue.Result.ItemIds.Contains(id))
                    fields |= clue.Result.Effects & ClueResult.ItemFields;
            return fields;
        }

        /// <summary>根据完整布局、公开状态和指定席位的私密状态，生成包含该席可见线索历史的快照。</summary>
        public BoardSnapshot CreateSnapshot(int seat)
        {
            var fields = new Dictionary<int, Effect>(publicFields);
            foreach (var pair in privateFields[seat])
                fields[pair.Key] = GetKnownFields(seat, pair.Key);
            var visible = history.Where(e => e.Audience == Public || e.Audience == seat).ToArray();
            return new BoardSnapshot(RoundId, versions[seat], Board, fields, visible);
        }

        /// <summary>扣费前锁定编号并预留恢复快照容量，暂不改变可见字段和历史。</summary>
        internal bool TryReserve(ClueEntry entry)
        {
            if (byGrant.ContainsKey(entry.GrantId)) return false;
            long size = BoardWire.EntrySize(entry);
            for (int seat = 0; seat < SeatCount; seat++)
                if ((entry.Audience == Public || entry.Audience == seat) && reservedBytes[seat] + size > BoardWire.MaxBytes)
                    return false;
            for (int seat = 0; seat < SeatCount; seat++)
                if (entry.Audience == Public || entry.Audience == seat) reservedBytes[seat] += size;
            byGrant.Add(entry.GrantId, entry);
            pending.Add(entry);
            return true;
        }

        /// <summary>将预留的线索写入历史，生成各接收席的可见字段增量。</summary>
        internal Dictionary<int, BoardDelta> RevealReserved(ClueEntry entry)
        {
            pending.Remove(entry);
            history.Add(entry);
            return CommitFields(entry.Audience, entry.Result.ItemIds, entry.Result.Effects & ClueResult.ItemFields, entry);
        }

        /// <summary>将全部逐件字段一次性公示给四席。</summary>
        public Dictionary<int, BoardDelta> RevealAll()
        {
            if (fullyRevealed) return new Dictionary<int, BoardDelta>();
            fullyRevealed = true;
            return CommitFields(Public, Board.BoardItems.Select(item => item.InstanceId).ToArray(), ClueResult.ItemFields, null);
        }

        /// <summary>先与各席旧状态求差，再更新授予范围的掩码。</summary>
        private Dictionary<int, BoardDelta> CommitFields(int audience, IReadOnlyList<int> ids, Effect fields, ClueEntry entry)
        {
            var changes = new Dictionary<int, BoardDelta>();
            for (int seat = 0; seat < SeatCount; seat++)
            {
                if (audience != Public && seat != audience) continue;
                var added = new Dictionary<int, Effect>();
                foreach (int id in ids)
                {
                    var difference = fields & ~GetKnownFields(seat, id);
                    if (difference != 0) added.Add(id, difference);
                }
                changes.Add(seat, new BoardDelta(RoundId, ++versions[seat], added, entry));
            }
            var target = audience == Public ? publicFields : privateFields[audience];
            foreach (int id in ids)
            {
                target.TryGetValue(id, out var previous);
                target[id] = previous | fields;
            }
            return changes;
        }
    }
}
