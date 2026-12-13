using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>发送给单个席位的交易状态。只有自己的候选描述和已授权的历史编号可见。</summary>
    [Serializable]
    public sealed class ClueSheet
    {
        public long balance;
        public bool completed;
        public bool won;
        public long netProfit;
        public long spent;
        public RareOffer[] rareOffers;
        public bool passed;
        public string auctionSummary;
        public int price;
        public int purchased;
        public int grantId;
        public string[] names;
        public int[] seatLevels;
        public int[] levels;
        public string[] descriptions;
    }

    /// <summary>在服务端固定各席候选目标、处理扣费并发放本轮唯一的公共结果。</summary>
    public sealed partial class AuctionFlow
    {
        private readonly string[] playerNames = new string[BoardDisclosure.SeatCount];

        /// <summary>锁定本局昵称，席位断开后成交记录仍显示原名。</summary>
        internal void SetNames(IReadOnlyList<string> names)
        {
            for (int i = 0; i < playerNames.Length; i++) playerNames[i] = names[i];
        }

        private readonly AuctionClueCatalog clueCatalog;
        private readonly System.Random drawRandom;
        private readonly HashSet<string> usedRules = new();
        private readonly List<ClueEntry>[] offers = new List<ClueEntry>[BoardDisclosure.SeatCount];
        private readonly long[] spent = new long[BoardDisclosure.SeatCount];
        private readonly int[] purchased = new int[BoardDisclosure.SeatCount];
        private readonly int[] seatLevels = new int[BoardDisclosure.SeatCount];
        private readonly long[] openingBalances = new long[BoardDisclosure.SeatCount];
        private bool completed;
        private int price, nextClueId, publicId;

        /// <summary>仅在阶段正式开始时抽取，确认、断线和补同步不改变结果。</summary>
        private void PrepareClues(AuctionProgress phase)
        {
            if (phase.Phase == AuctionPhase.RareClueAuction)
                OpenRareAuction();
            else if (phase.Phase == AuctionPhase.PersonalClue)
            {
                price = phaseSettings.CluePrice;
                Array.Fill(purchased, -1);
                Array.Clear(seatLevels, 0, seatLevels.Length);
                var reserved = new HashSet<string>();
                for (int seat = 0; seat < offers.Length; seat++)
                {
                    offers[seat] = new List<ClueEntry>();
                    if ((phase.ActiveSeats & (1 << seat)) != 0)
                        offers[seat].AddRange(Draw(AuctionClueChannel.Buy, seat, reserved).Take(3));
                }
            }
            else if (phase.Phase == AuctionPhase.PublicClue)
            {
                publicId = 0;
                foreach (var clue in Draw(AuctionClueChannel.Given, BoardDisclosure.Public, new HashSet<string>()))
                {
                    if (CommitClue(clue)) break;
                }
            }
        }

        /// <summary>按渠道洗牌后逐条试算；同轮各席不重复占用规则，未购买的规则下轮可重新入池。</summary>
        private IEnumerable<ClueEntry> Draw(AuctionClueChannel channel, int audience, HashSet<string> reserved)
        {
            if (clueCatalog == null) yield break;
            var pool = clueCatalog.Entries.Where(e => e != null && e.Channels.HasFlag(channel) && e.HasValidRule).ToArray();
            for (int i = 0; i < pool.Length; i++)
            {
                int pick = drawRandom.Next(i, pool.Length);
                (pool[i], pool[pick]) = (pool[pick], pool[i]);
                var rule = pool[i];
                string json = JsonUtility.ToJson(rule);
                if (usedRules.Contains(json) || reserved.Contains(json) ||
                    !resolver.TryResolve(state.Board, rule, id => state.GetKnownFields(audience, id), out var result))
                    continue;

                // 逐件线索至少增加一个可见字段。统计值为零也是有效答案。
                var fields = result.Effects & ClueResult.ItemFields;
                if (fields == result.Effects && result.ItemIds.All(id => (fields & ~state.GetKnownFields(audience, id)) == 0))
                    continue;
                reserved.Add(json);
                // 调试发放使用正编号，自动发放使用负编号。
                while (state.TryGetGrant(nextClueId, out _)) nextClueId--;
                yield return new ClueEntry(nextClueId--, audience, json, result);
            }
        }

        /// <summary>只接受当前席位的候选下标；提交失败时保留余额及购买资格。</summary>
        public bool TryBuy(int seat, int sequence, int index, double now)
        {
            if (Progress.Phase != AuctionPhase.PersonalClue || Progress.Sequence != sequence ||
                now >= Progress.Deadline || !Progress.CanContinue(seat) || purchased[seat] >= 0 ||
                index < 0 || index >= offers[seat].Count || openingBalances[seat] - spent[seat] < price) return false;

            if (!CommitClue(offers[seat][index], index)) return false;
            Publish(Progress);
            return true;
        }

        /// <summary>提交抽取时固定的结果，按棋盘披露范围发送增量。</summary>
        private bool CommitClue(ClueEntry clue, int index = -1)
        {
            if (usedRules.Contains(clue.RuleJson) || state.TryGetGrant(clue.GrantId, out _)) return false;
            var changes = state.Apply(clue);
            if (changes == null) return false;
            usedRules.Add(clue.RuleJson);
            // 主机也会同步收到增量回调，先完成记账，避免回调期间重复购买。
            if (clue.Audience == BoardDisclosure.Public)
                publicId = clue.GrantId;
            else if (clue.AuctionPrice > 0)
                spent[clue.Audience] += clue.AuctionPrice;
            else
            {
                int seat = clue.Audience;
                purchased[seat] = index;
                spent[seat] += price;
                seatLevels[seat] = JsonUtility.FromJson<AuctionClueCatalog.Entry>(clue.RuleJson).Level;
            }
            foreach (var change in changes) DeltaReady?.Invoke(change.Key, change.Value);
            return true;
        }

        /// <summary>裁剪成单席界面数据，其他席位只公开已购品级，不下发候选目标。</summary>
        public ClueSheet GetClueSheet(int seat)
        {
            bool personal = Progress.Phase == AuctionPhase.PersonalClue;
            int index = personal ? purchased[seat] : -1;
            var rules = personal
                ? offers[seat].Select(c => JsonUtility.FromJson<AuctionClueCatalog.Entry>(c.RuleJson)).ToArray()
                : Array.Empty<AuctionClueCatalog.Entry>();
            return new ClueSheet
            {
                names = (string[])playerNames.Clone(),
                rareOffers = Progress.Phase == AuctionPhase.RareClueAuction
                    ? lots.Select(lot => lot.Quote()).ToArray() : Array.Empty<RareOffer>(),
                passed = (passedSeats & (1 << seat)) != 0,
                auctionSummary = lastAuction,
                // 当前仅有线索支出，成交系统接入后再计算获拍和收益。
                completed = completed, won = false, netProfit = -spent[seat],
                balance = openingBalances[seat] - spent[seat], spent = spent[seat], price = price,
                purchased = index, seatLevels = (int[])seatLevels.Clone(),
                grantId = index >= 0 ? offers[seat][index].GrantId : Progress.Phase == AuctionPhase.PublicClue ? publicId : 0,
                levels = rules.Select(r => r.Level).ToArray(),
                descriptions = rules.Select(r => r.Text).ToArray()
            };
        }
    }
}
