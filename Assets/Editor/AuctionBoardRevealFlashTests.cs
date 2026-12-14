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

namespace AuctionRemake.EditorTests
{
    /// <summary>验证线索生效时 BoardView 通知与棋盘对应格子的闪烁高亮行为。</summary>
    public sealed class AuctionBoardRevealFlashTests
    {
        private const string CatalogAssetPath = "Assets/Data/SOdata/AuctionCollectibleCatalog.asset";
        private const string PhaseSettingsPath = "Assets/Data/SOdata/AuctionPhaseSettings.asset";
        private const string QualityPalettePath = "Assets/Data/SOdata/AuctionQualityPalette.asset";
        private const string TilePrefabPath = "Assets/Prefab/UI/AuctionBoardItemTile.prefab";
        private const string OpeningSkillPath = "Assets/Data/SOdata/Skills/Skill_雅.asset";

        private AuctionCollectibleCatalog catalog;
        private AuctionPhaseSettings phaseSettings;
        private AuctionQualityPalette qualityPalette;
        private AuctionBoardItemTile tilePrefab;
        private GameObject testRoot;

        /// <summary>加载项目正式目录、配色与地块预制体，供各用例构建隔离测试面板。</summary>
        [SetUp]
        public void SetUp()
        {
            catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(CatalogAssetPath);
            phaseSettings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(PhaseSettingsPath);
            qualityPalette = AssetDatabase.LoadAssetAtPath<AuctionQualityPalette>(QualityPalettePath);
            tilePrefab = AssetDatabase.LoadAssetAtPath<AuctionBoardItemTile>(TilePrefabPath);

            Assert.IsNotNull(catalog, "未能加载藏品目录资产。");
            Assert.IsNotNull(phaseSettings, "未能加载阶段时长配置资产。");
            Assert.IsNotNull(qualityPalette, "未能加载品质配色资产。");
            Assert.IsNotNull(tilePrefab, "未能加载地块预制体资产。");

            testRoot = new GameObject("Temp_BoardRevealFlashTests", typeof(RectTransform), typeof(Canvas));
        }

        /// <summary>销毁测试创建的临时画布与面板物体。</summary>
        [TearDown]
        public void TearDown()
        {
            if (testRoot != null)
                UnityEngine.Object.DestroyImmediate(testRoot);
        }

        /// <summary>线索揭示对应藏品时，应仅对命中的可见地块触发闪烁，且不篡改原有边框与底板颜色。</summary>
        [Test]
        public void ClueApplied_FlashesMatchingTilesAndPreservesOriginalColors()
        {
            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(101), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            var received = new List<IReadOnlyList<int>>();
            view.ClueApplied += ids => received.Add(ids);

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

            Assert.AreEqual(0, received.Count, "开局空快照不应触发线索闪烁。");

            var outlineClue = CreateClue(1, AuctionClueSelectionMode.RandomItems, 1, Effect.Outline);
            Assert.IsTrue(flow.GrantClue(1, outlineClue, BoardDisclosure.Public, out ClueEntry firstEntry));
            Assert.AreEqual(1, received.Count, "单条轮廓线索生效后应触发一次 ClueApplied。");
            CollectionAssert.AreEquivalent(firstEntry.Result.ItemIds, received[0]);

            int firstId = firstEntry.Result.ItemIds[0];
            AuctionBoardItemTile firstTile = panel.ActiveTiles.Single(t => t.InstanceId == firstId);
            Assert.IsTrue(firstTile.IsRevealFlashing, "刚被线索揭示的对应地块应进入闪烁状态。");
            AssertColorApprox(qualityPalette.OutlineBorderColor, firstTile.BorderColor, "闪烁层不应改动地块原有的边框色。");
            AssertColorApprox(qualityPalette.OutlineSurfaceColor, firstTile.SurfaceColor, "闪烁层不应改动地块原有的底板色。");

            // 模拟上一轮闪烁已自然结束，再下发第二条仅揭示另一件藏品品质的线索。
            InvokePrivate(panel, "ClearActiveFlashes");
            Assert.IsFalse(firstTile.IsRevealFlashing);

            var qualityClue = CreateClue(2, AuctionClueSelectionMode.RandomItems, 1, Effect.Quality);
            Assert.IsTrue(flow.GrantClue(2, qualityClue, BoardDisclosure.Public, out ClueEntry secondEntry));
            int secondId = secondEntry.Result.ItemIds[0];
            if (secondId != firstId)
            {
                AuctionBoardItemTile refreshedFirst = panel.ActiveTiles.Single(t => t.InstanceId == firstId);
                AuctionBoardItemTile secondTile = panel.ActiveTiles.Single(t => t.InstanceId == secondId);
                Assert.IsFalse(refreshedFirst.IsRevealFlashing, "未被本次线索命中的旧地块不应再次闪烁。");
                Assert.IsTrue(secondTile.IsRevealFlashing, "本次新揭示的品质单格标记应闪烁。");
            }
        }

        /// <summary>同批次连续到达多条线索时，后续重绘应保留先到线索的闪烁状态而不将其覆盖。</summary>
        [Test]
        public void MultiClueBatch_PreservesEarlierFlashesAcrossRefresh()
        {
            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(202), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

            var clueA = CreateClue(1, AuctionClueSelectionMode.ByQuality, 1, Effect.Outline, quality: AuctionClueQuality.C);
            var clueB = CreateClue(2, AuctionClueSelectionMode.ByQuality, 1, Effect.Quality, quality: AuctionClueQuality.B);
            Assert.IsTrue(flow.GrantClue(1, clueA, BoardDisclosure.Public, out ClueEntry entryA));
            Assert.IsTrue(flow.GrantClue(2, clueB, BoardDisclosure.Public, out ClueEntry entryB));

            var expectedIds = new HashSet<int>(entryA.Result.ItemIds.Concat(entryB.Result.ItemIds));
            Assert.Greater(expectedIds.Count, entryA.Result.ItemIds.Count, "两条线索应覆盖不同的藏品集合。");

            foreach (int id in expectedIds)
            {
                AuctionBoardItemTile tile = panel.ActiveTiles.Single(t => t.InstanceId == id);
                Assert.IsTrue(tile.IsRevealFlashing, $"连续到达线索后，藏品 #{id} 的地块应保持闪烁。");
            }
        }

        /// <summary>纯统计线索与未定位藏品的纯数值线索不应触发棋盘闪烁或泄露位置。</summary>
        [Test]
        public void StatisticalAndNonPositionalClues_DoNotFlash()
        {
            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(303), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            int appliedCount = 0;
            view.ClueApplied += _ => appliedCount++;

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

            var countClue = CreateClue(1, AuctionClueSelectionMode.None, 1, Effect.ItemCount);
            Assert.IsTrue(flow.GrantClue(1, countClue, BoardDisclosure.Public, out _));
            Assert.AreEqual(0, appliedCount, "纯统计线索不应触发棋盘闪烁。");
            Assert.AreEqual(0, panel.ActiveTileCount);

            var valueOnlyClue = CreateClue(2, AuctionClueSelectionMode.RandomItems, 1, Effect.Value);
            Assert.IsTrue(flow.GrantClue(2, valueOnlyClue, BoardDisclosure.Public, out _));
            Assert.AreEqual(0, appliedCount, "仅揭示价值而未定位的藏品不应触发棋盘闪烁。");
            Assert.AreEqual(0, panel.ActiveTileCount);
        }

        /// <summary>结算全盘揭示与暂停重绘状态均不应触发线索闪烁。</summary>
        [Test]
        public void RevealAll_AndPausedPanel_DoNotFlash()
        {
            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(404), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            int appliedCount = 0;
            view.ClueApplied += _ => appliedCount++;

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(6, 5, 24, 9));

            flow.RevealAll();
            Assert.AreEqual(0, appliedCount, "结算全盘揭示不应触发线索闪烁。");
            Assert.Greater(panel.ActiveTileCount, 0);
            Assert.IsTrue(panel.ActiveTiles.All(t => !t.IsRevealFlashing), "全盘揭示的地块不应处于闪烁状态。");

            // 新开一局验证 SetUpdatesPaused(true) 会停止并忽略后续闪烁。
            flow.StartRound(new BoardGenerationRequest(6, 5, 24, 9));
            var clue = CreateClue(1, AuctionClueSelectionMode.RandomItems, 1, Effect.Outline);
            Assert.IsTrue(flow.GrantClue(1, clue, BoardDisclosure.Public, out _));
            Assert.IsTrue(panel.ActiveTiles.Any(t => t.IsRevealFlashing));

            panel.SetUpdatesPaused(true);
            Assert.IsTrue(panel.ActiveTiles.All(t => !t.IsRevealFlashing), "暂停重绘后应立即停止背景棋盘闪烁。");

            var clue2 = CreateClue(2, AuctionClueSelectionMode.RandomItems, 1, Effect.Quality);
            Assert.IsTrue(flow.GrantClue(2, clue2, BoardDisclosure.Public, out _));
            Assert.IsTrue(panel.ActiveTiles.All(t => !t.IsRevealFlashing), "暂停期间收到新线索不应在背景棋盘触发闪烁。");
        }

        /// <summary>第一回合开局技能通过首份快照送达时应触发闪烁；中局重连快照不应重放历史闪烁。</summary>
        [Test]
        public void OpeningSkillSnapshot_Flashes_WhileMidMatchReconnectDoesNot()
        {
            var openingSkill = AssetDatabase.LoadAssetAtPath<CharacterSkillDefinition>(OpeningSkillPath);
            Assert.IsNotNull(openingSkill, "未能加载第一回合开局揭示技能资产。");

            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(505), new GaplessBoardGenerator(), phaseSettings,
                skillDefinitions: new[] { openingSkill });
            flow.SetPlayers(
                new[] { "P1", "P2", "P3", "P4" },
                new[] { new SeatCharacter { id = openingSkill.CharacterId, variant = 0 }, default, default, default });

            BoardSnapshot lastSnapshot = null;
            flow.SnapshotReady += (seat, snapshot) =>
            {
                if (seat != 0) return;
                lastSnapshot = snapshot;
                view.ApplySnapshot(snapshot);
            };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            var appliedBatches = new List<IReadOnlyList<int>>();
            view.ClueApplied += ids => appliedBatches.Add(ids);

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

            Assert.AreEqual(1, appliedBatches.Count, "开局首份快照携带开局技能揭示时应触发闪烁通知。");
            Assert.Greater(panel.ActiveTileCount, 0);
            Assert.IsTrue(panel.ActiveTiles.All(t => t.IsRevealFlashing), "开局技能揭示的地块应全部进入闪烁。");

            // 追加一条普通线索后再模拟断线重连到全新 BoardView，不应把历史线索全部重新闪烁。
            var normalClue = CreateClue(1, AuctionClueSelectionMode.RandomItems, 1, Effect.Outline);
            Assert.IsTrue(flow.GrantClue(1, normalClue, BoardDisclosure.Public, out _));
            flow.ResyncSeat(0);

            var reconnectView = new BoardView(catalog);
            int reconnectApplied = 0;
            reconnectView.ClueApplied += _ => reconnectApplied++;
            reconnectView.ApplySnapshot(lastSnapshot);
            Assert.AreEqual(0, reconnectApplied, "中局重连快照不应重放整盘历史闪烁。");
        }

        /// <summary>面板停用与解绑时应成对清理 BoardView.ClueApplied 监听和活跃闪烁状态。</summary>
        [Test]
        public void DisableAndUnbind_CleansUpSubscriptionsAndFlashes()
        {
            AuctionBoardPanel panel = CreateTestBoardPanel();
            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(606), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

            panel.BindView(view);
            InvokePrivate(panel, "OnEnable");
            flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

            var clue = CreateClue(1, AuctionClueSelectionMode.RandomItems, 1, Effect.Outline);
            Assert.IsTrue(flow.GrantClue(1, clue, BoardDisclosure.Public, out _));
            Assert.IsTrue(panel.ActiveTiles[0].IsRevealFlashing);
            Assert.AreEqual(1, GetEventSubscriberCount(view, "ClueApplied"));

            InvokePrivate(panel, "OnDisable");
            Assert.AreEqual(0, GetEventSubscriberCount(view, "Changed"));
            Assert.AreEqual(0, GetEventSubscriberCount(view, "ClueApplied"));
            Assert.IsFalse(panel.ActiveTiles[0].IsRevealFlashing);

            InvokePrivate(panel, "OnEnable");
            Assert.AreEqual(1, GetEventSubscriberCount(view, "ClueApplied"));

            panel.UnbindView();
            Assert.AreEqual(0, GetEventSubscriberCount(view, "Changed"));
            Assert.AreEqual(0, GetEventSubscriberCount(view, "ClueApplied"));
        }

        /// <summary>在临时画布下搭建与正式棋盘一致的最小 AuctionBoardPanel 结构。</summary>
        private AuctionBoardPanel CreateTestBoardPanel()
        {
            var panelGo = new GameObject("BoardPanel", typeof(RectTransform));
            panelGo.transform.SetParent(testRoot.transform, false);
            var panel = panelGo.AddComponent<AuctionBoardPanel>();

            var cellsGo = new GameObject("Cells", typeof(RectTransform), typeof(GridLayoutGroup));
            cellsGo.transform.SetParent(panelGo.transform, false);
            var grid = cellsGo.GetComponent<GridLayoutGroup>();
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 12;
            grid.cellSize = new Vector2(52f, 52f);
            grid.spacing = new Vector2(4f, 4f);
            grid.padding = new RectOffset(2, 2, 2, 2);
            var cellTemplate = new GameObject("Cell 1,1", typeof(RectTransform), typeof(Image));
            cellTemplate.transform.SetParent(cellsGo.transform, false);

            var footprintsGo = new GameObject("Item Footprints", typeof(RectTransform));
            footprintsGo.transform.SetParent(panelGo.transform, false);

            SetPrivateField(panel, "cellsGrid", grid);
            SetPrivateField(panel, "itemFootprintsRoot", footprintsGo.GetComponent<RectTransform>());
            SetPrivateField(panel, "tilePrefab", tilePrefab);
            SetPrivateField(panel, "qualityPalette", qualityPalette);
            return panel;
        }

        /// <summary>通过 JSON 构造合法的测试线索条目，避免直接修改只读资产。</summary>
        private static AuctionClueCatalog.Entry CreateClue(
            int level,
            AuctionClueSelectionMode mode,
            int count,
            Effect effects,
            AuctionClueQuality quality = AuctionClueQuality.None)
        {
            string json = $"{{\"level\":{level},\"text\":\"测试线索\",\"channels\":{(int)AuctionClueChannel.Given}," +
                          $"\"selectionMode\":{(int)mode},\"category\":0,\"quality\":{(int)quality}," +
                          $"\"occupiedCells\":1,\"count\":{count},\"revealEffects\":{(int)effects}}}";
            return JsonUtility.FromJson<AuctionClueCatalog.Entry>(json);
        }

        /// <summary>设置私有序列化字段以完成隔离测试装配。</summary>
        private static void SetPrivateField(object target, string fieldName, object value)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, $"类型 {target.GetType().Name} 缺少字段 {fieldName}。");
            field.SetValue(target, value);
        }

        /// <summary>调用私有无参生命周期或辅助方法。</summary>
        private static void InvokePrivate(object target, string methodName)
        {
            MethodInfo method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(method, $"类型 {target.GetType().Name} 缺少方法 {methodName}。");
            method.Invoke(target, null);
        }

        /// <summary>读取指定事件的当前订阅者数量。</summary>
        private static int GetEventSubscriberCount(object target, string eventName)
        {
            FieldInfo field = target.GetType().GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            var del = field?.GetValue(target) as Delegate;
            return del == null ? 0 : del.GetInvocationList().Length;
        }

        /// <summary>断言两个颜色在各通道上近似相等。</summary>
        private static void AssertColorApprox(Color expected, Color actual, string message)
        {
            Assert.AreEqual(expected.r, actual.r, 0.01f, message);
            Assert.AreEqual(expected.g, actual.g, 0.01f, message);
            Assert.AreEqual(expected.b, actual.b, 0.01f, message);
            Assert.AreEqual(expected.a, actual.a, 0.01f, message);
        }
    }
}
