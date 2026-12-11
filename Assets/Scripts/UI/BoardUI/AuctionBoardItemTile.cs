using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>渲染棋盘上单个已揭示轮廓的藏品地块，严格按 VisibleBoardItem 权限切换显示内容。</summary>
    [DisallowMultipleComponent]
    public sealed class AuctionBoardItemTile : MonoBehaviour
    {
        [SerializeField] private Image borderImage;
        [SerializeField] private Image surfaceImage;
        [SerializeField] private Image gridIconImage;
        [SerializeField] private Image categoryIconImage;
        [SerializeField] private Text qualityMarkLabel;

        /// <summary>获取当前地块绑定的本局藏品实例编号。</summary>
        public int InstanceId { get; private set; }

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
        public void ApplyLayout(Vector2 anchoredPosition, Vector2 size)
        {
            var rect = (RectTransform)transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;
            rect.localScale = Vector3.one;
        }

        /// <summary>根据单件可见投影与对应配色刷新地块边框、填充和居中图标或标记。</summary>
        public void Bind(VisibleBoardItem item, Color borderColor, Color surfaceColor)
        {
            InstanceId = item.InstanceId;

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
