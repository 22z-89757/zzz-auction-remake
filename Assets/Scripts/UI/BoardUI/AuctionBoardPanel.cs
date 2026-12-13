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

        private readonly List<GameObject> gridCells = new();
        private readonly List<AuctionBoardItemTile> activeTiles = new();
        private readonly Stack<AuctionBoardItemTile> tilePool = new();

        private BoardView boundView;
        private bool viewSubscribed;
        private bool updatesPaused;
        private bool gridDefaultsCaptured;
        private int defaultColumns = 12;
        private int defaultRows = 10;
        private Vector2 defaultCellSize = new(52f, 52f);
        private Vector2 defaultSpacing = new(4f, 4f);
        private GameObject cellTemplate;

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
            boundView = view;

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
            if (!paused && isActiveAndEnabled) Refresh();
        }

        /// <summary>根据当前席位的可见信息重绘网格、单格标记及真实轮廓。</summary>
        public void Refresh()
        {
            if (updatesPaused && boundView != null) return;
            EnsureGridDefaultsCaptured();
            RecycleActiveTiles();

            int width = boundView?.Width ?? 0;
            int height = boundView?.Height ?? 0;
            ConfigureGrid(width, height, out Vector2 cellSize, out Vector2 spacing, out RectOffset padding);

            if (boundView == null || width <= 0 || height <= 0 || itemFootprintsRoot == null || tilePrefab == null)
                return;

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
        }

        /// <summary>销毁时彻底解除视图订阅。</summary>
        private void OnDestroy()
        {
            UnsubscribeView();
            boundView = null;
        }

        /// <summary>订阅当前 BoardView 的变更通知。</summary>
        private void SubscribeView()
        {
            if (viewSubscribed || boundView == null) return;
            boundView.Changed += Refresh;
            viewSubscribed = true;
        }

        /// <summary>取消当前 BoardView 的变更通知订阅。</summary>
        private void UnsubscribeView()
        {
            if (!viewSubscribed || boundView == null) return;
            boundView.Changed -= Refresh;
            viewSubscribed = false;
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
            return tile;
        }

        /// <summary>回收当前全部活跃地块回对象池，避免增量刷新产生实例化抖动。</summary>
        private void RecycleActiveTiles()
        {
            for (int i = activeTiles.Count - 1; i >= 0; i--)
            {
                AuctionBoardItemTile tile = activeTiles[i];
                if (tile == null) continue;
                tile.gameObject.SetActive(false);
                tilePool.Push(tile);
            }

            activeTiles.Clear();
        }
    }
}
