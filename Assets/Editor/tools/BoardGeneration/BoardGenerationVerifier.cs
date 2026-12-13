using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using UnityEditor;
using UnityEngine;

namespace AuctionRemake.EditorTools.BoardGeneration
{
    /// <summary>
    /// 棋盘生成与场景装配根的编辑器自动化验证工具。
    /// 覆盖无空洞填充、边界尺寸、多种子复现、与 HTML 预览逐件对账、接口替换及装配清理。
    /// </summary>
    public static class BoardGenerationVerifier
    {
        private const string CatalogAssetPath = "Assets/Data/SOdata/AuctionCollectibleCatalog.asset";

        /// <summary>记录 HTML 预览工具在 12×10、101 格、seed=42 下的单件期望矩形。</summary>
        private readonly struct ExpectedRect
        {
            public readonly int X;
            public readonly int Y;
            public readonly int Width;
            public readonly int Height;

            /// <summary>构造单件期望矩形坐标与尺寸。</summary>
            public ExpectedRect(int x, int y, int width, int height)
            {
                X = x;
                Y = y;
                Width = width;
                Height = height;
            }
        }

        /// <summary>用于验证 AuctionFlow 与 AuctionMatchBootstrap 接口替换能力的自定义假生成器。</summary>
        private sealed class FakeBoardGenerator : IBoardGenerator
        {
            private readonly Func<BoardGenerationRequest, AuctionCollectibleCatalog, AuctionBoard> handler;
            public int CallCount { get; private set; }
            public BoardGenerationRequest LastRequest { get; private set; }

            /// <summary>注入自定义生成回调。</summary>
            public FakeBoardGenerator(Func<BoardGenerationRequest, AuctionCollectibleCatalog, AuctionBoard> handler)
            {
                this.handler = handler;
            }

            /// <summary>记录调用参数并返回自定义棋盘。</summary>
            public AuctionBoard Generate(BoardGenerationRequest request, AuctionCollectibleCatalog catalog)
            {
                CallCount++;
                LastRequest = request;
                return handler(request, catalog);
            }
        }

        // 来自 BoardPackingPreview.html（columns=12, rows=10, targetCells=101, seed=42）的 46 件参考序列。
        private static readonly ExpectedRect[] HtmlSeed42Reference =
        {
            new ExpectedRect(0, 0, 1, 2),
            new ExpectedRect(1, 0, 2, 1),
            new ExpectedRect(3, 0, 1, 2),
            new ExpectedRect(4, 0, 2, 2),
            new ExpectedRect(6, 0, 2, 2),
            new ExpectedRect(8, 0, 2, 1),
            new ExpectedRect(10, 0, 1, 2),
            new ExpectedRect(11, 0, 1, 2),
            new ExpectedRect(1, 1, 1, 2),
            new ExpectedRect(2, 1, 1, 2),
            new ExpectedRect(8, 1, 2, 2),
            new ExpectedRect(0, 2, 1, 2),
            new ExpectedRect(3, 2, 1, 2),
            new ExpectedRect(4, 2, 1, 2),
            new ExpectedRect(5, 2, 2, 1),
            new ExpectedRect(7, 2, 1, 2),
            new ExpectedRect(10, 2, 1, 1),
            new ExpectedRect(11, 2, 1, 2),
            new ExpectedRect(1, 3, 2, 2),
            new ExpectedRect(5, 3, 2, 3),
            new ExpectedRect(8, 3, 2, 1),
            new ExpectedRect(10, 3, 1, 2),
            new ExpectedRect(0, 4, 1, 1),
            new ExpectedRect(3, 4, 1, 2),
            new ExpectedRect(4, 4, 1, 1),
            new ExpectedRect(7, 4, 2, 2),
            new ExpectedRect(9, 4, 1, 1),
            new ExpectedRect(11, 4, 1, 1),
            new ExpectedRect(0, 5, 3, 2),
            new ExpectedRect(4, 5, 1, 2),
            new ExpectedRect(9, 5, 2, 1),
            new ExpectedRect(11, 5, 1, 1),
            new ExpectedRect(3, 6, 1, 2),
            new ExpectedRect(5, 6, 2, 2),
            new ExpectedRect(7, 6, 1, 2),
            new ExpectedRect(8, 6, 2, 1),
            new ExpectedRect(10, 6, 2, 2),
            new ExpectedRect(0, 7, 1, 1),
            new ExpectedRect(1, 7, 1, 2),
            new ExpectedRect(2, 7, 1, 1),
            new ExpectedRect(4, 7, 1, 1),
            new ExpectedRect(8, 7, 1, 1),
            new ExpectedRect(9, 7, 1, 1),
            new ExpectedRect(0, 8, 1, 1),
            new ExpectedRect(2, 8, 1, 1),
            new ExpectedRect(3, 8, 2, 1),
        };

        /// <summary>Unity 编辑器菜单入口：执行全部棋盘生成、接口解耦与装配根验证并输出结果到 Console。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成")]
        public static void RunFromMenu()
        {
            string summary = RunAllVerifications();
            Debug.Log(summary);
        }

        /// <summary>运行全部验证套件，任一断言失败即抛出异常，全部通过返回摘要文本。</summary>
        public static string RunAllVerifications()
        {
            AuctionCollectibleCatalog catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(CatalogAssetPath);
            AssertTrue(catalog != null && catalog.Entries.Count > 0, $"未能加载藏品目录资产：{CatalogAssetPath}");
            var settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>("Assets/Data/SOdata/AuctionPhaseSettings.asset");
            AssertTrue(settings != null, "未能加载阶段时长配置。");

            var report = new StringBuilder();
            report.AppendLine("[BoardGenerationVerifier] 全部校验通过：");

            VerifyHtmlSeed42Parity(catalog, report);
            VerifyEdgeCases(catalog, report);
            VerifyMultiSeedCoverageAndDeterminism(catalog, report);
            VerifyInvalidRequestsAndCatalogs(catalog, report);
            VerifyAuctionFlowInterfaceDecoupling(catalog, settings, report);
            VerifyMatchBootstrapAssemblyAndCleanup(catalog, settings, report);

            return report.ToString();
        }

        /// <summary>校验默认参数（12×10, 101 格, seed 42）与 HTML 预览工具 46 件矩形序列完全一致。</summary>
        private static void VerifyHtmlSeed42Parity(AuctionCollectibleCatalog catalog, StringBuilder report)
        {
            var generator = new GaplessBoardGenerator();
            var request = new BoardGenerationRequest(12, 10, 101, 42);
            AuctionBoard board = generator.Generate(request, catalog);

            VerifyBoardInvariants(board, request, catalog, "HTML-seed42");
            AssertEquals(HtmlSeed42Reference.Length, board.BoardItems.Count, "seed=42 生成件数与 HTML 预览不一致。");

            for (int i = 0; i < HtmlSeed42Reference.Length; i++)
            {
                BoardItem item = board.BoardItems[i];
                ExpectedRect expected = HtmlSeed42Reference[i];
                AssertTrue(catalog.TryGetById(item.CollectibleId, out AuctionCollectibleCatalog.Entry entry),
                    $"第 {i} 件藏品 ID={item.CollectibleId} 不在目录中。");
                AssertEquals(i + 1, item.InstanceId, $"第 {i} 件实例 ID 应连续递增。");
                AssertEquals(expected.X, item.Position.x, $"第 {i} 件 X 坐标与 HTML 不一致。");
                AssertEquals(expected.Y, item.Position.y, $"第 {i} 件 Y 坐标与 HTML 不一致。");
                AssertEquals(expected.Width, entry.GridSize.x, $"第 {i} 件宽度与 HTML 不一致。");
                AssertEquals(expected.Height, entry.GridSize.y, $"第 {i} 件高度与 HTML 不一致。");
            }

            report.AppendLine($"- HTML 逐件对账（12×10, 101 格, seed 42）：46/46 件矩形坐标与尺寸完全一致");
        }

        /// <summary>校验空盘、满盘、单行、单列、1×1 与 30×30 等边界尺寸。</summary>
        private static void VerifyEdgeCases(AuctionCollectibleCatalog catalog, StringBuilder report)
        {
            var generator = new GaplessBoardGenerator();
            var cases = new (string label, BoardGenerationRequest request)[]
            {
                ("empty", new BoardGenerationRequest(12, 10, 0, 42)),
                ("full", new BoardGenerationRequest(12, 10, 120, 42)),
                ("single-row-full", new BoardGenerationRequest(12, 1, 12, 42)),
                ("single-row-partial", new BoardGenerationRequest(12, 1, 7, 42)),
                ("single-col-full", new BoardGenerationRequest(1, 10, 10, 42)),
                ("single-col-partial", new BoardGenerationRequest(1, 10, 6, 42)),
                ("1x1-empty", new BoardGenerationRequest(1, 1, 0, 0)),
                ("1x1-full", new BoardGenerationRequest(1, 1, 1, 0)),
                ("30x30-full", new BoardGenerationRequest(30, 30, 900, 99)),
                ("30x30-partial", new BoardGenerationRequest(30, 30, 777, 99)),
            };

            for (int i = 0; i < cases.Length; i++)
            {
                (string label, BoardGenerationRequest request) = cases[i];
                AuctionBoard first = generator.Generate(request, catalog);
                AuctionBoard second = generator.Generate(request, catalog);
                VerifyBoardInvariants(first, request, catalog, label);
                AssertBoardsEqual(first, second, $"边界用例 {label} 同种子未复现。");
            }

            report.AppendLine($"- 边界用例校验：{cases.Length}/{cases.Length} 项通过（含空盘、满盘、单行、单列、1×1、30×30）");
        }

        /// <summary>在默认尺寸下连续校验 120 个种子的无空洞覆盖、同种子复现与不同种子差异性。</summary>
        private static void VerifyMultiSeedCoverageAndDeterminism(AuctionCollectibleCatalog catalog, StringBuilder report)
        {
            const int seedCount = 120;
            var generator = new GaplessBoardGenerator();
            var signatures = new HashSet<string>();
            int minItems = int.MaxValue;
            int maxItems = 0;
            bool observedDuplicateCollectible = false;

            for (int seed = 1; seed <= seedCount; seed++)
            {
                var request = new BoardGenerationRequest(12, 10, 101, seed);
                AuctionBoard first = generator.Generate(request, catalog);
                AuctionBoard second = generator.Generate(request, catalog);

                VerifyBoardInvariants(first, request, catalog, $"seed-{seed}");
                AssertBoardsEqual(first, second, $"seed={seed} 两次生成结果不一致。");

                minItems = Math.Min(minItems, first.BoardItems.Count);
                maxItems = Math.Max(maxItems, first.BoardItems.Count);

                var seenIds = new HashSet<int>();
                var sig = new StringBuilder();
                for (int i = 0; i < first.BoardItems.Count; i++)
                {
                    BoardItem item = first.BoardItems[i];
                    if (!seenIds.Add(item.CollectibleId))
                        observedDuplicateCollectible = true;
                    sig.Append(item.CollectibleId).Append('@').Append(item.Position.x).Append(',').Append(item.Position.y).Append(';');
                }

                signatures.Add(sig.ToString());
            }

            AssertEquals(seedCount, signatures.Count, "120 个不同种子应生成 120 种互不相同的布局。");
            AssertTrue(observedDuplicateCollectible, "多盘生成中应观察到同种藏品重复出现并分配独立实例 ID。");
            report.AppendLine($"- 连续多种子校验：{seedCount}/{seedCount} 种子无空洞且互异，件数范围 {minItems}..{maxItems}");
        }

        /// <summary>校验非法请求参数、缺 1×1 保底目录与尺寸不一致目录均被正确拒绝。</summary>
        private static void VerifyInvalidRequestsAndCatalogs(AuctionCollectibleCatalog catalog, StringBuilder report)
        {
            var generator = new GaplessBoardGenerator();

            AssertThrows<ArgumentNullException>(() => generator.Generate(new BoardGenerationRequest(12, 10, 10, 1), null), "空目录应抛出异常。");

            var invalidRequests = new[]
            {
                new BoardGenerationRequest(0, 10, 0, 1),
                new BoardGenerationRequest(31, 10, 10, 1),
                new BoardGenerationRequest(12, 0, 0, 1),
                new BoardGenerationRequest(12, 31, 10, 1),
                new BoardGenerationRequest(12, 10, -1, 1),
                new BoardGenerationRequest(12, 10, 121, 1),
            };

            for (int i = 0; i < invalidRequests.Length; i++)
            {
                BoardGenerationRequest bad = invalidRequests[i];
                AssertThrows<ArgumentOutOfRangeException>(() => generator.Generate(bad, catalog), $"非法参数 #{i} 应抛出异常。");
            }

            AuctionCollectibleCatalog noSingleCellCatalog = CreateTempCatalog(CreateTempEntry(1001, new Vector2Int(2, 2), 4));
            AuctionCollectibleCatalog invalidShapeCatalog = CreateTempCatalog(CreateTempEntry(1002, new Vector2Int(2, 2), 3));
            try
            {
                // 目标占格为 0 时无需 1×1 保底，允许生成空盘；目标占格大于 0 时必须拒绝。
                AuctionBoard empty = generator.Generate(new BoardGenerationRequest(4, 4, 0, 1), noSingleCellCatalog);
                AssertEquals(0, empty.BoardItems.Count, "缺 1×1 目录但目标为 0 格时应返回空盘。");
                AssertThrows<ArgumentException>(() => generator.Generate(new BoardGenerationRequest(4, 4, 4, 1), noSingleCellCatalog),
                    "缺少 1×1 保底藏品时应拒绝生成。");
                AssertThrows<ArgumentException>(() => generator.Generate(new BoardGenerationRequest(4, 4, 4, 1), invalidShapeCatalog),
                    "占格数与宽高不一致的条目应被拒绝。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(noSingleCellCatalog);
                UnityEngine.Object.DestroyImmediate(invalidShapeCatalog);
            }

            report.AppendLine("- 非法输入与异常目录校验：全部越界参数、缺 1×1 目录与畸形条目均正确拒绝");
        }

        /// <summary>校验 AuctionFlow 仅通过 IBoardGenerator 接口开局、支持假生成器替换，并拒绝空盘对象或非法目录 ID。</summary>
        private static void VerifyAuctionFlowInterfaceDecoupling(AuctionCollectibleCatalog catalog,
            AuctionPhaseSettings settings, StringBuilder report)
        {
            AssertThrows<ArgumentNullException>(() => new AuctionFlow(catalog, new System.Random(1), null, settings), "空生成器应被 AuctionFlow 构造拒绝。");

            // 1. 真实生成器通过 AuctionFlow.StartRound(request) 向四席发布一致的开局快照。
            var realFlow = new AuctionFlow(catalog, new System.Random(7), new GaplessBoardGenerator(), settings);
            var snapshots = new Dictionary<int, BoardSnapshot>();
            realFlow.SnapshotReady += (seat, snapshot) => snapshots[seat] = snapshot;

            var defaultRequest = new BoardGenerationRequest(12, 10, 101, 42);
            AuctionBoard generated = realFlow.StartRound(defaultRequest);
            AssertEquals(BoardDisclosure.SeatCount, snapshots.Count, "开局应向 4 个席位各推送一次快照。");
            for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++)
            {
                BoardSnapshot snap = snapshots[seat];
                AssertEquals(1, snap.RoundId, $"席位 {seat} 局号应为 1。");
                AssertEquals(0, snap.Version, $"席位 {seat} 初始版本应为 0。");
                AssertBoardsEqual(generated, snap.Board, $"席位 {seat} 快照布局与生成结果不一致。");
            }

            // 2. 注入自定义假生成器，验证无需改 AuctionFlow 即可替换策略。
            AuctionCollectibleCatalog.Entry oneByOne = FindFirstSingleCell(catalog);
            var fake = new FakeBoardGenerator((req, cat) => new AuctionBoard(
                req.Columns,
                req.Rows,
                new[]
                {
                    new BoardItem(1, oneByOne.Id, new Vector2Int(0, 0), new[] { new Vector2Int(0, 0) }),
                    new BoardItem(2, oneByOne.Id, new Vector2Int(1, 0), new[] { new Vector2Int(1, 0) }),
                }));

            var swappedFlow = new AuctionFlow(catalog, new System.Random(7), fake, settings);
            var swappedSnapshots = new List<(int seat, BoardSnapshot snapshot)>();
            swappedFlow.SnapshotReady += (seat, snap) => swappedSnapshots.Add((seat, snap));

            var customRequest = new BoardGenerationRequest(4, 3, 2, 123);
            AuctionBoard customBoard = swappedFlow.StartRound(customRequest);
            AssertEquals(1, fake.CallCount, "自定义假生成器应被调用一次。");
            AssertEquals(123, fake.LastRequest.Seed, "传递给接口的请求种子应保持原样。");
            AssertEquals(2, customBoard.BoardItems.Count, "开局应直接使用替代生成器返回的棋盘。");
            AssertEquals(BoardDisclosure.SeatCount, swappedSnapshots.Count, "替代策略开局也应推送 4 席快照。");

            // 3. 假生成器返回 null 或未登记目录 ID 时拒绝提交，且局号不变、不发快照。
            var nullGenerator = new FakeBoardGenerator((_, _) => null);
            var nullFlow = new AuctionFlow(catalog, new System.Random(7), nullGenerator, settings);
            int nullSnapCount = 0;
            nullFlow.SnapshotReady += (_, _) => nullSnapCount++;
            nullFlow.StartRound(customBoard);
            AssertEquals(BoardDisclosure.SeatCount, nullSnapCount, "基线有效开局应推送 4 席。");

            nullSnapCount = 0;
            AssertThrows<ArgumentNullException>(() => nullFlow.StartRound(customRequest), "生成器返回 null 时应拒绝提交。");
            AssertEquals(0, nullSnapCount, "失败开局不得推送任何快照。");

            var invalidIdGenerator = new FakeBoardGenerator((req, _) => new AuctionBoard(
                req.Columns,
                req.Rows,
                new[] { new BoardItem(1, -999999, new Vector2Int(0, 0), new[] { new Vector2Int(0, 0) }) }));
            var invalidIdFlow = new AuctionFlow(catalog, new System.Random(7), invalidIdGenerator, settings);
            int lastRoundId = 0;
            int invalidSnapCount = 0;
            invalidIdFlow.SnapshotReady += (_, snap) =>
            {
                lastRoundId = snap.RoundId;
                invalidSnapCount++;
            };

            invalidIdFlow.StartRound(customBoard);
            AssertEquals(1, lastRoundId, "基线局号应为 1。");
            invalidSnapCount = 0;
            AssertThrows<ArgumentException>(() => invalidIdFlow.StartRound(customRequest), "含非法目录 ID 的棋盘应拒绝提交。");
            AssertEquals(0, invalidSnapCount, "非法目录 ID 开局不得推送快照。");

            // 再验证局号确实未被失败开局递增。
            invalidIdFlow.ResyncSeat(0);
            AssertEquals(1, lastRoundId, "失败开局不得递增局号。");

            report.AppendLine("- AuctionFlow 接口解耦校验：四席同步、自定义假生成器替换、空盘与非法目录 ID 原子拒绝均通过");
        }

        /// <summary>校验单局装配根 AuctionMatchBootstrap 的策略替换、事件接线（含补同步）与停用反订阅清理。</summary>
        private static void VerifyMatchBootstrapAssemblyAndCleanup(AuctionCollectibleCatalog catalog,
            AuctionPhaseSettings settings, StringBuilder report)
        {
            GameObject syncGo = null;
            GameObject bootstrapGo = null;
            try
            {
                syncGo = new GameObject("Temp_BoardDisclosureSync");
                BoardDisclosureSync sync = syncGo.AddComponent<BoardDisclosureSync>();

                bootstrapGo = new GameObject("Temp_AuctionMatchBootstrap");
                AuctionMatchBootstrap bootstrap = bootstrapGo.AddComponent<AuctionMatchBootstrap>();
                bootstrap.SetCatalog(catalog);
                bootstrap.SetPhaseSettings(settings);
                bootstrap.AttachSync(sync);

                // 1. 默认装配与三条事件线校验。
                AuctionFlow defaultFlow = bootstrap.AssembleServer();
                AssertTrue(defaultFlow != null && ReferenceEquals(defaultFlow, bootstrap.ServerFlow), "AssembleServer 应创建并持有 ServerFlow。");
                AssertEquals(1, GetEventSubscriberCount(sync, "SeatResyncRequested"), "装配后 Sync.SeatResyncRequested 应绑定 1 个监听。");
                AssertEquals(1, GetEventSubscriberCount(defaultFlow, "SnapshotReady"), "装配后 Flow.SnapshotReady 应绑定 1 个监听。");
                AssertEquals(1, GetEventSubscriberCount(defaultFlow, "DeltaReady"), "装配后 Flow.DeltaReady 应绑定 1 个监听。");

                // 2. 替换为自定义假生成器并验证 SeatResyncRequested 事件能路由至 ServerFlow.ResyncSeat。
                AuctionCollectibleCatalog.Entry singleCell = FindFirstSingleCell(catalog);
                var fake = new FakeBoardGenerator((req, _) => new AuctionBoard(
                    req.Columns,
                    req.Rows,
                    new[] { new BoardItem(1, singleCell.Id, new Vector2Int(0, 0), new[] { new Vector2Int(0, 0) }) }));
                bootstrap.SetBoardGenerator(fake);

                AuctionFlow replacedFlow = bootstrap.ServerFlow;
                AssertTrue(replacedFlow != null && !ReferenceEquals(defaultFlow, replacedFlow), "SetBoardGenerator 应使用新策略重建 ServerFlow。");
                AssertEquals(0, GetEventSubscriberCount(defaultFlow, "SnapshotReady"), "旧 Flow 事件应已解绑。");
                AssertEquals(1, GetEventSubscriberCount(sync, "SeatResyncRequested"), "替换后 Sync.SeatResyncRequested 不得重复叠加。");

                int resyncedSeat = -1;
                replacedFlow.StartRound(new BoardGenerationRequest(3, 3, 1, 7));
                AssertEquals(1, fake.CallCount, "装配根替换后的策略应被用于开局。");

                replacedFlow.SnapshotReady += (seat, _) => resyncedSeat = seat;
                InvokeSeatResyncRequested(sync, 2);
                AssertEquals(2, resyncedSeat, "触发 Sync.SeatResyncRequested(2) 应路由至 ServerFlow.ResyncSeat(2) 并发布快照。");

                // 3. 验证 TeardownServer 与停用清理（EditMode 下 MonoBehaviour 不会自动触发 OnDisable，因此同步验证 TeardownServer、AttachSync(null) 与 OnDisable）。
                bootstrap.TeardownServer();
                AssertTrue(bootstrap.ServerFlow == null, "TeardownServer 后 ServerFlow 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "SeatResyncRequested"), "TeardownServer 后 Sync.SeatResyncRequested 应清空。");
                AssertEquals(1, GetEventSubscriberCount(replacedFlow, "SnapshotReady"), "TeardownServer 后仅剩测试临时订阅，Sync.SendSnapshot 已移除。");

                bootstrap.AssembleServer();
                AssertTrue(bootstrap.ServerFlow != null, "重新装配后 ServerFlow 应恢复。");
                bootstrap.AttachSync(null);
                AssertTrue(bootstrap.ServerFlow == null, "切换为空同步对象后 ServerFlow 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "SeatResyncRequested"), "AttachSync(null) 后 Sync.SeatResyncRequested 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "ServerReady"), "AttachSync(null) 后 Sync.ServerReady 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "ServerStopped"), "AttachSync(null) 后 Sync.ServerStopped 应清空。");

                bootstrap.AttachSync(sync);
                bootstrap.AssembleServer();
                MethodInfo onDisable = typeof(AuctionMatchBootstrap).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
                onDisable.Invoke(bootstrap, null);
                AssertTrue(bootstrap.ServerFlow == null, "停用装配根后 ServerFlow 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "SeatResyncRequested"), "停用后 Sync.SeatResyncRequested 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "ServerReady"), "停用后 Sync.ServerReady 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "ServerStopped"), "停用后 Sync.ServerStopped 应清空。");
            }
            finally
            {
                if (bootstrapGo != null) UnityEngine.Object.DestroyImmediate(bootstrapGo);
                if (syncGo != null) UnityEngine.Object.DestroyImmediate(syncGo);
            }

            report.AppendLine("- AuctionMatchBootstrap 装配校验：默认装配、策略替换、SeatResyncRequested 路由与停用反订阅清理均通过");
        }

        /// <summary>逐格验证棋盘满足：前 TargetCells 格各被覆盖 1 次、其余格 0 次、每件落在当时首个空格且与目录尺寸一致。</summary>
        private static void VerifyBoardInvariants(
            AuctionBoard board,
            BoardGenerationRequest request,
            AuctionCollectibleCatalog catalog,
            string label)
        {
            AssertEquals(request.Columns, board.Width, $"{label}: 棋盘宽度不匹配。");
            AssertEquals(request.Rows, board.Height, $"{label}: 棋盘高度不匹配。");

            int capacity = request.Columns * request.Rows;
            var counts = new int[capacity];

            for (int i = 0; i < board.BoardItems.Count; i++)
            {
                BoardItem item = board.BoardItems[i];
                AssertEquals(i + 1, item.InstanceId, $"{label}: 实例 ID 应从 1 顺序递增。");
                AssertTrue(catalog.TryGetById(item.CollectibleId, out AuctionCollectibleCatalog.Entry entry),
                    $"{label}: 藏品 ID={item.CollectibleId} 不在目录中。");

                int width = entry.GridSize.x;
                int height = entry.GridSize.y;
                AssertEquals(width * height, item.OccupiedCells.Count, $"{label}: 占格数与目录尺寸不符。");

                int firstEmpty = -1;
                for (int k = 0; k < request.TargetCells; k++)
                {
                    if (counts[k] == 0)
                    {
                        firstEmpty = k;
                        break;
                    }
                }

                AssertEquals(firstEmpty, item.Position.y * request.Columns + item.Position.x,
                    $"{label}: 第 {i} 件未放置在当时的首个空格。");

                var expectedCells = new HashSet<Vector2Int>();
                for (int dy = 0; dy < height; dy++)
                {
                    for (int dx = 0; dx < width; dx++)
                    {
                        var cell = new Vector2Int(item.Position.x + dx, item.Position.y + dy);
                        expectedCells.Add(cell);
                        counts[cell.y * request.Columns + cell.x]++;
                    }
                }

                for (int c = 0; c < item.OccupiedCells.Count; c++)
                    AssertTrue(expectedCells.Remove(item.OccupiedCells[c]), $"{label}: 第 {i} 件占格坐标与矩形不符。");
                AssertEquals(0, expectedCells.Count, $"{label}: 第 {i} 件缺少矩形占格。");
            }

            for (int idx = 0; idx < capacity; idx++)
            {
                int expectedCount = idx < request.TargetCells ? 1 : 0;
                AssertEquals(expectedCount, counts[idx], $"{label}: 格子索引 {idx} 覆盖次数不符。");
            }
        }

        /// <summary>逐件比较两份棋盘的宽高、顺序、实例 ID、目录 ID、位置与占格完全一致。</summary>
        private static void AssertBoardsEqual(AuctionBoard expected, AuctionBoard actual, string message)
        {
            AssertEquals(expected.Width, actual.Width, message);
            AssertEquals(expected.Height, actual.Height, message);
            AssertEquals(expected.BoardItems.Count, actual.BoardItems.Count, message);
            for (int i = 0; i < expected.BoardItems.Count; i++)
            {
                BoardItem a = expected.BoardItems[i];
                BoardItem b = actual.BoardItems[i];
                AssertEquals(a.InstanceId, b.InstanceId, message);
                AssertEquals(a.CollectibleId, b.CollectibleId, message);
                AssertEquals(a.Position, b.Position, message);
                AssertEquals(a.OccupiedCells.Count, b.OccupiedCells.Count, message);
                for (int c = 0; c < a.OccupiedCells.Count; c++)
                    AssertEquals(a.OccupiedCells[c], b.OccupiedCells[c], message);
            }
        }

        /// <summary>查找目录中第一件 1×1 单格藏品供测试构造合法棋盘。</summary>
        private static AuctionCollectibleCatalog.Entry FindFirstSingleCell(AuctionCollectibleCatalog catalog)
        {
            for (int i = 0; i < catalog.Entries.Count; i++)
            {
                AuctionCollectibleCatalog.Entry entry = catalog.Entries[i];
                if (entry.GridSize.x == 1 && entry.GridSize.y == 1)
                    return entry;
            }

            throw new InvalidOperationException("藏品目录中未找到 1×1 藏品。");
        }

        /// <summary>构造仅存在于内存中的临时藏品目录用于异常场景测试。</summary>
        private static AuctionCollectibleCatalog CreateTempCatalog(params AuctionCollectibleCatalog.Entry[] entries)
        {
            AuctionCollectibleCatalog catalog = ScriptableObject.CreateInstance<AuctionCollectibleCatalog>();
            FieldInfo field = typeof(AuctionCollectibleCatalog).GetField("entries", BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(catalog, entries);
            return catalog;
        }

        /// <summary>构造临时藏品条目用于校验异常目录拦截逻辑。</summary>
        private static AuctionCollectibleCatalog.Entry CreateTempEntry(int id, Vector2Int gridSize, int occupiedCells)
        {
            var entry = new AuctionCollectibleCatalog.Entry();
            SetPrivateField(entry, "id", id);
            SetPrivateField(entry, "displayName", $"Test_{id}");
            SetPrivateField(entry, "gridSize", gridSize);
            SetPrivateField(entry, "occupiedCells", occupiedCells);
            return entry;
        }

        /// <summary>设置私有序列化字段以构造隔离的测试数据。</summary>
        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            field.SetValue(target, value);
        }

        /// <summary>读取指定对象事件的当前订阅数量，用于验证装配与反订阅清理。</summary>
        private static int GetEventSubscriberCount(object target, string eventName)
        {
            FieldInfo field = target.GetType().GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            var del = field?.GetValue(target) as Delegate;
            return del == null ? 0 : del.GetInvocationList().Length;
        }

        /// <summary>在 EditMode 验证中模拟 BoardDisclosureSync 触发 SeatResyncRequested 事件。</summary>
        private static void InvokeSeatResyncRequested(BoardDisclosureSync sync, int seat)
        {
            FieldInfo field = typeof(BoardDisclosureSync).GetField("SeatResyncRequested", BindingFlags.Instance | BindingFlags.NonPublic);
            var handler = field?.GetValue(sync) as Action<int>;
            handler?.Invoke(seat);
        }

        /// <summary>断言条件为真，否则抛出异常中止校验。</summary>
        private static void AssertTrue(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException($"[校验失败] {message}");
        }

        /// <summary>断言两值相等，否则抛出包含期望值与实际值的异常。</summary>
        private static void AssertEquals<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"[校验失败] {message} (expected={expected}, actual={actual})");
        }

        /// <summary>断言目标委托抛出指定类型异常。</summary>
        private static void AssertThrows<TException>(Action action, string message) where TException : Exception
        {
            try
            {
                action();
            }
            catch (TException)
            {
                return;
            }

            throw new InvalidOperationException($"[校验失败] {message}（未抛出 {typeof(TException).Name}）");
        }
    }
}
