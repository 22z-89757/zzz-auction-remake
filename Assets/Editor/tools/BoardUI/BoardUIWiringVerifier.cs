using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using AuctionRemake.Data;
using AuctionRemake.EditorTools.BoardGeneration;
using AuctionRemake.Gameplay;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.Networking;
using AuctionRemake.UI;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.EditorTools.BoardUI
{
    /// <summary>
    /// 验证大厅与棋盘场景的职责分离、单局装配及棋盘渲染。
    /// </summary>
    public static class BoardUIWiringVerifier
    {
        private const string MainScenePath = "Assets/Scenes/MainLogicScene.unity";
        private const string BoardScenePath = "Assets/Scenes/" + AuctionBoardSceneFlow.SceneName + ".unity";
        private const string CatalogAssetPath = "Assets/Data/SOdata/AuctionCollectibleCatalog.asset";
        private const string PhaseSettingsPath = "Assets/Data/SOdata/AuctionPhaseSettings.asset";
        private const string QualityPaletteAssetPath = "Assets/Data/SOdata/AuctionQualityPalette.asset";
        private const string TilePrefabAssetPath = "Assets/Prefab/AuctionBoardItemTile.prefab";

        /// <summary>从编辑器菜单校验场景装配与棋盘 UI 渲染并输出结果。</summary>
        [MenuItem("Tools/zzz-auction-remake/BoardUI/验证棋盘UI与场景装配")]
        public static void RunFromMenu()
        {
            string summary = RunAllVerifications();
            Debug.Log(summary);
        }

        /// <summary>运行全部场景挂载校验、BoardView 渲染断言与棋盘生成回归检查，失败时抛出明确异常。</summary>
        public static string RunAllVerifications()
        {
            AssertTrue(!EditorApplication.isPlayingOrWillChangePlaymode, "请在编辑模式下验证棋盘 UI 与场景装配。");
            AssertTrue(SceneUtility.GetBuildIndexByScenePath(BoardScenePath) >= 0, "棋盘场景未加入构建列表。");
            AuctionCollectibleCatalog catalog = AssetDatabase.LoadAssetAtPath<AuctionCollectibleCatalog>(CatalogAssetPath);
            AssertTrue(catalog != null, $"未能加载藏品目录：{CatalogAssetPath}");

            var report = new StringBuilder();
            report.AppendLine("[BoardUI 自动化校验通过]");

            Scene mainScene = SceneManager.GetSceneByPath(MainScenePath);
            Scene boardScene = SceneManager.GetSceneByPath(BoardScenePath);
            bool mainWasLoaded = mainScene.isLoaded;
            bool boardWasLoaded = boardScene.isLoaded;
            bool removeMain = !mainScene.IsValid();
            bool removeBoard = !boardScene.IsValid();
            try
            {
                if (!mainWasLoaded)
                    mainScene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Additive);
                if (!boardWasLoaded)
                    boardScene = EditorSceneManager.OpenScene(BoardScenePath, OpenSceneMode.Additive);

                AuctionBoardPanel sceneBoardPanel = VerifySceneWiring(mainScene, boardScene, catalog, report);
                VerifyBoardPanelRendering(sceneBoardPanel, catalog, report);
                VerifyBootstrapViewWiringAndCleanup(sceneBoardPanel, catalog, report);
            }
            finally
            {
                // 只关闭此次校验加载的场景，保留用户原先打开或卸载的场景。
                if (!boardWasLoaded && boardScene.isLoaded)
                    EditorSceneManager.CloseScene(boardScene, removeBoard);
                if (!mainWasLoaded && mainScene.isLoaded)
                    EditorSceneManager.CloseScene(mainScene, removeMain);
            }

            string generationSummary = BoardGenerationVerifier.RunAllVerifications();
            report.AppendLine("- 棋盘生成回归校验：全部通过");
            report.AppendLine(generationSummary.TrimEnd());

            return report.ToString();
        }

        /// <summary>检查指定界面只挂在所属场景的 UI 根节点下。</summary>
        private static void VerifyExclusivePanels(Transform owner, Transform other, params string[] names)
        {
            foreach (string name in names)
            {
                AssertTrue(owner.Find(name) != null, $"{owner.gameObject.scene.name} 缺少 UI/{name}。");
                AssertTrue(other.Find(name) == null, $"{other.gameObject.scene.name} 不应包含 UI/{name}。");
            }
        }

        /// <summary>核对大厅与棋盘界面归属、单局组件接线与共享配色，返回棋盘面板供渲染校验复用。</summary>
        private static AuctionBoardPanel VerifySceneWiring(
            Scene mainScene, Scene boardScene, AuctionCollectibleCatalog catalog, StringBuilder report)
        {
            foreach (GameObject root in mainScene.GetRootGameObjects())
            {
                AssertTrue(root.GetComponentInChildren<BoardDisclosureSync>(true) == null, "大厅不应提前创建 BoardDisclosureSync。");
                AssertTrue(root.GetComponentInChildren<AuctionMatchBootstrap>(true) == null, "大厅不应提前创建 AuctionMatchBootstrap。");
            }

            GameObject mainUI = FindRootGameObject(mainScene, "UI");
            GameObject boardUI = FindRootGameObject(boardScene, "UI");
            AssertTrue(mainUI != null && boardUI != null, "大厅和棋盘场景都应包含 UI 根物体。");
            VerifyExclusivePanels(mainUI.transform, boardUI.transform,
                "AuctionLobbyUI", "CharacterSelectionUI", "AuctionCatalogUI", "AuctionTutorialUI");
            VerifyExclusivePanels(boardUI.transform, mainUI.transform,
                "MainAuctionUI", "AuctionBidUI", "ClueHistoryUI", "AuctionPhaseTransitionUI", "AuctionSettlementUI", "AuctionVictoryRewardUI");
            AssertTrue(boardUI.transform.Find("MainAuctionUI").gameObject.activeInHierarchy, "棋盘场景应默认显示 MainAuctionUI。");
            VerifyGameBootstrap(mainScene, mainUI);
            VerifySceneReferences(mainUI.GetComponent<GameUIManager>());
            VerifySceneReferences(boardUI.GetComponent<MatchUIManager>());
            VerifySceneReferences(boardUI.GetComponent<AuctionBoardNavigation>());

            GameObject syncGo = FindRootGameObject(boardScene, "BoardDisclosureSync");
            AssertTrue(syncGo != null && syncGo.activeSelf, "AuctionBoardScene 根层级缺少激活的 BoardDisclosureSync 物体。");

            NetworkObject netObj = syncGo.GetComponent<NetworkObject>();
            BoardDisclosureSync sync = syncGo.GetComponent<BoardDisclosureSync>();
            AssertTrue(netObj != null && sync != null, "BoardDisclosureSync 物体缺少 NetworkObject 或 BoardDisclosureSync 组件。");
            AssertTrue(ReferenceEquals(sync.Catalog, catalog), "BoardDisclosureSync.Catalog 应指向 AuctionCollectibleCatalog.asset。");

            GameObject bootstrapGo = FindRootGameObject(boardScene, "AuctionMatchBootstrap");
            AssertTrue(bootstrapGo != null && bootstrapGo.activeSelf, "AuctionBoardScene 根层级缺少激活的 AuctionMatchBootstrap 物体。");

            AuctionMatchBootstrap bootstrap = bootstrapGo.GetComponent<AuctionMatchBootstrap>();
            AssertTrue(bootstrap != null, "AuctionMatchBootstrap 物体缺少 AuctionMatchBootstrap 组件。");
            var phaseSettings = GetPrivateField<AuctionPhaseSettings>(bootstrap, "phaseSettings");
            AssertTrue(phaseSettings != null && AssetDatabase.GetAssetPath(phaseSettings) == PhaseSettingsPath,
                "单局装配根应绑定 AuctionPhaseSettings.asset。");
            AssertTrue(GetPrivateField<MatchUIManager>(bootstrap, "matchUI") == boardUI.GetComponent<MatchUIManager>(),
                "单局装配根缺少棋盘界面管理器。");
            AssertTrue(ReferenceEquals(bootstrap.DisclosureSync, sync), "AuctionMatchBootstrap.DisclosureSync 应绑定场景中的 BoardDisclosureSync。");

            AuctionCollectibleCatalog bootstrapCatalog = GetPrivateField<AuctionCollectibleCatalog>(bootstrap, "catalog");
            AssertTrue(ReferenceEquals(bootstrapCatalog, catalog), "AuctionMatchBootstrap.catalog 应指向 AuctionCollectibleCatalog.asset。");

            Transform boardTransform = boardUI.transform.Find("MainAuctionUI/Layout/Blind Box Board");
            AssertTrue(boardTransform != null, "未找到 UI/MainAuctionUI/Layout/Blind Box Board。");

            AuctionBoardPanel boardPanel = boardTransform.GetComponent<AuctionBoardPanel>();
            AssertTrue(boardPanel != null, "Blind Box Board 未挂载 AuctionBoardPanel。");
            AssertTrue(ReferenceEquals(bootstrap.BoardPanel, boardPanel), "AuctionMatchBootstrap.BoardPanel 应绑定 Blind Box Board 上的 AuctionBoardPanel。");

            GridLayoutGroup cellsGrid = GetPrivateField<GridLayoutGroup>(boardPanel, "cellsGrid");
            RectTransform footprintsRoot = GetPrivateField<RectTransform>(boardPanel, "itemFootprintsRoot");
            AuctionBoardItemTile tilePrefab = GetPrivateField<AuctionBoardItemTile>(boardPanel, "tilePrefab");
            AuctionBoardItemTile expectedTilePrefab = AssetDatabase.LoadAssetAtPath<AuctionBoardItemTile>(TilePrefabAssetPath);
            AuctionQualityPalette expectedPalette = AssetDatabase.LoadAssetAtPath<AuctionQualityPalette>(QualityPaletteAssetPath);

            AssertTrue(expectedPalette != null, $"未能加载共享品质配色资产：{QualityPaletteAssetPath}");
            AssertTrue(ReferenceEquals(boardPanel.QualityPalette, expectedPalette), $"AuctionBoardPanel.qualityPalette 应指向 {QualityPaletteAssetPath}。");

            Transform catalogTransform = mainUI.transform.Find("AuctionCatalogUI");
            AuctionCatalogPanel catalogPanel = catalogTransform != null ? catalogTransform.GetComponent<AuctionCatalogPanel>() : null;
            AssertTrue(catalogPanel != null, "未找到 UI/AuctionCatalogUI 上的 AuctionCatalogPanel。");
            AuctionQualityPalette catalogPalette = GetPrivateField<AuctionQualityPalette>(catalogPanel, "qualityPalette");
            AssertTrue(ReferenceEquals(catalogPalette, expectedPalette), $"AuctionCatalogPanel.qualityPalette 应与棋盘共用同一份 {QualityPaletteAssetPath}。");

            AssertTrue(cellsGrid != null && cellsGrid.transform.childCount == 120, "AuctionBoardPanel.cellsGrid 应绑定 12×10（120 格）的 Cells 节点。");
            AssertTrue(footprintsRoot != null && footprintsRoot.childCount == 0, "Item Footprints 不应残留静态美术样板子物体。");
            AssertTrue(tilePrefab != null && ReferenceEquals(tilePrefab, expectedTilePrefab), $"AuctionBoardPanel.tilePrefab 应指向 {TilePrefabAssetPath}。");

            var settlementBoard = GetPrivateField<AuctionBoardPanel>(boardUI.GetComponent<MatchUIManager>(), "settlementBoard");
            AssertTrue(settlementBoard.transform.IsChildOf(boardUI.transform.Find("AuctionSettlementUI")) &&
                settlementBoard.QualityPalette == expectedPalette &&
                GetPrivateField<AuctionBoardItemTile>(settlementBoard, "tilePrefab") == expectedTilePrefab,
                "结算页应使用独立棋盘并复用藏品预制体及品质配色。");
            AssertTrue(GetPrivateField<GridLayoutGroup>(settlementBoard, "cellsGrid").transform.childCount == 120 &&
                GetPrivateField<RectTransform>(settlementBoard, "itemFootprintsRoot").childCount == 0,
                "结算页应包含 120 个背景格和空的藏品渲染层。");

            report.AppendLine("- 大厅与棋盘界面已分离，棋盘场景的同步、单局装配、棋盘面板、共享配色与预制体引用校验通过");
            return boardPanel;
        }

        /// <summary>确认组件引用的场景物体属于当前场景，数据配置来自已保存的资产。</summary>
        private static void VerifySceneReferences(MonoBehaviour source)
        {
            AssertTrue(source != null, "场景缺少待校验的组件。");
            using var serialized = new SerializedObject(source);
            var property = serialized.GetIterator();
            while (property.NextVisible(true))
            {
                if (property.propertyType != SerializedPropertyType.ObjectReference || property.name == "m_Script")
                    continue;

                var target = property.objectReferenceValue;
                if (target is ScriptableObject && AssetDatabase.Contains(target)) continue;
                var owner = target is Component component ? component.gameObject : target as GameObject;
                AssertTrue(owner != null && owner.scene == source.gameObject.scene,
                    $"{source.GetType().Name}.{property.name} 未绑定到所在场景的物体。");
            }
        }

        /// <summary>核对主装配根的跨组件依赖和开局配置，防止引用迁移后漏接。</summary>
        private static void VerifyGameBootstrap(Scene mainScene, GameObject mainUI)
        {
            GameObject root = FindRootGameObject(mainScene, "AuctionGameBootstrap");
            AssertTrue(root != null && root.activeSelf, "主场景缺少启用的 AuctionGameBootstrap。");
            var game = root.GetComponent<AuctionGameBootstrap>();
            AssertTrue(game != null && game.enabled, "主装配根组件未启用。");
            VerifySceneReferences(game);
            AssertTrue(GetPrivateField<GameUIManager>(game, "gameUI") == mainUI.GetComponent<GameUIManager>(),
                "主场景装配根缺少全局界面管理器。");
            AssertTrue(GetPrivateField<AuctionBoardSceneFlow>(game, "sceneFlow") == mainUI.GetComponent<AuctionBoardSceneFlow>(),
                "主装配根应注入 UI 上的场景流程。");
            var entry = GetPrivateField<DirectIpConnectionEntry>(game, "connection");
            AssertTrue(entry.Session != null && GetPrivateField<NetworkManager>(entry.Session, "networkManager") != null,
                "直连入口缺少会话或网络管理器。");
            var room = GetPrivateField<AuctionRoom>(game, "room");
            AssertTrue(room.GetComponent<NetworkObject>() != null, "房间缺少 NetworkObject。");
            var steam = GetPrivateField<SteamConnectionEntry>(game, "steamConnection");
            AssertTrue(steam != null && steam.gameObject == entry.Session.gameObject &&
                GetPrivateField<NetworkSession>(steam, "session") == entry.Session &&
                GetPrivateField<AuctionRoom>(steam, "room") == room,
                "Steam 入口应挂在会话对象上，并与直连入口共用会话和房间。");
            var steamTransport = GetPrivateField<SteamNetworkTransport>(steam, "transport");
            AssertTrue(steamTransport != null && steamTransport.gameObject == entry.Session.gameObject,
                "Steam 入口应引用会话对象上的 Steam 传输组件。");

            var settings = GetPrivateField<AuctionBoardSettings>(game, "boardSettings");
            AssertTrue(settings.Columns is >= 1 and <= 30 && settings.Rows is >= 1 and <= 30 &&
                settings.MinTargetCells >= 0 && settings.MinTargetCells <= settings.MaxTargetCells &&
                settings.MaxTargetCells <= settings.Columns * settings.Rows,
                "共用棋盘配置的尺寸或目标占格区间无效。");
        }

        /// <summary>在临时隔离克隆面板上验证 BoardView 空盘、不泄露未揭示轮廓、逐级增量升级、全盘揭示、动态尺寸与清空回收。</summary>
        private static void VerifyBoardPanelRendering(
            AuctionBoardPanel sceneBoardPanel,
            AuctionCollectibleCatalog catalog,
            StringBuilder report)
        {
            GameObject tempCanvasGo = null;
            try
            {
                // 克隆场景中的 Blind Box Board 到临时画布进行离线测试，避免污染已保存场景。
                tempCanvasGo = new GameObject("Temp_BoardUIVerifyCanvas", typeof(RectTransform), typeof(Canvas));
                AuctionBoardPanel panel = UnityEngine.Object.Instantiate(sceneBoardPanel, tempCanvasGo.transform, false);
                panel.gameObject.SetActive(true);

                var view = new BoardView(catalog);
                var flow = new AuctionFlow(catalog, new System.Random(1001), new GaplessBoardGenerator(),
                    AssetDatabase.LoadAssetAtPath<AuctionPhaseSettings>(PhaseSettingsPath));
                flow.SnapshotReady += (seat, snapshot) => { if (seat == 0) view.ApplySnapshot(snapshot); };
                flow.DeltaReady += (seat, delta) => { if (seat == 0) view.ApplyDelta(delta); };

                MethodInfo onEnable = typeof(AuctionBoardPanel).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo onDisable = typeof(AuctionBoardPanel).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);

                panel.BindView(view);
                onEnable.Invoke(panel, null);

                // 1. 开局空快照：120 个背景格，0 个藏品地块。
                AuctionBoard board = flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));
                AssertEquals(120, panel.ActiveCellCount, "标准 12×10 开局快照应显示 120 个网格单元。");
                AssertEquals(0, panel.ActiveTileCount, "开局未获得任何线索前不应渲染任何藏品地块。");

                // 2. 用多格藏品检查单格定位、检索条件和轮廓升级。
                BoardItem targetItem = System.Linq.Enumerable.First(board.BoardItems, item => item.OccupiedCells.Count > 1);
                int id = targetItem.InstanceId;
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, id, Effect.Value | Effect.OccupiedCells);
                AssertEquals(0, panel.ActiveTileCount, "仅数值线索不能显示位置。");
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, id, Effect.Quality);
                AssertEquals(1, panel.ActiveTileCount, "品质线索应显示一个标记。");
                var marker = panel.ActiveTiles[0];
                var markerRect = (RectTransform)marker.transform;
                AssertTrue(marker.IsMarker && marker.IsQualityMarkVisible && !marker.IsCategoryIconVisible,
                    "仅品质线索应使用虚线和品质菱形。");
                AssertTrue(markerRect.sizeDelta == new Vector2(52, 52), "未揭示轮廓时只显示一个格子。");
                AssertApprox(2 + 56 * targetItem.Position.x, markerRect.anchoredPosition.x, "标记横坐标错误。");
                AssertApprox(-2 - 56 * targetItem.Position.y, markerRect.anchoredPosition.y, "标记纵坐标错误。");
                AuctionCatalogSearch markerSearch = default;
                marker.Clicked += criteria => markerSearch = criteria;
                marker.OnPointerClick(new PointerEventData(EventSystem.current));
                AssertTrue(markerSearch.Shape == 0 && markerSearch.Quality != 0 && markerSearch.Category == 0,
                    "单格标记不能附加 1×1 条件。");
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, id, Effect.Category);
                AssertTrue(panel.ActiveTileCount == 1 && panel.ActiveTiles[0].IsMarker &&
                    panel.ActiveTiles[0].IsCategoryIconVisible, "追加品类应在原标记上显示图标。");
                var singleIcon = GetPrivateField<Image>(panel.ActiveTiles[0], "categoryIconImage").rectTransform;
                Vector2 singleSize = singleIcon.rect.size * singleIcon.localScale.x;
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, id, Effect.Outline);
                var expanded = panel.ActiveTiles[0];
                var expandedIcon = GetPrivateField<Image>(expanded, "categoryIconImage").rectTransform;
                AssertTrue(singleSize == expandedIcon.rect.size * expandedIcon.localScale.x &&
                    expandedIcon.anchoredPosition == Vector2.zero, "多格轮廓的品类图标应保持单格大小并居中。");
                AssertTrue(panel.ActiveTileCount == 1 && !expanded.IsMarker && expanded.IsCategoryIconVisible &&
                    ((RectTransform)expanded.transform).sizeDelta != new Vector2(52, 52), "轮廓应展开为实线且保留品类。");
                board = flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, id, Effect.Category);
                AssertTrue(panel.ActiveTiles[0].IsMarker && panel.ActiveTiles[0].IsCategoryIconVisible &&
                    !panel.ActiveTiles[0].IsQualityMarkVisible, "仅品类应显示中性虚线图标。");
                board = flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));

                // 3. 逐级增量揭示另一件藏品：Outline -> +Quality -> +Category -> +Identity。
                BoardItem progressiveItem = board.BoardItems[1];
                AssertTrue(catalog.TryGetById(progressiveItem.CollectibleId, out AuctionCollectibleCatalog.Entry entry),
                    "测试藏品必须存在于目录中。");

                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, progressiveItem.InstanceId, Effect.Outline);
                AssertEquals(1, panel.ActiveTileCount, "仅揭示 Outline 后应恰好渲染 1 个藏品地块。");
                AuctionBoardItemTile tile = panel.ActiveTiles[0];
                AssertTrue(tile.GetComponent<Image>().raycastTarget, "已揭示的地块应能响应点击。");
                AuctionCatalogSearch search = default;
                int clicks = 0;
                panel.CatalogRequested += criteria =>
                {
                    search = criteria;
                    clicks++;
                };
                var pointer = new PointerEventData(EventSystem.current);
                tile.OnPointerClick(pointer);
                AssertEquals(AuctionCatalogIndex.ShapeFlagFromGridSize(entry.GridSize), search.Shape, "轮廓检索尺寸错误。");
                AssertTrue(search.Quality == 0 && search.Category == 0, "轮廓检索不得包含未知品质和品类。");
                AssertEquals(progressiveItem.InstanceId, tile.InstanceId, "渲染地块实例 ID 不匹配。");
                AssertTrue(!tile.IsMarker && !tile.IsGridIconVisible && !tile.IsCategoryIconVisible && !tile.IsQualityMarkVisible,
                    "仅 Outline 态不应显示图标或品质菱形。");

                // 核对像素坐标与尺寸公式（padding=2, cell=52, spacing=4）。
                var tileRect = (RectTransform)tile.transform;
                float expectedX = 2f + progressiveItem.Position.x * 56f;
                float expectedY = -(2f + progressiveItem.Position.y * 56f);
                float expectedW = entry.GridSize.x * 52f + (entry.GridSize.x - 1) * 4f;
                float expectedH = entry.GridSize.y * 52f + (entry.GridSize.y - 1) * 4f;
                AssertApprox(expectedX, tileRect.anchoredPosition.x, "地块左上 X 像素坐标与网格不对齐。");
                AssertApprox(expectedY, tileRect.anchoredPosition.y, "地块左上 Y 像素坐标与网格不对齐。");
                AssertApprox(expectedW, tileRect.sizeDelta.x, "地块宽度像素尺寸与占格不对齐。");
                AssertApprox(expectedH, tileRect.sizeDelta.y, "地块高度像素尺寸与占格不对齐。");

                Color outlineBorder = panel.QualityPalette.OutlineBorderColor;
                AssertColorApprox(outlineBorder, tile.BorderColor, "纯 Outline 态外边框应为中性轮廓色。");

                // 升级至 Outline + Quality：品质色 + 菱形。
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, progressiveItem.InstanceId, Effect.Quality);
                AssertEquals(1, panel.ActiveTileCount, "追加 Quality 不应增加重复地块。");
                tile = panel.ActiveTiles[0];
                tile.OnPointerClick(pointer);
                AssertEquals(AuctionCatalogIndex.QualityFlagFromValue(entry.Quality), search.Quality, "品质检索条件错误。");
                AssertTrue(search.Category == 0, "未揭示的品类应保持全部。");
                AssertTrue(tile.IsQualityMarkVisible && !tile.IsCategoryIconVisible && !tile.IsGridIconVisible,
                    "Outline + Quality 态应显示品质菱形并隐藏图标。");
                AssertTrue(!ColorsApprox(outlineBorder, tile.BorderColor), "Outline + Quality 态应切换为品质边框色。");

                // 升级至 Outline + Quality + Category：品类图标替换菱形。
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, progressiveItem.InstanceId, Effect.Category);
                tile = panel.ActiveTiles[0];
                tile.OnPointerClick(pointer);
                AssertEquals(AuctionCatalogIndex.CategoryFlagFromValue(entry.CategoryId), search.Category, "品类检索条件错误。");
                AssertEquals(3, clicks, "重复利用地块后每次点击只应触发一次图鉴检索。");
                AssertTrue(!search.CollectibleId.HasValue, "仅知道轮廓、品质和品类时不能传出目录编号。");
                AssertTrue(tile.IsCategoryIconVisible && !tile.IsQualityMarkVisible && !tile.IsGridIconVisible,
                    "Outline + Quality + Category 态应显示品类图标并隐藏菱形。");

                // 升级至 FullInformation（含 Identity）：格子图标替换品类图标。
                ApplySyntheticDelta(view, view.RoundId, view.Version + 1, progressiveItem.InstanceId, Effect.Identity | Effect.Value);
                tile = panel.ActiveTiles[0];
                tile.OnPointerClick(pointer);
                AssertTrue(search.CollectibleId == entry.Id, "身份揭示后应传出真实目录编号。");
                var exact = new AuctionCatalogIndex(catalog.Entries).Find(search.Shape, search.Quality, search.Category, search.CollectibleId);
                AssertTrue(exact.Indices.Count == 1 && catalog.Entries[exact.Indices[0]].Id == entry.Id &&
                    exact.Average == entry.Value, "图鉴应仅展示已揭示藏品及其自身价值。");
                AssertTrue(tile.IsGridIconVisible && !tile.IsCategoryIconVisible && !tile.IsQualityMarkVisible,
                    "Identity 揭示后应显示 GridIcon 并隐藏品类图标与品质菱形。");

                // 4. 开启同布局新一局以与 AuctionFlow 版本号对齐，验证界面停用期间收到全盘揭示，重新启用后立即补刷全部 46 件藏品。
                board = flow.StartRound(new BoardGenerationRequest(12, 10, 101, 42));
                AssertEquals(0, panel.ActiveTileCount, "新局开局快照应重置回 0 个地块。");

                onDisable.Invoke(panel, null);
                AssertEquals(0, GetEventSubscriberCount(view, "Changed"), "停用棋盘面板后应退订 BoardView.Changed。");

                flow.RevealAll();
                AssertEquals(0, panel.ActiveTileCount, "停用期间不应触发无谓重绘。");

                onEnable.Invoke(panel, null);
                AssertEquals(1, GetEventSubscriberCount(view, "Changed"), "重新启用后应恢复订阅 BoardView.Changed。");
                AssertEquals(board.BoardItems.Count, panel.ActiveTileCount, "RevealAll 后重新启用应渲染全部 46 件藏品。");
                for (int i = 0; i < panel.ActiveTiles.Count; i++)
                    AssertTrue(panel.ActiveTiles[i].IsGridIconVisible, $"全盘揭示后第 {i} 件应显示完整图标。");

                // 5. 动态非标准尺寸（6×5）适配与 Clear() 回收还原。
                AuctionBoard smallBoard = flow.StartRound(new BoardGenerationRequest(6, 5, 24, 9));
                AssertEquals(30, panel.ActiveCellCount, "6×5 棋盘应激活 30 个背景网格单元。");
                AssertEquals(0, panel.ActiveTileCount, "新局开局快照应回收上一局全部地块。");
                flow.RevealAll();
                AssertEquals(smallBoard.BoardItems.Count, panel.ActiveTileCount, "6×5 棋盘全盘揭示后地块数应与件数一致。");

                view.Clear();
                AssertEquals(0, panel.ActiveTileCount, "BoardView.Clear() 后应回收全部地块。");
                AssertEquals(120, panel.ActiveCellCount, "清空视图后应恢复默认 12×10 空白网格。");

                panel.UnbindView();
                AssertTrue(panel.BoundView == null, "UnbindView 后 BoundView 应为空。");
                AssertEquals(0, GetEventSubscriberCount(view, "Changed"), "UnbindView 后不得残留 BoardView.Changed 订阅。");
            }
            finally
            {
                if (tempCanvasGo != null)
                    UnityEngine.Object.DestroyImmediate(tempCanvasGo);
            }

            report.AppendLine("- BoardView 渲染与披露边界校验：空盘、单格虚线、轮廓升级、图鉴检索、隐藏补刷、46 件全盘揭示、6×5 动态网格与对象池回收全部通过");
        }

        /// <summary>校验 AuctionMatchBootstrap 对 BoardDisclosureSync.ViewReady / ViewReleased 的客户端接线与反订阅清理。</summary>
        private static void VerifyBootstrapViewWiringAndCleanup(
            AuctionBoardPanel sceneBoardPanel,
            AuctionCollectibleCatalog catalog,
            StringBuilder report)
        {
            GameObject tempRoot = null;
            GameObject tempSyncGo = null;
            try
            {
                tempRoot = new GameObject("Temp_BootstrapViewVerify");
                // NetworkObject 在未启动监听时修改父节点会触发 NGO 报错，因此保持根级并在 finally 独立销毁。
                tempSyncGo = new GameObject("Temp_BoardDisclosureSync");
                BoardDisclosureSync sync = tempSyncGo.AddComponent<BoardDisclosureSync>();

                AuctionBoardPanel panel = UnityEngine.Object.Instantiate(sceneBoardPanel, tempRoot.transform, false);
                panel.gameObject.SetActive(true);

                AuctionMatchBootstrap bootstrap = new GameObject("Bootstrap").AddComponent<AuctionMatchBootstrap>();
                bootstrap.transform.SetParent(tempRoot.transform, false);
                bootstrap.SetCatalog(catalog);
                bootstrap.AttachBoardPanel(panel);
                bootstrap.AttachSync(sync);

                AssertEquals(1, GetEventSubscriberCount(sync, "ViewReady"), "AttachSync 后应订阅 Sync.ViewReady。");
                AssertEquals(1, GetEventSubscriberCount(sync, "ViewReleased"), "AttachSync 后应订阅 Sync.ViewReleased。");

                var mockView = new BoardView(catalog);
                InvokeEvent(sync, "ViewReady", mockView);
                AssertTrue(ReferenceEquals(panel.BoundView, mockView), "Sync.ViewReady 应将本地 BoardView 自动绑定到棋盘面板。");

                InvokeEvent(sync, "ViewReleased", mockView);
                AssertTrue(panel.BoundView == null, "Sync.ViewReleased 应解绑并清空棋盘面板。");

                MethodInfo onDisable = typeof(AuctionMatchBootstrap).GetMethod("OnDisable", BindingFlags.Instance | BindingFlags.NonPublic);
                onDisable.Invoke(bootstrap, null);
                AssertEquals(0, GetEventSubscriberCount(sync, "ViewReady"), "停用装配根后 Sync.ViewReady 应清空。");
                AssertEquals(0, GetEventSubscriberCount(sync, "ViewReleased"), "停用装配根后 Sync.ViewReleased 应清空。");
            }
            finally
            {
                if (tempRoot != null)
                    UnityEngine.Object.DestroyImmediate(tempRoot);
                if (tempSyncGo != null)
                    UnityEngine.Object.DestroyImmediate(tempSyncGo);
            }

            report.AppendLine("- AuctionMatchBootstrap 客户端视图接线校验：ViewReady 自动绑定、ViewReleased 自动解绑与停用反订阅清理全部通过");
        }

        /// <summary>通过内部构造函数构造单次增量并应用到本地 BoardView，用于精确验证单种揭示标记。</summary>
        private static void ApplySyntheticDelta(BoardView view, int roundId, int version, int instanceId, Effect addedEffect)
        {
            ConstructorInfo ctor = typeof(BoardDelta).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(int), typeof(int), typeof(Dictionary<int, Effect>), typeof(ClueEntry) },
                null);
            AssertTrue(ctor != null, "未能定位 BoardDelta 内部构造函数。");

            var delta = (BoardDelta)ctor.Invoke(new object[]
            {
                roundId,
                version,
                new Dictionary<int, Effect> { { instanceId, addedEffect } },
                null
            });
            view.ApplyDelta(delta);
        }

        /// <summary>按名称查找指定场景的根物体。</summary>
        private static GameObject FindRootGameObject(Scene scene, string name)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                if (roots[i].name == name)
                    return roots[i];
            }

            return null;
        }

        /// <summary>读取目标对象的私有实例字段。</summary>
        private static T GetPrivateField<T>(object target, string fieldName)
        {
            FieldInfo field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            AssertTrue(field != null, $"类型 {target.GetType().Name} 缺少私有字段 {fieldName}。");
            return (T)field.GetValue(target);
        }

        /// <summary>读取指定事件的当前订阅者数量。</summary>
        private static int GetEventSubscriberCount(object target, string eventName)
        {
            FieldInfo field = target.GetType().GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            var del = field?.GetValue(target) as Delegate;
            return del == null ? 0 : del.GetInvocationList().Length;
        }

        /// <summary>在离线校验中触发目标对象上的单参数事件。</summary>
        private static void InvokeEvent<TArg>(object target, string eventName, TArg arg)
        {
            FieldInfo field = target.GetType().GetField(eventName, BindingFlags.Instance | BindingFlags.NonPublic);
            var handler = field?.GetValue(target) as Action<TArg>;
            handler?.Invoke(arg);
        }

        /// <summary>判断两个颜色各通道是否近似相等。</summary>
        private static bool ColorsApprox(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.01f &&
            Mathf.Abs(a.g - b.g) < 0.01f &&
            Mathf.Abs(a.b - b.b) < 0.01f &&
            Mathf.Abs(a.a - b.a) < 0.01f;

        /// <summary>断言两个颜色近似一致。</summary>
        private static void AssertColorApprox(Color expected, Color actual, string message)
        {
            if (!ColorsApprox(expected, actual))
                throw new InvalidOperationException($"[校验失败] {message} (expected={expected}, actual={actual})");
        }

        /// <summary>断言两个浮点数在 0.05 像素容差内一致。</summary>
        private static void AssertApprox(float expected, float actual, string message)
        {
            if (Mathf.Abs(expected - actual) > 0.05f)
                throw new InvalidOperationException($"[校验失败] {message} (expected={expected}, actual={actual})");
        }

        /// <summary>断言布尔条件为真。</summary>
        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException($"[校验失败] {message}");
        }

        /// <summary>断言两个值相等。</summary>
        private static void AssertEquals<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new InvalidOperationException($"[校验失败] {message} (expected={expected}, actual={actual})");
        }
    }
}
