using System;
using System.Collections.Generic;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>统一维护拍卖各档品质（C/B/A/S/Z）与未揭示轮廓的界面配色，供图鉴、棋盘、线索与结算界面共享。</summary>
    [CreateAssetMenu(menuName = "Auction/Quality Palette", fileName = "AuctionQualityPalette")]
    public sealed class AuctionQualityPalette : ScriptableObject
    {
        /// <summary>描述单一品质档位在不同界面场景下的配色与展示标识。</summary>
        [Serializable]
        public struct QualityStyle
        {
            [SerializeField, Min(1)] private int quality;
            [SerializeField] private string label;
            [SerializeField] private Color catalogBackdropColor;
            [SerializeField] private Color boardBorderColor;
            [SerializeField] private Color boardSurfaceColor;

            public int Quality => quality;
            public string Label => label;
            public Color CatalogBackdropColor => catalogBackdropColor;
            public Color BoardBorderColor => boardBorderColor;
            public Color BoardSurfaceColor => boardSurfaceColor;

            /// <summary>构造单档品质配色记录。</summary>
            public QualityStyle(
                int quality,
                string label,
                Color catalogBackdropColor,
                Color boardBorderColor,
                Color boardSurfaceColor)
            {
                this.quality = quality;
                this.label = label;
                this.catalogBackdropColor = catalogBackdropColor;
                this.boardBorderColor = boardBorderColor;
                this.boardSurfaceColor = boardSurfaceColor;
            }
        }

        [Header("仅揭示轮廓（品质未知）配色")]
        [SerializeField] private Color outlineBorderColor = new(0.741176f, 0.713726f, 0.662745f, 1f);
        [SerializeField] private Color outlineSurfaceColor = new(0.12549f, 0.129412f, 0.14902f, 1f);

        [Header("各档品质配色（1=C, 2=B, 3=A, 4=S, 5=Z）")]
        [SerializeField] private QualityStyle[] styles =
        {
            new(1, "C",
                new Color(0.239216f, 0.439216f, 0.352941f, 1f),
                new Color(0.403922f, 0.74902f, 0.545098f, 1f),
                new Color(0.233725f, 0.379969f, 0.307043f, 1f)),
            new(2, "B",
                new Color(0.27451f, 0.423529f, 0.568627f, 1f),
                new Color(0.415686f, 0.670588f, 0.92549f, 1f),
                new Color(0.238902f, 0.345459f, 0.474416f, 1f)),
            new(3, "A",
                new Color(0.447059f, 0.317647f, 0.592157f, 1f),
                new Color(0.670588f, 0.403922f, 0.945098f, 1f),
                new Color(0.351059f, 0.228125f, 0.483043f, 1f)),
            new(4, "S",
                new Color(0.71f, 0.537f, 0.18f, 1f),
                new Color(0.980392f, 0.780392f, 0.294118f, 1f),
                new Color(0.487373f, 0.393773f, 0.196612f, 1f)),
            new(5, "Z",
                new Color(0.596078f, 0.286275f, 0.227451f, 1f),
                new Color(0.945098f, 0.419608f, 0.364706f, 1f),
                new Color(0.47451f, 0.223529f, 0.203922f, 1f))
        };

        /// <summary>获取仅揭示轮廓时的默认边框颜色。</summary>
        public Color OutlineBorderColor => outlineBorderColor;

        /// <summary>获取仅揭示轮廓时的默认填充颜色。</summary>
        public Color OutlineSurfaceColor => outlineSurfaceColor;

        /// <summary>获取已配置的全部品质样式列表。</summary>
        public IReadOnlyList<QualityStyle> Styles => styles;

        /// <summary>按品质数值查找对应样式配置。</summary>
        public bool TryGetStyle(int quality, out QualityStyle style)
        {
            if (styles != null)
            {
                for (int i = 0; i < styles.Length; i++)
                {
                    if (styles[i].Quality == quality)
                    {
                        style = styles[i];
                        return true;
                    }
                }
            }

            style = default;
            return false;
        }

        /// <summary>获取图鉴卡片使用的品质底色；未配置该档位时返回回退色。</summary>
        public Color GetCatalogBackdropColor(int quality, Color fallback)
        {
            return TryGetStyle(quality, out QualityStyle style) ? style.CatalogBackdropColor : fallback;
        }

        /// <summary>获取棋盘地块的外边框与内填充颜色；品质未知或未配置时返回中性轮廓配色。</summary>
        public void GetBoardColors(int? quality, out Color borderColor, out Color surfaceColor)
        {
            if (quality.HasValue && TryGetStyle(quality.Value, out QualityStyle style))
            {
                borderColor = style.BoardBorderColor;
                surfaceColor = style.BoardSurfaceColor;
                return;
            }

            borderColor = outlineBorderColor;
            surfaceColor = outlineSurfaceColor;
        }
    }
}
