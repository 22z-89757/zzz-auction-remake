using System;
using AuctionRemake.Data;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>在服务端串行处理开局、线索授予、结算公开和席位恢复。</summary>
    public sealed class AuctionFlow
    {
        private readonly AuctionCollectibleCatalog catalog;
        private readonly ClueResolver resolver;
        private BoardDisclosure state;
        public event Action<int, BoardSnapshot> SnapshotReady;
        public event Action<int, BoardDelta> DeltaReady;

        /// <summary>由服务端提供目录和可重现的随机源。</summary>
        public AuctionFlow(AuctionCollectibleCatalog catalog, System.Random random)
        {
            this.catalog = catalog;
            resolver = new ClueResolver(catalog, random);
        }

        /// <summary>接收已摆好的棋盘并主动为四席提供开局快照。</summary>
        public void StartRound(AuctionBoard board)
        {
            if (board == null) throw new ArgumentNullException(nameof(board));
            foreach (var item in board.BoardItems)
                if (!catalog.TryGetById(item.CollectibleId, out _))
                    throw new ArgumentException("布局含有未配置的藏品目录 ID。", nameof(board));
            state = new BoardDisclosure(checked((state?.RoundId ?? 0) + 1), board);
            for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++) ResyncSeat(seat);
        }

        /// <summary>在服务端结算并记录线索，向受影响的席位发布增量。相同发放指令复用原记录。</summary>
        public bool GrantClue(int grantId, AuctionClueCatalog.Entry clue, int audience, out ClueEntry entry)
        {
            entry = null;
            if (state == null || clue == null || audience < BoardDisclosure.Public || audience >= BoardDisclosure.SeatCount)
                return false;
            string rule = JsonUtility.ToJson(clue);
            if (state.TryGetGrant(grantId, out var previous))
            {
                if (previous.Audience != audience || previous.RuleJson != rule) return false;
                entry = previous;
                return true;
            }

            if (!resolver.TryResolve(state.Board, clue, id => state.GetKnownFields(audience, id), out var result))
                return false;
            var resolved = new ClueEntry(grantId, audience, rule, result);
            var changes = state.Apply(resolved);
            if (changes == null) return false;
            entry = resolved;
            foreach (var change in changes)
                DeltaReady?.Invoke(change.Key, change.Value);
            return true;
        }

        /// <summary>发布指定席位的当前快照。</summary>
        public void ResyncSeat(int seat)
        {
            if (state != null && seat >= 0 && seat < BoardDisclosure.SeatCount)
                SnapshotReady?.Invoke(seat, state.CreateSnapshot(seat));
        }

        /// <summary>在拍卖结束后通过增量公开全部藏品。</summary>
        public void RevealAll()
        {
            if (state == null) return;
            foreach (var change in state.RevealAll())
                DeltaReady?.Invoke(change.Key, change.Value);
        }
    }
}
