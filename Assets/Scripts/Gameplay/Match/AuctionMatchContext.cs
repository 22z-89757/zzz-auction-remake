using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Gameplay.Board;

namespace AuctionRemake.Gameplay
{
    /// <summary>四席公开的角色快照。只同步角色编号和头像序号，图片由各端本地读取。</summary>
    [Serializable]
    public struct SeatCharacter
    {
        public int id;
        public int variant;

        /// <summary>服务端开局时按同角色分组，不重复抽完一组头像后再复用，单人固定用主头像。</summary>
        public static SeatCharacter[] Draw(IReadOnlyList<int> ids, Func<int, int> portraitCount, Random random)
        {
            var result = new SeatCharacter[ids.Count];
            var groups = Enumerable.Range(0, ids.Count).Where(i => ids[i] != 0).GroupBy(i => ids[i]);
            foreach (var group in groups)
            {
                int count = portraitCount(group.Key);
                if (count < 1) throw new ArgumentException("开局角色缺少头像。", nameof(ids));
                int[] pool = Enumerable.Range(0, group.Count() == 1 ? 1 : count).ToArray();
                int remaining = pool.Length;
                foreach (int seat in group)
                {
                    if (remaining == 0) remaining = pool.Length;
                    int pick = random.Next(remaining);
                    result[seat] = new SeatCharacter { id = group.Key, variant = pool[pick] };
                    remaining--;
                    (pool[pick], pool[remaining]) = (pool[remaining], pool[pick]);
                }
            }
            return result;
        }
    }

    /// <summary>主机交给单局的只读开局快照，空席保留原下标，避免其他玩家换位。</summary>
    public sealed class AuctionMatchContext
    {
        public const int SeatCount = 4;
        public int HallIndex { get; }
        public BoardGenerationRequest BoardRequest { get; }
        public IReadOnlyList<string> Names { get; }
        public IReadOnlyList<SeatCharacter> Characters { get; }
        public IReadOnlyList<long> Balances { get; }
        public IReadOnlyList<ulong?> Seats { get; }

        /// <summary>复制全部席位，隔离后续房间成员变化。</summary>
        public AuctionMatchContext(int hallIndex, BoardGenerationRequest boardRequest, IReadOnlyList<ulong?> seats, IReadOnlyList<long> balances = null,
            IReadOnlyList<string> names = null, IReadOnlyList<SeatCharacter> characters = null)
        {
            if (hallIndex < 0) throw new ArgumentOutOfRangeException(nameof(hallIndex));
            if (seats == null || seats.Count != SeatCount)
                throw new ArgumentException("开局需要完整的四席快照。", nameof(seats));

            if (balances != null && (balances.Count != SeatCount || balances.Any(value => value < 0)))
                throw new ArgumentException("席位余额无效。", nameof(balances));
            Balances = balances == null ? null : Array.AsReadOnly(balances.ToArray());
            if (names != null && names.Count != SeatCount) throw new ArgumentException("席位昵称数量错误。", nameof(names));
            Names = Array.AsReadOnly(names?.ToArray() ?? new string[SeatCount]);
            if (characters != null && characters.Count != SeatCount)
                throw new ArgumentException("席位角色数量错误。", nameof(characters));
            Characters = Array.AsReadOnly(characters?.ToArray() ?? new SeatCharacter[SeatCount]);
            HallIndex = hallIndex;
            BoardRequest = boardRequest;
            Seats = Array.AsReadOnly(seats.ToArray());
        }
    }
}
