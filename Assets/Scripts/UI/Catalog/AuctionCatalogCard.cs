using AuctionRemake.Data;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>显示一条藏品记录，并在卡片复用时覆盖所有物品相关内容。</summary>
    public sealed class AuctionCatalogCard : MonoBehaviour
    {
        [SerializeField] private Text title;
        [SerializeField] private Image categoryIcon;
        [SerializeField] private Image icon;
        [SerializeField] private Image iconBackdrop;
        [SerializeField] private GameObject qualityBadge;
        [SerializeField] private Text qualityLabel;
        [SerializeField] private Text value;
        [SerializeField] private Image shape;
        [SerializeField] private Text shapeDimensions;

        /// <summary>把目录字段和对应的界面样式绑定到卡片。</summary>
        public void Bind(AuctionCollectibleCatalog.Entry entry, string valueDisplay, Color rarityColor, Sprite shapeSprite)
        {
            // 卡片顶部直接展示藏品类别图标与类别名称，不显示单件物品名称。
            title.text = entry.CategoryName;
            if (categoryIcon != null)
            {
                categoryIcon.sprite = entry.CategoryIcon;
                categoryIcon.enabled = categoryIcon.sprite != null;
            }
            icon.sprite = entry.OriginalIcon;
            icon.enabled = icon.sprite != null;
            iconBackdrop.color = rarityColor;
            BindQuality(entry.Quality, rarityColor);
            NumberText.Set(value, valueDisplay);
            shape.sprite = shapeSprite;
            shape.enabled = shapeSprite != null;
            shapeDimensions.enabled = shapeSprite == null;
            if (shapeDimensions.enabled)
                NumberText.Set(shapeDimensions, $"{entry.GridSize.x}×{entry.GridSize.y}");
        }

        /// <summary>更新图片右下角的品质字母及对应品质颜色，并在无效品质时隐藏角标。</summary>
        private void BindQuality(int quality, Color rarityColor)
        {
            string label = FormatQuality(quality);
            bool hasQuality = label.Length > 0;
            if (qualityBadge != null)
                qualityBadge.SetActive(hasQuality);
            if (qualityLabel != null)
            {
                qualityLabel.enabled = hasQuality;
                if (hasQuality)
                {
                    qualityLabel.text = label;
                    qualityLabel.color = ToBadgeTextColor(rarityColor);
                }
            }
        }

        /// <summary>将品质数值转换为对应的单字母标识。</summary>
        private static string FormatQuality(int quality) => quality switch
        {
            1 => "C",
            2 => "B",
            3 => "A",
            4 => "S",
            5 => "Z",
            _ => string.Empty
        };

        /// <summary>保持品质底色的色相并提升明度，确保字母在深色角标上清晰可读。</summary>
        private static Color ToBadgeTextColor(Color rarityColor)
        {
            Color.RGBToHSV(rarityColor, out float h, out float s, out float v);
            var textColor = Color.HSVToRGB(h, Mathf.Min(1f, s * 1.15f), Mathf.Max(v, 0.88f));
            textColor.a = 1f;
            return textColor;
        }
    }
}
