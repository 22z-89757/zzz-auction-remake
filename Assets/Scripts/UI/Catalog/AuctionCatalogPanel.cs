using System;
using System.Collections.Generic;
using System.Globalization;
using AuctionRemake.Data;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>连接拍卖图鉴、筛选选项和可复用的两列卡片列表。</summary>
    public sealed class AuctionCatalogPanel : MonoBehaviour
    {
        /// <summary>关联一个占格选项及列表共用的占格图，零尺寸表示全部。</summary>
        [Serializable]
        private sealed class ShapeOption
        {
            public Vector2Int size;
            public Button button;
            public Image surface;
            public Image icon;
        }

        /// <summary>关联一个稀有度或品类选项，零值表示全部。</summary>
        [Serializable]
        private sealed class FilterOption
        {
            public int value;
            public Button button;
            public Image surface;
        }

        private const int Columns = 2;
        private const int BufferedRows = 1;
        private static readonly ProfilerMarker OpenMarker = new("AuctionCatalog.Open");
        private static readonly ProfilerMarker FilterMarker = new("AuctionCatalog.Filter");
        private static readonly ProfilerMarker VisibleMarker = new("AuctionCatalog.RefreshVisible");
        private static readonly ProfilerMarker BindMarker = new("AuctionCatalog.BindCard");

        [SerializeField] private AuctionCollectibleCatalog catalog;
        [SerializeField] private AuctionCatalogCard cardPrefab;
        [SerializeField] private ScrollRect scroll;
        [SerializeField] private GameObject filterPanel;
        [SerializeField] private Text averageCaption;
        [SerializeField] private Text averageValue;
        [SerializeField] private GameObject emptyMessage;
        [SerializeField] private ShapeOption[] shapeOptions;
        [SerializeField] private FilterOption[] qualityOptions;
        [SerializeField] private FilterOption[] categoryOptions;
        [SerializeField] private AuctionQualityPalette qualityPalette;
        [SerializeField] private Color optionColor;
        [SerializeField] private Color selectedColor;
        [SerializeField] private Vector2 listPadding = new(10, 9);
        [SerializeField] private Vector2 cardSpacing = new(8, 11);

        private readonly Dictionary<Vector2Int, Sprite> shapeIcons = new();
        private readonly Dictionary<int, AuctionCatalogCard> visibleCards = new();
        private readonly Stack<AuctionCatalogCard> availableCards = new();
        private AuctionCatalogIndex index;
        private AuctionCatalogIndex.Result result;
        private string[] valueDisplays;
        private Vector2 cardSize;
        private AuctionCatalogShapeFilter allConfiguredShapes;
        private AuctionCatalogQualityFilter allConfiguredQualities;
        private AuctionCatalogCategoryFilter allConfiguredCategories;
        private int? exactId;
        private AuctionCatalogShapeFilter selectedShapes;
        private AuctionCatalogQualityFilter selectedQualities;
        private AuctionCatalogCategoryFilter selectedCategories;
        private int visibleStart;
        private int visibleEnd;
        private float viewportHeight;

        /// <summary>连接场景按钮和滚动事件，并缓存占格图与多选全集掩码。</summary>
        private void Awake()
        {
            cardSize = ((RectTransform)cardPrefab.transform).sizeDelta;
            foreach (var option in shapeOptions)
            {
                if (option.icon != null)
                    shapeIcons.Add(option.size, option.icon.sprite);
                var flag = AuctionCatalogIndex.ShapeFlagFromGridSize(option.size);
                allConfiguredShapes |= flag;
                option.button.onClick.AddListener(() => ToggleShape(flag));
            }

            foreach (var option in qualityOptions)
            {
                var flag = AuctionCatalogIndex.QualityFlagFromValue(option.value);
                allConfiguredQualities |= flag;
                option.button.onClick.AddListener(() => ToggleQuality(flag));
            }

            foreach (var option in categoryOptions)
            {
                var flag = AuctionCatalogIndex.CategoryFlagFromValue(option.value);
                allConfiguredCategories |= flag;
                option.button.onClick.AddListener(() => ToggleCategory(flag));
            }

            scroll.onValueChanged.AddListener(OnScroll);
        }

        /// <summary>先写入本次入口的条件，再显示图鉴，避免先绘制一帧全部藏品。</summary>
        public void Open(AuctionCatalogSearch search)
        {
            exactId = search.CollectibleId;
            selectedShapes = search.Shape;
            selectedQualities = search.Quality;
            selectedCategories = search.Category;
            if (isActiveAndEnabled)
            {
                filterPanel.SetActive(false);
                ApplySelection();
            }
            else
                gameObject.SetActive(true);
        }

        /// <summary>首次显示时构建目录索引，并应用本次打开时指定的条件。</summary>
        private void OnEnable()
        {
            using var marker = OpenMarker.Auto();
            if (index == null)
            {
                var entries = catalog.Entries;
                index = new AuctionCatalogIndex(entries);
                valueDisplays = new string[entries.Count];
                for (int i = 0; i < entries.Count; i++)
                    valueDisplays[i] = entries[i]?.Value.ToString("N0", CultureInfo.InvariantCulture);
            }

            filterPanel.SetActive(false);
            ApplySelection();
        }

        /// <summary>关闭时清除本次检索，普通入口下次从完整图鉴开始。</summary>
        private void OnDisable()
        {
            filterPanel.SetActive(false);
            exactId = null;
            selectedShapes = AuctionCatalogShapeFilter.None;
            selectedQualities = AuctionCatalogQualityFilter.None;
            selectedCategories = AuctionCatalogCategoryFilter.None;
        }

        /// <summary>当画布布局改变视口高度时，更新可见卡片范围。</summary>
        private void LateUpdate()
        {
            if (!Mathf.Approximately(viewportHeight, scroll.viewport.rect.height))
                RefreshVisible();
        }

        /// <summary>切换占格形状筛选标记，点击「全部」、取消最后一项或全选具体项时回到「全部」。</summary>
        private void ToggleShape(AuctionCatalogShapeFilter flag)
        {
            var next = (AuctionCatalogShapeFilter)ToggleMask((int)selectedShapes, (int)flag, (int)allConfiguredShapes);
            Select(next, selectedQualities, selectedCategories);
        }

        /// <summary>切换品质筛选标记，点击「全部」、取消最后一项或全选具体项时回到「全部」。</summary>
        private void ToggleQuality(AuctionCatalogQualityFilter flag)
        {
            var next = (AuctionCatalogQualityFilter)ToggleMask((int)selectedQualities, (int)flag, (int)allConfiguredQualities);
            Select(selectedShapes, next, selectedCategories);
        }

        /// <summary>切换品类筛选标记，点击「全部」、取消最后一项或全选具体项时回到「全部」。</summary>
        private void ToggleCategory(AuctionCatalogCategoryFilter flag)
        {
            var next = (AuctionCatalogCategoryFilter)ToggleMask((int)selectedCategories, (int)flag, (int)allConfiguredCategories);
            Select(selectedShapes, selectedQualities, next);
        }

        /// <summary>按位切换多选掩码；0 表示「全部」，具体选项全部选中时自动归并为「全部」。</summary>
        private static int ToggleMask(int current, int clicked, int allConfigured)
        {
            if (clicked == 0)
                return 0;

            int next = current ^ clicked;
            return allConfigured != 0 && next == allConfigured ? 0 : next;
        }

        /// <summary>判断某选项按钮在当前多选掩码下是否应显示选中态；处于「全部」时该组所有按钮均高亮。</summary>
        private static bool IsOptionSelected(int currentMask, int optionFlag) =>
            currentMask == 0 || (currentMask & optionFlag) != 0;

        /// <summary>应用变化的多选筛选条件，条件未变时保留当前滚动位置。</summary>
        private void Select(
            AuctionCatalogShapeFilter shapes,
            AuctionCatalogQualityFilter qualities,
            AuctionCatalogCategoryFilter categories)
        {
            // 玩家主动筛选后退出单件查看，恢复普通候选查询。
            if (!exactId.HasValue && shapes == selectedShapes && qualities == selectedQualities && categories == selectedCategories)
                return;
            exactId = null;

            using var marker = FilterMarker.Auto();
            selectedShapes = shapes;
            selectedQualities = qualities;
            selectedCategories = categories;
            ApplySelection();
        }

        /// <summary>用一次位掩码筛选更新选中态、统计与列表，并从结果顶部开始显示。</summary>
        private void ApplySelection()
        {
            foreach (var option in shapeOptions)
            {
                int flag = (int)AuctionCatalogIndex.ShapeFlagFromGridSize(option.size);
                option.surface.color = IsOptionSelected((int)selectedShapes, flag) ? selectedColor : optionColor;
            }

            foreach (var option in qualityOptions)
            {
                int flag = (int)AuctionCatalogIndex.QualityFlagFromValue(option.value);
                option.surface.color = IsOptionSelected((int)selectedQualities, flag) ? selectedColor : optionColor;
            }

            foreach (var option in categoryOptions)
            {
                int flag = (int)AuctionCatalogIndex.CategoryFlagFromValue(option.value);
                option.surface.color = IsOptionSelected((int)selectedCategories, flag) ? selectedColor : optionColor;
            }

            result = index.Find(selectedShapes, selectedQualities, selectedCategories, exactId);
            averageCaption.text = exactId.HasValue ? "藏品价值" :
                                  selectedShapes == AuctionCatalogShapeFilter.None &&
                                  selectedQualities == AuctionCatalogQualityFilter.None &&
                                  selectedCategories == AuctionCatalogCategoryFilter.None
                ? "所有藏品平均价值" : "当前藏品平均价值";
            NumberText.Set(averageValue, result.AverageDisplay);
            emptyMessage.SetActive(result.Indices.Count == 0);

            RecycleOutside(0, 0);
            visibleStart = visibleEnd = 0;
            int rows = (result.Indices.Count + Columns - 1) / Columns;
            float height = rows > 0 ? listPadding.y * 2 + rows * cardSize.y + (rows - 1) * cardSpacing.y : 0;
            scroll.StopMovement();
            scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
            var position = scroll.content.anchoredPosition;
            position.y = 0;
            scroll.content.anchoredPosition = position;
            scroll.verticalNormalizedPosition = 1f;
            RefreshVisible();
        }

        /// <summary>滚动时根据内容位置更新卡片池。</summary>
        private void OnScroll(Vector2 position)
        {
            if (isActiveAndEnabled)
                RefreshVisible();
        }

        /// <summary>保留可见行及相邻缓冲行，仅绑定新进入范围的条目。</summary>
        private void RefreshVisible()
        {
            using var marker = VisibleMarker.Auto();
            viewportHeight = scroll.viewport.rect.height;
            float maxOffset = Mathf.Max(0, scroll.content.rect.height - viewportHeight);
            float offset = Mathf.Clamp(scroll.content.anchoredPosition.y, 0, maxOffset);
            float rowStride = cardSize.y + cardSpacing.y;
            int firstRow = Mathf.Max(0, Mathf.FloorToInt((offset - listPadding.y) / rowStride) - BufferedRows);
            int afterLastRow = Mathf.FloorToInt((offset + viewportHeight - listPadding.y) / rowStride) + 1 + BufferedRows;
            int start = Mathf.Min(result.Indices.Count, firstRow * Columns);
            int end = Mathf.Min(result.Indices.Count, Mathf.Max(start, afterLastRow * Columns));
            if (start == visibleStart && end == visibleEnd)
                return;

            RecycleOutside(start, end);
            for (int i = start; i < end; i++)
            {
                if (!visibleCards.ContainsKey(i))
                    ShowCard(i);
            }

            visibleStart = start;
            visibleEnd = end;
        }

        /// <summary>回收新范围之外的卡片，保留两个范围重叠的部分。</summary>
        private void RecycleOutside(int start, int end)
        {
            for (int i = visibleStart; i < visibleEnd; i++)
            {
                if (i >= start && i < end)
                    continue;

                var card = visibleCards[i];
                visibleCards.Remove(i);
                availableCards.Push(card);
                card.gameObject.SetActive(false);
            }

        }

        /// <summary>给结果位置绑定一张可复用卡片，并按行列定位。</summary>
        private void ShowCard(int resultIndex)
        {
            using var marker = BindMarker.Auto();
            var card = availableCards.Count > 0 ? availableCards.Pop() : Instantiate(cardPrefab, scroll.content, false);
            int entryIndex = result.Indices[resultIndex];
            var entry = catalog.Entries[entryIndex];
            Color color = qualityPalette != null
                ? qualityPalette.GetCatalogBackdropColor(entry.Quality, optionColor)
                : optionColor;
            shapeIcons.TryGetValue(entry.GridSize, out var shape);
            card.Bind(entry, valueDisplays[entryIndex], color, shape);
            ((RectTransform)card.transform).anchoredPosition = new Vector2(
                listPadding.x + resultIndex % Columns * (cardSize.x + cardSpacing.x),
                -listPadding.y - resultIndex / Columns * (cardSize.y + cardSpacing.y));
            visibleCards.Add(resultIndex, card);
            card.gameObject.SetActive(true);
        }
    }
}
