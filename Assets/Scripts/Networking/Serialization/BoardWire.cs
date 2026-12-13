using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>将棋盘快照和增量编码成 RPC 使用的字节数组，并从收到的字节数组还原消息。</summary>
    public static class BoardWire
    {
        // NGO 的单条 RPC 参数最多 64 KiB，预留数组长度和传输头空间。
        public const int MaxBytes = 64 * 1024 - 128;

        /// <summary>为布局、每件的最终标记以及空历史预留恢复空间。</summary>
        internal static long SnapshotReserve(AuctionBoard board) =>
            7L * sizeof(int) + board.BoardItems.Sum(i => 28L + 8L * i.OccupiedCells.Count);

        /// <summary>计算一条历史的精确字节数，提交前核对各接收席剩余容量。</summary>
        internal static long EntrySize(ClueEntry entry) =>
            48L + Encoding.UTF8.GetByteCount(entry.RuleJson) + 4L * entry.Result.ItemIds.Count;

        /// <summary>编码布局、有效标记和本席全部历史。</summary>
        public static byte[] Encode(BoardSnapshot snapshot)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(snapshot.RoundId);
            w.Write(snapshot.Version);
            w.Write(snapshot.Board.Width);
            w.Write(snapshot.Board.Height);
            w.Write(snapshot.Board.BoardItems.Count);
            foreach (var item in snapshot.Board.BoardItems)
            {
                w.Write(item.InstanceId);
                w.Write(item.CollectibleId);
                WritePoint(w, item.Position);
                w.Write(item.OccupiedCells.Count);
                foreach (var cell in item.OccupiedCells) WritePoint(w, cell);
            }
            WriteFields(w, snapshot.Fields);
            w.Write(snapshot.History.Count);
            foreach (var entry in snapshot.History) WriteEntry(w, entry);
            return Finish(stream);
        }

        /// <summary>只编码本次新增的字段和已结算线索。</summary>
        public static byte[] Encode(BoardDelta delta)
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write(delta.RoundId);
            w.Write(delta.Version);
            WriteFields(w, delta.AddedFields);
            w.Write(delta.Entry != null);
            if (delta.Entry != null) WriteEntry(w, delta.Entry);
            return Finish(stream);
        }

        /// <summary>校验并重建完整快照。</summary>
        public static BoardSnapshot ReadSnapshot(byte[] bytes)
        {
            using var r = Open(bytes);
            int round = r.ReadInt32(), version = r.ReadInt32();
            int width = r.ReadInt32(), height = r.ReadInt32();
            var items = new BoardItem[ReadCount(r, 20)];
            for (int i = 0; i < items.Length; i++)
            {
                int id = r.ReadInt32(), collectible = r.ReadInt32();
                var position = ReadPoint(r);
                var cells = new Vector2Int[ReadCount(r, 8)];
                for (int n = 0; n < cells.Length; n++) cells[n] = ReadPoint(r);
                items[i] = new BoardItem(id, collectible, position, cells);
            }
            var board = new AuctionBoard(width, height, items);
            var fields = ReadFields(r);
            var history = new ClueEntry[ReadCount(r, 48)];
            for (int i = 0; i < history.Length; i++) history[i] = ReadEntry(r);
            CheckEnd(r);
            return new BoardSnapshot(round, version, board, fields, history);
        }

        /// <summary>解码独立于布局的增量。</summary>
        public static BoardDelta ReadDelta(byte[] bytes)
        {
            using var r = Open(bytes);
            int round = r.ReadInt32(), version = r.ReadInt32();
            var fields = ReadFields(r);
            var entry = r.ReadBoolean() ? ReadEntry(r) : null;
            CheckEnd(r);
            return new BoardDelta(round, version, fields, entry);
        }

        /// <summary>写入原指令与结果；目标仅用于逐件效果。</summary>
        private static void WriteEntry(BinaryWriter w, ClueEntry entry)
        {
            w.Write(entry.GrantId);
            w.Write(entry.Audience);
            w.Write(entry.AuctionPrice);
            byte[] rule = Encoding.UTF8.GetBytes(entry.RuleJson);
            w.Write(rule.Length);
            w.Write(rule);
            var result = entry.Result;
            w.Write((int)result.Effects);
            w.Write(result.Count);
            w.Write(result.ValueSum);
            w.Write(result.CellSum);
            w.Write(result.HighestQuality);
            w.Write(result.ItemIds.Count);
            foreach (int id in result.ItemIds) w.Write(id);
        }

        /// <summary>恢复已结算结果以便回看，无需重算。</summary>
        private static ClueEntry ReadEntry(BinaryReader r)
        {
            int grant = r.ReadInt32(), audience = r.ReadInt32();
            long auctionPrice = r.ReadInt64();
            string rule = Encoding.UTF8.GetString(r.ReadBytes(ReadCount(r, 1)));
            var effects = (Effect)r.ReadInt32();
            int count = r.ReadInt32();
            long sum = r.ReadInt64();
            int cells = r.ReadInt32(), quality = r.ReadInt32();
            var ids = new int[ReadCount(r, 4)];
            for (int i = 0; i < ids.Length; i++) ids[i] = r.ReadInt32();
            return new ClueEntry(grant, audience, rule, new ClueResult(effects, ids, count, sum, cells, quality), auctionPrice);
        }

        /// <summary>写入实例编号及揭示位。</summary>
        private static void WriteFields(BinaryWriter w, IReadOnlyDictionary<int, Effect> fields)
        {
            w.Write(fields.Count);
            foreach (var pair in fields)
            {
                w.Write(pair.Key);
                w.Write((int)pair.Value);
            }
        }

        /// <summary>读取逐件标记并拒绝重复编号。</summary>
        private static Dictionary<int, Effect> ReadFields(BinaryReader r)
        {
            int count = ReadCount(r, 8);
            var fields = new Dictionary<int, Effect>(count);
            for (int i = 0; i < count; i++) fields.Add(r.ReadInt32(), (Effect)r.ReadInt32());
            return fields;
        }

        /// <summary>只允许当前消息容得下的元素数。</summary>
        private static int ReadCount(BinaryReader r, int minimumSize)
        {
            int count = r.ReadInt32();
            if (count < 0 || count > (r.BaseStream.Length - r.BaseStream.Position) / minimumSize)
                throw new InvalidDataException("棋盘消息的集合长度无效。");
            return count;
        }

        /// <summary>限制输入消息的整体字节数。</summary>
        private static BinaryReader Open(byte[] bytes)
        {
            if (bytes == null || bytes.Length > MaxBytes) throw new InvalidDataException("棋盘消息过大。");
            return new BinaryReader(new MemoryStream(bytes, false));
        }

        /// <summary>校验写入大小后返回独立缓冲区。</summary>
        private static byte[] Finish(MemoryStream stream)
        {
            if (stream.Length > MaxBytes) throw new InvalidDataException("棋盘消息过大。");
            return stream.ToArray();
        }

        /// <summary>拒绝带有意外尾部数据的消息。</summary>
        private static void CheckEnd(BinaryReader r)
        {
            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("棋盘消息含多余字节。");
        }

        /// <summary>以列、行顺序写坐标。</summary>
        private static void WritePoint(BinaryWriter w, Vector2Int point)
        {
            w.Write(point.x);
            w.Write(point.y);
        }

        /// <summary>按写入顺序恢复坐标。</summary>
        private static Vector2Int ReadPoint(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32());
    }
}
