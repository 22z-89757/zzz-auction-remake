using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证棋盘估值器的形状匹配、统计线索融合、跨维度防双算以及装配根注入链路。</summary>
    public sealed class BoardValueEstimatorTests
    {
        private AuctionCollectibleCatalog catalog;

        /// <summary>加载项目正式藏品目录供估值器校验使用。</summary>
        [SetUp]
        public void SetUp()
        {
            catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(
                "Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
            Assert.IsNotNull(catalog);
        }

        /// <summary>空视图或未揭示任何逐件信息与统计总价时返回空估值。</summary>
        [Test]
        public void EmptyViewOrNoRevealedItemsReturnsEmptyEstimate()
        {
            var estimator = new BoardValueEstimator(catalog);
            Assert.IsFalse(estimator.Estimate(null).HasValue);

            var entry = catalog.Entries[0];
            var view = CreateViewWithBoard(new[] { BuildItem(1, entry, Vector2Int.zero) });
            BoardValueEstimate result = estimator.Estimate(view);
            Assert.IsFalse(result.HasValue);
            Assert.AreEqual(0, result.Low);
            Assert.AreEqual(0, result.High);
        }

        /// <summary>直接揭示单件价值或藏品身份时返回精确估值。</summary>
        [Test]
        public void RevealedValueOrIdentityProducesExactEstimate()
        {
            var estimator = new BoardValueEstimator(catalog);
            var first = catalog.Entries[0];
            var second = catalog.Entries[1];
            var view = CreateViewWithBoard(new[]
            {
                BuildItem(1, first, Vector2Int.zero),
                BuildItem(2, second, new Vector2Int(5, 0))
            });

            ApplyDelta(view, 1, 1, 1, Effect.Value);
            BoardValueEstimate afterFirst = estimator.Estimate(view);
            Assert.IsTrue(afterFirst.HasValue);
            Assert.IsTrue(afterFirst.IsExact);
            Assert.AreEqual(first.Value, afterFirst.Low);
            Assert.AreEqual(first.Value, afterFirst.High);

            ApplyDelta(view, 1, 2, 2, Effect.Identity);
            BoardValueEstimate afterBoth = estimator.Estimate(view);
            Assert.IsTrue(afterBoth.IsExact);
            Assert.AreEqual((long)first.Value + second.Value, afterBoth.Low);
        }

        /// <summary>揭示轮廓时严格按宽高（如 3×4 与 4×3 区分）匹配，仅揭示占格数时按总格数匹配。</summary>
        [Test]
        public void OutlineMatchesGridSizeWhileOccupiedCellsFallbackMatchesCellCount()
        {
            var estimator = new BoardValueEstimator(catalog);
            var shape3x4 = catalog.Entries.First(e => e.GridSize == new Vector2Int(3, 4));
            var shape4x3 = catalog.Entries.First(e => e.GridSize == new Vector2Int(4, 3));

            var viewOutline = CreateViewWithBoard(new[] { BuildItem(1, shape3x4, Vector2Int.zero) });
            ApplyDelta(viewOutline, 1, 1, 1, Effect.Outline);
            var expected3x4 = catalog.Entries.Where(e => e.GridSize == new Vector2Int(3, 4)).ToList();
            BoardValueEstimate est3x4 = estimator.Estimate(viewOutline);
            Assert.AreEqual(expected3x4.Min(e => e.Value), est3x4.Low);
            Assert.AreEqual(expected3x4.Max(e => e.Value), est3x4.High);

            // 验证 3×4 与 4×3 不会被混为一谈（目录中 3×4 最低值显著高于 4×3）。
            var expected4x3 = catalog.Entries.Where(e => e.GridSize == new Vector2Int(4, 3)).ToList();
            Assert.AreNotEqual(expected3x4.Min(e => e.Value), expected4x3.Min(e => e.Value));

            // 仅揭示 OccupiedCells（无 Outline）时退回按总占格数 12 格匹配。
            var viewCellsOnly = CreateViewWithBoard(new[] { BuildItem(1, shape4x3, Vector2Int.zero) });
            ApplyDelta(viewCellsOnly, 1, 1, 1, Effect.OccupiedCells);
            var expected12Cells = catalog.Entries.Where(e => e.OccupiedCells == 12).ToList();
            BoardValueEstimate estCellsOnly = estimator.Estimate(viewCellsOnly);
            Assert.AreEqual(expected12Cells.Min(e => e.Value), estCellsOnly.Low);
            Assert.AreEqual(expected12Cells.Max(e => e.Value), estCellsOnly.High);
        }

        /// <summary>已知某品类总价值时替代该品类下已揭示单件防双算，同时正常累加其他明确组外单件。</summary>
        [Test]
        public void CategoryTotalValueReplacesInGroupItemsWithoutDoubleCounting()
        {
            var estimator = new BoardValueEstimator(catalog);
            var jewelry1 = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.Jewelry);
            var jewelry2 = catalog.Entries.Last(e => e.CategoryId == (int)AuctionClueCategory.Jewelry);
            var tactical = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.TacticalEquipment);

            var view = CreateViewWithBoard(new[]
            {
                BuildItem(1, jewelry1, new Vector2Int(0, 0)),
                BuildItem(2, jewelry2, new Vector2Int(4, 0)),
                BuildItem(3, tactical, new Vector2Int(8, 0))
            });

            // 揭示第一件珠宝的轮廓与品类，以及战术装备的完整价值。
            ApplyDelta(view, 1, 1, 1, Effect.Outline | Effect.Category);
            ApplyDelta(view, 1, 2, 3, Effect.Value | Effect.Category);

            // 发放“珠宝饰品总价值”统计线索。
            long jewelryTotal = (long)jewelry1.Value + jewelry2.Value;
            ClueEntry totalClue = BuildStatClue(10, Mode.ByCategory, Effect.TotalValue,
                category: AuctionClueCategory.Jewelry, valueSum: jewelryTotal);
            ApplyDelta(view, 1, 3, new Dictionary<int, Effect>(), totalClue);

            BoardValueEstimate result = estimator.Estimate(view);
            Assert.IsTrue(result.HasValue);
            Assert.IsTrue(result.IsExact);
            Assert.AreEqual(jewelryTotal + tactical.Value, result.Low);
        }

        /// <summary>仅有平均单件价值而无件数时不加入估值；补齐件数或全量轮廓后合并为总价值。</summary>
        [Test]
        public void AverageValueRequiresKnownCountToContribute()
        {
            var estimator = new BoardValueEstimator(catalog);
            var s1 = catalog.Entries.First(e => e.Quality == (int)AuctionClueQuality.S);
            var s2 = catalog.Entries.Last(e => e.Quality == (int)AuctionClueQuality.S);
            var ind1 = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.IndustrialSupplies && e.Quality != (int)AuctionClueQuality.S);
            var ind2 = catalog.Entries.Last(e => e.CategoryId == (int)AuctionClueCategory.IndustrialSupplies && e.Quality != (int)AuctionClueQuality.S);

            var view = CreateViewWithBoard(new[]
            {
                BuildItem(1, s1, new Vector2Int(0, 0)),
                BuildItem(2, s2, new Vector2Int(4, 0)),
                BuildItem(3, ind1, new Vector2Int(0, 5)),
                BuildItem(4, ind2, new Vector2Int(4, 5))
            });

            // 1. 仅收到“S 级平均单件价值”：不知件数，不得纳入估值。
            long sTotal = (long)s1.Value + s2.Value;
            ClueEntry sAvgClue = BuildStatClue(1, Mode.ByQuality, Effect.AverageValue,
                quality: AuctionClueQuality.S, count: 2, valueSum: sTotal);
            ApplyDelta(view, 1, 1, new Dictionary<int, Effect>(), sAvgClue);
            Assert.IsFalse(estimator.Estimate(view).HasValue, "仅知道平均单件价值且未知件数时不应加入估值。");

            // 2. 收到“S 级总数量 = 2 件”后，自动合并换算为精确 S 级总价。
            ClueEntry sCountClue = BuildStatClue(2, Mode.ByQuality, Effect.ItemCount,
                quality: AuctionClueQuality.S, count: 2);
            ApplyDelta(view, 1, 2, new Dictionary<int, Effect>(), sCountClue);
            BoardValueEstimate afterSCount = estimator.Estimate(view);
            Assert.IsTrue(afterSCount.IsExact);
            Assert.AreEqual(sTotal, afterSCount.Low);

            // 3. 收到“工业物资平均单件价值”但未给件数：仍然不改变估值。
            long indTotal = (long)ind1.Value + ind2.Value;
            ClueEntry indAvgClue = BuildStatClue(3, Mode.ByCategory, Effect.AverageValue,
                category: AuctionClueCategory.IndustrialSupplies, count: 2, valueSum: indTotal);
            ApplyDelta(view, 1, 3, new Dictionary<int, Effect>(), indAvgClue);
            BoardValueEstimate afterIndAvg = estimator.Estimate(view);
            Assert.IsTrue(afterIndAvg.IsExact);
            Assert.AreEqual(sTotal, afterIndAvg.Low);

            // 4. 收到“显示工业物资全部轮廓”全量逐件线索后得知件数为 2，自动合并出工业物资精确总价；
            //    且此时已知工业物资 2 件的真实品类与轮廓，结合 S 级总价做跨维度无双算检验。
            ClueEntry indFullOutline = BuildPerItemClue(4, Mode.ByCategory, Effect.Outline | Effect.Category,
                new[] { 3, 4 }, category: AuctionClueCategory.IndustrialSupplies);
            ApplyDelta(view, 1, 4, new Dictionary<int, Effect>
            {
                { 3, Effect.Outline | Effect.Category },
                { 4, Effect.Outline | Effect.Category }
            }, indFullOutline);

            BoardValueEstimate afterIndFull = estimator.Estimate(view);
            Assert.IsTrue(afterIndFull.HasValue);
            Assert.LessOrEqual(afterIndFull.Low, sTotal + indTotal);
            Assert.GreaterOrEqual(afterIndFull.High, sTotal + indTotal);
            // 工业物资与 S 级总价合并后上限恰好不超过两者之和，绝不额外叠加两件工业物资轮廓价。
            Assert.LessOrEqual(afterIndFull.High, sTotal + indTotal);
        }

        /// <summary>品类总价与品质总价跨维度重叠时按容斥收紧区间，并随单件揭示进一步收缩。</summary>
        [Test]
        public void CrossDimensionCategoryAndQualityTotalsTightenWithoutDoubleCounting()
        {
            var estimator = new BoardValueEstimator(catalog);
            var jewelryB = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.Jewelry && e.Quality == (int)AuctionClueQuality.B);
            var jewelryS = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.Jewelry && e.Quality == (int)AuctionClueQuality.S);
            var industrialB = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.IndustrialSupplies && e.Quality == (int)AuctionClueQuality.B);
            var tacticalA = catalog.Entries.First(e => e.CategoryId == (int)AuctionClueCategory.TacticalEquipment && e.Quality == (int)AuctionClueQuality.A);

            var view = CreateViewWithBoard(new[]
            {
                BuildItem(1, jewelryB, new Vector2Int(0, 0)),
                BuildItem(2, jewelryS, new Vector2Int(4, 0)),
                BuildItem(3, industrialB, new Vector2Int(0, 5)),
                BuildItem(4, tacticalA, new Vector2Int(4, 5))
            });

            long jewelryTotal = (long)jewelryB.Value + jewelryS.Value;
            long qualityBTotal = (long)jewelryB.Value + industrialB.Value;
            long actualUnion = (long)jewelryB.Value + jewelryS.Value + industrialB.Value;

            // 1. 同时拿到珠宝总价与 B 级总价。
            ApplyDelta(view, 1, 1, new Dictionary<int, Effect>(),
                BuildStatClue(1, Mode.ByCategory, Effect.TotalValue, category: AuctionClueCategory.Jewelry, valueSum: jewelryTotal));
            ApplyDelta(view, 1, 2, new Dictionary<int, Effect>(),
                BuildStatClue(2, Mode.ByQuality, Effect.TotalValue, quality: AuctionClueQuality.B, valueSum: qualityBTotal));

            BoardValueEstimate step1 = estimator.Estimate(view);
            long expectedStep1Low = jewelryTotal + qualityBTotal - Math.Min(jewelryTotal, qualityBTotal);
            long expectedStep1High = jewelryTotal + qualityBTotal;
            Assert.AreEqual(expectedStep1Low, step1.Low);
            Assert.AreEqual(expectedStep1High, step1.High);
            Assert.LessOrEqual(step1.Low, actualUnion);
            Assert.GreaterOrEqual(step1.High, actualUnion);

            // 2. 揭示一件明确在 B 级且非珠宝的藏品（工业物资 B 级完整信息）：交叉上限扣减，总下界抬升。
            ApplyDelta(view, 1, 3, 3, Effect.FullInformation);
            BoardValueEstimate step2 = estimator.Estimate(view);
            long expectedInterMax2 = Math.Min(jewelryTotal, qualityBTotal - industrialB.Value);
            Assert.AreEqual(jewelryTotal + qualityBTotal - expectedInterMax2, step2.Low);
            Assert.AreEqual(expectedStep1High, step2.High);
            Assert.Greater(step2.Low, step1.Low);

            // 3. 再揭示交叉区藏品（珠宝 B 级完整信息）：交叉下限抬升，总上界下降并精确锁定！
            ApplyDelta(view, 1, 4, 1, Effect.FullInformation);
            BoardValueEstimate step3 = estimator.Estimate(view);
            Assert.IsTrue(step3.IsExact);
            Assert.AreEqual(actualUnion, step3.Low);

            // 4. 再揭示一件组外藏品（战术装备 A 级）：直接累加到并集上。
            ApplyDelta(view, 1, 5, 4, Effect.FullInformation);
            BoardValueEstimate step4 = estimator.Estimate(view);
            Assert.IsTrue(step4.IsExact);
            Assert.AreEqual(actualUnion + tacticalA.Value, step4.Low);
        }

        /// <summary>归属未知单件在预算不足以落入已知组时自动判定为组外，多件溢出时安全计入下界。</summary>
        [Test]
        public void AmbiguousItemUsesResidualBudgetAndOverflowLowerBound()
        {
            var estimator = new BoardValueEstimator(catalog);
            var lowC = catalog.Entries.First(e => e.Quality == (int)AuctionClueQuality.C);
            var highZ = catalog.Entries.First(e => e.Quality == (int)AuctionClueQuality.Z);

            // 场景 A：已知 C 级总价极低，而揭示了一件仅知轮廓+价值的 Z 级藏品（品类/品质未知，但价值远超 C 级总价）。
            var viewBudgetExceed = CreateViewWithBoard(new[]
            {
                BuildItem(1, lowC, new Vector2Int(0, 0)),
                BuildItem(2, highZ, new Vector2Int(4, 0))
            });
            ApplyDelta(viewBudgetExceed, 1, 1, new Dictionary<int, Effect>(),
                BuildStatClue(1, Mode.ByQuality, Effect.TotalValue, quality: AuctionClueQuality.C, valueSum: lowC.Value));
            ApplyDelta(viewBudgetExceed, 1, 2, 2, Effect.Value);

            BoardValueEstimate estA = estimator.Estimate(viewBudgetExceed);
            Assert.IsTrue(estA.IsExact);
            Assert.AreEqual((long)lowC.Value + highZ.Value, estA.Low);

            // 场景 B：真实合法的多件预算溢出——已知“收藏纪念”总价仅够容纳 1 件 S 级藏品，
            // 棋盘上揭示 2 件仅知品质为 S（品类未知）的藏品（实际 1 件在收藏纪念、1 件在工业物资），
            // 每件单独都能落入收藏纪念，但两件最小组内代价之和超出总价，溢出部分必须安全体现在总下界中。
            var memS = catalog.Entries
                .Where(e => e.CategoryId == (int)AuctionClueCategory.Memorabilia && e.Quality == (int)AuctionClueQuality.S)
                .OrderBy(e => e.Value).First();
            var indS = catalog.Entries
                .Where(e => e.CategoryId == (int)AuctionClueCategory.IndustrialSupplies && e.Quality == (int)AuctionClueQuality.S)
                .OrderBy(e => e.Value).First();
            long memTotal = memS.Value;
            var viewOverflow = CreateViewWithBoard(new[]
            {
                BuildItem(1, memS, new Vector2Int(0, 0)),
                BuildItem(2, indS, new Vector2Int(4, 0))
            });
            ApplyDelta(viewOverflow, 1, 1, new Dictionary<int, Effect>(),
                BuildStatClue(1, Mode.ByCategory, Effect.TotalValue, category: AuctionClueCategory.Memorabilia, valueSum: memTotal));
            ApplyDelta(viewOverflow, 1, 2, 1, Effect.Quality);
            ApplyDelta(viewOverflow, 1, 3, 2, Effect.Quality);

            BoardValueEstimate estB = estimator.Estimate(viewOverflow);
            long actualTotalB = (long)memS.Value + indS.Value;
            Assert.Greater(estB.Low, memTotal, "两件 S 级藏品不可能同时装入仅够 1 件的品类总价中，下界应严格高于品类总价。");
            Assert.LessOrEqual(estB.Low, actualTotalB);
            Assert.GreaterOrEqual(estB.High, actualTotalB);

            // 场景 C：已知“收藏纪念”总价及件数为 1 且该 1 件已明确归属，
            // 另一件品类未知的 S 级单件因件数已满被判定必然在组外，直接累加组外 S 级区间。
            ApplyDelta(viewOverflow, 1, 4, new Dictionary<int, Effect>(),
                BuildStatClue(2, Mode.ByCategory, Effect.ItemCount, category: AuctionClueCategory.Memorabilia, count: 1));
            ApplyDelta(viewOverflow, 1, 5, 1, Effect.Category);

            var nonMemS = catalog.Entries
                .Where(e => e.CategoryId != (int)AuctionClueCategory.Memorabilia && e.Quality == (int)AuctionClueQuality.S)
                .ToList();
            BoardValueEstimate estC = estimator.Estimate(viewOverflow);
            Assert.AreEqual(memTotal + nonMemS.Min(e => e.Value), estC.Low);
            Assert.AreEqual(memTotal + nonMemS.Max(e => e.Value), estC.High);
        }

        /// <summary>随机真实棋盘回归验证：在多组单件与统计线索组合下，真实已覆盖总价始终落在估值区间内。</summary>
        [Test]
        public void RandomizedBoardsAndCluesAlwaysContainActualCoveredValue()
        {
            var estimator = new BoardValueEstimator(catalog);
            var generator = new GaplessBoardGenerator();
            var rng = new System.Random(20261215);
            var entryById = catalog.Entries.ToDictionary(e => e.Id);

            Effect[] perItemMasks =
            {
                Effect.Outline,
                Effect.Quality,
                Effect.Category,
                Effect.Value,
                Effect.OccupiedCells,
                Effect.Outline | Effect.Category,
                Effect.Outline | Effect.Quality,
                Effect.Quality | Effect.Category,
                Effect.FullInformation
            };

            for (int trial = 0; trial < 80; trial++)
            {
                AuctionBoard board = generator.Generate(new BoardGenerationRequest(12, 10, 90, 120, 1000 + trial), catalog);
                var view = new BoardView(catalog);
                view.ApplySnapshot(CreateSnapshot(trial + 1, 0, board));

                int version = 0;
                int grantId = 1;
                var coveredIds = new HashSet<int>();

                // 随机施加 1~4 条单件揭示增量。
                int revealCount = rng.Next(1, Math.Min(6, board.BoardItems.Count + 1));
                for (int r = 0; r < revealCount; r++)
                {
                    BoardItem pick = board.BoardItems[rng.Next(board.BoardItems.Count)];
                    Effect mask = perItemMasks[rng.Next(perItemMasks.Length)];
                    ApplyDelta(view, trial + 1, ++version, pick.InstanceId, mask);
                    coveredIds.Add(pick.InstanceId);
                }

                // 随机施加 1~2 条品类总价线索。
                int catClues = rng.Next(0, 3);
                for (int c = 0; c < catClues; c++)
                {
                    var cat = (AuctionClueCategory)rng.Next(1, 7);
                    var matching = board.BoardItems.Where(i => entryById[i.CollectibleId].CategoryId == (int)cat).ToList();
                    long sum = matching.Sum(i => (long)entryById[i.CollectibleId].Value);
                    ApplyDelta(view, trial + 1, ++version, new Dictionary<int, Effect>(),
                        BuildStatClue(grantId++, Mode.ByCategory, Effect.TotalValue, category: cat, valueSum: sum));
                    foreach (var m in matching) coveredIds.Add(m.InstanceId);
                }

                // 随机施加 0~2 条品质总价线索或均价+件数线索。
                int qualClues = rng.Next(0, 3);
                for (int q = 0; q < qualClues; q++)
                {
                    var qual = (AuctionClueQuality)rng.Next(1, 6);
                    var matching = board.BoardItems.Where(i => entryById[i.CollectibleId].Quality == (int)qual).ToList();
                    long sum = matching.Sum(i => (long)entryById[i.CollectibleId].Value);
                    if (rng.Next(2) == 0)
                    {
                        ApplyDelta(view, trial + 1, ++version, new Dictionary<int, Effect>(),
                            BuildStatClue(grantId++, Mode.ByQuality, Effect.TotalValue, quality: qual, valueSum: sum));
                        foreach (var m in matching) coveredIds.Add(m.InstanceId);
                    }
                    else if (matching.Count > 0)
                    {
                        // 先给均价再按 50% 概率补件数，检验“无件数忽略、有件数纳入”均严格成立。
                        ApplyDelta(view, trial + 1, ++version, new Dictionary<int, Effect>(),
                            BuildStatClue(grantId++, Mode.ByQuality, Effect.AverageValue, quality: qual, count: matching.Count, valueSum: sum));
                        if (rng.Next(2) == 0)
                        {
                            ApplyDelta(view, trial + 1, ++version, new Dictionary<int, Effect>(),
                                BuildStatClue(grantId++, Mode.ByQuality, Effect.ItemCount, quality: qual, count: matching.Count));
                            foreach (var m in matching) coveredIds.Add(m.InstanceId);
                        }
                    }
                }

                long actualCovered = coveredIds.Sum(id =>
                {
                    board.TryGetItem(id, out var item);
                    return (long)entryById[item.CollectibleId].Value;
                });

                BoardValueEstimate estimate = estimator.Estimate(view);
                Assert.IsTrue(estimate.HasValue, $"第 {trial} 局应产出有效估值。");
                Assert.LessOrEqual(estimate.Low, actualCovered,
                    $"第 {trial} 局估值下界 ({estimate.Low}) 超过真实已覆盖总价 ({actualCovered})。");
                Assert.GreaterOrEqual(estimate.High, actualCovered,
                    $"第 {trial} 局估值上界 ({estimate.High}) 低于真实已覆盖总价 ({actualCovered})。");
            }
        }

        /// <summary>装配根注入估值器给 MatchUIManager 后，视图变更与策略替换均能驱动估值文本刷新。</summary>
        [Test]
        public void BootstrapEstimatorInjectionDrivesMatchUIRefresh()
        {
            GameObject root = null;
            GameObject syncGo = null;
            try
            {
                root = new GameObject("Temp_EstimatorWiringTest");
                syncGo = new GameObject("Temp_Sync");
                var sync = syncGo.AddComponent<BoardDisclosureSync>();
                var ui = root.AddComponent<MatchUIManager>();
                var estimateText = new GameObject("EstimateText").AddComponent<Text>();
                estimateText.transform.SetParent(root.transform, false);
                var bootstrap = new GameObject("Bootstrap").AddComponent<AuctionMatchBootstrap>();
                bootstrap.transform.SetParent(root.transform, false);

                SetPrivateField(ui, "sync", sync);
                SetPrivateField(ui, "estimate", estimateText);
                SetPrivateField(bootstrap, "matchUI", ui);
                bootstrap.SetCatalog(catalog);

                var view = new BoardView(catalog);
                typeof(BoardDisclosureSync).GetProperty("View").SetValue(sync, view);

                var firstEstimate = new BoardValueEstimate(12000, 45000);
                var stub = new StubEstimator(firstEstimate);
                bootstrap.SetValueEstimator(stub);

                Assert.AreSame(stub, bootstrap.ValueEstimator);
                Assert.AreEqual("12,000  ~  45,000", estimateText.text);
                Assert.AreEqual(1, stub.CallCount);

                // 模拟 BindEstimate 订阅后，BoardView 变化应通过注入的估值器重新刷新显示。
                typeof(MatchUIManager).GetMethod("BindEstimate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(ui, new object[] { view });
                stub.Next = new BoardValueEstimate(88000, 88000);
                var board = new AuctionBoard(12, 10, new[] { BuildItem(1, catalog.Entries[0], Vector2Int.zero) });
                view.ApplySnapshot(CreateSnapshot(1, 0, board));

                Assert.AreEqual("88,000", estimateText.text);

                // 替换为返回空估值的策略时应立即显示横线。
                bootstrap.SetValueEstimator(new StubEstimator(BoardValueEstimate.Empty));
                Assert.AreEqual("—", estimateText.text);

                typeof(MatchUIManager).GetMethod("UnbindEstimate", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(ui, new object[] { view });
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                if (syncGo != null) UnityEngine.Object.DestroyImmediate(syncGo);
            }
        }

        /// <summary>按目录条目占格尺寸在指定左上角构建单件棋盘实例。</summary>
        private static BoardItem BuildItem(int instanceId, AuctionCollectibleCatalog.Entry entry, Vector2Int origin)
        {
            var cells = new List<Vector2Int>(entry.OccupiedCells);
            for (int dy = 0; dy < entry.GridSize.y; dy++)
                for (int dx = 0; dx < entry.GridSize.x; dx++)
                    cells.Add(new Vector2Int(origin.x + dx, origin.y + dy));
            return new BoardItem(instanceId, entry.Id, origin, cells);
        }

        /// <summary>构造带初始空白快照的本地 BoardView。</summary>
        private BoardView CreateViewWithBoard(BoardItem[] items)
        {
            var view = new BoardView(catalog);
            var board = new AuctionBoard(12, 10, items);
            view.ApplySnapshot(CreateSnapshot(1, 0, board));
            return view;
        }

        /// <summary>构造纯统计类线索历史条目，用于测试统计推理与均价合并逻辑。</summary>
        private static ClueEntry BuildStatClue(
            int grantId,
            Mode selectionMode,
            Effect effects,
            AuctionClueCategory category = AuctionClueCategory.None,
            AuctionClueQuality quality = AuctionClueQuality.None,
            int occupiedCells = 1,
            int count = 0,
            long valueSum = 0)
        {
            string ruleJson = BuildRuleJson(selectionMode, effects, category, quality, occupiedCells);
            ClueResult result = CreateClueResult(effects, Array.Empty<int>(), count, valueSum, 0, 0);
            return new ClueEntry(grantId, BoardDisclosure.Public, ruleJson, result);
        }

        /// <summary>构造全量逐件线索历史条目，用于测试由全量轮廓推导件数的联动逻辑。</summary>
        private static ClueEntry BuildPerItemClue(
            int grantId,
            Mode selectionMode,
            Effect effects,
            int[] itemIds,
            AuctionClueCategory category = AuctionClueCategory.None,
            AuctionClueQuality quality = AuctionClueQuality.None)
        {
            string ruleJson = BuildRuleJson(selectionMode, effects, category, quality, 1);
            ClueResult result = CreateClueResult(effects, itemIds, 0, 0, 0, 0);
            return new ClueEntry(grantId, BoardDisclosure.Public, ruleJson, result);
        }

        /// <summary>按与 AuctionClueCatalog.Entry 一致的序列化字段名生成规则 JSON。</summary>
        private static string BuildRuleJson(
            Mode selectionMode,
            Effect effects,
            AuctionClueCategory category,
            AuctionClueQuality quality,
            int occupiedCells)
        {
            return $"{{\"level\":3,\"text\":\"\",\"channels\":4,\"selectionMode\":{(int)selectionMode}," +
                   $"\"category\":{(int)category},\"quality\":{(int)quality},\"occupiedCells\":{occupiedCells}," +
                   $"\"count\":1,\"revealEffects\":{(int)effects}}}";
        }

        /// <summary>反射构造 ClueResult 测试实例。</summary>
        private static ClueResult CreateClueResult(
            Effect effects, int[] ids, int count, long valueSum, int cellSum, int highestQuality)
        {
            ConstructorInfo ctor = typeof(ClueResult).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(Effect), typeof(int[]), typeof(int), typeof(long), typeof(int), typeof(int) }, null);
            Assert.IsNotNull(ctor);
            return (ClueResult)ctor.Invoke(new object[] { effects, ids, count, valueSum, cellSum, highestQuality });
        }

        /// <summary>反射构造测试用 BoardSnapshot，保持核心类型封装边界。</summary>
        private static BoardSnapshot CreateSnapshot(int round, int version, AuctionBoard board)
        {
            ConstructorInfo ctor = typeof(BoardSnapshot).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(int), typeof(int), typeof(AuctionBoard), typeof(Dictionary<int, Effect>), typeof(ClueEntry[]) }, null);
            return (BoardSnapshot)ctor.Invoke(new object[]
            {
                round, version, board, new Dictionary<int, Effect>(), Array.Empty<ClueEntry>()
            });
        }

        /// <summary>反射构造单件字段增量并应用到指定 BoardView。</summary>
        private static void ApplyDelta(BoardView view, int round, int version, int instanceId, Effect added) =>
            ApplyDelta(view, round, version, new Dictionary<int, Effect> { { instanceId, added } }, null);

        /// <summary>反射构造带可选线索历史条目的增量并应用到指定 BoardView。</summary>
        private static void ApplyDelta(
            BoardView view, int round, int version, Dictionary<int, Effect> added, ClueEntry entry)
        {
            ConstructorInfo ctor = typeof(BoardDelta).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new[] { typeof(int), typeof(int), typeof(Dictionary<int, Effect>), typeof(ClueEntry) }, null);
            var delta = (BoardDelta)ctor.Invoke(new object[] { round, version, added, entry });
            view.ApplyDelta(delta);
        }

        /// <summary>设置测试替身组件的私有字段。</summary>
        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"缺少私有字段 {fieldName}");
            field.SetValue(target, value);
        }

        /// <summary>测试用桩估值器，用于验证装配根替换策略与刷新调用次数。</summary>
        private sealed class StubEstimator : IBoardValueEstimator
        {
            public BoardValueEstimate Next { get; set; }
            public int CallCount { get; private set; }

            /// <summary>使用预设的估值结果初始化测试桩。</summary>
            public StubEstimator(BoardValueEstimate initial) => Next = initial;

            /// <summary>递增调用计数并返回预设结果。</summary>
            public BoardValueEstimate Estimate(BoardView view)
            {
                CallCount++;
                return Next;
            }
        }
    }
}
