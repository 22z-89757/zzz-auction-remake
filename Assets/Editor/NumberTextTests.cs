using System.Linq;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using AuctionRemake.UI.Lobby;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>在预览场景中用实际字体与布局验证数字栏，不修改正在编辑的场景。</summary>
    public sealed class NumberTextTests
    {
        private const string Largest = "9,223,372,036,854,775,807";
        private const string Loss = "-9,223,372,036,854,775,808";

        /// <summary>核对不同画布缩放下的实际生成字符，防止末位被截掉或换行。</summary>
        private static void Check(Text label, params string[] samples)
        {
            using var generator = new TextGenerator();
            foreach (string sample in samples)
            {
                NumberText.Set(label, sample);
                foreach (float scale in new[] { 0.75f, 0.8f, 1f, 1.2f, 1.5f, 2.4f })
                {
                    var settings = label.GetGenerationSettings(label.rectTransform.rect.size);
                    settings.scaleFactor = scale;
                    generator.Populate(label.text, settings);
                    string context = $"{label.transform.parent.name}/{label.name} {sample} ×{scale}";
                    Assert.AreEqual(sample.Length, generator.characterCountVisible, context);
                    Assert.AreEqual(1, generator.lineCount, context);
                }
            }
            NumberText.Set(label, "0");
            Assert.AreEqual(label.fontSize, label.resizeTextMaxSize, "长数字清除后应恢复原字号");
        }

        /// <summary>按脚本绑定定位数字框，避免依赖重名的场景节点。</summary>
        private static Text Field(SerializedObject data, string path) =>
            (Text)data.FindProperty(path).objectReferenceValue;

        /// <summary>查询预览场景中包含未激活面板的组件。</summary>
        private static T[] Find<T>(Scene scene) where T : Component =>
            scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).ToArray();

        /// <summary>核对两阶段金额、估值区间、竞价按钮和全部结算席位。</summary>
        [Test]
        public void MatchNumbersStayOnOneLine()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                using var ui = new SerializedObject(Find<MatchUIManager>(scene).Single());
                using var clues = new SerializedObject(Find<AuctionCluePanel>(scene).Single());
                Check(Field(clues, "spent"), "600,000", "690,000", "3,750,000", "123,456,789", Largest);
                Check(Field(clues, "balance"), "3,000,000", Largest);
                Check(Field(ui, "estimate"), $"1,234,567,890  ~  {Largest}", $"{Largest}  ~  {Largest}");
                Check(Field(ui, "countdownLabel"), "120", "3600", "延时中");
                Check(Field(ui, "bidPanel.highest"), "27,400,000", Largest);
                Check(Field(ui, "bidPanel.status"), "已被超价    剩余出价次数    2147483647");
                var draft = Field(ui, "bidPanel.draft");
                draft.rectTransform.sizeDelta = new Vector2(432, 47);
                Check(draft, $"待出价    <color=#FAC74B>{Largest}</color>");
                var minimum = (Button)ui.FindProperty("bidPanel.minimum").objectReferenceValue;
                Check(minimum.GetComponentInChildren<Text>(true), $"最低出价  {Largest}");
                var cost = (GameObject)ui.FindProperty("bidPanel.rushCost").objectReferenceValue;
                Check(cost.transform.Find("Surface/Label").GetComponent<Text>(), "3,000,000", "2,147,483,647");
                for (int i = 0; i < 4; i++)
                    Check(Field(ui, $"bidPanel.prices.Array.data[{i}]"), Largest);
                for (int i = 0; i < 3; i++)
                {
                    var button = (Button)ui.FindProperty($"bidPanel.adjust.Array.data[{i}]").objectReferenceValue;
                    Check(button.GetComponentInChildren<Text>(true), Loss, "+" + Largest);
                    Check(Field(ui, $"finalResult.others.Array.data[{i}]"), "+4,251,850", Loss, "+" + Largest);
                }
                foreach (string key in new[] { "value", "cost", "profit", "rewardAmount" })
                    Check(Field(ui, "finalResult." + key), "10,392,600", Loss, "+" + Largest);
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>实例化珍贵线索报价条、线索表和价格弹窗，核对运行时创建的窄栏。</summary>
        [Test]
        public void ClueAndItemPricesStayOnOneLine()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/AuctionBoardScene.unity");
            try
            {
                var panel = Find<AuctionCluePanel>(scene).Single();
                panel.Initialize();
                panel.RefreshHistory(new BoardView(null));
                using var clues = new SerializedObject(panel);
                var records = (ScrollRect)clues.FindProperty("records").objectReferenceValue;
                var table = records.transform.parent.Find("Summary Table").GetComponentInChildren<ScrollRect>(true);
                var cells = table.content.GetChild(1).GetComponentsInChildren<Text>(true);
                Check(cells[1], "2147483647");
                Check(cells[2], "2147483647");
                Check(cells[3], "2,147,483,647.99");
                Check(cells[4], Largest);
                var tile = Object.Instantiate((AuctionClueTile)clues.FindProperty("tilePrefab").objectReferenceValue, panel.transform);
                tile.ShowBid(new RareOffer { level = 1, leader = 0, current = long.MaxValue,
                    state = AuctionLotState.Sold, description = "线索" }, 0, "玩家", false, false, 0, null);
                using var tileData = new SerializedObject(tile);
                Check(Field(tileData, "price"), "3,000,000", Largest);
                Check(tile.GetComponentsInChildren<Text>(true).Single(t => t.name == "Value"), Largest);
                Check(Field(tileData, "auctionTimer"), "2147483647 秒");
                var popup = Object.Instantiate(AssetDatabase.LoadAssetAtPath<SettlementItemPricePopup>(
                    "Assets/Prefab/UI/SettlementItemPricePopup.prefab"), panel.transform);
                using var popupData = new SerializedObject(popup);
                Check(Field(popupData, "priceLabel"), "2,147,483,647");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }

        /// <summary>核对大厅余额、战绩、场次费用与图鉴卡片。</summary>
        [Test]
        public void LobbyAndCatalogNumbersStayOnOneLine()
        {
            var scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/MainLogicScene.unity");
            try
            {
                using var ui = new SerializedObject(Find<GameUIManager>(scene).Single());
                foreach (string key in new[] { "balanceLabel", "profitLabel", "bestLabel" })
                    Check(Field(ui, key), "3,000,000", Loss);
                Check(Field(ui, "winRateLabel"), "100.0%");
                var halls = Find<AuctionLobbyHallCard>(scene);
                Assert.IsNotEmpty(halls);
                foreach (var hall in halls)
                {
                    using var card = new SerializedObject(hall);
                    Check(Field(card, "entryFeeLabel"), "2,147,483,647");
                    Check(Field(card, "recommendedCapitalLabel"), "2,147,483,647");
                }
                var catalog = Find<AuctionCatalogPanel>(scene).Single();
                using var catalogData = new SerializedObject(catalog);
                Check(Field(catalogData, "averageValue"), "2,147,483,647.99");
                var item = Object.Instantiate(AssetDatabase.LoadAssetAtPath<AuctionCatalogCard>(
                    "Assets/Prefab/UI/AuctionCatalogCard.prefab"), catalog.transform);
                using var itemData = new SerializedObject(item);
                Check(Field(itemData, "value"), "2,147,483,647");
                Check(Field(itemData, "shapeDimensions"), "12×12");
            }
            finally { EditorSceneManager.ClosePreviewScene(scene); }
        }
    }
}
