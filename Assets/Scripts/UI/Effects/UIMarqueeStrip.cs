using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI.Effects
{
    /// <summary>驱动单条可配置方向、速度与字形样式的无缝循环滚动文字条，通过整体平移 Track 容器降低每帧脏标记开销。</summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class UIMarqueeStrip : MonoBehaviour
    {
        [Header("文字内容")]
        [SerializeField] private string content = "AUCTION TYCOON      BLIND BOX";
        [SerializeField] private TMP_FontAsset tmpFont;
        [SerializeField] private Material tmpMaterial;
        [SerializeField] private Font fallbackFont;
        [SerializeField] private int fontSize = 96;
        [SerializeField] private FontStyles tmpFontStyle = FontStyles.Bold;
        [SerializeField] private FontStyle fallbackFontStyle = FontStyle.Bold;
        [SerializeField] private Color textColor = new(1f, 0.94f, 0.80f, 0.06f);
        [SerializeField] private float characterSpacing = 10f;
        [SerializeField] private float horizontalStretch = 1.18f;
        [SerializeField] private float extraTileSpacing = 120f;

        [Header("滚动参数")]
        [SerializeField] private float speed = 22f;
        [SerializeField] private bool scrollRight;
        [SerializeField] private float initialOffsetRatio;

        private RectTransform rectTransform;
        private RectTransform trackRectTransform;
        private float tileWidth;
        private float scrollOffset;
        private float lastContainerWidth;
        private bool built;

        /// <summary>当前滚动偏移量（像素），便于调试或运行期检查滚动进度。</summary>
        public float CurrentScrollOffset => scrollOffset;

        /// <summary>进入运行态时构建固定排布的平铺文字块并初始化轨道偏移。</summary>
        private void Start()
        {
            BuildTiles();
        }

        /// <summary>容器宽度变化时重建平铺数量，保证任意分辨率下都无缝衔接。</summary>
        private void OnRectTransformDimensionsChange()
        {
            if (!Application.isPlaying || !built)
                return;

            float width = ((RectTransform)transform).rect.width;
            if (Mathf.Abs(width - lastContainerWidth) > 1f)
                BuildTiles();
        }

        /// <summary>每帧仅平移 Track 父容器并按单块宽度取模回绕，避免逐个修改子文字块坐标。</summary>
        private void Update()
        {
            if (!built || tileWidth <= 1f || trackRectTransform == null)
                return;

            float dir = scrollRight ? 1f : -1f;
            scrollOffset += dir * speed * Time.unscaledDeltaTime;

            // 规约到 [-tileWidth, 0) 区间，避免长时间运行产生浮点精度漂移
            scrollOffset %= tileWidth;
            if (scrollOffset > 0f)
                scrollOffset -= tileWidth;

            ApplyTrackOffset();
        }

        /// <summary>根据容器宽度与单段文字实际宽度计算平铺数量，在 Track 内一次性固定摆放所有文字块。</summary>
        public void BuildTiles()
        {
            rectTransform = (RectTransform)transform;
            EnsureTrackRoot();
            ClearExistingTiles();

            float containerWidth = Mathf.Max(rectTransform.rect.width, 1600f);
            float containerHeight = Mathf.Max(rectTransform.rect.height, fontSize * 1.4f);
            float stretch = Mathf.Max(0.5f, horizontalStretch);
            lastContainerWidth = containerWidth;

            if (tmpFont != null)
                BuildTmpTiles(containerWidth, containerHeight, stretch);
            else
                BuildLegacyTiles(containerWidth, containerHeight, stretch);

            scrollOffset = -(Mathf.Repeat(initialOffsetRatio, 1f) * tileWidth);
            built = true;
            ApplyTrackOffset();
        }

        /// <summary>使用 TextMeshPro SDF 材质构建平铺文字块，并按固定步长一次性排布在 Track 内。</summary>
        private void BuildTmpTiles(float containerWidth, float containerHeight, float stretch)
        {
            var first = CreateTmpTile("Tile_0", containerHeight, stretch);
            float measuredWidth = first.GetPreferredValues(content).x * stretch;
            tileWidth = Mathf.Max(measuredWidth + extraTileSpacing, 64f);

            var firstRt = first.rectTransform;
            firstRt.sizeDelta = new Vector2(tileWidth / stretch, containerHeight);
            firstRt.anchoredPosition = Vector2.zero;

            int totalCount = Mathf.CeilToInt(containerWidth / tileWidth) + 2;
            for (int i = 1; i < totalCount; i++)
            {
                var tile = CreateTmpTile($"Tile_{i}", containerHeight, stretch);
                var rt = tile.rectTransform;
                rt.sizeDelta = new Vector2(tileWidth / stretch, containerHeight);
                rt.anchoredPosition = new Vector2(i * tileWidth, 0f);
            }
        }

        /// <summary>当未配置 TMP 字体时回退到 Legacy Text 构建固定排布的平铺文字块。</summary>
        private void BuildLegacyTiles(float containerWidth, float containerHeight, float stretch)
        {
            if (fallbackFont == null)
                fallbackFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            var first = CreateLegacyTile("Tile_0", containerHeight, stretch);
            Canvas.ForceUpdateCanvases();
            float measuredWidth = first.preferredWidth * stretch;
            tileWidth = Mathf.Max(measuredWidth + extraTileSpacing, 64f);

            var firstRt = first.rectTransform;
            firstRt.sizeDelta = new Vector2(tileWidth / stretch, containerHeight);
            firstRt.anchoredPosition = Vector2.zero;

            int totalCount = Mathf.CeilToInt(containerWidth / tileWidth) + 2;
            for (int i = 1; i < totalCount; i++)
            {
                var tile = CreateLegacyTile($"Tile_{i}", containerHeight, stretch);
                var rt = tile.rectTransform;
                rt.sizeDelta = new Vector2(tileWidth / stretch, containerHeight);
                rt.anchoredPosition = new Vector2(i * tileWidth, 0f);
            }
        }

        /// <summary>确保用于整体平移的 Track 父容器存在且尺寸与当前滚动条对齐。</summary>
        private void EnsureTrackRoot()
        {
            var existing = transform.Find("Track");
            if (existing != null)
            {
                trackRectTransform = (RectTransform)existing;
            }
            else
            {
                var go = new GameObject("Track", typeof(RectTransform));
                go.transform.SetParent(transform, false);
                trackRectTransform = (RectTransform)go.transform;
            }

            trackRectTransform.anchorMin = Vector2.zero;
            trackRectTransform.anchorMax = Vector2.one;
            trackRectTransform.pivot = new Vector2(0.5f, 0.5f);
            trackRectTransform.offsetMin = Vector2.zero;
            trackRectTransform.offsetMax = Vector2.zero;
            trackRectTransform.localScale = Vector3.one;
        }

        /// <summary>清理旧的平铺文字块，避免重建时残留重复节点。</summary>
        private void ClearExistingTiles()
        {
            if (trackRectTransform == null)
                return;

            for (int i = trackRectTransform.childCount - 1; i >= 0; i--)
            {
                var child = trackRectTransform.GetChild(i).gameObject;
                if (Application.isPlaying)
                    Destroy(child);
                else
                    DestroyImmediate(child);
            }
        }

        /// <summary>创建单个不可交互的 TextMeshPro 文字块，应用自定义 SDF 材质、字距与横向比例。</summary>
        private TextMeshProUGUI CreateTmpTile(string tileName, float height, float stretch)
        {
            var go = new GameObject(tileName, typeof(RectTransform), typeof(CanvasRenderer), typeof(TextMeshProUGUI));
            go.transform.SetParent(trackRectTransform, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(1200f, height);
            rt.localScale = new Vector3(stretch, 1f, 1f);

            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = tmpFont;
            if (tmpMaterial != null)
                tmp.fontSharedMaterial = tmpMaterial;
            tmp.text = content;
            tmp.fontSize = fontSize;
            tmp.fontStyle = tmpFontStyle;
            tmp.color = textColor;
            tmp.characterSpacing = characterSpacing;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = false;
            tmp.raycastTarget = false;
            return tmp;
        }

        /// <summary>创建单个不可交互的 Legacy Text 备用文字块。</summary>
        private Text CreateLegacyTile(string tileName, float height, float stretch)
        {
            var go = new GameObject(tileName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.transform.SetParent(trackRectTransform, false);

            var rt = (RectTransform)go.transform;
            rt.anchorMin = new Vector2(0f, 0.5f);
            rt.anchorMax = new Vector2(0f, 0.5f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.sizeDelta = new Vector2(1000f, height);
            rt.localScale = new Vector3(stretch, 1f, 1f);

            var txt = go.GetComponent<Text>();
            txt.text = content;
            txt.font = fallbackFont;
            txt.fontSize = fontSize;
            txt.fontStyle = fallbackFontStyle;
            txt.color = textColor;
            txt.alignment = TextAnchor.MiddleLeft;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            txt.supportRichText = false;
            txt.raycastTarget = false;
            return txt;
        }

        /// <summary>将当前滚动偏移量直接应用到 Track 父容器的水平坐标上。</summary>
        private void ApplyTrackOffset()
        {
            trackRectTransform.anchoredPosition = new Vector2(scrollOffset, 0f);
        }
    }
}
