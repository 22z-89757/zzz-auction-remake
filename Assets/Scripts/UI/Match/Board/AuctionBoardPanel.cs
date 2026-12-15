using System.Collections.Generic;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>监听棋盘视图，复用地块显示单格标记或已揭示的藏品轮廓。</summary>
    [DisallowMultipleComponent]
    public sealed class AuctionBoardPanel : MonoBehaviour
    {
        private static readonly Color FallbackOutlineBorderColor = new(0.741176f, 0.713726f, 0.662745f, 1f);
        private static readonly Color FallbackOutlineSurfaceColor = new(0.12549f, 0.129412f, 0.14902f, 1f);

        [SerializeField] private GridLayoutGroup cellsGrid;
        [SerializeField] private RectTransform itemFootprintsRoot;
        [SerializeField] private AuctionBoardItemTile tilePrefab;
        [SerializeField] private AuctionQualityPalette qualityPalette;

        [Header("线索揭示闪烁效果")]
        [SerializeField, Min(1)] private int revealFlashPulseCount = 4;
        [SerializeField, Min(0.1f)] private float revealFlashPulseDuration = 0.52f;
        [SerializeField, Range(0f, 1f)] private float revealFlashOverlayAlpha = 0.78f;
        [SerializeField, Range(0f, 1f)] private float revealFlashRimAlpha = 0.95f;

        private readonly List<GameObject> gridCells = new();
        private readonly List<AuctionBoardItemTile> activeTiles = new();
        private readonly Stack<AuctionBoardItemTile> tilePool = new();
        private readonly Dictionary<int, float> activeFlashStarts = new();
        private readonly List<int> expiredFlashIds = new();
        private readonly HashSet<int> newlyFlashedIds = new();

        private BoardView boundView;
        private bool viewSubscribed;
        private bool updatesPaused;
        private bool gridDefaultsCaptured;
        private int trackedFlashRoundId;
        private int defaultColumns = 12;
        private int defaultRows = 10;
        private Vector2 defaultCellSize = new(52f, 52f);
        private Vector2 defaultSpacing = new(4f, 4f);
        private GameObject cellTemplate;

        /// <summary>获取单次线索揭示闪烁的总时长（秒）。</summary>
        private float RevealFlashTotalDuration => revealFlashPulseCount * revealFlashPulseDuration;

        /// <summary>获取当前引用的共享品质配色资产。</summary>
        public AuctionQualityPalette QualityPalette => qualityPalette;

        /// <summary>获取当前绑定的棋盘可见视图；未绑定时为空。</summary>
        public BoardView BoundView => boundView;

        /// <summary>获取当前棋盘上处于显示状态的藏品地块数量。</summary>
        public int ActiveTileCount => activeTiles.Count;

        /// <summary>获取当前处于显示状态的背景网格单元数量。</summary>
        public int ActiveCellCount { get; private set; }

        /// <summary>获取当前已渲染的只读地块列表，便于检验各藏品的呈现状态。</summary>
        public IReadOnlyList<AuctionBoardItemTile> ActiveTiles => activeTiles;

        /// <summary>点击标记或轮廓时，请求按本地可见条件打开图鉴。</summary>
        public event System.Action<AuctionCatalogSearch> CatalogRequested;

        /// <summary>左键点击任意地块时传出地块实例，供结算界面的浮动价格提示等交互监听。</summary>
        public event System.Action<AuctionBoardItemTile> TileSelected;

        /// <summary>绑定或切换 BoardView；界面隐藏时仅保存引用并在重新显示时自动补刷。</summary>
        public void BindView(BoardView view)
        {
            // 场景卸载或退出 Play Mode 时面板可能已被销毁，仅安全退订事件而不访问底层 Unity 状态。
            if (this == null)
            {
                UnsubscribeView();
                boundView = null;
                return;
            }

            if (ReferenceEquals(boundView, view))
            {
                if (isActiveAndEnabled && boundView != null)
                {
                    SubscribeView();
                    Refresh();
                }

                return;
            }

            UnsubscribeView();
            ClearActiveFlashes();
            boundView = view;
            trackedFlashRoundId = boundView?.RoundId ?? 0;

            if (isActiveAndEnabled)
            {
                if (boundView != null)
                    SubscribeView();
                Refresh();
            }
            else if (boundView == null)
            {
                RecycleActiveTiles();
            }
        }

        /// <summary>解绑当前 BoardView 并清空棋盘上所有已渲染的藏品地块。</summary>
        public void UnbindView()
        {
            BindView(null);
        }

        /// <summary>暂停重绘时保留当前网格和地块作为结算背景，重开后立即对齐新局。</summary>
        public void SetUpdatesPaused(bool paused)
        {
            updatesPaused = paused;
            if (paused)
            {
                ClearActiveFlashes();
                return;
            }
            if (isActiveAndEnabled) Refresh();
        }

        /// <summary>根据当前席位的可见信息重绘网格、单格标记及真实轮廓。</summary>
        public void Refresh()
        {
            if (updatesPaused && boundView != null) return;
            EnsureGridDefaultsCaptured();
            RecycleActiveTiles();

            int currentRound = boundView?.RoundId ?? 0;
            if (boundView == null || currentRound != trackedFlashRoundId)
            {
                activeFlashStarts.Clear();
                trackedFlashRoundId = currentRound;
            }

            int width = boundView?.Width ?? 0;
            int height = boundView?.Height ?? 0;
            ConfigureGrid(width, height, out Vector2 cellSize, out Vector2 spacing, out RectOffset padding);

            if (boundView == null || width <= 0 || height <= 0 || itemFootprintsRoot == null || tilePrefab == null)
                return;

            float now = Time.unscaledTime;
            PruneExpiredFlashes(now);

            foreach (VisibleBoardItem item in boundView.GetVisibleItems())
            {
                if (!item.Position.HasValue) continue;
                // 未知轮廓先占一个显示格，后续揭示时在同一位置展开。
                int minX = item.Position.Value.x, minY = item.Position.Value.y;
                int maxX = minX, maxY = minY;
                if (item.Outline != null)
                    ComputeBounds(item.Outline, width, height, out minX, out minY, out maxX, out maxY);
                int spanX = maxX - minX + 1;
                int spanY = maxY - minY + 1;

                Vector2 anchoredPosition = new(
                    padding.left + minX * (cellSize.x + spacing.x),
                    -(padding.top + minY * (cellSize.y + spacing.y)));
                Vector2 size = new(
                    spanX * cellSize.x + (spanX - 1) * spacing.x,
                    spanY * cellSize.y + (spanY - 1) * spacing.y);

                ResolveColors(item.Quality, out Color borderColor, out Color surfaceColor);
                AuctionBoardItemTile tile = RentTile();
                tile.gameObject.name = $"Item_{item.InstanceId}";
                float cellScale = Mathf.Min(cellSize.x / defaultCellSize.x, cellSize.y / defaultCellSize.y);
                tile.ApplyLayout(anchoredPosition, size, cellScale);
                tile.Bind(item, new Vector2Int(spanX, spanY), borderColor, surfaceColor);
                tile.gameObject.SetActive(true);
                activeTiles.Add(tile);

                // 同批次多条线索连续刷新时，保留未播完的闪烁进度避免先到线索被重绘抹掉。
                if (activeFlashStarts.TryGetValue(item.InstanceId, out float startTime))
                {
                    float elapsed = Mathf.Max(0f, now - startTime);
                    if (elapsed < RevealFlashTotalDuration)
                        StartTileFlash(tile, elapsed);
                    else
                        activeFlashStarts.Remove(item.InstanceId);
                }
            }
        }

        /// <summary>界面启用时恢复对 BoardView 的事件监听并立即与最新状态对齐。</summary>
        private void OnEnable()
        {
            if (boundView != null)
                SubscribeView();
            Refresh();
        }

        /// <summary>界面停用时退订变更事件，保留视图引用以便重新打开时即时刷新。</summary>
        private void OnDisable()
        {
            UnsubscribeView();
            ClearActiveFlashes();
        }

        /// <summary>销毁时彻底解除视图订阅。</summary>
        private void OnDestroy()
        {
            UnsubscribeView();
            ClearActiveFlashes();
            boundView = null;
        }

        /// <summary>订阅当前 BoardView 的变更与线索生效通知。</summary>
        private void SubscribeView()
        {
            if (viewSubscribed || boundView == null) return;
            boundView.Changed += Refresh;
            boundView.ClueApplied += HandleClueApplied;
            viewSubscribed = true;
        }

        /// <summary>取消当前 BoardView 的变更与线索生效通知订阅。</summary>
        private void UnsubscribeView()
        {
            if (!viewSubscribed || boundView == null) return;
            boundView.Changed -= Refresh;
            boundView.ClueApplied -= HandleClueApplied;
            viewSubscribed = false;
        }

        /// <summary>响应线索或技能在棋盘生效，为本次命中的可见藏品地块触发闪烁高亮。</summary>
        private void HandleClueApplied(IReadOnlyList<int> instanceIds)
        {
            if (updatesPaused || !isActiveAndEnabled || boundView == null || instanceIds == null || instanceIds.Count == 0)
                return;

            trackedFlashRoundId = boundView.RoundId;
            float now = Time.unscaledTime;
            newlyFlashedIds.Clear();
            for (int i = 0; i < instanceIds.Count; i++)
            {
                int id = instanceIds[i];
                activeFlashStarts[id] = now;
                newlyFlashedIds.Add(id);
            }

            for (int i = 0; i < activeTiles.Count; i++)
            {
                AuctionBoardItemTile tile = activeTiles[i];
                if (tile != null && newlyFlashedIds.Contains(tile.InstanceId))
                    StartTileFlash(tile, 0f);
            }
        }

        /// <summary>在指定地块上启动或续播揭示闪烁，并在自然结束时清理对应的活跃记录。</summary>
        private void StartTileFlash(AuctionBoardItemTile tile, float elapsedOffset)
        {
            int id = tile.InstanceId;
            float expectedStart = activeFlashStarts.TryGetValue(id, out float recorded) ? recorded : -1f;
            tile.PlayRevealFlash(
                tile.BorderColor,
                revealFlashPulseCount,
                revealFlashPulseDuration,
                revealFlashOverlayAlpha,
                revealFlashRimAlpha,
                elapsedOffset,
                () =>
                {
                    if (activeFlashStarts.TryGetValue(id, out float current) && Mathf.Approximately(current, expectedStart))
                        activeFlashStarts.Remove(id);
                });
        }

        /// <summary>移除已超过总闪烁时长的登记条目，防止重绘时复用过期记录。</summary>
        private void PruneExpiredFlashes(float now)
        {
            if (activeFlashStarts.Count == 0) return;

            float duration = RevealFlashTotalDuration;
            expiredFlashIds.Clear();
            foreach (var pair in activeFlashStarts)
            {
                if (now - pair.Value >= duration)
                    expiredFlashIds.Add(pair.Key);
            }

            for (int i = 0; i < expiredFlashIds.Count; i++)
                activeFlashStarts.Remove(expiredFlashIds[i]);
        }

        /// <summary>清空全部闪烁登记并立即停止活跃地块的闪烁动画。</summary>
        private void ClearActiveFlashes()
        {
            activeFlashStarts.Clear();
            for (int i = 0; i < activeTiles.Count; i++)
                activeTiles[i]?.StopRevealFlash();
        }

        /// <summary>缓存场景中预设的网格默认参数与单元格列表，便于不同尺寸切换与空盘还原。</summary>
        private void EnsureGridDefaultsCaptured()
        {
            if (gridDefaultsCaptured || cellsGrid == null) return;

            defaultColumns = Mathf.Max(1, cellsGrid.constraintCount);
            defaultCellSize = cellsGrid.cellSize;
            defaultSpacing = cellsGrid.spacing;

            Transform gridTransform = cellsGrid.transform;
            gridCells.Clear();
            for (int i = 0; i < gridTransform.childCount; i++)
                gridCells.Add(gridTransform.GetChild(i).gameObject);

            if (gridCells.Count > 0)
            {
                cellTemplate = gridCells[0];
                defaultRows = Mathf.Max(1, Mathf.CeilToInt((float)gridCells.Count / defaultColumns));
            }

            gridDefaultsCaptured = true;
        }

        /// <summary>按目标棋盘宽高配置背景网格，标准尺寸零分配复用原布局，非标准尺寸自动等比缩放。</summary>
        private void ConfigureGrid(
            int boardWidth,
            int boardHeight,
            out Vector2 cellSize,
            out Vector2 spacing,
            out RectOffset padding)
        {
            if (cellsGrid == null)
            {
                cellSize = defaultCellSize;
                spacing = defaultSpacing;
                padding = new RectOffset();
                ActiveCellCount = 0;
                return;
            }

            int targetColumns = boardWidth > 0 ? boardWidth : defaultColumns;
            int targetRows = boardHeight > 0 ? boardHeight : defaultRows;
            padding = cellsGrid.padding;
            spacing = defaultSpacing;

            cellsGrid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            cellsGrid.constraintCount = targetColumns;

            if (targetColumns == defaultColumns && targetRows == defaultRows)
            {
                cellSize = defaultCellSize;
            }
            else
            {
                var gridRect = (RectTransform)cellsGrid.transform;
                Vector2 containerSize = gridRect.rect.size;
                if (containerSize.x <= 0f || containerSize.y <= 0f)
                    containerSize = gridRect.sizeDelta;

                float availableWidth = Mathf.Max(1f, containerSize.x - padding.horizontal - (targetColumns - 1) * spacing.x);
                float availableHeight = Mathf.Max(1f, containerSize.y - padding.vertical - (targetRows - 1) * spacing.y);
                float side = Mathf.Max(1f, Mathf.Floor(Mathf.Min(availableWidth / targetColumns, availableHeight / targetRows)));
                cellSize = new Vector2(side, side);
            }

            cellsGrid.cellSize = cellSize;

            int requiredCells = targetColumns * targetRows;
            while (gridCells.Count < requiredCells && cellTemplate != null)
            {
                GameObject clone = Instantiate(cellTemplate, cellsGrid.transform, false);
                clone.name = $"Cell {gridCells.Count % targetColumns + 1},{gridCells.Count / targetColumns + 1}";
                gridCells.Add(clone);
            }

            int visibleCount = Mathf.Min(requiredCells, gridCells.Count);
            for (int i = 0; i < gridCells.Count; i++)
            {
                bool shouldBeActive = i < visibleCount;
                if (gridCells[i].activeSelf != shouldBeActive)
                    gridCells[i].SetActive(shouldBeActive);
            }

            ActiveCellCount = visibleCount;
        }

        /// <summary>计算藏品占格列表在棋盘范围内的最小外接格坐标。</summary>
        private static void ComputeBounds(
            IReadOnlyList<Vector2Int> cells,
            int boardWidth,
            int boardHeight,
            out int minX,
            out int minY,
            out int maxX,
            out int maxY)
        {
            minX = int.MaxValue;
            minY = int.MaxValue;
            maxX = int.MinValue;
            maxY = int.MinValue;

            for (int i = 0; i < cells.Count; i++)
            {
                Vector2Int cell = cells[i];
                if (cell.x < minX) minX = cell.x;
                if (cell.y < minY) minY = cell.y;
                if (cell.x > maxX) maxX = cell.x;
                if (cell.y > maxY) maxY = cell.y;
            }

            minX = Mathf.Clamp(minX, 0, boardWidth - 1);
            minY = Mathf.Clamp(minY, 0, boardHeight - 1);
            maxX = Mathf.Clamp(maxX, minX, boardWidth - 1);
            maxY = Mathf.Clamp(maxY, minY, boardHeight - 1);
        }

        /// <summary>从共享品质配色资产解析边框与内底板颜色，未配置资产时回退到中性轮廓配色。</summary>
        private void ResolveColors(int? quality, out Color borderColor, out Color surfaceColor)
        {
            if (qualityPalette != null)
            {
                qualityPalette.GetBoardColors(quality, out borderColor, out surfaceColor);
                return;
            }

            borderColor = FallbackOutlineBorderColor;
            surfaceColor = FallbackOutlineSurfaceColor;
        }

        /// <summary>从对象池借出或新建一个地块实例。</summary>
        private AuctionBoardItemTile RentTile()
        {
            while (tilePool.Count > 0)
            {
                AuctionBoardItemTile pooled = tilePool.Pop();
                if (pooled != null)
                    return pooled;
            }

            // 每个地块仅在创建时接线一次，回收和重绘共用该监听。
            var tile = Instantiate(tilePrefab, itemFootprintsRoot, false);
            tile.Clicked += search => CatalogRequested?.Invoke(search);
            tile.TileClicked += selected => TileSelected?.Invoke(selected);
            return tile;
        }

        /// <summary>回收当前全部活跃地块回对象池，避免增量刷新产生实例化抖动。</summary>
        private void RecycleActiveTiles()
        {
            for (int i = activeTiles.Count - 1; i >= 0; i--)
            {
                AuctionBoardItemTile tile = activeTiles[i];
                if (tile == null) continue;
                tile.StopRevealFlash();
                tile.gameObject.SetActive(false);
                tilePool.Push(tile);
            }

            activeTiles.Clear();
        }
    }
}
