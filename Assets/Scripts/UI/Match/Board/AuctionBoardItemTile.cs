using System;
using AuctionRemake.Gameplay.Board;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>按本席可见信息绘制单格虚线标记或藏品的真实轮廓。</summary>
    [DisallowMultipleComponent]
    public sealed class AuctionBoardItemTile : MonoBehaviour, IPointerClickHandler
    {
        private static readonly Color WarmHighlightTint = new(1f, 0.98f, 0.88f, 1f);
        private static readonly Vector2 RimBasePadding = new(6f, 6f);
        private static readonly Vector2 RimPeakPadding = new(12f, 12f);

        [SerializeField] private Image borderImage;
        [SerializeField] private AuctionDashedBorder dashedBorder;
        [SerializeField] private Image surfaceImage;
        [SerializeField] private Image gridIconImage;
        [SerializeField] private Image categoryIconImage;
        [SerializeField] private Text qualityMarkLabel;
        [SerializeField] private Image revealFlashRim;
        [SerializeField] private Image revealFlashOverlay;
        private AuctionCatalogSearch search;
        private Sequence revealFlashSequence;
        public event Action<AuctionCatalogSearch> Clicked;
        /// <summary>左键点击地块时传出地块自身，供结算棋盘等需要定位地块和读取完整属性的界面使用。</summary>
        public event Action<AuctionBoardItemTile> TileClicked;

        /// <summary>鼠标左键或触摸点击地块时，只传出当前显示信息对应的检索条件并通知地块点击事件。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && isActiveAndEnabled)
            {
                Clicked?.Invoke(search);
                TileClicked?.Invoke(this);
            }
        }

        /// <summary>获取当前地块绑定的本局藏品实例编号。</summary>
        public int InstanceId { get; private set; }

        /// <summary>获取当前地块最近一次绑定的可见藏品投影数据。</summary>
        public VisibleBoardItem BoundItem { get; private set; }

        /// <summary>当前是否仅显示位置标记，无法确定真实尺寸。</summary>
        public bool IsMarker => dashedBorder.enabled;

        /// <summary>获取当前外边框颜色，供验证与状态核对。</summary>
        public Color BorderColor => borderImage != null ? borderImage.color : Color.clear;

        /// <summary>获取当前内底板颜色，供验证与状态核对。</summary>
        public Color SurfaceColor => surfaceImage != null ? surfaceImage.color : Color.clear;

        /// <summary>指示当前是否正在显示藏品网格图标（Identity 已揭示）。</summary>
        public bool IsGridIconVisible => gridIconImage != null && gridIconImage.enabled && gridIconImage.sprite != null;

        /// <summary>指示当前是否正在显示品类图标（Category 已揭示且 Identity 未揭示）。</summary>
        public bool IsCategoryIconVisible => categoryIconImage != null && categoryIconImage.enabled && categoryIconImage.sprite != null;

        /// <summary>指示当前是否正在显示品质菱形标记（Quality 已揭示且未揭示品类与身份）。</summary>
        public bool IsQualityMarkVisible => qualityMarkLabel != null && qualityMarkLabel.enabled;

        /// <summary>指示当前地块是否正在播放线索揭示闪烁高亮。</summary>
        public bool IsRevealFlashing { get; private set; }

        /// <summary>按棋盘左上角坐标系设置地块的像素位置与外接尺寸。</summary>
        public void ApplyLayout(Vector2 anchoredPosition, Vector2 size, float cellScale)
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;
            // 品类图标居中且只跟随单格缩放，不随藏品跨格数放大。
            categoryIconImage.rectTransform.localScale = new Vector3(cellScale, cellScale, 1f);
        }

        /// <summary>根据单件可见投影与对应配色刷新地块边框、填充和居中图标或标记。</summary>
        public void Bind(VisibleBoardItem item, Vector2Int shape, Color borderColor, Color surfaceColor)
        {
            BoundItem = item;
            InstanceId = item.InstanceId;
            // 每次复用都重置边框。单格标记不能给图鉴附加 1×1 筛选条件。
            dashedBorder.enabled = item.Outline == null;
            search = new AuctionCatalogSearch(IsMarker ? Vector2Int.zero : shape, item.Quality, item.Category, item.CollectibleId);

            if (borderImage != null)
                borderImage.color = borderColor;
            if (surfaceImage != null)
                surfaceImage.color = surfaceColor;

            // 居中内容按已揭示信息优先级展示：完整身份图标 > 品类图标 > 品质菱形 > 纯轮廓留空。
            Sprite identitySprite = item.GridIcon != null ? item.GridIcon : item.Icon;
            bool showIdentity = identitySprite != null;
            bool showCategory = !showIdentity && item.CategoryIcon != null;
            bool showQualityMark = !showIdentity && !showCategory && item.Quality.HasValue;

            if (gridIconImage != null)
            {
                gridIconImage.sprite = showIdentity ? identitySprite : null;
                gridIconImage.color = Color.white;
                gridIconImage.enabled = showIdentity;
            }

            if (categoryIconImage != null)
            {
                categoryIconImage.sprite = showCategory ? item.CategoryIcon : null;
                categoryIconImage.color = borderColor;
                categoryIconImage.enabled = showCategory;
            }

            if (qualityMarkLabel != null)
            {
                qualityMarkLabel.color = borderColor;
                qualityMarkLabel.enabled = showQualityMark;
            }
        }

        /// <summary>播放外圈光晕与顶层高光叠加的节奏闪烁，不改动原有边框和底板颜色；支持重绘后按已流逝时长无缝续播。</summary>
        public void PlayRevealFlash(
            Color borderColor,
            int pulseCount,
            float pulseDuration,
            float overlayPeakAlpha,
            float rimPeakAlpha,
            float elapsedOffset = 0f,
            Action onCompleted = null)
        {
            KillFlashTween();

            float totalDuration = pulseCount * pulseDuration;
            if (pulseCount <= 0 || pulseDuration <= 0f || elapsedOffset >= totalDuration)
            {
                StopRevealFlash();
                onCompleted?.Invoke();
                return;
            }

            EnsureFlashVisuals();
            // 置顶当前闪烁地块，避免外圈扩张光晕被相邻地块遮挡。
            transform.SetAsLastSibling();

            Color overlayColor = Color.Lerp(borderColor, WarmHighlightTint, 0.68f);
            Color rimColor = Color.Lerp(borderColor, Color.white, 0.45f);

            revealFlashRim.gameObject.SetActive(true);
            revealFlashOverlay.gameObject.SetActive(true);
            IsRevealFlashing = true;

            if (!Application.isPlaying)
            {
                // 编辑态单元测试不驱动 DOTween 时钟，直接停在峰值态便于状态断言。
                revealFlashOverlay.color = WithAlpha(overlayColor, overlayPeakAlpha);
                revealFlashRim.color = WithAlpha(rimColor, rimPeakAlpha);
                revealFlashRim.rectTransform.sizeDelta = RimPeakPadding;
                return;
            }

            revealFlashOverlay.color = WithAlpha(overlayColor, overlayPeakAlpha * 0.2f);
            revealFlashRim.color = WithAlpha(rimColor, rimPeakAlpha * 0.3f);
            revealFlashRim.rectTransform.sizeDelta = RimBasePadding;

            Sequence seq = DOTween.Sequence().SetUpdate(true);
            for (int i = 0; i < pulseCount; i++)
            {
                float decay = Mathf.Max(0.45f, 1f - 0.12f * i);
                float peakOverlay = overlayPeakAlpha * decay;
                float peakRim = rimPeakAlpha * decay;
                float troughOverlay = i < pulseCount - 1 ? peakOverlay * 0.14f : 0f;
                float troughRim = i < pulseCount - 1 ? peakRim * 0.2f : 0f;
                // 首拍快速亮起以立即抓住视线，后续节拍柔和明暗交替并在末拍自然淡出。
                float riseDuration = i == 0 ? pulseDuration * 0.16f : pulseDuration * 0.28f;
                float fallDuration = pulseDuration - riseDuration;

                seq.Append(revealFlashOverlay.DOFade(peakOverlay, riseDuration).SetEase(Ease.OutQuad));
                seq.Join(revealFlashRim.DOFade(peakRim, riseDuration).SetEase(Ease.OutQuad));
                seq.Join(revealFlashRim.rectTransform.DOSizeDelta(RimPeakPadding, riseDuration).SetEase(Ease.OutQuad));

                seq.Append(revealFlashOverlay.DOFade(troughOverlay, fallDuration).SetEase(Ease.InOutSine));
                seq.Join(revealFlashRim.DOFade(troughRim, fallDuration).SetEase(Ease.InOutSine));
                seq.Join(revealFlashRim.rectTransform.DOSizeDelta(RimBasePadding, fallDuration).SetEase(Ease.InOutSine));
            }

            seq.OnComplete(() =>
            {
                StopRevealFlash();
                onCompleted?.Invoke();
            });
            revealFlashSequence = seq;

            if (elapsedOffset > 0f)
                revealFlashSequence.Goto(elapsedOffset, true);
        }

        /// <summary>立即停止闪烁补间并隐藏高光层，供对象池回收和界面隐藏时复用。</summary>
        public void StopRevealFlash()
        {
            KillFlashTween();
            IsRevealFlashing = false;

            if (revealFlashOverlay != null)
            {
                revealFlashOverlay.color = WithAlpha(revealFlashOverlay.color, 0f);
                revealFlashOverlay.gameObject.SetActive(false);
            }

            if (revealFlashRim != null)
            {
                revealFlashRim.color = WithAlpha(revealFlashRim.color, 0f);
                revealFlashRim.rectTransform.sizeDelta = RimBasePadding;
                revealFlashRim.gameObject.SetActive(false);
            }
        }

        /// <summary>节点停用或回收入池时清理运行中的闪烁补间，防止影响后续复用的地块。</summary>
        private void OnDisable()
        {
            StopRevealFlash();
        }

        /// <summary>销毁前彻底释放闪烁补间。</summary>
        private void OnDestroy()
        {
            KillFlashTween();
        }

        /// <summary>按需创建外圈光晕层（置于底板之下）与顶层高光层（置于图标之上），复用地块原有圆角贴图。</summary>
        private void EnsureFlashVisuals()
        {
            if (revealFlashRim == null)
            {
                revealFlashRim = CreateFlashImage("RevealFlashRim", RimBasePadding);
                // 放在 Surface 之前，中间区域由底板遮挡，从而自然形成贴合地块形状的外圈亮边。
                revealFlashRim.transform.SetAsFirstSibling();
            }

            if (revealFlashOverlay == null)
            {
                revealFlashOverlay = CreateFlashImage("RevealFlashOverlay", Vector2.zero);
                revealFlashOverlay.transform.SetAsLastSibling();
            }
        }

        /// <summary>创建不拦截点击的拉伸式闪烁图层，沿用边框图像配置保证圆角一致。</summary>
        private Image CreateFlashImage(string objectName, Vector2 sizeDelta)
        {
            var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.layer = gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = sizeDelta;
            rect.localScale = Vector3.one;

            var image = go.GetComponent<Image>();
            if (borderImage != null)
            {
                image.sprite = borderImage.sprite;
                image.type = borderImage.type;
                image.pixelsPerUnitMultiplier = borderImage.pixelsPerUnitMultiplier;
            }
            image.raycastTarget = false;
            image.color = Color.clear;
            go.SetActive(false);
            return image;
        }

        /// <summary>安全终止当前闪烁补间序列。</summary>
        private void KillFlashTween()
        {
            revealFlashSequence?.Kill();
            revealFlashSequence = null;
        }

        /// <summary>返回保留 RGB 并替换为指定透明度的颜色副本。</summary>
        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
