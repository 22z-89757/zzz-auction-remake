using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证结算棋盘格点击弹出浮动价格小窗的定位、内容刷新、切换收起与场景绑定。</summary>
    public sealed class SettlementItemPricePopupTests
    {
        private const string CatalogAssetPath = "Assets/Data/SOdata/AuctionCollectibleCatalog.asset";
        private const string PhaseSettingsPath = "Assets/Data/SOdata/AuctionPhaseSettings.asset";
        private const string QualityPalettePath = "Assets/Data/SOdata/AuctionQualityPalette.asset";
        private const string TilePrefabPath = "Assets/Prefab/UI/AuctionBoardItemTile.prefab";
        private const string PopupPrefabPath = "Assets/Prefab/UI/SettlementItemPricePopup.prefab";
        private const string BoardScenePath = "Assets/Scenes/AuctionBoardScene.unity";

        private AuctionCollectibleCatalog catalog;
        private AuctionPhaseSettings phaseSettings;
        private AuctionQualityPalette palette;
        private AuctionBoardItemTile tilePrefab;
        private SettlementItemPricePopup popupPrefab;
        private GameObject testRoot;

        /// <summary>加载项目正式目录、阶段配置、配色、地块与价格浮窗预制体。</summary>
        [SetUp]
        public void SetUp()
        {
            catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(CatalogAssetPath);
            phaseSettings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(PhaseSettingsPath);
            palette = AssetDatabase.LoadAssetAtPath<AuctionQualityPalette>(QualityPalettePath);
            tilePrefab = AssetDatabase.LoadAssetAtPath<AuctionBoardItemTile>(TilePrefabPath);
            popupPrefab = AssetDatabase.LoadAssetAtPath<SettlementItemPricePopup>(PopupPrefabPath);

            Assert.IsNotNull(catalog);
            Assert.IsNotNull(phaseSettings);
            Assert.IsNotNull(palette);
            Assert.IsNotNull(tilePrefab);
            Assert.IsNotNull(popupPrefab);

            testRoot = new GameObject("Temp_SettlementPricePopupTests", typeof(RectTransform), typeof(Canvas));
            var rootRect = (RectTransform)testRoot.transform;
            rootRect.sizeDelta = new Vector2(1600f, 900f);
        }

        /// <summary>清理临时测试画布。</summary>
        [TearDown]
        public void TearDown()
        {
            if (testRoot != null)
                Object.DestroyImmediate(testRoot);
        }

        /// <summary>点击已揭示价值的结算格子会在格子正上方展示价格，点同一格收起、点其他格无缝切换，未揭示价值不弹出。</summary>
        [Test]
        public void ClickingTileShowsPricePopupAboveTileAndSupportsToggleAndSwitch()
        {
            var layout = new GameObject("Layout", typeof(RectTransform));
            layout.transform.SetParent(testRoot.transform, false);
            var layoutRect = (RectTransform)layout.transform;
            layoutRect.anchorMin = new Vector2(0.5f, 0.5f);
            layoutRect.anchorMax = new Vector2(0.5f, 0.5f);
            layoutRect.pivot = new Vector2(0.5f, 0.5f);
            layoutRect.sizeDelta = new Vector2(1600f, 900f);
            layoutRect.anchoredPosition = Vector2.zero;

            var boardHost = new GameObject("RevealedBoard", typeof(RectTransform));
            boardHost.transform.SetParent(layout.transform, false);
            var boardRect = (RectTransform)boardHost.transform;
            boardRect.anchorMin = new Vector2(0.5f, 0.5f);
            boardRect.anchorMax = new Vector2(0.5f, 0.5f);
            boardRect.pivot = new Vector2(0.5f, 0.5f);
            boardRect.sizeDelta = new Vector2(600f, 400f);
            boardRect.anchoredPosition = new Vector2(0f, -60f);

            var entryA = catalog.Entries[0];
            var entryB = catalog.Entries[1];
            var itemA = new BoardItem(10, entryA.Id, new Vector2Int(1, 2), new[] { new Vector2Int(1, 2) });
            var itemB = new BoardItem(20, entryB.Id, new Vector2Int(5, 3), new[] { new Vector2Int(5, 3) });
            var board = new AuctionBoard(8, 6, new[] { itemA, itemB });

            var view = new BoardView(catalog);
            var flow = new AuctionFlow(catalog, new System.Random(7), new GaplessBoardGenerator(), phaseSettings);
            flow.SnapshotReady += (seat, snap) => { if (seat == 0) view.ApplySnapshot(snap); };
            flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };
            flow.StartRound(board);
            flow.RevealAll();

            var visibleA = view.GetVisibleItems().Single(v => v.InstanceId == itemA.InstanceId);
            var visibleB = view.GetVisibleItems().Single(v => v.InstanceId == itemB.InstanceId);

            AuctionBoardItemTile tileA = Object.Instantiate(tilePrefab, boardRect, false);
            tileA.ApplyLayout(new Vector2(60f, -180f), new Vector2(60f, 60f), 1f);
            tileA.Bind(visibleA, Vector2Int.one, Color.white, Color.black);

            AuctionBoardItemTile tileB = Object.Instantiate(tilePrefab, boardRect, false);
            tileB.ApplyLayout(new Vector2(360f, -240f), new Vector2(60f, 60f), 1f);
            tileB.Bind(visibleB, Vector2Int.one, Color.white, Color.black);

            SettlementItemPricePopup popup = Object.Instantiate(popupPrefab, layoutRect, false);
            popup.gameObject.SetActive(false);

            AuctionBoardItemTile clickedTile = null;
            tileA.TileClicked += t => { clickedTile = t; popup.ToggleOrShow(t, palette); };
            tileB.TileClicked += t => { clickedTile = t; popup.ToggleOrShow(t, palette); };

            Canvas.ForceUpdateCanvases();

            // 首次点击格子 A：浮窗显示在格子 A 上方并展示名称与格式化价格。
            var pointer = new PointerEventData(null) { button = PointerEventData.InputButton.Left };
            tileA.OnPointerClick(pointer);
            Assert.AreSame(tileA, clickedTile);
            Assert.IsTrue(popup.IsShowing);
            Assert.AreEqual(itemA.InstanceId, popup.CurrentInstanceId);
            Assert.AreEqual(entryA.DisplayName, popup.DisplayedNameText);
            Assert.AreEqual(entryA.Value.ToString("N0"), popup.DisplayedPriceText);

            var cornersA = new Vector3[4];
            ((RectTransform)tileA.transform).GetWorldCorners(cornersA);
            Vector2 tileATopLocal = layoutRect.InverseTransformPoint((cornersA[1] + cornersA[2]) * 0.5f);
            var popupRect = (RectTransform)popup.transform;
            Assert.Greater(popupRect.anchoredPosition.y, tileATopLocal.y, "价格浮窗应显示在被点击格子的上方。");

            // 切换到格子 B：更新为格子 B 的价格且位置同步移动。
            Vector2 posA = popupRect.anchoredPosition;
            tileB.OnPointerClick(pointer);
            Assert.IsTrue(popup.IsShowing);
            Assert.AreEqual(itemB.InstanceId, popup.CurrentInstanceId);
            Assert.AreEqual(entryB.Value.ToString("N0"), popup.DisplayedPriceText);
            Assert.AreNotEqual(posA, popupRect.anchoredPosition);

            // 再次点击格子 B：自动收起浮窗。
            tileB.OnPointerClick(pointer);
            Assert.IsFalse(popup.IsShowing);
            Assert.AreEqual(-1, popup.CurrentInstanceId);

            // 未揭示价值的地块不应弹出价格浮窗。
            var unrevealedView = new BoardView(catalog);
            var unrevealedFlow = new AuctionFlow(catalog, new System.Random(9), new GaplessBoardGenerator(), phaseSettings);
            unrevealedFlow.SnapshotReady += (seat, snap) => { if (seat == 0) unrevealedView.ApplySnapshot(snap); };
            unrevealedFlow.DeltaReady += (seat, delta) => { if (seat == 0) unrevealedView.ApplyDelta(delta); };
            unrevealedFlow.StartRound(board);
            var outlineRule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(
                $"{{\"id\":1,\"selectionMode\":{(int)AuctionClueSelectionMode.RandomItems},\"count\":1,\"revealEffects\":{(int)Effect.Outline}}}");
            Assert.IsTrue(unrevealedFlow.GrantClue(1, outlineRule, BoardDisclosure.Public, out _));
            var hiddenItem = unrevealedView.GetVisibleItems().First();
            tileA.Bind(hiddenItem, Vector2Int.one, Color.white, Color.black);
            Assert.IsFalse(popup.ToggleOrShow(tileA, palette));
            Assert.IsFalse(popup.IsShowing);
        }

        /// <summary>结算场景中的 MatchUIManager 已正确绑定浮动价格小窗预制体。</summary>
        [Test]
        public void AuctionBoardSceneBindsPricePopupPrefab()
        {
            var scene = EditorSceneManager.OpenScene(BoardScenePath, OpenSceneMode.Additive);
            try
            {
                var manager = scene.GetRootGameObjects()
                    .SelectMany(r => r.GetComponentsInChildren<MatchUIManager>(true))
                    .FirstOrDefault();
                Assert.IsNotNull(manager, "AuctionBoardScene 中应存在 MatchUIManager。");
                var so = new SerializedObject(manager);
                Assert.AreSame(popupPrefab, so.FindProperty("itemPricePopupPrefab").objectReferenceValue,
                    "MatchUIManager 应已绑定 SettlementItemPricePopup 预制体。");
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
        }
    }
}
