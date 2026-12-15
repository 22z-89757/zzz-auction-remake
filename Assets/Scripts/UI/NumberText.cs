using System.Globalization;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>统一数字栏的单行排版及金额格式。</summary>
    public static class NumberText
    {
        /// <summary>每三位用英文逗号分隔，收益和调价可额外显示正号。</summary>
        public static string Format(long amount, bool signed = false) =>
            (signed && amount > 0 ? "+" : "") + amount.ToString("N0", CultureInfo.InvariantCulture);

        /// <summary>均价保留最多两位小数。</summary>
        public static string Average(decimal amount) => amount.ToString("#,0.##", CultureInfo.InvariantCulture);

        /// <summary>按完整单行宽度限制字号，再由 Unity 适配画布缩放和实际可用高度。</summary>
        public static void Set(Text label, string text)
        {
            int maximum = label.fontSize;
            float width = label.rectTransform.rect.width;
            if (width > 0 && label.font != null && !string.IsNullOrEmpty(text))
            {
                // 原生最佳适应允许换行，长金额和带颜色标签的报价需按原字号测量整行。
                var settings = label.GetGenerationSettings(Vector2.zero);
                settings.resizeTextForBestFit = false;
                settings.scaleFactor = 1;
                float preferred = label.cachedTextGeneratorForLayout.GetPreferredWidth(text, settings);
                if (preferred > width - 4 && preferred > 0)
                    maximum = Mathf.Max(8, Mathf.FloorToInt(maximum * (width - 4) / preferred));
            }
            label.horizontalOverflow = HorizontalWrapMode.Wrap;
            label.verticalOverflow = VerticalWrapMode.Truncate;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = Mathf.Min(8, maximum);
            label.resizeTextMaxSize = maximum;
            label.text = text;
        }
    }
}
