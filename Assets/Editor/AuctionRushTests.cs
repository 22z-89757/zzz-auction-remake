using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.Gameplay.Skills;
using NUnit.Framework;
using UnityEditor;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证抢拍权限、扣费、私密揭晓、手动报价及菲欧妮技能联动。</summary>
    public sealed class AuctionRushTests
    {
        private const string Data = "Assets/Data/SOdata/";
        private AuctionCollectibleCatalog catalog;
        private AuctionPhaseSettings settings;
        private AuctionClueCatalog clues;
        private ClueDrawSettings drawSettings;
        private CharacterSkillDefinition[] skills;

        /// <summary>加载项目内真实配置资产，确保测试覆盖线上参数与技能规则。</summary>
        [SetUp]
        public void SetUp()
        {
            catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(Data + "AuctionCollectibleCatalog.asset");
            settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(Data + "AuctionPhaseSettings.asset");
            clues = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>(Data + "AuctionClueCatalog.asset");
            drawSettings = AssetDatabase.LoadAssetAtPath<ClueDrawSettings>(Data + "ClueDrawSettings.asset");
            skills = AssetDatabase.FindAssets("t:CharacterSkillDefinition", new[] { Data + "Skills" })
                .Select(id => AssetDatabase.LoadAssetAtPath<CharacterSkillDefinition>(AssetDatabase.GUIDToAssetPath(id)))
                .ToArray();
        }

        /// <summary>构造带真实线索池与技能系统的单局流程。</summary>
        private AuctionFlow CreateFlow(int first = 0, int second = 0, int third = 0, int fourth = 0)
        {
            var flow = new AuctionFlow(catalog, new System.Random(31), new GaplessBoardGenerator(),
                settings, clues, drawSettings, skills);
            flow.SetPlayers(new[] { "甲", "乙", "丙", "丁" },
                SeatCharacter.Draw(new[] { first, second, third, fourth }, _ => 2, new System.Random(7)));
            return flow;
        }

        /// <summary>按截止时间推进到目标回合与阶段，防止死循环。</summary>
        private static void AdvanceUntil(AuctionFlow flow, int round, AuctionPhase phase)
        {
            for (int i = 0; i < 64; i++)
            {
                if (flow.Progress.Round == round && flow.Progress.Phase == phase) return;
                flow.Tick(flow.Progress.Deadline);
            }
            Assert.Fail($"未进入第 {round} 回合 {phase}，当前为第 {flow.Progress.Round} 回合 {flow.Progress.Phase}");
        }

        /// <summary>前两回合禁止抢拍，第 3 回合抢拍后揭晓私密线索，无人手动报价则流拍。</summary>
        [Test]
        public void RushRevealsPrivateClueAndLeavesFinalAuctionUnsoldWithoutBids()
        {
            var flow = CreateFlow();
            var snapshots = new BoardSnapshot[4];
            flow.SnapshotReady += (seat, snap) => snapshots[seat] = BoardWire.ReadSnapshot(BoardWire.Encode(snap));
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 11), 15, 0, hallIndex: 0);

            // 第 1、2 回合均不可抢拍
            Assert.IsFalse(flow.GetClueSheet(1).canRush);
            Assert.AreEqual(0, flow.GetClueSheet(1).rushFee);
            Assert.IsFalse(flow.TryRush(1, flow.Progress.Sequence, 1));

            AdvanceUntil(flow, 2, AuctionPhase.PersonalClue);
            Assert.IsFalse(flow.GetClueSheet(1).canRush);
            Assert.AreEqual(0, flow.GetClueSheet(1).rushFee);
            Assert.IsFalse(flow.TryRush(1, flow.Progress.Sequence, flow.Progress.Deadline - 2));

            // 进入第 3 回合个人线索购买，席位 1 抢拍成功，席位 2 并发抢拍被拒
            AdvanceUntil(flow, 3, AuctionPhase.PersonalClue);
            int seq = flow.Progress.Sequence;
            int entryFee = settings.EntryFee(0);
            int fee = settings.RushFee(3, 0);
            Assert.IsTrue(flow.GetClueSheet(1).canRush);
            Assert.AreEqual(fee, flow.GetClueSheet(1).rushFee);
            Assert.IsTrue(flow.TryRush(1, seq, flow.Progress.Deadline - 2));
            Assert.IsFalse(flow.TryRush(2, seq, flow.Progress.Deadline - 1));
            Assert.AreEqual(1, flow.GetClueSheet(0).rushSeat);
            Assert.AreEqual(entryFee + fee, flow.GetClueSheet(1).spent);
            Assert.IsFalse(flow.GetClueSheet(2).canRush);

            // 当前阶段收尾后插入 8 秒抢拍线索揭晓，仅席位 1 获得 1 条线索
            double endPersonal = flow.Progress.Deadline;
            flow.Tick(endPersonal);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(endPersonal + settings.ClueReview, flow.Progress.Deadline, 1e-6);
            Assert.IsTrue(flow.GetClueSheet(1).rushReview);
            Assert.AreEqual(1, flow.GetClueSheet(1).reviewIds.Length);
            Assert.IsEmpty(flow.GetClueSheet(0).reviewIds);
            Assert.IsEmpty(flow.GetClueSheet(2).reviewIds);
            Assert.IsEmpty(flow.GetClueSheet(3).reviewIds);

            flow.ResyncSeat(1);
            flow.ResyncSeat(2);
            int privateCountSeat1 = snapshots[1].History.Count(e => e.Audience == 1);
            int privateCountSeat2 = snapshots[2].History.Count(e => e.Audience == 2);
            Assert.AreEqual(1, privateCountSeat1);
            Assert.AreEqual(0, privateCountSeat2);

            // 8 秒结束后跳过后续回合直接过渡到最终拍卖
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.Transition, flow.Progress.Phase);
            Assert.AreEqual(AuctionPhase.FinalAuction, flow.Progress.NextPhase);
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.FinalAuction, flow.Progress.Phase);

            // 最终拍卖等待玩家手动报价，所有席位均保留全部次数。
            long opening = settings.FinalOpeningPrice(0);
            var finalSeat1 = flow.GetClueSheet(1).finalOffer;
            var finalSeat2 = flow.GetClueSheet(2).finalOffer;
            Assert.AreEqual(-1, finalSeat1.leader);
            Assert.AreEqual(0, finalSeat1.current);
            Assert.AreEqual(opening, finalSeat1.next);
            Assert.That(finalSeat1.prices, Is.All.EqualTo(0L));
            Assert.AreEqual(settings.FinalBidLimit, finalSeat1.remaining);
            Assert.AreEqual(settings.FinalBidLimit, finalSeat2.remaining);

            // 无人报价时直接进入结算并只扣入场费与抢拍费。
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            var settled1 = flow.GetClueSheet(1);
            Assert.IsFalse(settled1.won);
            Assert.AreEqual(-(entryFee + fee), settled1.netProfit);
        }

        /// <summary>抢拍只要求付得起抢拍费，剩余余额可继续购买线索。</summary>
        [Test]
        public void RushChargesOnlyFeeAndLeavesBalanceAvailableForClues()
        {
            long entryFee = settings.EntryFee(0);
            int fee = settings.RushFee(3, 0);
            var flow = CreateFlow();
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 13), 15, 0,
                new long[] { entryFee + fee - 1, entryFee + fee + settings.CluePrice, entryFee + fee, settings.PlayerProfile.InitialBalance },
                hallIndex: 0);

            AdvanceUntil(flow, 3, AuctionPhase.PersonalClue);
            int seq = flow.Progress.Sequence;
            // 席位 0 差 1 币，无法抢拍
            Assert.IsFalse(flow.GetClueSheet(0).canRush);
            Assert.IsFalse(flow.TryRush(0, seq, flow.Progress.Deadline - 2));

            // 席位 2 刚好够抢拍费，席位 1 抢拍后还能花完剩余余额。
            Assert.IsTrue(flow.GetClueSheet(2).canRush);
            Assert.IsTrue(flow.GetClueSheet(1).canRush);
            Assert.IsTrue(flow.TryRush(1, seq, flow.Progress.Deadline - 2));
            Assert.IsTrue(flow.TryBuy(1, seq, 0, flow.Progress.Deadline - 1));
            Assert.AreEqual(0, flow.GetClueSheet(1).balance);
        }

        /// <summary>第 4 回合抢拍后，抢拍者手动提交首个有效报价才扣一次。</summary>
        [Test]
        public void RushConsumesOneBidOnlyAfterManualOpeningOffer()
        {
            var flow = CreateFlow();
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 11), 15, 0, hallIndex: 0);
            AdvanceUntil(flow, 4, AuctionPhase.PersonalClue);
            Assert.IsTrue(flow.TryRush(1, flow.Progress.Sequence, flow.Progress.Deadline - 2));
            AdvanceUntil(flow, 4, AuctionPhase.FinalAuction);
            Assert.IsTrue(flow.TryFinalBid(1, flow.Progress.Sequence, settings.FinalOpeningPrice(0),
                flow.Progress.Deadline - 2));
            var offer = flow.GetClueSheet(1).finalOffer;
            Assert.AreEqual(1, offer.leader);
            Assert.AreEqual(settings.FinalBidLimit - 1, offer.remaining);
        }

        /// <summary>先揭晓其他席位的购买结果，再单独揭晓抢拍奖励；公示中抢拍则等公示结束。</summary>
        [Test]
        public void RushInPurchasePreservesBuyersCluesAndRushInReviewInsertsEightSecondPhase()
        {
            // 场景 A：第 3 回合个人购买中，席位 2 先买 1 条，席位 1 随后抢拍
            var flowA = CreateFlow();
            flowA.StartMatch(new BoardGenerationRequest(6, 5, 24, 17), 15, 0);
            AdvanceUntil(flowA, 3, AuctionPhase.PersonalClue);
            int seqA = flowA.Progress.Sequence;
            Assert.IsTrue(flowA.TryBuy(2, seqA, 0, flowA.Progress.Deadline - 3));
            Assert.IsTrue(flowA.TryRush(1, seqA, flowA.Progress.Deadline - 2));
            flowA.Tick(flowA.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.ClueReview, flowA.Progress.Phase);
            Assert.IsFalse(flowA.GetClueSheet(1).rushReview);
            Assert.IsEmpty(flowA.GetClueSheet(1).reviewIds);
            Assert.AreEqual(1, flowA.GetClueSheet(2).reviewIds.Length);
            flowA.Tick(flowA.Progress.Deadline);
            Assert.IsTrue(flowA.GetClueSheet(1).rushReview);
            Assert.AreEqual(1, flowA.GetClueSheet(1).reviewIds.Length);
            Assert.IsEmpty(flowA.GetClueSheet(2).reviewIds);
            Assert.IsEmpty(flowA.GetClueSheet(0).reviewIds);

            // 场景 B：第 3 回合公共线索公示阶段内抢拍，公示结束后单独插入 8 秒抢拍线索揭晓
            var flowB = CreateFlow();
            flowB.StartMatch(new BoardGenerationRequest(6, 5, 24, 19), 15, 0);
            AdvanceUntil(flowB, 3, AuctionPhase.ClueReview);
            Assert.IsFalse(flowB.GetClueSheet(0).rushReview);
            Assert.IsTrue(flowB.TryRush(0, flowB.Progress.Sequence, flowB.Progress.Deadline - 1));
            flowB.Tick(flowB.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.ClueReview, flowB.Progress.Phase);
            Assert.IsTrue(flowB.GetClueSheet(0).rushReview);
            Assert.AreEqual(1, flowB.GetClueSheet(0).reviewIds.Length);
            Assert.IsEmpty(flowB.GetClueSheet(1).reviewIds);
            flowB.Tick(flowB.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.Transition, flowB.Progress.Phase);
            Assert.AreEqual(AuctionPhase.FinalAuction, flowB.Progress.NextPhase);
        }

        /// <summary>菲欧妮的购买或获拍结果先单独揭晓，随后才展示基础和技能共三条抢拍线索。</summary>
        [TestCase(AuctionPhase.PersonalClue)]
        [TestCase(AuctionPhase.RareClueAuction)]
        public void FionaReviewsTradeBeforeThreeRushClues(AuctionPhase phase)
        {
            var flow = CreateFlow(1641, 0, 0, 0);
            var notices = new List<(int seat, string text)>();
            flow.SkillNoticeReady += (seat, text) => notices.Add((seat, text));
            flow.StartMatch(new BoardGenerationRequest(6, 5, 24, 29), 15, 0);
            notices.Clear();

            AdvanceUntil(flow, 3, phase);
            int sequence = flow.Progress.Sequence;
            double end = flow.Progress.Deadline;
            if (phase == AuctionPhase.RareClueAuction)
                Assert.IsTrue(flow.TryRareBid(0, sequence, 0, flow.GetClueSheet(0).rareOffers[0].next,
                    end - settings.RareExtensionSeconds - 1));
            Assert.IsTrue(flow.TryRush(0, sequence, end - 2));
            if (phase == AuctionPhase.PersonalClue)
                Assert.IsTrue(flow.TryBuy(0, sequence, 0, end - 1));
            Assert.AreEqual(phase, flow.Progress.Phase);
            Assert.AreEqual(1, notices.Count);
            Assert.AreEqual(0, notices[0].seat);
            Assert.AreEqual("额外线索", notices[0].text);

            flow.Tick(end);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.IsFalse(flow.GetClueSheet(0).rushReview);
            Assert.AreEqual(phase == AuctionPhase.RareClueAuction, flow.GetClueSheet(1).waitingForRareClues);
            Assert.AreEqual(phase == AuctionPhase.PersonalClue, flow.GetClueSheet(1).waitingForPurchasedClues);
            int tradeId = flow.GetClueSheet(0).reviewIds.Single();
            int tradeSequence = flow.Progress.Sequence;
            double reviewEnd = flow.Progress.Deadline;
            Assert.AreEqual(end + settings.ClueReview, reviewEnd, 1e-6);

            flow.Tick(reviewEnd);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(tradeSequence + 1, flow.Progress.Sequence);
            Assert.AreEqual(reviewEnd + settings.ClueReview, flow.Progress.Deadline, 1e-6);
            Assert.IsTrue(flow.GetClueSheet(0).rushReview);
            Assert.IsFalse(flow.GetClueSheet(1).waitingForRareClues);
            Assert.IsFalse(flow.GetClueSheet(1).waitingForPurchasedClues);
            CollectionAssert.DoesNotContain(flow.GetClueSheet(0).reviewIds, tradeId);
            Assert.AreEqual(3, flow.GetClueSheet(0).reviewIds.Length);
            Assert.AreEqual(3, flow.GetClueSheet(0).reviewIds.Distinct().Count());
            Assert.IsEmpty(flow.GetClueSheet(1).reviewIds);
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.Transition, flow.Progress.Phase);
            Assert.AreEqual(AuctionPhase.FinalAuction, flow.Progress.NextPhase);
        }
    }
}
