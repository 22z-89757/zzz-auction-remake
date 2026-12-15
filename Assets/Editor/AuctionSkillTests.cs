using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.Gameplay.Skills;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.EditorTests
{
    /// <summary>使用实际技能配置和模拟时钟检查阶段时序、席位隔离和交易结果。</summary>
    public sealed class AuctionSkillTests
    {
        private const string Data = "Assets/Data/SOdata/";
        private AuctionFlow flow;
        private AuctionCollectibleCatalog catalog;
        private AuctionPhaseSettings settings;
        private CharacterSkillDefinition[] definitions;
        private readonly List<(int seat, string text)> notices = new();
        private readonly List<SkillContext> events = new();
        private readonly BoardSnapshot[] snapshots = new BoardSnapshot[4];

        /// <summary>从项目目录加载配置；每个测试创建独立对局。</summary>
        [SetUp]
        public void SetUp()
        {
            catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(Data + "AuctionCollectibleCatalog.asset");
            definitions = AssetDatabase.FindAssets("t:CharacterSkillDefinition", new[] { Data + "Skills" })
                .Select(id => AssetDatabase.LoadAssetAtPath<CharacterSkillDefinition>(AssetDatabase.GUIDToAssetPath(id))).ToArray();
            events.Clear();
            notices.Clear();
        }

        /// <summary>固定四席角色，用真实传输格式检查快照中的私密字段。</summary>
        private void Create(int first, int second = 0, int third = 0, int fourth = 0)
        {
            settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(Data + "AuctionPhaseSettings.asset");
            flow = new AuctionFlow(catalog, new System.Random(23), new GaplessBoardGenerator(),
                settings,
                AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>(Data + "AuctionClueCatalog.asset"),
                AssetDatabase.LoadAssetAtPath<ClueDrawSettings>(Data + "ClueDrawSettings.asset"), definitions);
            flow.SetPlayers(new string[4], SeatCharacter.Draw(new[] { first, second, third, fourth }, _ => 2, new System.Random(5)));
            flow.SkillNoticeReady += (seat, text) => notices.Add((seat, text));
            flow.HookReached += events.Add;
            flow.SnapshotReady += (seat, snapshot) => snapshots[seat] = BoardWire.ReadSnapshot(BoardWire.Encode(snapshot));
        }

        /// <summary>逐个阶段走到指定回合，超出正常局长即失败。</summary>
        private void Until(int round, AuctionPhase phase = AuctionPhase.PersonalClue)
        {
            for (int i = 0; i < 64; i++)
            {
                if (flow.Progress.Round == round && flow.Progress.Phase == phase) return;
                flow.Tick(flow.Progress.Deadline);
            }
            Assert.Fail($"未进入第 {round} 回合 {phase}");
        }

        /// <summary>开局同角色分别触发，空席和其他角色的快照不带结果，断线恢复不重播。</summary>
        [Test]
        public void PrivateNoticesAndResultsAreIndependentForRepeatedCharacters()
        {
            Create(1651, 0, 1651, 1651);
            var board = flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 7, 0);
            int count = board.BoardItems.Count(item => catalog.TryGetById(item.CollectibleId, out var entry) && entry.Quality == 5);
            CollectionAssert.AreEqual(new[] { 0, 2 }, notices.Select(n => n.seat));
            Assert.AreNotEqual(flow.GetClueSheet(0).characters[0].variant, flow.GetClueSheet(2).characters[2].variant);
            foreach (int seat in new[] { 0, 2 })
            {
                var entry = snapshots[seat].History.Single();
                Assert.AreEqual(seat, entry.Audience);
                Assert.AreEqual(count, entry.Result.Count);
                Assert.IsEmpty(entry.Result.ItemIds);
            }
            Assert.IsEmpty(snapshots[1].History);
            Assert.IsEmpty(snapshots[3].History);
            StringAssert.DoesNotContain("Z级检测", JsonUtility.ToJson(flow.GetClueSheet(1)));
            flow.RemoveSeat(2, 0);
            flow.RestoreSeat(2);
            flow.ResyncSeat(2);
            Assert.AreEqual(1, snapshots[2].History.Count);
            Assert.AreEqual(2, notices.Count);
            flow.StartRound(board);
            CollectionAssert.AreEqual(new[] { 0, 2, 0, 2, 3 }, notices.Select(n => n.seat));
        }

        /// <summary>验证候选保底、付费上限、免费购买结转和重复请求防护。</summary>
        [Test]
        public void PurchaseModifiersAreScopedAndChargedOnce()
        {
            Create(1601, 1641, 1551);
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 15, 0);
            Assert.AreEqual(3, flow.GetClueSheet(0).levels.Length);
            Assert.IsTrue(flow.GetClueSheet(0).levels.All(level => level >= 4));
            Assert.AreEqual(1, flow.GetClueSheet(3).purchaseLimit);
            int seq = flow.Progress.Sequence;
            long entryFee = settings.EntryFee(0);
            int price = flow.GetClueSheet(3).price;
            Assert.Greater(price, 0);
            Assert.AreEqual(0, flow.GetClueSheet(2).price);
            Assert.IsTrue(flow.TryBuy(1, seq, 0, 0));
            Assert.IsTrue(flow.TryBuy(1, seq, 1, 0));
            Assert.IsFalse(flow.TryBuy(1, seq, 2, 0));
            Assert.AreEqual(entryFee + 2 * price, flow.GetClueSheet(1).spent);
            Assert.IsTrue(flow.TryBuy(2, seq, 0, 0));
            Assert.AreEqual(0, flow.GetClueSheet(2).price);
            Assert.IsFalse(flow.TryBuy(2, seq, 0, 0));
            Assert.IsTrue(flow.TryBuy(2, seq, 1, 0));
            Assert.AreEqual(1, flow.GetClueSheet(2).freeRemaining);
            Assert.AreEqual(entryFee, flow.GetClueSheet(2).spent);
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(2, flow.GetClueSheet(2).reviewIds.Length);
            Assert.IsEmpty(flow.GetClueSheet(3).reviewIds);
            Until(2);
            Assert.AreEqual(1, flow.GetClueSheet(1).purchaseLimit);
            Assert.AreEqual(1, flow.GetClueSheet(2).freeRemaining);
            Assert.AreEqual(0, flow.GetClueSheet(2).price);
            Assert.AreEqual(2, flow.GetClueSheet(2).purchaseLimit);
            Assert.AreEqual(4, events.Count(e => e.Hook == SkillHook.CluePurchased));

            // 用完结转的最后一次免费机会后，本轮仍可正常付费一次。
            seq = flow.Progress.Sequence;
            double now = flow.Progress.Deadline - 1;
            Assert.IsTrue(flow.TryBuy(2, seq, 0, now));
            Assert.AreEqual(entryFee, flow.GetClueSheet(2).spent);
            Assert.AreEqual(price, flow.GetClueSheet(2).price);
            Assert.AreEqual(2, flow.GetClueSheet(2).purchaseLimit);
            Assert.IsTrue(flow.TryBuy(2, seq, 1, now));
            Assert.IsFalse(flow.TryBuy(2, seq, 2, now));
            Assert.AreEqual(entryFee + price, flow.GetClueSheet(2).spent);
        }

        /// <summary>佩洛伊斯即使零余额也能从开局连续免费选购三条线索。</summary>
        [Test]
        public void FreeCluesAreAvailableImmediatelyWithZeroBalance()
        {
            Create(1551);
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 15, 0, new long[4]);
            for (int i = 0; i < 3; i++)
            {
                var sheet = flow.GetClueSheet(0);
                Assert.AreEqual(3, sheet.purchaseLimit);
                Assert.AreEqual(3 - i, sheet.freeRemaining);
                Assert.AreEqual(0, sheet.price);
                Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, i, 0));
            }
            Assert.AreEqual(0, flow.GetClueSheet(0).spent);
            Assert.AreEqual(0, flow.GetClueSheet(0).freeRemaining);
            Until(2);
            Assert.AreEqual(0, flow.GetClueSheet(0).freeRemaining);
            Assert.Greater(flow.GetClueSheet(0).price, 0);
            Assert.IsFalse(flow.TryBuy(0, flow.Progress.Sequence, 0, flow.Progress.Deadline - 1));
        }

        /// <summary>出价与被超价不会提前发放奖励，成交时只奖励实际获拍者，过渡和结算不重复派发。</summary>
        [Test]
        public void RealPhasePairsAndWinningSeatAreDispatchedOnce()
        {
            Create(1631, 1631);
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 15, 0);
            Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 0, 0));
            Until(1, AuctionPhase.RareClueAuction);
            int seq = flow.Progress.Sequence;
            double now = flow.Progress.Deadline - 1;
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, flow.GetClueSheet(0).rareOffers[0].next, now));
            Assert.IsTrue(flow.TryRareBid(1, seq, 0, flow.GetClueSheet(1).rareOffers[0].next, now));
            Assert.IsEmpty(notices);
            Assert.AreEqual(0, events.Single(e => e.Hook == SkillHook.Outbid).Actor);
            flow.Tick(flow.GetClueSheet(1).rareOffers.Max(l => l.deadline));
            Assert.AreEqual(1, notices.Single().seat);
            flow.ResyncSeat(1);
            var reward = snapshots[1].History.Single(e => e.RuleJson.Contains("额外揭示"));
            Assert.AreEqual(2, reward.Result.ItemIds.Distinct().Count());
            Assert.AreEqual(Effect.FullInformation, reward.Result.Effects);
            Until(4, AuctionPhase.Settlement);
            flow.RevealAll();
            Assert.AreEqual(1, notices.Count);
            Assert.AreEqual(SkillHook.MatchStart, events.First().Hook);
            Assert.AreEqual(SkillHook.MatchEnd, events.Last().Hook);
            Assert.AreEqual(4, events.Count(e => e.Hook == SkillHook.RoundStart));
            Assert.AreEqual(4, events.Count(e => e.Hook == SkillHook.RoundEnd));
            var enters = events.Where(e => e.Hook == SkillHook.PhaseEnter).ToArray();
            var exits = events.Where(e => e.Hook == SkillHook.PhaseExit).ToArray();
            CollectionAssert.AreEqual(enters.Select(e => e.Sequence), exits.Select(e => e.Sequence));
            CollectionAssert.AreEqual(new[] { SkillStage.Purchase, SkillStage.PurchaseReview, SkillStage.PublicReview,
                SkillStage.RareAuction, SkillStage.RareReview }, enters.Where(e => e.Round == 1).Select(e => e.Stage));
            Assert.IsFalse(events.Any(e => e.Stage == SkillStage.Any));
        }

        /// <summary>窃取只复制真实成交结果，不复制公共记录，不让其他席位收到技能。</summary>
        [Test]
        public void CopyAfterPurchaseReusesTheOpponentsResult()
        {
            Create(1331);
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 15, 0);
            Assert.IsTrue(flow.TryBuy(1, flow.Progress.Sequence, 0, 0));
            Until(2);
            Assert.IsEmpty(notices);
            flow.ResyncSeat(1);
            var original = snapshots[1].History.Single(e => e.Audience == 1);
            Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 1, flow.Progress.Deadline - 1));
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(0, notices.Single().seat);
            flow.ResyncSeat(0);
            flow.ResyncSeat(1);
            var copy = snapshots[0].History.Single(e => e.RuleJson.Contains("线索窃取"));
            Assert.AreEqual(original.Result.Effects, copy.Result.Effects);
            Assert.AreEqual(original.Result.Count, copy.Result.Count);
            Assert.AreEqual(original.Result.ValueSum, copy.Result.ValueSum);
            CollectionAssert.AreEqual(original.Result.ItemIds, copy.Result.ItemIds);
            Assert.IsFalse(snapshots[1].History.Any(e => e.GrantId == copy.GrantId));
            Until(4);
            Assert.AreEqual(1, notices.Count);
        }

        /// <summary>构造覆盖各品类与各品质的固定棋盘，使目标筛选不依赖随机布局。</summary>
        private AuctionCollectibleCatalog.Entry[] StartFixedBoard()
        {
            var entries = catalog.Entries.GroupBy(e => e.CategoryId).Select(g => g.First())
                .Concat(catalog.Entries.GroupBy(e => e.Quality).Select(g => g.First()))
                .Concat(catalog.Entries.Where(e => e.CategoryId == (int)AuctionClueCategory.Memorabilia).Take(3)).ToArray();
            var items = entries.Select((e, i) => new BoardItem(i, e.Id, new Vector2Int(i, 0), new[] { new Vector2Int(i, 0) }));
            flow.StartRound(new AuctionBoard(entries.Length, 1, items));
            return entries;
        }

        /// <summary>仅取当前测试席位自己得到的结果，排除公共揭示干扰。</summary>
        private ClueResult[] Results(int seat)
        {
            flow.ResyncSeat(seat);
            return snapshots[seat].History.Where(entry => entry.Audience == seat).Select(entry => entry.Result).ToArray();
        }

        /// <summary>验证逐级揭示、随机品类互斥、双品类筛选和第四回合全品质揭示。</summary>
        [Test]
        public void RevealFiltersFollowRoundAndCategoryRules()
        {
            Create(1091, 1431, 1511, 1581);
            var entries = StartFixedBoard();
            var ids = Enumerable.Range(0, entries.Length).ToArray();
            CollectionAssert.AreEquivalent(ids.Where(i => entries[i].CategoryId == 3 || entries[i].CategoryId == 5),
                Results(2).Single().ItemIds);
            Until(3);
            Assert.IsEmpty(Results(3));
            var qualities = Results(0);
            Assert.AreEqual(3, qualities.Length);
            for (int round = 1; round <= 3; round++)
                CollectionAssert.AreEquivalent(ids.Where(i => entries[i].Quality == round), qualities[round - 1].ItemIds);
            var categoryResults = Results(1);
            var categories = categoryResults.Select(r => r.ItemIds.Select(i => entries[i].CategoryId).Distinct().Single());
            Assert.AreEqual(3, categories.Distinct().Count());
            Assert.IsTrue(categoryResults.All(r => r.Effects == (Effect.Outline | Effect.Quality | Effect.Category)));
            Until(4);
            CollectionAssert.AreEquivalent(ids, Results(3).Single().ItemIds);
            Assert.AreEqual(Effect.Quality, Results(3).Single().Effects);
        }

        /// <summary>分步揭示只使用本席已知信息，收藏纪念末轮抽样向上取整且不重复。</summary>
        [Test]
        public void ProgressiveRevealsUseOnlyTheOwnersKnowledge()
        {
            Create(1191, 1031, 1581);
            var entries = StartFixedBoard();
            int count = entries.Count(e => e.CategoryId == (int)AuctionClueCategory.Memorabilia);
            // 第二回合已明确是收藏纪念，轮廓应同时带品类图标，技能本身不提前揭示品质。
            Until(2);
            var reveal = Results(0)[1];
            Assert.AreEqual(Effect.Outline | Effect.Category, reveal.Effects);
            var view = new BoardView(catalog);
            view.ApplySnapshot(snapshots[0]);
            var marked = view.GetVisibleItems().Where(item => reveal.ItemIds.Contains(item.InstanceId)).ToArray();
            Assert.AreEqual(count, marked.Length);
            Assert.IsTrue(marked.All(item => item.Outline != null && item.CategoryIcon != null &&
                item.Category == (int)AuctionClueCategory.Memorabilia));
            Until(4);
            var collection = Results(0);
            Assert.AreEqual(count, collection[0].Count);
            Assert.IsEmpty(collection[0].ItemIds);
            Assert.AreEqual(Effect.Category | Effect.Quality, collection[2].Effects);
            Assert.AreEqual(Effect.FullInformation, collection[3].Effects);
            Assert.AreEqual((count + 2) / 3, collection[3].ItemIds.Distinct().Count());
            Assert.IsTrue(collection[3].ItemIds.All(i => entries[i].CategoryId == 5));
            var outline = Results(1).Last();
            Assert.AreEqual(Effect.Outline, outline.Effects);
            var known = snapshots[1].History.Where(c => c.Result.Effects.HasFlag(Effect.Quality))
                .SelectMany(c => c.Result.ItemIds).Distinct();
            CollectionAssert.AreEquivalent(known, outline.ItemIds);
        }

        /// <summary>调整内存副本检查高优先级先执行、零概率、每回合与每局次数上限。</summary>
        [Test]
        public void PriorityChanceAndLimitsAreAppliedPerRule()
        {
            var source = definitions.Where(d => d.CharacterId == 1551 || d.CharacterId == 1641 || d.CharacterId == 1601);
            definitions = source.Select(d => Object.Instantiate(d)).OrderBy(d => d.CharacterId).ToArray();
            try
            {
                foreach (var skill in definitions)
                {
                    var rule = skill.Rules[0];
                    rule.hook = SkillHook.PhaseEnter;
                    rule.stage = SkillStage.Any;
                    rule.rounds = SkillRounds.All;
                    rule.roundLimit = 1;
                    rule.matchLimit = 2;
                    rule.effect = SkillEffect.Discount;
                    rule.priority = skill.CharacterId == 1641 ? 10 : 0;
                    rule.chance = skill.CharacterId == 1601 ? 0 : 1;
                }
                Create(1551, 1601, 1641, 1551);
                flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 9), 15, 0);
                Until(4);
                CollectionAssert.AreEqual(new[] { 2, 0, 3, 2, 0, 3 }, notices.Select(n => n.seat));
            }
            finally
            {
                foreach (var skill in definitions) Object.DestroyImmediate(skill);
            }
        }
    }
}
