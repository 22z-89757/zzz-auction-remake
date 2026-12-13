using System;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>按本席可见信息绘制单格虚线标记或藏品的真实轮廓。</summary>
    [DisallowMultipleComponent]
    public sealed class AuctionBoardItemTile : MonoBehaviour, IPointerClickHandler
    {
        [SerializeField] private Image borderImage;
        [SerializeField] private AuctionDashedBorder dashedBorder;
        [SerializeField] private Image surfaceImage;
        [SerializeField] private Image gridIconImage;
        [SerializeField] private Image categoryIconImage;
        [SerializeField] private Text qualityMarkLabel;
        private AuctionCatalogSearch search;
        public event Action<AuctionCatalogSearch> Clicked;

        /// <summary>鼠标左键或触摸点击地块时，只传出当前显示信息对应的检索条件。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && isActiveAndEnabled)
                Clicked?.Invoke(search);
        }

        /// <summary>获取当前地块绑定的本局藏品实例编号。</summary>
        public int InstanceId { get; private set; }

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
    }
}
