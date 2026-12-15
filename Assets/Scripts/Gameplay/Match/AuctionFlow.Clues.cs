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
        public FinalOffer finalOffer;
        public bool passed;
        public string auctionSummary;
        public int price;
        public int purchased;
        public int[] purchasedIndices;
        public int purchaseLimit;
        public int freeRemaining;
        public int[] reviewIds;
        public bool waitingForPurchasedClues;
        public bool waitingForRareClues;
        public string[] names;
        public SeatCharacter[] characters;
        public int[] seatLevels;
        public int[] levels;
        public AuctionClueRevealEffects[] effects;
        public string[] descriptions;
        public int rushSeat;
        public int rushFee;
        public bool canRush;
        public bool rushReview;
    }

    /// <summary>在服务端固定各席候选目标、处理扣费并发放本轮唯一的公共结果。</summary>
    public sealed partial class AuctionFlow
    {
        private readonly string[] playerNames = new string[BoardDisclosure.SeatCount];
        private readonly SeatCharacter[] playerCharacters = new SeatCharacter[BoardDisclosure.SeatCount];

        /// <summary>固定本局昵称和角色头像，阶段刷新与断线补发均沿用同一份分配。</summary>
        public void SetPlayers(IReadOnlyList<string> names, IReadOnlyList<SeatCharacter> characters)
        {
            if (names?.Count != playerNames.Length || characters?.Count != playerCharacters.Length)
                throw new ArgumentException("昵称和角色必须按完整席位提供。");
            for (int i = 0; i < playerNames.Length; i++)
            {
                playerNames[i] = names[i];
                playerCharacters[i] = characters[i];
            }
        }

        private readonly ClueGenerator generator;
        private readonly HashSet<string> usedRules = new();
        private readonly List<ClueEntry>[] offers = new List<ClueEntry>[BoardDisclosure.SeatCount];
        private readonly long[] spent = new long[BoardDisclosure.SeatCount];
        private readonly List<int>[] bought = Enumerable.Range(0, BoardDisclosure.SeatCount)
            .Select(_ => new List<int>()).ToArray();
        private readonly int[] seatLevels = new int[BoardDisclosure.SeatCount];
        private readonly long[] openingBalances = new long[BoardDisclosure.SeatCount];
        private bool completed;
        private int price;
        private readonly List<ClueEntry> reviewBatch = new();
        private AuctionClueChannel reviewChannel;

        /// <summary>仅在阶段正式开始时抽取，确认、断线和补同步不改变结果。</summary>
        private void PrepareClues(AuctionProgress phase)
        {
            if (phase.Phase == AuctionPhase.RareClueAuction)
                OpenRareAuction();
            else if (phase.Phase == AuctionPhase.PersonalClue)
            {
                price = phaseSettings.CluePriceForHall(finalHall);
                Array.Clear(seatLevels, 0, seatLevels.Length);
                var reserved = new HashSet<string>();
                for (int seat = 0; seat < offers.Length; seat++)
                    offers[seat] = new List<ClueEntry>();
                // 筛选条件更严格的席位先抽，仍遵守同一批候选不重复的约束。
                foreach (int seat in Enumerable.Range(0, offers.Length).OrderByDescending(i => modifiers[i].MinimumLevel))
                {
                    if ((phase.ActiveSeats & (1 << seat)) == 0) continue;
                    var modifier = modifiers[seat];
                    offers[seat].AddRange(Draw(AuctionClueChannel.Buy, seat, reserved, modifier.MinimumLevel)
                        .Take(3 + modifier.ExtraCandidates));
                }
            }
        }

        /// <summary>过渡前确定本轮是否有公共线索，抽不到时直接预告珍贵拍卖。</summary>
        private bool PreparePublicClue()
        {
            foreach (var clue in Draw(AuctionClueChannel.Given, BoardDisclosure.Public, new HashSet<string>()))
                if (ReserveClue(clue)) return true;
            return false;
        }

        /// <summary>传入当前局已用和本批预留记录，未配置目录的调试局不抽取。</summary>
        private IEnumerable<ClueEntry> Draw(AuctionClueChannel channel, int audience, HashSet<string> reserved, int minimum = 1) =>
            generator?.Draw(channel, audience, state, usedRules, reserved, Math.Max(1, minimum)) ?? Enumerable.Empty<ClueEntry>();

        /// <summary>优先使用全局免费次数，面板价格与服务端扣款保持一致。</summary>
        private int NextPurchasePrice(int seat) => modifiers[seat].FreePurchases > 0 ? 0 :
            (int)((long)price * (100 - modifiers[seat].Discount) / 100);

        /// <summary>只接受当前席位的候选下标；提交失败时保留余额及购买资格。</summary>
        public bool TryBuy(int seat, int sequence, int index, double now)
        {
            if (Progress.Phase != AuctionPhase.PersonalClue || Progress.Sequence != sequence ||
                now >= Progress.Deadline || !Progress.CanContinue(seat) ||
                index < 0 || index >= offers[seat].Count || bought[seat].Contains(index)) return false;

            var modifier = modifiers[seat];
            bool useFree = modifier.FreePurchases > 0;
            int cost = NextPurchasePrice(seat);
            if ((!useFree && modifier.PaidRemaining <= 0) ||
                openingBalances[seat] - spent[seat] < cost ||
                !ReserveClue(offers[seat][index])) return false;
            // 线索锁定成功后才扣次数，免费购买不占本轮常规名额。
            if (useFree) modifier.FreePurchases--;
            else modifier.PaidRemaining--;
            bought[seat].Add(index);
            spent[seat] += cost;
            seatLevels[seat] = JsonUtility.FromJson<AuctionClueCatalog.Entry>(offers[seat][index].RuleJson).Level;
            Trigger(SkillHook.CluePurchased, seat);
            Publish(Progress);
            return true;
        }

        /// <summary>锁定本批次的结果，购买和成交立即记账，答案保留到查看阶段。</summary>
        private bool ReserveClue(ClueEntry clue)
        {
            // 开拍时还不知道买家，个人候选也可能和同批已购线索重叠。仅在目标失效时重新抽取。
            if (usedRules.Contains(clue.RuleJson) || !resolver.TryConfirmTargets(state, clue, out clue) ||
                !state.TryReserve(clue)) return false;
            usedRules.Add(clue.RuleJson);
            if (clue.Audience != BoardDisclosure.Public) trades.Add(clue);
            reviewBatch.Add(clue);
            return true;
        }

        /// <summary>全员共用一次倒计时。先发送各席可见的增量，再让界面按本批编号读取答案。</summary>
        private void EnterReview(AuctionClueChannel channel, int active, double now)
        {
            reviewChannel = channel;
            BeginPhase(Progress.Round, AuctionPhase.ClueReview, active, now);
            foreach (var clue in reviewBatch)
            {
                foreach (var change in state.RevealReserved(clue))
                    DeltaReady?.Invoke(change.Key, change.Value);
                Trigger(SkillHook.ClueRevealed, clue.Audience);
            }
            Publish(Progress);
        }

        /// <summary>裁剪成单席界面数据，其他席位只公开已购品级，不下发候选目标。</summary>
        public ClueSheet GetClueSheet(int seat)
        {
            bool personal = Progress.Phase == AuctionPhase.PersonalClue;
            int index = personal && bought[seat].Count > 0 ? bought[seat][^1] : -1;
            var rules = personal
                ? offers[seat].Select(c => JsonUtility.FromJson<AuctionClueCatalog.Entry>(c.RuleJson)).ToArray()
                : Array.Empty<AuctionClueCatalog.Entry>();
            long profit = NetProfit(seat);
            int paid = modifiers[seat].PaidRemaining;
            int free = modifiers[seat].FreePurchases;
            bool reviewing = Progress.Phase == AuctionPhase.ClueReview;
            var reviewIds = reviewing
                ? reviewBatch.Where(c => c.Audience == BoardDisclosure.Public || c.Audience == seat)
                    .Select(c => c.GrantId).ToArray()
                : Array.Empty<int>();
            // 只在本批揭晓时提示未获线索的席位，购买过程中仍可正常选购。
            bool waitingForOthers = reviewing && reviewIds.Length == 0;
            return new ClueSheet
            {
                names = (string[])playerNames.Clone(),
                characters = (SeatCharacter[])playerCharacters.Clone(),
                rareOffers = Progress.Phase == AuctionPhase.RareClueAuction
                    ? lots.Select(lot => lot.Quote()).ToArray() : Array.Empty<RareOffer>(),
                passed = (passedSeats & (1 << seat)) != 0,
                auctionSummary = lastAuction,
                finalOffer = FinalSnapshot(seat),
                completed = completed, won = completed && finalLot?.LeaderSeat == seat, netProfit = profit,
                balance = openingBalances[seat] + profit, spent = spent[seat],
                price = personal ? NextPurchasePrice(seat) : price,
                purchasedIndices = personal ? bought[seat].ToArray() : Array.Empty<int>(),
                purchaseLimit = personal ? Math.Min(offers[seat].Count, bought[seat].Count + paid + free) : 0,
                freeRemaining = personal ? free : 0,
                purchased = index, seatLevels = (int[])seatLevels.Clone(),
                reviewIds = reviewIds,
                waitingForPurchasedClues = waitingForOthers && reviewChannel == AuctionClueChannel.Buy,
                waitingForRareClues = waitingForOthers && reviewChannel == AuctionClueChannel.Bid,
                effects = rules.Select(r => r.RevealEffects).ToArray(),
                levels = rules.Select(r => r.Level).ToArray(),
                descriptions = rules.Select(r => r.Text).ToArray(),
                rushSeat = rushSeat,
                rushFee = CurrentRushFee(),
                canRush = CanRushSeat(seat, 0, false),
                rushReview = reviewing && reviewChannel == AuctionClueChannel.None
            };
        }
    }
}
