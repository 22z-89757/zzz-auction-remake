using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Gameplay.Board;

namespace AuctionRemake.Gameplay
{
    /// <summary>主机交给单局的只读开局快照，空席保留原下标，避免其他玩家换位。</summary>
    public sealed class AuctionMatchContext
    {
        public const int SeatCount = 4;
        public int HallIndex { get; }
        public BoardGenerationRequest BoardRequest { get; }
        public IReadOnlyList<string> Names { get; }
        public IReadOnlyList<long> Balances { get; }
        public IReadOnlyList<ulong?> Seats { get; }

        /// <summary>复制全部席位，隔离后续房间成员变化。</summary>
        public AuctionMatchContext(int hallIndex, BoardGenerationRequest boardRequest, IReadOnlyList<ulong?> seats, IReadOnlyList<long> balances = null,
            IReadOnlyList<string> names = null)
        {
            if (hallIndex < 0) throw new ArgumentOutOfRangeException(nameof(hallIndex));
            if (seats == null || seats.Count != SeatCount)
                throw new ArgumentException("开局需要完整的四席快照。", nameof(seats));

            if (balances != null && (balances.Count != SeatCount || balances.Any(value => value < 0)))
                throw new ArgumentException("席位余额无效。", nameof(balances));
            Balances = balances == null ? null : Array.AsReadOnly(balances.ToArray());
            if (names != null && names.Count != SeatCount) throw new ArgumentException("席位昵称数量错误。", nameof(names));
            Names = Array.AsReadOnly(names?.ToArray() ?? new string[SeatCount]);
            HallIndex = hallIndex;
            BoardRequest = boardRequest;
            Seats = Array.AsReadOnly(seats.ToArray());
        }
    }
}
