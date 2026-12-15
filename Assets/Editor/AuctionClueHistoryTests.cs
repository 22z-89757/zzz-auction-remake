using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;
using Mode = AuctionRemake.Data.AuctionClueSelectionMode;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证拍卖场景中的线索记录只用一个文本框，并按本席历史调整滚动范围。</summary>
    public sealed class AuctionClueHistoryTests
    {
        /// <summary>统计只取线索明确给出的字段，逐件揭示和结算揭盘都不能补充表格。</summary>
        [Test]
        public void SummaryCombinesOnlyConfirmedGroupInformation()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                var panel = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<AuctionCluePanel>(true)).Single();
                panel.Initialize();
                using var data = new SerializedObject(panel);
                var records = (ScrollRect)data.FindProperty("records").objectReferenceValue;
                var table = records.transform.parent.Find("Summary Table").GetComponentInChildren<ScrollRect>(true);
                var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>("Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
                var settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>("Assets/Data/SOdata/AuctionPhaseSettings.asset");
                var clues = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
                var group = catalog.Entries.Where(x => x.Quality == (int)AuctionClueQuality.S && x.OccupiedCells == 1)
                    .GroupBy(x => x.CategoryId).First(g => g.Count() >= 3).Take(3).ToArray();
                var board = new AuctionBoard(3, 1, group.Select((entry, index) =>
                    new BoardItem(index + 1, entry.Id, new Vector2Int(index, 0), new[] { new Vector2Int(index, 0) })));
                var flow = new AuctionFlow(catalog, new System.Random(1), new GaplessBoardGenerator(), settings);
                var view = new BoardView(catalog);
                flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
                flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };
                flow.StartRound(board);
                var total = group.Sum(entry => (long)entry.Value);
                string average = (total / 3m).ToString("#,0.##");
                string name = group[0].CategoryName;
                var outline = clues.Entries.First(x => x.SelectionMode == Mode.ByCategory &&
                    (int)x.Category == group[0].CategoryId && x.RevealEffects.HasFlag(Effect.Outline));
                Assert.IsTrue(flow.GrantClue(1, outline, 0, out _));
                Assert.AreEqual(3, view.GetVisibleItems().Count());
                panel.RefreshHistory(view);
                CollectionAssert.AreEqual(new[] { name, "—", "—", "—", "—" }, ReadSummaryRow(table, name));
                Assert.IsNull(ReadSummaryRow(table, "单件占格"));

                Assert.IsTrue(flow.GrantClue(2, clues.Entries.First(x => x.SelectionMode == Mode.ByQuality &&
                    x.Quality == AuctionClueQuality.S && x.RevealEffects == Effect.AverageValue), 0, out _));
                panel.RefreshHistory(view);
                CollectionAssert.AreEqual(new[] { "S", "—", "—", average, "—" }, ReadSummaryRow(table, "S"));
                Assert.IsNull(ReadSummaryRow(table, "单件占格"));

                Assert.IsTrue(flow.GrantClue(3, clues.Entries.First(x => x.SelectionMode == Mode.ByQuality &&
                    x.Quality == AuctionClueQuality.S && x.RevealEffects == Effect.ItemCount), 0, out _));
                Assert.IsTrue(flow.GrantClue(4, clues.Entries.First(x => x.SelectionMode == Mode.ByOccupiedCells &&
                    x.OccupiedCells == 1 && x.RevealEffects == Effect.AverageValue), 0, out _));
                panel.RefreshHistory(view);
                CollectionAssert.AreEqual(new[] { "S", "3", "—", average, total.ToString("N0") }, ReadSummaryRow(table, "S"));
                CollectionAssert.AreEqual(new[] { "1 格", "—", "—", average, "—" }, ReadSummaryRow(table, "1 格"));
                Assert.IsNull(ReadSummaryRow(table, "2 格"));

                Assert.IsTrue(flow.GrantClue(5, clues.Entries.First(x => x.SelectionMode == Mode.ByQuality &&
                    x.Quality == AuctionClueQuality.S && x.RevealEffects == Effect.TotalOccupiedCells), 0, out _));
                Assert.IsTrue(flow.GrantClue(6, clues.Entries.First(x => x.SelectionMode == Mode.ByCategory &&
                    (int)x.Category == group[0].CategoryId && x.RevealEffects == Effect.TotalValue), 0, out _));
                panel.RefreshHistory(view);
                CollectionAssert.AreEqual(new[] { "S", "3", "3", average, total.ToString("N0") }, ReadSummaryRow(table, "S"));
                CollectionAssert.AreEqual(new[] { name, "—", "—", "—", total.ToString("N0") }, ReadSummaryRow(table, name));

                var beforeReveal = table.content.GetComponentsInChildren<Text>(true).Select(label => label.text).ToArray();
                flow.RevealAll();
                Assert.IsTrue(view.IsFullyRevealed);
                panel.RefreshHistory(view);
                CollectionAssert.AreEqual(beforeReveal, table.content.GetComponentsInChildren<Text>(true).Select(label => label.text));
                panel.RefreshHistory(new BoardView(catalog));
                Assert.IsNull(ReadSummaryRow(table, "单件占格"));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>读取重新打开表格时会显示的一行，排除上次刷新后已隐藏的行。</summary>
        private static string[] ReadSummaryRow(ScrollRect table, string name)
        {
            foreach (Transform row in table.content)
            {
                if (!row.gameObject.activeSelf) continue;
                var labels = row.GetComponentsInChildren<Text>(true);
                if (labels[0].text == name) return labels.Select(label => label.text).ToArray();
            }
            return null;
        }

        /// <summary>检查历史抽屉的初始页、往返切换和重新打开时的页签高亮。</summary>
        [Test]
        public void HighlightFollowsVisibleHistoryPage()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                var panel = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<AuctionCluePanel>(true)).Single();
                using var data = new SerializedObject(panel);
                var records = (ScrollRect)data.FindProperty("records").objectReferenceValue;
                var drawer = records.transform.parent.gameObject;
                var table = drawer.transform.Find("Summary Table").gameObject;
                var recordsTab = drawer.transform.Find("Tabs/记录").GetComponent<Button>();
                var tableTab = drawer.transform.Find("Tabs/表格").GetComponent<Button>();
                // 在预览场景中执行原本仅运行时生效的切页事件。
                foreach (var tab in new[] { recordsTab, tableTab })
                    for (int i = 0; i < tab.onClick.GetPersistentEventCount(); i++)
                        tab.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.EditorAndRuntime);
                panel.Initialize();
                AssertTab(recordsTab, records.gameObject, true);
                AssertTab(tableTab, table, false);
                tableTab.onClick.Invoke();
                AssertTab(recordsTab, records.gameObject, false);
                AssertTab(tableTab, table, true);
                drawer.SetActive(false);
                drawer.SetActive(true);
                panel.RefreshHistory(new BoardView(null));
                AssertTab(recordsTab, records.gameObject, false);
                AssertTab(tableTab, table, true);
                recordsTab.onClick.Invoke();
                AssertTab(recordsTab, records.gameObject, true);
                AssertTab(tableTab, table, false);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        /// <summary>核对页签的内容显隐、边框、背景和文字颜色。</summary>
        private static void AssertTab(Button tab, GameObject page, bool selected)
        {
            Assert.AreEqual(selected, page.activeSelf);
            Assert.AreEqual(selected ? "FAC74B" : "5E584F", ColorUtility.ToHtmlStringRGB(tab.GetComponent<Image>().color));
            Assert.AreEqual(selected ? "FAC74B" : "0F0F11", ColorUtility.ToHtmlStringRGB(tab.targetGraphic.color));
            Assert.AreEqual(selected ? "0F0F11" : "F5F2E9", ColorUtility.ToHtmlStringRGB(tab.GetComponentInChildren<Text>(true).color));
        }

        /// <summary>模拟多次发放、滚动与重新打开，检查倒序、单位、可见范围和空记录。</summary>
        [Test]
        public void HistoryShowsLocalEntriesInOneScrollableText()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                var panel = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<AuctionCluePanel>(true)).Single();
                using var data = new SerializedObject(panel);
                var scroll = (ScrollRect)data.FindProperty("records").objectReferenceValue;
                panel.Initialize();
                // 预览场景没有游戏画布的运行时缩放，独立测量记录区。
                scroll.transform.SetParent(null, false);
                scroll.transform.localScale = Vector3.one;
                var text = scroll.content.GetComponentsInChildren<Text>().Single();
                var catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>("Assets/Data/SOdata/AuctionCollectibleCatalog.asset");
                var settings = AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>("Assets/Data/SOdata/AuctionPhaseSettings.asset");
                var clues = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
                var count = clues.Entries.First(rule => rule.RevealEffects == AuctionClueRevealEffects.ItemCount);
                var flow = new AuctionFlow(catalog, new System.Random(1), new GaplessBoardGenerator(), settings);
                var view = new BoardView(catalog);
                flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
                flow.StartRound(new BoardGenerationRequest(6, 5, 24, 9));
                for (int i = 1; i <= 30; i++)
                    Assert.IsTrue(flow.GrantClue(i, count, i == 30 ? BoardDisclosure.Public : 0, out _));
                Assert.IsTrue(flow.GrantClue(31, count, 1, out _));
                flow.ResyncSeat(0);
                panel.RefreshHistory(view);

                var lines = text.text.Split('\n');
                Assert.AreEqual(30, lines.Length);
                StringAssert.Contains("公共", lines.First());
                StringAssert.Contains("个人", lines.Last());
                StringAssert.DoesNotContain("?", text.text);
                Assert.AreEqual(1, lines.First().Count(c => c == '件'));
                Assert.IsEmpty(scroll.content.GetComponentsInChildren<AuctionClueTile>(true));
                Assert.IsEmpty(scroll.content.GetComponentsInChildren<Image>());
                Assert.Greater(text.preferredHeight, scroll.viewport.rect.height);
                Assert.GreaterOrEqual(text.rectTransform.rect.height, text.preferredHeight);
                scroll.verticalNormalizedPosition = 0;
                Assert.Greater(scroll.content.anchoredPosition.y, 0);
                float oldHeight = scroll.content.rect.height;
                float oldOffset = scroll.content.anchoredPosition.y;
                panel.RefreshHistory(view, resetScroll: false);
                Assert.AreEqual(oldOffset, scroll.content.anchoredPosition.y, 0.01f);
                Assert.IsTrue(flow.GrantClue(32, count, 0, out _));
                flow.ResyncSeat(0);
                panel.RefreshHistory(view, resetScroll: false);
                Assert.Greater(scroll.content.rect.height, oldHeight);
                Assert.AreEqual(oldOffset + scroll.content.rect.height - oldHeight, scroll.content.anchoredPosition.y, 0.01f);
                panel.RefreshHistory(view);
                Assert.AreEqual(0, scroll.content.anchoredPosition.y, 0.01f);
                panel.RefreshHistory(new BoardView(catalog));
                StringAssert.Contains("暂无", text.text);
                Assert.AreEqual(scroll.viewport.rect.height, scroll.content.rect.height);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
