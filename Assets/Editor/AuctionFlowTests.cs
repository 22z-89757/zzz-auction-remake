using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using NUnit.Framework;
using UnityEditor;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.EditorTests
{
    /// <summary>用模拟服务端时间和项目实际目录验证单局流程。</summary>
    public sealed class AuctionFlowTests
    {
        private AuctionFlow flow;
        private AuctionPhaseSettings settings;
        private readonly System.Collections.Generic.List<AuctionHallSettings> clonedHalls = new();
        private readonly BoardGenerationRequest request = new(6, 5, 24, 9);

        /// <summary>每个测试独立装配流程，阶段时长刻意不同以检查配置读取。</summary>
        [SetUp]
        public void SetUp()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
            // 仅修改内存副本（含场次 SO 副本），测试与生产资产中的实际调参数值相互独立。
            settings = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(
                "Assets/Data/SOdata/AuctionPhaseSettings.asset"));
            clonedHalls.Clear();
            using var data = new SerializedObject(settings);
            data.FindProperty("personalClue").intValue = 4;
            data.FindProperty("clueReview").intValue = 8;
            data.FindProperty("rareClueAuction").intValue = 2;
            data.FindProperty("rareExtensionSeconds").intValue = 5;
            data.FindProperty("finalAuction").intValue = 5;
            data.FindProperty("transition").floatValue = 1.5f;
            var hallsProp = data.FindProperty("halls");
            for (int i = 0; i < hallsProp.arraySize; i++)
            {
                var sourceHall = hallsProp.GetArrayElementAtIndex(i).objectReferenceValue as AuctionHallSettings;
                if (sourceHall == null) continue;
                var clone = UnityEngine.Object.Instantiate(sourceHall);
                clonedHalls.Add(clone);
                hallsProp.GetArrayElementAtIndex(i).objectReferenceValue = clone;
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            flow = new AuctionFlow(catalog, new System.Random(1), new GaplessBoardGenerator(), settings);
        }

        /// <summary>释放本次用例独立创建的配置副本。</summary>
        [TearDown]
        public void TearDown()
        {
            foreach (var hall in clonedHalls)
                if (hall != null) UnityEngine.Object.DestroyImmediate(hall);
            clonedHalls.Clear();
            UnityEngine.Object.DestroyImmediate(settings);
        }

        /// <summary>重选同角色时先分配不同头像，超过库存再重新抽取，其他角色与空席互不影响。</summary>
        [Test]
        public void CharacterVariantsAreDrawnWithoutReplacement()
        {
            var random = new System.Random(17);
            var mixed = SeatCharacter.Draw(new[] { 1601, 0, 1651, 1651 }, id => id == 1601 ? 2 : 1, random);
            CollectionAssert.AreEqual(new[] { 1601, 0, 1651, 1651 }, mixed.Select(s => s.id));
            Assert.IsTrue(mixed.All(s => s.variant == 0));
            var first = new System.Collections.Generic.HashSet<int>();
            for (int i = 0; i < 24; i++)
            {
                var group = SeatCharacter.Draw(new[] { 1641, 1641, 1641, 1641 }, _ => 2, random);
                first.Add(group[0].variant);
                CollectionAssert.AreEquivalent(new[] { 0, 1 }, group.Take(2).Select(s => s.variant));
                CollectionAssert.AreEquivalent(new[] { 0, 1 }, group.Skip(2).Select(s => s.variant));
            }
            Assert.AreEqual(2, first.Count);
        }

        /// <summary>确认房间数据变化不改写本局角色，经过网络使用的 JSON 编解码后保留席位和头像。</summary>
        [Test]
        public void CharacterSnapshotPreservesSeatsAndVariants()
        {
            var roles = SeatCharacter.Draw(new[] { 1601, 1641, 1601, 1641 }, _ => 2, new System.Random(42));
            var context = new AuctionMatchContext(0, request, new ulong?[] { 0, 1, 2, 3 }, characters: roles);
            roles[0] = default;
            Assert.AreEqual(1601, context.Characters[0].id);
            Assert.AreNotEqual(context.Characters[0].variant, context.Characters[2].variant);
            Assert.AreNotEqual(context.Characters[1].variant, context.Characters[3].variant);
            var sheet = new ClueSheet { characters = context.Characters.ToArray() };
            var copy = UnityEngine.JsonUtility.FromJson<ClueSheet>(UnityEngine.JsonUtility.ToJson(sheet));
            CollectionAssert.AreEqual(context.Characters, copy.characters);
        }

        /// <summary>从开局推进至最终拍卖，覆盖实际过渡与场次配置。</summary>
        private double EnterFinal(int hall = 0, long[] balances = null, int activeSeats = 15)
        {
            flow.StartMatch(request, activeSeats, 0, balances, hall);
            for (int i = 0; i < 48 && flow.Progress.Phase != AuctionPhase.FinalAuction; i++)
                flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.FinalAuction, flow.Progress.Phase);
            return flow.Progress.Deadline;
        }

        /// <summary>最终拍卖仅首拍和有效加价发出提示，同帧连续报价、补同步和过期请求分别验证。</summary>
        [Test]
        public void FinalBidNoticeFiresOncePerAcceptedOffer()
        {
            int notices = 0;
            flow.FinalBidAccepted += () => notices++;
            double now = EnterFinal() - 1;
            int seq = flow.Progress.Sequence;
            long price = settings.FinalOpeningPrice(0);
            long step = settings.FinalIncrement(0);
            Assert.AreEqual(0, notices);
            Assert.IsTrue(flow.TryFinalBid(0, seq, price, now));
            Assert.AreEqual(1, notices);
            Assert.IsFalse(flow.TryFinalBid(0, seq, price + step, now));
            Assert.IsFalse(flow.TryFinalBid(1, seq, price, now));
            flow.ResyncSeat(1);
            Assert.AreEqual(1, notices);
            Assert.IsTrue(flow.TryFinalBid(1, seq, price + step, now));
            Assert.IsTrue(flow.TryFinalBid(2, seq, price + 2 * step, now));
            Assert.IsFalse(flow.TryFinalBid(3, seq, price + 3 * step, flow.Progress.Deadline));
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(3, notices);
        }

        /// <summary>报价冲突不扣次数，连续延时只由新截止时间推进。</summary>
        [Test]
        public void FinalBidsExtendWithoutChangingSequence()
        {
            EnableClues();
            double end = EnterFinal(1);
            int sequence = flow.Progress.Sequence;
            long price = settings.FinalOpeningPrice(1);
            long step = settings.FinalIncrement(1);
            Assert.AreEqual(price, flow.GetClueSheet(0).finalOffer.next);
            Assert.IsFalse(flow.TryFinalBid(0, sequence - 1, price, end - 1));
            Assert.IsFalse(flow.TryFinalBid(0, sequence, price - 1, end - 1));
            Assert.IsTrue(flow.TryFinalBid(0, sequence, price, end - 1));
            Assert.IsFalse(flow.TryFinalBid(1, sequence, price, end - 1));
            Assert.IsFalse(flow.TryFinalBid(0, sequence, price + step, end - 1));
            Assert.AreEqual(4, flow.GetClueSheet(0).finalOffer.remaining);
            Assert.AreEqual(5, flow.GetClueSheet(1).finalOffer.remaining);
            flow.Tick(end);
            Assert.AreEqual(end + 4, flow.Progress.Deadline);
            Assert.IsTrue(flow.TryFinalBid(1, sequence, price + step * 3, end + 3));
            Assert.AreEqual(end + 8, flow.Progress.Deadline);
            Assert.AreEqual(sequence, flow.Progress.Sequence);
            Assert.IsFalse(flow.TryFinalBid(2, sequence, price + step * 4, end + 8));
            Assert.AreEqual(0, flow.GetClueSheet(0).finalOffer.value);
            flow.Tick(end + 8);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            var sheet = flow.GetClueSheet(1);
            long entryFee = settings.EntryFee(1);
            Assert.IsTrue(sheet.completed && sheet.won);
            Assert.AreEqual(entryFee, sheet.spent);
            Assert.AreEqual(sheet.finalOffer.value - price - step * 3 - entryFee, sheet.netProfit);
            Assert.AreEqual(settings.PlayerProfile.InitialBalance + sheet.netProfit, sheet.balance);
            flow.ResyncSeat(1);
            Assert.AreEqual(sheet.balance, flow.GetClueSheet(1).balance);
        }

        /// <summary>只有有效报价扣次数，离线席位和余额不足的提交被拒绝。</summary>
        [Test]
        public void FinalBidLimitAndBalanceArePerSeat()
        {
            long afford = settings.EntryFee(0) + settings.FinalOpeningPrice(0) + settings.FinalIncrement(0) * 10L;
            double end = EnterFinal(0, new[] { afford, afford, 0L, afford });
            int seq = flow.Progress.Sequence;
            double now = end - 2;
            long price = flow.GetClueSheet(0).finalOffer.next;
            Assert.IsFalse(flow.TryFinalBid(2, seq, price, now));
            flow.RemoveSeat(3, now);
            Assert.IsFalse(flow.TryFinalBid(3, seq, price, now));
            for (int i = 0; i < 10; i++)
                Assert.IsTrue(flow.TryFinalBid(i % 2, seq, flow.GetClueSheet(0).finalOffer.next, now));
            Assert.IsFalse(flow.TryFinalBid(0, seq, flow.GetClueSheet(0).finalOffer.next, now));
            var sheet = flow.GetClueSheet(0);
            var copy = UnityEngine.JsonUtility.FromJson<ClueSheet>(UnityEngine.JsonUtility.ToJson(sheet));
            Assert.AreEqual(0, copy.finalOffer.remaining);
            Assert.AreEqual(1, copy.finalOffer.leader);
            CollectionAssert.AreEqual(sheet.finalOffer.prices, copy.finalOffer.prices);
        }

        /// <summary>常规时段不提前截短，断线恢复保留最终报价与次数，开拍后的配置修改不影响本场。</summary>
        [Test]
        public void FinalAuctionUsesOneDeadlineAcrossReconnect()
        {
            using var config = new SerializedObject(settings);
            config.FindProperty("finalAuction").intValue = 30;
            config.ApplyModifiedPropertiesWithoutUndo();
            double end = EnterFinal();
            int seq = flow.Progress.Sequence;
            var first = flow.GetClueSheet(0).finalOffer;
            Assert.IsTrue(flow.TryFinalBid(0, seq, first.next, end - 29));
            Assert.AreEqual(end, flow.Progress.Deadline);
            flow.RemoveSeat(0, end - 20);
            Assert.AreEqual(0, flow.GetClueSheet(1).finalOffer.leader);
            flow.RestoreSeat(0);
            Assert.AreEqual(4, flow.GetClueSheet(0).finalOffer.remaining);
            config.FindProperty("finalExtensionSeconds").intValue = 0;
            config.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(flow.TryFinalBid(1, seq, flow.GetClueSheet(1).finalOffer.next, end - 2));
            Assert.AreEqual(end + 3, flow.Progress.Deadline);
            end = EnterFinal();
            Assert.IsTrue(flow.TryFinalBid(0, flow.Progress.Sequence, first.next, end - 1));
            Assert.AreEqual(end, flow.Progress.Deadline);
        }

        /// <summary>满员时按获拍者净亏损的四分之一返还，重开流拍不沿用旧返款。</summary>
        [Test]
        public void FinalNetLossAndUnsoldRestart()
        {
            const long amount = 100000003;
            long entryFee = settings.EntryFee(2);
            long opening = amount + entryFee;
            double end = EnterFinal(2, new[] { opening, opening, opening, opening });
            Assert.IsTrue(flow.TryFinalBid(0, flow.Progress.Sequence, amount, end - 5));
            flow.Tick(end);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            long value = flow.GetClueSheet(0).finalOffer.value;
            Assert.AreEqual(value, flow.GetClueSheet(0).balance);
            long loss = amount + entryFee - value;
            Assert.AreEqual(-loss, flow.GetClueSheet(0).netProfit);
            for (int i = 1; i < 4; i++)
                Assert.AreEqual(loss / 4 - entryFee, flow.GetClueSheet(i).netProfit);
            end = EnterFinal();
            Assert.AreEqual(5, flow.GetClueSheet(0).finalOffer.remaining);
            flow.Tick(end);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            var result = flow.GetClueSheet(0);
            Assert.IsTrue(result.completed);
            Assert.IsFalse(result.won);
            Assert.AreEqual(-1, result.finalOffer.leader);
            Assert.AreEqual(-settings.EntryFee(0), result.netProfit);
        }

        /// <summary>两人坐在不连续席位，空位不收费也不领返款，网络快照仍保留实际席位。</summary>
        [Test]
        public void EmptySeatsHaveNoBalanceAndDoNotChangeRefund()
        {
            const long amount = 100000003;
            // 固定非零投入，避免场次改为免费时无法检出按成交溢价返款的错误。
            const long fee = 1440000;
            using (var hall = new SerializedObject(clonedHalls[0]))
            {
                hall.FindProperty("entryFee").intValue = (int)fee;
                hall.ApplyModifiedPropertiesWithoutUndo();
            }
            long opening = amount + fee;
            double end = EnterFinal(0, new[] { opening, opening, opening, opening }, 0b0101);
            flow.RestoreSeat(1);
            Assert.AreEqual(0b0101, flow.Progress.ActiveSeats);
            Assert.IsTrue(flow.TryFinalBid(2, flow.Progress.Sequence, amount, end - 5));
            flow.Tick(flow.Progress.Deadline);
            var sheet = flow.GetClueSheet(0);
            var offer = UnityEngine.JsonUtility.FromJson<FinalOffer>(UnityEngine.JsonUtility.ToJson(sheet.finalOffer));
            long loss = amount + fee - offer.value;
            Assert.Greater(loss, 0);
            Assert.AreEqual(loss / 4 - fee, sheet.netProfit);
            Assert.AreEqual(opening + sheet.netProfit, sheet.balance);
            CollectionAssert.AreEqual(new[] { sheet.netProfit, 0L, -loss, 0L }, offer.profits);
            Assert.IsTrue(offer.HasParticipant(0) && offer.HasParticipant(2));
            foreach (int seat in new[] { 1, 3 })
            {
                Assert.IsFalse(offer.HasParticipant(seat));
                var empty = flow.GetClueSheet(seat);
                Assert.AreEqual(0, empty.spent);
                Assert.AreEqual(0, empty.balance);
            }
        }

        /// <summary>使用正式线索目录装配服务端，保留原测试的无目录模式。</summary>
        private AuctionClueCatalog EnableClues(ClueDrawSettings weights = null)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
            var clues = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
            weights ??= AssetDatabase.LoadAssetAtPath<ClueDrawSettings>("Assets/Data/SOdata/ClueDrawSettings.asset");
            Assert.IsNotNull(weights);
            flow = new AuctionFlow(catalog, new System.Random(17), new GaplessBoardGenerator(), settings, clues, weights);
            return clues;
        }

        /// <summary>创建只指定抽取方式、件数和字段的线索，用于验证实际发放结果。</summary>
        private static AuctionClueCatalog.Entry MakeRule(Effect fields, int count, Mode mode = Mode.RandomItems) =>
            UnityEngine.JsonUtility.FromJson<AuctionClueCatalog.Entry>(
                $"{{\"selectionMode\":{(int)mode},\"count\":{count},\"revealEffects\":{(int)fields}}}");

        /// <summary>同席多次抽取只命中缺少目标字段的实例，其他席位的私密信息不影响抽取。</summary>
        [Test]
        public void RandomItemsExcludeKnownFieldsForRecipientOnly()
        {
            int count = flow.StartRound(request).BoardItems.Count;
            Assert.Greater(count, 2);
            var quality = MakeRule(Effect.Quality, 1);
            Assert.IsTrue(flow.GrantClue(1, quality, BoardDisclosure.Public, out var shared));
            Assert.IsTrue(flow.GrantClue(2, MakeRule(Effect.Quality, count - 2), 0, out var own));
            Assert.IsFalse(flow.GrantClue(3, MakeRule(Effect.Quality, 2), 0, out _));
            Assert.IsTrue(flow.GrantClue(4, quality, 0, out var last));
            Assert.AreEqual(count, shared.Result.ItemIds.Concat(own.Result.ItemIds)
                .Concat(last.Result.ItemIds).Distinct().Count());
            Assert.IsFalse(flow.GrantClue(5, quality, 0, out _));
            Assert.IsTrue(flow.GrantClue(6, MakeRule(Effect.Quality, count - 1), 1, out _));
            // 已知品质仍可补充品类，同一组字段全部已知后不再命中。
            var combined = MakeRule(Effect.Quality | Effect.Category, count);
            Assert.IsTrue(flow.GrantClue(7, combined, 0, out _));
            Assert.IsFalse(flow.GrantClue(8, combined, 0, out _));
            Assert.IsTrue(flow.GrantClue(9, MakeRule(Effect.TotalValue, count), 0, out var stats));
            Assert.IsEmpty(stats.Result.ItemIds);
        }

        /// <summary>极值先按原始棋盘确定，不能因最大藏品已知而把较小藏品当成最大。</summary>
        [Test]
        public void RandomItemsDoNotChangeExtremaWhenKnown()
        {
            flow.StartRound(request);
            Assert.IsTrue(flow.GrantClue(1, MakeRule(Effect.Outline, 1, Mode.MostOccupiedCells), 0, out _));
            Assert.IsFalse(flow.GrantClue(2, MakeRule(Effect.Outline, 1, Mode.MostOccupiedCells | Mode.RandomItems), 0, out _));
        }

        /// <summary>用单条随机品质线索隔离购买和竞拍的目标复核逻辑。</summary>
        private AuctionClueCatalog EnableRandomQuality(AuctionClueChannel channel)
        {
            var clues = UnityEngine.ScriptableObject.CreateInstance<AuctionClueCatalog>();
            UnityEngine.JsonUtility.FromJsonOverwrite(
                $"{{\"entries\":[{{\"level\":1,\"channels\":{(int)channel},\"selectionMode\":{(int)Mode.RandomItems}," +
                $"\"count\":1,\"revealEffects\":{(int)Effect.Quality}}}]}}", clues);
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
            flow = new AuctionFlow(catalog, new System.Random(1), new GaplessBoardGenerator(), settings, clues);
            return clues;
        }

        /// <summary>已购买但未揭晓的字段占用抽取名额，不提前出现在玩家快照中。</summary>
        [Test]
        public void PendingPurchaseOnlyBlocksOwnersRandomTargets()
        {
            var clues = EnableRandomQuality(AuctionClueChannel.Buy);
            try
            {
                int count = flow.StartMatch(request, 1, 0).BoardItems.Count;
                Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 0, 1));
                BoardSnapshot snapshot = null;
                flow.SnapshotReady += (_, value) => snapshot = value;
                flow.ResyncSeat(0);
                Assert.IsEmpty(snapshot.Fields);
                Assert.IsEmpty(snapshot.History);
                Assert.IsFalse(flow.GrantClue(1, MakeRule(Effect.Quality, count), 0, out _));
                Assert.IsTrue(flow.GrantClue(2, MakeRule(Effect.Quality, count - 1), 0, out _));
                flow.Tick(flow.Progress.Deadline);
                flow.ResyncSeat(0);
                Assert.AreEqual(count, snapshot.Fields.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clues);
            }
        }

        /// <summary>开拍前无法预知买家；成交时只能揭示买家尚未知晓的品质，不足则不扣费。</summary>
        [TestCase(0)]
        [TestCase(1)]
        public void RareRandomItemsUseWinnerKnowledgeBeforeCharging(int remaining)
        {
            var clues = EnableRandomQuality(AuctionClueChannel.Bid);
            try
            {
                int count = flow.StartMatch(request, 1, 0).BoardItems.Count;
                Assert.IsTrue(flow.GrantClue(1, MakeRule(Effect.Quality, count - remaining), 0, out var known));
                flow.Tick(flow.Progress.Deadline);
                flow.Tick(flow.Progress.Deadline);
                Assert.AreEqual(AuctionPhase.RareClueAuction, flow.Progress.Phase);
                long price = settings.RareOpeningPrice;
                Assert.IsTrue(flow.TryRareBid(0, flow.Progress.Sequence, 0, price, flow.Progress.Deadline - 1));
                Assert.AreEqual(settings.EntryFee(0) + remaining * price, flow.GetClueSheet(0).spent);
                BoardSnapshot snapshot = null;
                flow.SnapshotReady += (_, value) => snapshot = value;
                flow.ResyncSeat(0);
                Assert.AreEqual(1 + remaining, snapshot.History.Count);
                if (remaining > 0)
                {
                    var won = snapshot.History.Last();
                    Assert.AreEqual(price, won.AuctionPrice);
                    CollectionAssert.DoesNotContain(known.Result.ItemIds, won.Result.ItemIds.Single());
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(clues);
            }
        }

        /// <summary>四席连续完成四轮，核对渠道、去重、私密历史、公共一致性与重开。</summary>
        [Test]
        public void DrawsOncePerPhaseAndKeepsPurchasesPrivate()
        {
            var clues = EnableClues();
            var snapshots = new BoardSnapshot[4];
            flow.SnapshotReady += (seat, snapshot) => snapshots[seat] = snapshot;
            var used = new System.Collections.Generic.HashSet<string>();
            long entryFee = settings.EntryFee(0);
            flow.StartMatch(request, 15, 0);
            for (int round = 1; round <= AuctionFlow.MaxRounds; round++)
            {
                var seq = flow.Progress.Sequence;
                for (int seat = 0; seat < 4; seat++)
                {
                    var sheet = flow.GetClueSheet(seat);
                    Assert.AreEqual(3, sheet.descriptions.Distinct().Count());
                    foreach (string text in sheet.descriptions)
                    {
                        Assert.IsFalse(used.Contains(text));
                        Assert.IsTrue(clues.Entries.Any(e => e.Text == text && e.Channels.HasFlag(AuctionClueChannel.Buy)));
                    }
                    int index = seat % 3;
                    Assert.IsTrue(flow.TryBuy(seat, seq, index, flow.Progress.Deadline - 1));
                    Assert.IsFalse(flow.TryBuy(seat, seq, index, flow.Progress.Deadline - 1));
                    flow.ResyncSeat(seat);
                    var after = flow.GetClueSheet(seat);
                    CollectionAssert.AreEqual(sheet.descriptions, after.descriptions);
                    Assert.AreEqual(entryFee + round * settings.CluePrice, after.spent);
                    Assert.AreEqual(settings.PlayerProfile.InitialBalance - after.spent, after.balance);
                    Assert.AreEqual(sheet.levels[index], flow.GetClueSheet((seat + 1) % 4).seatLevels[seat]);
                    Assert.IsEmpty(after.reviewIds);
                    Assert.AreEqual(2 * (round - 1), snapshots[seat].History.Count);
                    Assert.IsTrue(snapshots[seat].History.All(e => e.Audience == seat || e.Audience == BoardDisclosure.Public));
                    Assert.IsTrue(used.Add(sheet.descriptions[index]));
                }
                flow.Tick(flow.Progress.Deadline);
                Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
                for (int seat = 0; seat < 4; seat++)
                {
                    flow.ResyncSeat(seat);
                    Assert.AreEqual(2 * round - 1, snapshots[seat].History.Count);
                    Assert.AreEqual(seat, snapshots[seat].History.Last().Audience);
                    Assert.AreEqual(snapshots[seat].History.Last().GrantId, flow.GetClueSheet(seat).reviewIds.Single());
                }
                flow.Tick(flow.Progress.Deadline);
                flow.Tick(flow.Progress.Deadline);
                Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
                Assert.IsFalse(flow.TryBuy(0, flow.Progress.Sequence, 0, flow.Progress.Deadline - 1));
                for (int seat = 0; seat < 4; seat++)
                {
                    flow.ResyncSeat(seat);
                    Assert.AreEqual(2 * round, snapshots[seat].History.Count);
                    Assert.AreSame(snapshots[0].History.Last(), snapshots[seat].History.Last());
                    Assert.AreEqual(snapshots[seat].History.Last().GrantId, flow.GetClueSheet(seat).reviewIds.Single());
                    Assert.IsEmpty(flow.GetClueSheet(seat).descriptions);
                }
                var rule = UnityEngine.JsonUtility.FromJson<AuctionClueCatalog.Entry>(snapshots[0].History.Last().RuleJson);
                Assert.IsTrue(rule.Channels.HasFlag(AuctionClueChannel.Given));
                Assert.IsTrue(used.Add(rule.Text));
                for (int step = 0; step < 4; step++) flow.Tick(flow.Progress.Deadline);
            }
            flow.StartMatch(request, 1, 100);
            Assert.AreEqual(entryFee, flow.GetClueSheet(0).spent);
            Assert.IsEmpty(snapshots[0].History);
        }

        /// <summary>一人购买时，仅未购买者在揭晓期间收到等待提示，进入公共线索后清除。</summary>
        [Test]
        public void OneBuyerTriggersSharedReviewWithoutLeakingAnswers()
        {
            EnableClues();
            var snapshots = new BoardSnapshot[4];
            flow.SnapshotReady += (seat, snapshot) => snapshots[seat] = snapshot;
            int grants = 0;
            flow.DeltaReady += (_, _) =>
            {
                Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
                grants++;
            };
            flow.StartMatch(request, 15, 0);
            int purchase = flow.Progress.Sequence;
            Assert.IsTrue(flow.TryBuy(2, purchase, 0, 1));
            Assert.IsFalse(flow.GetClueSheet(0).waitingForPurchasedClues);
            flow.ResyncSeat(2);
            Assert.IsEmpty(snapshots[2].History);
            Assert.IsEmpty(snapshots[2].Fields);
            Assert.AreEqual(0, grants);
            for (int i = 0; i < 4; i++) Assert.IsTrue(flow.TryContinue(i, purchase, 2));
            var review = flow.Progress;
            Assert.AreEqual(AuctionPhase.ClueReview, review.Phase);
            Assert.AreEqual(10, review.Deadline);
            Assert.AreEqual(0, review.ReadySeats);
            Assert.AreEqual(1, grants);
            Assert.IsFalse(flow.TryContinue(0, purchase, 3));
            for (int i = 0; i < 4; i++)
            {
                flow.ResyncSeat(i);
                var sheet = UnityEngine.JsonUtility.FromJson<ClueSheet>(UnityEngine.JsonUtility.ToJson(flow.GetClueSheet(i)));
                Assert.AreEqual(i == 2 ? 1 : 0, sheet.reviewIds.Length);
                Assert.AreEqual(i != 2, sheet.waitingForPurchasedClues);
                Assert.IsFalse(sheet.waitingForRareClues);
                CollectionAssert.AreEqual(snapshots[i].History.Select(c => c.GrantId), sheet.reviewIds);
                Assert.IsEmpty(sheet.descriptions);
                Assert.IsFalse(flow.TryBuy(i, review.Sequence, 1, 3));
                Assert.IsTrue(flow.TryContinue(i, review.Sequence, 3));
            }
            Assert.AreEqual(1, grants);
            Assert.IsFalse(flow.GetClueSheet(0).waitingForPurchasedClues);
            double start = FinishTransition(3, AuctionPhase.ClueReview);
            Assert.IsFalse(flow.GetClueSheet(0).waitingForPurchasedClues);
            Assert.AreEqual(5, grants);
            Assert.AreEqual(start + 8, flow.Progress.Deadline);
            Assert.AreEqual(0, flow.Progress.ReadySeats);
            int id = flow.GetClueSheet(0).reviewIds.Single();
            for (int i = 1; i < 4; i++) Assert.AreEqual(id, flow.GetClueSheet(i).reviewIds.Single());
            CheckTimeout(AuctionPhase.ClueReview, start + 8);
            Assert.AreEqual(AuctionPhase.RareClueAuction, flow.Progress.NextPhase);
        }

        /// <summary>仅有一条可解规则时不重复填充；已购规则不会再被公示。</summary>
        [Test]
        public void HandlesExhaustedPoolAndReentrantPurchase()
        {
            var source = EnableClues();
            var limited = UnityEngine.Object.Instantiate(source);
            try
            {
                using var data = new SerializedObject(limited);
                var entries = data.FindProperty("entries");
                entries.arraySize = 2;
                entries.GetArrayElementAtIndex(0).FindPropertyRelative("channels").intValue =
                    (int)(AuctionClueChannel.Buy | AuctionClueChannel.Given);
                entries.GetArrayElementAtIndex(1).FindPropertyRelative("count").intValue = 999;
                data.ApplyModifiedPropertiesWithoutUndo();
                var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                    "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
                flow = new AuctionFlow(catalog, new System.Random(1), new GaplessBoardGenerator(), settings, limited);
                flow.StartMatch(request, 1, 0);
                Assert.AreEqual(1, flow.GetClueSheet(0).descriptions.Length);
                int grants = 0;
                flow.DeltaReady += (seat, delta) =>
                {
                    grants++;
                    Assert.AreEqual(settings.EntryFee(0) + settings.CluePrice, flow.GetClueSheet(0).spent);
                    Assert.IsFalse(flow.TryBuy(0, flow.Progress.Sequence, 0, 1));
                };
                Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 0, 1));
                Assert.AreEqual(0, grants);
                flow.Tick(flow.Progress.Deadline);
                Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
                flow.Tick(flow.Progress.Deadline);
                Assert.AreEqual(AuctionPhase.RareClueAuction, flow.Progress.NextPhase);
                Assert.IsEmpty(flow.GetClueSheet(0).reviewIds);
                Assert.AreEqual(1, grants);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(limited);
            }
        }

        /// <summary>拒绝越权、过期、重复确认后或超出余额的购买请求。</summary>
        [Test]
        public void RejectsInvalidPurchases()
        {
            EnableClues();
            flow.StartMatch(request, 3, 0);
            int seq = flow.Progress.Sequence;
            Assert.IsFalse(flow.TryBuy(2, seq, 0, 1));
            Assert.IsFalse(flow.TryBuy(0, seq, -1, 1));
            Assert.IsFalse(flow.TryBuy(0, seq, 3, 1));
            Assert.IsFalse(flow.TryBuy(0, seq, 0, flow.Progress.Deadline));
            Assert.IsTrue(flow.TryContinue(0, seq, 1));
            Assert.IsFalse(flow.TryBuy(0, seq, 0, 2));
            flow.StartMatch(request, 3, 3);
            Assert.IsFalse(flow.TryBuy(0, seq, 0, 3));
            flow.StartMatch(request, 3, 4, new long[AuctionMatchContext.SeatCount]);
            Assert.IsFalse(flow.TryBuy(0, flow.Progress.Sequence, 0, 5));
            Assert.AreEqual(0, flow.GetClueSheet(0).spent);
        }

        /// <summary>联机各席独立扣费，调试揭盘不记战绩，正常结算提供实际余额。</summary>
        [Test]
        public void UsesPerSeatBalancesForSettlement()
        {
            EnableClues();
            var balances = new long[] { 0, 5000000000L, 0, 0 };
            flow.StartMatch(request, 3, 0, balances);
            flow.RevealAll();
            Assert.IsFalse(flow.GetClueSheet(1).completed);
            flow.StartMatch(request, 3, 0, balances);
            Assert.IsFalse(flow.TryBuy(0, flow.Progress.Sequence, 0, 1));
            Assert.IsTrue(flow.TryBuy(1, flow.Progress.Sequence, 0, 1));
            for (int i = 0; i < 32 && flow.Progress.Phase != AuctionPhase.Settlement; i++)
                flow.Tick(flow.Progress.Deadline);
            var result = flow.GetClueSheet(1);
            long entryFee = settings.EntryFee(0);
            Assert.IsTrue(result.completed);
            Assert.AreEqual(-(entryFee + settings.CluePrice), result.netProfit);
            Assert.AreEqual(balances[1] - entryFee - settings.CluePrice, result.balance);
            Assert.AreEqual(0, flow.GetClueSheet(0).balance);
        }

        /// <summary>用真实目录推进到首轮珍贵线索拍卖。</summary>
        private int StartRare(long[] balances = null)
        {
            EnableClues();
            flow.StartMatch(request, 15, 0, balances);
            for (int i = 0; i < 4; i++) flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.RareClueAuction, flow.Progress.Phase);
            Assert.AreEqual(3, flow.GetClueSheet(0).rareOffers.Length);
            return flow.Progress.Sequence;
        }

        /// <summary>各渠道独立控制星级，缺少可用规则时不重复填充或抽到禁用星级。</summary>
        [Test]
        public void DrawWeightsControlChannelsIndependently()
        {
            var weights = UnityEngine.ScriptableObject.CreateInstance<ClueDrawSettings>();
            try
            {
                using var config = new SerializedObject(weights);
                foreach (string key in new[] { "one", "two", "three", "four", "five", "six" })
                {
                    config.FindProperty("buy." + key).intValue = key == "one" ? 1 : 0;
                    config.FindProperty("given." + key).intValue = key == "two" ? 1 : 0;
                    config.FindProperty("bid." + key).intValue = key == "four" ? 1 : 0;
                }
                config.ApplyModifiedPropertiesWithoutUndo();
                EnableClues(weights);
                BoardSnapshot snapshot = null;
                flow.SnapshotReady += (_, data) => snapshot = data;
                flow.StartMatch(request, 1, 0);
                var sheet = flow.GetClueSheet(0);
                CollectionAssert.AreEqual(new[] { 1, 1 }, sheet.levels);
                Assert.AreEqual(2, sheet.effects.Length);
                for (int i = 0; i < 4; i++) flow.Tick(flow.Progress.Deadline);
                flow.ResyncSeat(0);
                var rule = UnityEngine.JsonUtility.FromJson<AuctionClueCatalog.Entry>(snapshot.History.Single().RuleJson);
                Assert.AreEqual(2, rule.Level);
                var offers = flow.GetClueSheet(0).rareOffers;
                Assert.AreEqual(3, offers.Length);
                Assert.IsTrue(offers.All(o => o.level == 4));
                config.FindProperty("buy.one").intValue = 0;
                config.ApplyModifiedPropertiesWithoutUndo();
                flow.StartMatch(request, 1, 0);
                Assert.IsEmpty(flow.GetClueSheet(0).levels);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(weights);
            }
        }

        /// <summary>公开报价只携带规则作用文本和类型，不向非获拍者发送目标或计算结果。</summary>
        [Test]
        public void RareOffersShareOnlyDescriptionsAndPublicMetadata()
        {
            StartRare();
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
            var offers = flow.GetClueSheet(0).rareOffers;
            foreach (var offer in offers)
            {
                string json = UnityEngine.JsonUtility.ToJson(offer);
                var copy = UnityEngine.JsonUtility.FromJson<RareOffer>(json);
                Assert.IsFalse(string.IsNullOrWhiteSpace(copy.description));
                Assert.IsTrue(catalog.Entries.Any(rule => rule.Text == copy.description &&
                    rule.RevealEffects == copy.effects && rule.Level == copy.level));
                foreach (var field in new[] { "itemIds", "result", "valueSum", "cellSum", "ruleJson", "highestQuality" })
                    StringAssert.DoesNotContain(field.ToLowerInvariant(), json.ToLowerInvariant());
            }
            for (int seat = 1; seat < 4; seat++)
                CollectionAssert.AreEqual(offers.Select(o => o.description),
                    flow.GetClueSheet(seat).rareOffers.Select(o => o.description));
        }

        /// <summary>每笔有效报价只提示一次，放弃、冲突、补同步及结拍不额外提示。</summary>
        [Test]
        public void RareBidNoticeFollowsAcceptedBidsIncludingImmediateClose()
        {
            int seq = StartRare();
            var notices = new System.Collections.Generic.List<int>();
            flow.RareBidAccepted += notices.Add;
            double now = flow.Progress.Deadline - 1;
            long price = settings.RareOpeningPrice;
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, price, now));
            Assert.IsFalse(flow.TryRareBid(1, seq, 0, price, now));
            Assert.IsTrue(flow.TryRareBid(1, seq, 0, price + settings.RareIncrement, now));
            flow.ResyncSeat(1);
            Assert.IsTrue(flow.TryRareBid(3, seq, -1, 0, now));
            CollectionAssert.AreEqual(new[] { 0, 0 }, notices);

            // 三名未放弃的玩家各领先一条，最后一笔出价使本轮立即结束。
            Assert.IsTrue(flow.TryRareBid(0, seq, 1, price, now));
            Assert.IsTrue(flow.TryRareBid(2, seq, 2, price, now));
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            CollectionAssert.AreEqual(new[] { 0, 0, 1, 2 }, notices);
        }

        /// <summary>超价释放、并发报价、切标和到期结算不泄露其他席位的答案。</summary>
        [Test]
        public void RareBidsLockReleaseAndSettlePrivately()
        {
            int seq = StartRare();
            long entryFee = settings.EntryFee(0);
            long start = settings.RareOpeningPrice;
            long raise = start + settings.RareIncrement;
            double deadline = flow.Progress.Deadline, now = deadline - 1;
            var sheet = flow.GetClueSheet(0);
            Assert.IsEmpty(sheet.descriptions);
            Assert.IsTrue(sheet.rareOffers.All(o => o.leader == -1 && o.next == start && o.level > 0));
            Assert.IsFalse(flow.TryRareBid(-1, seq, 0, start, now));
            Assert.IsFalse(flow.TryRareBid(0, seq - 1, 0, start, now));
            Assert.IsFalse(flow.TryRareBid(0, seq, 3, start, now));
            Assert.IsFalse(flow.TryRareBid(0, seq, 0, raise, now));
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, start, now));
            Assert.IsFalse(flow.TryRareBid(0, seq, 1, start, now));
            Assert.IsFalse(flow.TryRareBid(0, seq, -1, 0, now));
            Assert.IsFalse(flow.TryRareBid(1, seq, 0, start, now));
            Assert.IsTrue(flow.TryRareBid(1, seq, 0, raise, now));
            Assert.IsTrue(flow.TryRareBid(0, seq, 1, start, now));
            Assert.IsFalse(flow.TryRareBid(2, seq, 2, start, deadline));
            Assert.AreEqual(entryFee, flow.GetClueSheet(1).spent);
            Assert.AreEqual(1, flow.GetClueSheet(3).rareOffers[0].leader);
            var snapshots = new BoardSnapshot[4];
            flow.SnapshotReady += (seat, snapshot) => snapshots[seat] = BoardWire.ReadSnapshot(BoardWire.Encode(snapshot));
            flow.ResyncSeat(2);
            Assert.IsFalse(snapshots[2].History.Any(e => e.AuctionPrice > 0));
            int grants = 0;
            flow.DeltaReady += (seat, delta) =>
            {
                var entry = BoardWire.ReadDelta(BoardWire.Encode(delta)).Entry;
                Assert.AreEqual(seat, entry.Audience);
                Assert.AreEqual(seat == 0 ? start : raise, entry.AuctionPrice);
                grants++;
            };
            flow.Tick(deadline);
            Assert.AreEqual(0, grants);
            Assert.AreEqual(AuctionLotState.Unsold, flow.GetClueSheet(0).rareOffers[2].state);
            flow.Tick(now + 5);
            flow.Tick(now + 5);
            Assert.AreEqual(2, grants);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            for (int i = 0; i < 4; i++)
            {
                flow.ResyncSeat(i);
                var result = flow.GetClueSheet(i);
                Assert.AreEqual(entryFee + (i == 0 ? start : i == 1 ? raise : 0), result.spent);
                Assert.AreEqual(i < 2 ? 1 : 0, snapshots[i].History.Count(e => e.AuctionPrice > 0));
                Assert.AreEqual(i < 2 ? 1 : 0, result.reviewIds.Length);
                Assert.AreEqual(i >= 2, result.waitingForRareClues);
                Assert.IsFalse(result.waitingForPurchasedClues);
                Assert.IsTrue(snapshots[i].History.All(e => e.Audience == BoardDisclosure.Public || e.Audience == i));
            }
            Assert.IsTrue(UnityEngine.JsonUtility.FromJson<AuctionClueCatalog.Entry>(
                snapshots[1].History.Last().RuleJson).Channels.HasFlag(AuctionClueChannel.Bid));
            flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(entryFee + raise, flow.GetClueSheet(1).spent);
            Assert.AreEqual(-(entryFee + raise), flow.GetClueSheet(1).netProfit);
        }

        /// <summary>每轮都购买并拍得私密线索，最后一轮也必须查看完才进入最终拍卖。</summary>
        [Test]
        public void AllThreeReviewsRunBeforeAdvancingEachRound()
        {
            EnableClues();
            flow.StartMatch(request, 15, 0);
            double now = 0;
            for (int round = 1; round <= AuctionFlow.MaxRounds; round++)
            {
                Assert.AreEqual(round, flow.Progress.Round);
                Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 0, now + 1));
                CheckTimeout(AuctionPhase.PersonalClue, now += settings.PersonalClue);
                CheckTimeout(AuctionPhase.ClueReview, now += settings.ClueReview);
                now = FinishTransition(now, AuctionPhase.ClueReview);
                CheckTimeout(AuctionPhase.ClueReview, now += settings.ClueReview);
                now = FinishTransition(now, AuctionPhase.RareClueAuction);
                Assert.IsTrue(flow.TryRareBid(1, flow.Progress.Sequence, 0, settings.RareOpeningPrice, now + 1));
                now = flow.GetClueSheet(1).rareOffers[0].deadline;
                flow.Tick(now);
                Assert.AreEqual(round, flow.Progress.Round);
                Assert.IsEmpty(flow.GetClueSheet(0).reviewIds);
                Assert.AreEqual(1, flow.GetClueSheet(1).reviewIds.Length);
                CheckTimeout(AuctionPhase.ClueReview, now += settings.ClueReview);
                now = FinishTransition(now, round == AuctionFlow.MaxRounds
                    ? AuctionPhase.FinalAuction : AuctionPhase.PersonalClue);
            }
            CheckTimeout(AuctionPhase.FinalAuction, now += settings.FinalAuction);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            long entryFee = settings.EntryFee(0);
            Assert.AreEqual(entryFee + AuctionFlow.MaxRounds * settings.CluePrice, flow.GetClueSheet(0).spent);
            Assert.AreEqual(entryFee + AuctionFlow.MaxRounds * settings.RareOpeningPrice, flow.GetClueSheet(1).spent);
        }

        /// <summary>按十五秒时间轴验证独立延时、成交解锁和补同步的公开状态。</summary>
        [Test]
        public void RareSoftCloseTimeline()
        {
            using var data = new SerializedObject(settings);
            data.FindProperty("rareClueAuction").intValue = 15;
            data.ApplyModifiedPropertiesWithoutUndo();
            int seq = StartRare();
            long entryFee = settings.EntryFee(0);
            long price = settings.RareOpeningPrice;
            double t = flow.Progress.Deadline - 15;
            int grants = 0;
            flow.DeltaReady += (_, _) => grants++;
            Assert.IsTrue(flow.TryRareBid(2, seq, 2, price, t + 8));
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, price, t + 11));
            Assert.IsTrue(flow.TryRareBid(1, seq, 1, price, t + 13));
            flow.Tick(t + 15);
            Assert.AreEqual(t + 15, flow.Progress.Deadline);
            Assert.AreEqual(entryFee + price, flow.GetClueSheet(2).spent);
            ClueSheet restored = null;
            flow.ProgressReady += (seat, _) =>
            {
                if (seat == 3) restored = UnityEngine.JsonUtility.FromJson<ClueSheet>(
                    UnityEngine.JsonUtility.ToJson(flow.GetClueSheet(seat)));
            };
            flow.ResyncSeat(3);
            Assert.AreEqual(AuctionLotState.Sold, restored.rareOffers[2].state);
            Assert.AreEqual(t + 16, restored.rareOffers[0].deadline);
            Assert.AreEqual(t + 18, restored.rareOffers[1].deadline);
            Assert.IsFalse(flow.TryRareBid(3, seq, 2, price + settings.RareIncrement, t + 15));
            flow.Tick(t + 16);
            Assert.AreEqual(entryFee + price, flow.GetClueSheet(0).spent);
            long raise = price + settings.RareIncrement;
            Assert.IsTrue(flow.TryRareBid(0, seq, 1, raise, t + 17));
            Assert.AreEqual(t + 22, restored.rareOffers[1].deadline);
            flow.Tick(t + 21);
            Assert.AreEqual(seq, flow.Progress.Sequence);
            Assert.AreEqual(0, grants);
            Assert.IsEmpty(flow.GetClueSheet(0).reviewIds);
            flow.Tick(t + 22);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(t + 30, flow.Progress.Deadline);
            Assert.AreEqual(3, grants);
            Assert.AreEqual(2, flow.GetClueSheet(0).reviewIds.Distinct().Count());
            Assert.IsEmpty(restored.reviewIds);
            Assert.IsTrue(restored.waitingForRareClues);
            Assert.IsTrue(flow.GetClueSheet(1).waitingForRareClues);
            Assert.AreEqual(entryFee + price + raise, flow.GetClueSheet(0).spent);
            Assert.AreEqual(entryFee, flow.GetClueSheet(1).spent);
            flow.Tick(t + 30);
            Assert.IsFalse(flow.GetClueSheet(3).waitingForRareClues);
            Assert.AreEqual(AuctionPhase.PersonalClue, flow.Progress.NextPhase);
            Assert.AreEqual(2, flow.Progress.Round);
        }

        /// <summary>报价先于本帧 Tick 到达时，先扣除到期成交款再检查下一笔报价。</summary>
        [Test]
        public void BidBeforeTickUsesSettledBalance()
        {
            long entryFee = settings.EntryFee(0);
            long price = settings.RareOpeningPrice;
            long raise = price + settings.RareIncrement;
            int seq = StartRare(new[] { entryFee + price + raise - 1, entryFee + price, entryFee + raise, entryFee + raise });
            double end = flow.Progress.Deadline;
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, price, end - 2));
            Assert.IsTrue(flow.TryRareBid(1, seq, 1, price, end - 1));
            Assert.IsFalse(flow.TryRareBid(0, seq, 1, raise, end + 3));
            Assert.AreEqual(raise - 1, flow.GetClueSheet(0).balance);
            Assert.AreEqual(end + 4, flow.GetClueSheet(2).rareOffers[1].deadline);
            Assert.IsTrue(flow.TryRareBid(2, seq, 1, raise, end + 3));
            flow.Tick(end + 3);
            Assert.AreEqual(entryFee + price, flow.GetClueSheet(0).spent);
        }

        /// <summary>当前无人可以出价时，保留先成交者稍后加价的机会。</summary>
        [Test]
        public void EarlierWinnerCanBidWhenOthersPassed()
        {
            int seq = StartRare();
            double end = flow.Progress.Deadline;
            long price = settings.RareOpeningPrice;
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, price, end - 2));
            Assert.IsTrue(flow.TryRareBid(1, seq, 1, price, end - 1));
            Assert.IsTrue(flow.TryRareBid(2, seq, -1, 0, end - 1));
            Assert.IsTrue(flow.TryRareBid(3, seq, -1, 0, end - 1));
            Assert.AreEqual(seq, flow.Progress.Sequence);
            Assert.IsTrue(flow.TryRareBid(0, seq, 1, price + settings.RareIncrement, end + 3));
            Assert.AreEqual(settings.EntryFee(0) + price, flow.GetClueSheet(0).spent);
        }

        /// <summary>延时期间断线只能撤回未到期报价，成交保留且空拍品可重新竞价。</summary>
        [Test]
        public void DisconnectDuringExtension()
        {
            int seq = StartRare();
            double end = flow.Progress.Deadline;
            long entryFee = settings.EntryFee(0);
            long price = settings.RareOpeningPrice;
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, price, end - 2));
            Assert.IsTrue(flow.TryRareBid(1, seq, 1, price, end - 1));
            flow.RemoveSeat(0, end + 3);
            flow.RemoveSeat(1, end + 3);
            Assert.AreEqual(entryFee + price, flow.GetClueSheet(0).spent);
            Assert.AreEqual(entryFee, flow.GetClueSheet(1).spent);
            Assert.AreEqual(end + 4, flow.GetClueSheet(2).rareOffers[1].deadline);
            Assert.IsFalse(flow.TryRareBid(1, seq, 1, price, end + 3));
            flow.RestoreSeat(1);
            Assert.IsTrue(flow.TryRareBid(1, seq, 1, price, end + 3));
            Assert.AreEqual(end + 8, flow.GetClueSheet(2).rareOffers[1].deadline);
        }

        /// <summary>离线领先者撤标，资金不足与已放弃席位不阻塞提前成交。</summary>
        [Test]
        public void RarePassDisconnectAndBalance()
        {
            long entryFee = settings.EntryFee(0);
            long start = settings.RareOpeningPrice;
            int seq = StartRare(new[] { entryFee + start, entryFee + start, entryFee + start, entryFee + start - 1 });
            double now = flow.Progress.Deadline - 1;
            Assert.IsFalse(flow.TryRareBid(3, seq, 1, start, now));
            Assert.IsTrue(flow.TryRareBid(0, seq, 0, start, now));
            flow.RemoveSeat(0, now);
            Assert.AreEqual(-1, flow.GetClueSheet(1).rareOffers[0].leader);
            Assert.IsFalse(flow.TryRareBid(0, seq, 0, start, now));
            Assert.IsTrue(flow.TryRareBid(2, seq, -1, 0, now));
            Assert.IsFalse(flow.TryRareBid(2, seq, 0, start, now));
            Assert.IsTrue(flow.TryRareBid(1, seq, 0, start, now));
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(1, flow.GetClueSheet(1).reviewIds.Length);
            Assert.IsEmpty(flow.GetClueSheet(2).reviewIds);
            Assert.AreEqual(entryFee, flow.GetClueSheet(0).spent);
            Assert.AreEqual(0, flow.GetClueSheet(1).balance);
            Assert.IsFalse(flow.TryRareBid(1, seq, 0, start, now));
        }

        /// <summary>全员放弃时三件流拍，余额不变，下一局不继承任何报价。</summary>
        [Test]
        public void RareAllPassAndRestart()
        {
            int seq = StartRare();
            double now = flow.Progress.Deadline - 1;
            for (int i = 0; i < 4; i++) Assert.IsTrue(flow.TryRareBid(i, seq, -1, 0, now));
            Assert.AreEqual(AuctionPhase.Transition, flow.Progress.Phase);
            Assert.AreEqual(AuctionPhase.PersonalClue, flow.Progress.NextPhase);
            Assert.AreEqual("流拍  /  流拍  /  流拍", flow.GetClueSheet(0).auctionSummary);
            Assert.AreEqual(settings.EntryFee(0), flow.GetClueSheet(0).spent);
            flow.StartMatch(request, 1, 100);
            Assert.IsEmpty(flow.GetClueSheet(0).auctionSummary);
            Assert.IsFalse(flow.GetClueSheet(0).passed);
        }

        /// <summary>配置改动仅影响新进入的阶段，已同步的截止时间保持不变。</summary>
        [Test]
        public void ReadsSettingsOnPhaseEntry()
        {
            EnableClues();
            flow.StartMatch(request, 1, 10);
            using var data = new SerializedObject(settings);
            data.FindProperty("personalClue").intValue = 1;
            data.FindProperty("clueReview").intValue = 7;
            data.ApplyModifiedPropertiesWithoutUndo();
            flow.Tick(12);
            Assert.AreEqual(14, flow.Progress.Deadline);
            flow.Tick(14);
            FinishTransition(14, AuctionPhase.ClueReview);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(22.5, flow.Progress.Deadline);
        }

        /// <summary>过渡不能被继续跳过，到期后才进入预告的阶段。</summary>
        private double FinishTransition(double start, AuctionPhase target)
        {
            var transition = flow.Progress;
            Assert.AreEqual(AuctionPhase.Transition, transition.Phase);
            Assert.AreEqual(target, transition.NextPhase);
            Assert.AreEqual(start + 1.5, transition.Deadline);
            Assert.AreEqual(1.5f, transition.TransitionDuration);
            Assert.IsFalse(flow.TryContinue(0, transition.Sequence, start + 0.5));
            flow.Tick(transition.Deadline - 0.01);
            Assert.AreEqual(transition, flow.Progress);
            flow.Tick(transition.Deadline);
            Assert.AreEqual(target, flow.Progress.Phase);
            Assert.AreEqual(transition.Sequence + 1, flow.Progress.Sequence);
            return transition.Deadline;
        }

        /// <summary>断线或补同步不改变过渡截止时间，延迟推进也给下一阶段完整操作时间。</summary>
        [Test]
        public void TransitionSurvivesResyncAndDisconnect()
        {
            EnableClues();
            var received = new AuctionProgress[4];
            flow.ProgressReady += (seat, progress) => received[seat] = progress;
            flow.StartMatch(request, 15, 10);
            flow.Tick(14);
            var original = flow.Progress;
            Assert.IsTrue(received.All(p => p.Equals(original)));
            flow.RemoveSeat(1, 14.5);
            received[2] = default;
            flow.ResyncSeat(2);
            Assert.AreEqual(original.NextPhase, received[2].NextPhase);
            Assert.AreEqual(original.Deadline, received[2].Deadline);
            Assert.AreEqual(original.TransitionDuration, received[2].TransitionDuration);
            Assert.AreEqual(13, received[2].ActiveSeats);
            flow.Tick(16);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
            Assert.AreEqual(24, flow.Progress.Deadline);
        }

        /// <summary>完整跑完四轮，验证单局布局、私密记录及结算只揭晓一次。</summary>
        [Test]
        public void TimersPreserveBoardAndRevealOnce()
        {
            var snapshots = new BoardSnapshot[4];
            int reveals = 0;
            flow.SnapshotReady += (seat, snapshot) => snapshots[seat] = snapshot;
            flow.DeltaReady += (seat, delta) => { if (delta.Entry == null) reveals++; };
            var board = flow.StartMatch(request, 15, 10);
            var clues = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
            Assert.IsTrue(flow.GrantClue(1, clues.Entries[0], 2, out var clue));
            double now = 10;
            for (int round = 1; round <= 4; round++)
            {
                Assert.AreEqual(round, flow.Progress.Round);
                CheckTimeout(AuctionPhase.PersonalClue, now += 4);
                // 无线索目录时不插入空的查看阶段。
                now = FinishTransition(now, AuctionPhase.RareClueAuction);
                CheckTimeout(AuctionPhase.RareClueAuction, now += 2);
                Assert.AreEqual(System.Math.Min(round + 1, 4), flow.Progress.Round);
                now = FinishTransition(now, round < 4 ? AuctionPhase.PersonalClue : AuctionPhase.FinalAuction);
            }
            Assert.AreEqual(0, reveals);
            Assert.AreEqual(4, flow.Progress.Round);
            CheckTimeout(AuctionPhase.FinalAuction, now += 5);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            Assert.AreEqual(0, flow.Progress.Deadline);
            Assert.AreEqual(4, reveals);
            flow.Tick(now + 500);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            Assert.AreEqual(4, reveals);
            for (int seat = 0; seat < 4; seat++)
            {
                flow.ResyncSeat(seat);
                var snapshot = snapshots[seat];
                Assert.AreSame(board, snapshot.Board);
                Assert.AreEqual(1, snapshot.RoundId);
                Assert.AreEqual(seat == 2 ? clue : null, snapshot.History.SingleOrDefault());
                Assert.AreEqual(board.BoardItems.Count, snapshot.Fields.Count);
                Assert.IsTrue(snapshot.Fields.Values.All(fields => fields == ClueResult.ItemFields));
            }
        }

        /// <summary>截止前保持当前阶段，截止时不可继续且只推进一步。</summary>
        private void CheckTimeout(AuctionPhase phase, double deadline)
        {
            flow.Tick(deadline - 0.01);
            Assert.AreEqual(phase, flow.Progress.Phase);
            Assert.AreEqual(deadline, flow.Progress.Deadline);
            int sequence = flow.Progress.Sequence;
            Assert.IsFalse(flow.TryContinue(0, sequence, deadline));
            flow.Tick(deadline);
            Assert.AreEqual(sequence + 1, flow.Progress.Sequence);
        }

        /// <summary>各席先收到结算阶段再揭晓，补发快照也不能把答案送到主棋盘。</summary>
        [Test]
        public void SettlementPrecedesRevealAndResync()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
            var views = Enumerable.Range(0, 4).Select(_ => new BoardView(catalog)).ToArray();
            var phases = new AuctionPhase[4];
            flow.ProgressReady += (seat, progress) => phases[seat] = progress.Phase;
            flow.SnapshotReady += (seat, snapshot) =>
            {
                views[seat].ApplySnapshot(snapshot);
                if (views[seat].IsFullyRevealed) Assert.AreEqual(AuctionPhase.Settlement, phases[seat]);
            };
            flow.DeltaReady += (seat, delta) =>
            {
                Assert.AreEqual(AuctionPhase.Settlement, phases[seat]);
                views[seat].ApplyDelta(delta);
            };
            flow.StartMatch(request, 15, 0);
            for (int i = 0; i < 17; i++)
            {
                Assert.IsFalse(views.Any(view => view.IsFullyRevealed));
                flow.Tick(flow.Progress.Deadline);
            }
            Assert.IsTrue(views.All(view => view.IsFullyRevealed));
            phases[2] = AuctionPhase.Waiting;
            views[2].Clear();
            flow.ResyncSeat(2);
            Assert.IsTrue(views[2].IsFullyRevealed);
            flow.StartMatch(request.WithSeed(42), 15, 100);
            Assert.IsFalse(views.Any(view => view.IsFullyRevealed));
            // 编辑器全盘揭示入口同样先切结算页，重复触发不再推进。
            flow.RevealAll();
            Assert.IsTrue(views.All(view => view.IsFullyRevealed));
            int sequence = flow.Progress.Sequence;
            flow.RevealAll();
            Assert.AreEqual(sequence, flow.Progress.Sequence);
        }

        /// <summary>四席只在前两阶段可全员跳过，重复、越界、旧阶段请求均无效。</summary>
        [Test]
        public void FourSeatsMustAgreeAndCannotSkipAuction()
        {
            EnableClues();
            var received = new AuctionProgress[4];
            flow.ProgressReady += (seat, progress) => received[seat] = progress;
            flow.StartMatch(request, 15, 0);
            double now = 1;
            foreach (var phase in new[] { AuctionPhase.PersonalClue, AuctionPhase.ClueReview })
            {
                int sequence = flow.Progress.Sequence;
                Assert.IsFalse(flow.TryContinue(-1, sequence, now));
                Assert.IsFalse(flow.TryContinue(4, sequence, now));
                for (int seat = 0; seat < 4; seat++)
                {
                    Assert.AreEqual(phase, flow.Progress.Phase);
                    Assert.IsTrue(flow.TryContinue(seat, sequence, now));
                    Assert.IsFalse(flow.TryContinue(seat, sequence, now));
                    Assert.IsTrue(received.All(p => p.Equals(flow.Progress)));
                }
                now = FinishTransition(now, phase == AuctionPhase.PersonalClue ? AuctionPhase.ClueReview : AuctionPhase.RareClueAuction);
                Assert.IsFalse(flow.TryContinue(0, sequence, now));
                Assert.AreEqual(0, flow.Progress.ReadySeats);
            }
            Assert.AreEqual(AuctionPhase.RareClueAuction, flow.Progress.Phase);
            Assert.IsFalse(flow.TryContinue(0, flow.Progress.Sequence, now));
        }

        /// <summary>空席和离线席不阻塞剩余玩家，补同步不重置进度。</summary>
        [Test]
        public void DisconnectRechecksRemainingSeats()
        {
            EnableClues();
            flow.StartMatch(request, 0b1010, 0);
            Assert.IsFalse(flow.TryContinue(0, flow.Progress.Sequence, 1));
            Assert.IsTrue(flow.TryContinue(3, flow.Progress.Sequence, 1));
            AuctionProgress restored = default;
            flow.ProgressReady += (seat, progress) => { if (seat == 3) restored = progress; };
            flow.ResyncSeat(3);
            Assert.AreEqual(8, restored.ReadySeats);
            Assert.AreEqual(4, restored.Deadline);
            flow.RemoveSeat(1, 2);
            double now = FinishTransition(2, AuctionPhase.ClueReview);
            Assert.AreEqual(AuctionPhase.ClueReview, restored.Phase);
            Assert.AreEqual(8, restored.ActiveSeats);
            Assert.IsTrue(flow.TryContinue(3, restored.Sequence, now));
            FinishTransition(now, AuctionPhase.RareClueAuction);
            Assert.AreEqual(AuctionPhase.RareClueAuction, restored.Phase);
        }

        /// <summary>重开后拒绝上局请求并清空确认状态，单人确认后也经过过渡。</summary>
        [Test]
        public void RestartInvalidatesOldRequests()
        {
            EnableClues();
            flow.StartMatch(request, 3, 1);
            int old = flow.Progress.Sequence;
            Assert.IsTrue(flow.TryContinue(0, old, 2));
            flow.StartMatch(request.WithSeed(10), 1, 3);
            Assert.AreEqual(1, flow.Progress.Round);
            Assert.AreEqual(0, flow.Progress.ReadySeats);
            Assert.IsFalse(flow.TryContinue(0, old, 3));
            Assert.IsTrue(flow.TryContinue(0, flow.Progress.Sequence, 3));
            FinishTransition(3, AuctionPhase.ClueReview);
            Assert.AreEqual(AuctionPhase.ClueReview, flow.Progress.Phase);
        }

        /// <summary>最终拍卖的三个调整值从单场 SO 读取并满足相反数与倍数约束，支持按列表扩展多场且开拍后不受配置改动影响。</summary>
        [Test]
        public void FinalAdjustDeltasComeFromSettingsAndPreserveInvariant()
        {
            Assert.GreaterOrEqual(settings.Halls.Count, 1, "场次配置列表应至少包含当前开放的单场 SO。");
            for (int hall = 0; hall < settings.Halls.Count; hall++)
            {
                long[] deltas = settings.FinalAdjustDeltas(hall);
                Assert.AreEqual(3, deltas.Length);
                Assert.Greater(deltas[1], 0);
                Assert.AreEqual(-deltas[1], deltas[0]);
                Assert.AreEqual(deltas[1] * settings.FinalAdjustLargeMultiplier(hall), deltas[2]);
            }

            EnterFinal(0);
            var before = flow.GetClueSheet(0).finalOffer;
            long[] expected = settings.FinalAdjustDeltas(0);
            CollectionAssert.AreEqual(expected, before.adjustDeltas);

            var copy = UnityEngine.JsonUtility.FromJson<ClueSheet>(UnityEngine.JsonUtility.ToJson(flow.GetClueSheet(0)));
            CollectionAssert.AreEqual(expected, copy.finalOffer.adjustDeltas);

            using (var hallConfig = new SerializedObject(clonedHalls[0]))
            {
                hallConfig.FindProperty("finalAdjustStep").intValue = 50000;
                hallConfig.FindProperty("finalAdjustLargeMultiplier").intValue = 4;
                hallConfig.ApplyModifiedPropertiesWithoutUndo();
            }

            // 开拍后不改写当前局，重开后读取新配置。
            CollectionAssert.AreEqual(expected, flow.GetClueSheet(0).finalOffer.adjustDeltas);
            EnterFinal(0);
            CollectionAssert.AreEqual(new long[] { -50000, 50000, 200000 }, flow.GetClueSheet(0).finalOffer.adjustDeltas);

            // 向列表追加新场次 SO 后，按场次下标读取各自独立参数。
            var secondHall = UnityEngine.ScriptableObject.CreateInstance<AuctionHallSettings>();
            clonedHalls.Add(secondHall);
            using (var secondConfig = new SerializedObject(secondHall))
            {
                secondConfig.FindProperty("finalAdjustStep").intValue = 100000;
                secondConfig.FindProperty("finalAdjustLargeMultiplier").intValue = 3;
                secondConfig.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var phaseConfig = new SerializedObject(settings))
            {
                var hallsProp = phaseConfig.FindProperty("halls");
                int idx = hallsProp.arraySize;
                hallsProp.InsertArrayElementAtIndex(idx);
                hallsProp.GetArrayElementAtIndex(idx).objectReferenceValue = secondHall;
                phaseConfig.ApplyModifiedPropertiesWithoutUndo();
            }
            CollectionAssert.AreEqual(new long[] { -100000, 100000, 300000 }, settings.FinalAdjustDeltas(1));
        }

        /// <summary>开局时在线席位的入场费立即计入本局投入，扣减可用余额与结算净收益，空席不扣费。</summary>
        [Test]
        public void EntryFeeIsRecordedInSpentOnMatchStart()
        {
            EnableClues();
            const long entryFee = 50000;
            using (var hallConfig = new SerializedObject(clonedHalls[0]))
            {
                hallConfig.FindProperty("entryFee").intValue = (int)entryFee;
                hallConfig.ApplyModifiedPropertiesWithoutUndo();
            }

            long initial = entryFee + settings.CluePrice;
            // 仅席位 0、1 在线，席位 2、3 为空席。
            flow.StartMatch(request, 0b0011, 0, new[] { initial, entryFee, initial, initial }, hallIndex: 0);

            Assert.AreEqual(entryFee, flow.GetClueSheet(0).spent);
            Assert.AreEqual(settings.CluePrice, flow.GetClueSheet(0).balance);
            Assert.AreEqual(entryFee, flow.GetClueSheet(1).spent);
            Assert.AreEqual(0, flow.GetClueSheet(1).balance);
            Assert.AreEqual(0, flow.GetClueSheet(2).spent);

            // 席位 0 扣除入场费后恰好够买 1 条个人线索，席位 1 已无余额无法购买。
            Assert.IsTrue(flow.TryBuy(0, flow.Progress.Sequence, 0, 1));
            Assert.IsFalse(flow.TryBuy(1, flow.Progress.Sequence, 0, 1));
            Assert.AreEqual(entryFee + settings.CluePrice, flow.GetClueSheet(0).spent);
            Assert.AreEqual(0, flow.GetClueSheet(0).balance);

            // 推进至流拍结算，净收益须同时扣除入场费与线索费。
            for (int i = 0; i < 64 && flow.Progress.Phase != AuctionPhase.Settlement; i++)
                flow.Tick(flow.Progress.Deadline);
            Assert.AreEqual(AuctionPhase.Settlement, flow.Progress.Phase);
            Assert.AreEqual(-(entryFee + settings.CluePrice), flow.GetClueSheet(0).netProfit);
            Assert.AreEqual(-entryFee, flow.GetClueSheet(1).netProfit);
        }
    }
}
