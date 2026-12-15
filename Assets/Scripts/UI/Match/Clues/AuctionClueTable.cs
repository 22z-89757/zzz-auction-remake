using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>在原统计页内复用紧凑行，按品质、品类和占格统计线索分段排版。</summary>
    internal sealed class AuctionClueTable
    {
        private const int RowHeight = 30;
        private static readonly int[] ColumnWidths = { 102, 78, 94, 158, 170 };
        private static readonly Color Gold = new Color32(250, 199, 75, 255);
        private static readonly Color White = new Color32(245, 242, 233, 255);
        private static readonly Color Muted = new Color32(180, 175, 165, 255);
        private readonly List<Text[]> rows = new();
        private readonly ScrollRect scroll;
        private readonly Font font;
        private int used;
        private int offset;

        /// <summary>沿用场景中的底板和字体，超出可用高度时允许滚动。</summary>
        public AuctionClueTable(RectTransform surface, Font font)
        {
            this.font = font;
            foreach (Transform child in surface) child.gameObject.SetActive(false);
            var viewport = CreateRect(surface, "Summary Viewport", 0, 4, surface.rect.width, surface.rect.height - 8);
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = CreateRect(viewport, "Rows", 0, 0, viewport.rect.width, viewport.rect.height);
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = RowHeight;
        }

        /// <summary>刷新所有分组并隐藏多余行，只有重新打开时才回到顶部。</summary>
        public void Display(AuctionClueSummary summary, bool resetScroll)
        {
            used = 0;
            offset = 0;
            AddSection("品质", summary.Qualities);
            AddSection("品类", summary.Categories);
            if (summary.Sizes.Count > 0) AddSection("单件占格", summary.Sizes.Values);
            for (int i = used; i < rows.Count; i++) rows[i][0].transform.parent.gameObject.SetActive(false);
            scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Mathf.Max(offset, scroll.viewport.rect.height));
            if (resetScroll)
            {
                scroll.StopMovement();
                scroll.content.anchoredPosition = Vector2.zero;
            }
        }

        /// <summary>每段重复列名，没有对应统计的字段保留横线。</summary>
        private void AddSection(string title, IEnumerable<AuctionClueSummary.Row> data)
        {
            if (used > 0) offset += 6;
            WriteRow(true, title, "件数", "总占格", "平均价值", "总价值");
            foreach (var row in data)
                WriteRow(false, row.Name, row.Count?.ToString() ?? "—", row.Cells?.ToString() ?? "—",
                    row.Average.HasValue ? NumberText.Average(row.Average.Value) : "—",
                    row.Total.HasValue ? NumberText.Format(row.Total.Value) : "—");
        }

        /// <summary>按固定列宽复用行，数值右对齐，组标题沿用页签金色。</summary>
        private void WriteRow(bool header, params string[] values)
        {
            if (used == rows.Count)
            {
                var line = CreateRect(scroll.content, $"Row {used}", 12, offset, 602, RowHeight);
                var background = line.gameObject.AddComponent<Image>();
                background.raycastTarget = false;
                background.color = header ? new Color32(56, 49, 34, 255) :
                    used % 2 == 0 ? new Color32(34, 33, 36, 255) : new Color32(43, 42, 44, 255);
                var cells = new Text[ColumnWidths.Length];
                int x = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    cells[i] = CreateText(line, $"Column {i}", x + 8, 0, ColumnWidths[i] - 16);
                    cells[i].alignment = i == 0 ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight;
                    cells[i].fontStyle = header ? FontStyle.Bold : FontStyle.Normal;
                    x += ColumnWidths[i];
                }
                rows.Add(cells);
            }
            var row = rows[used++];
            row[0].transform.parent.gameObject.SetActive(true);
            for (int i = 0; i < row.Length; i++)
            {
                if (!header && i > 0) NumberText.Set(row[i], values[i]);
                else row[i].text = values[i];
                row[i].color = header ? Gold : values[i] == "—" ? Muted : White;
            }
            offset += RowHeight;
        }

        /// <summary>创建单行文字，长金额可适当缩小字号。</summary>
        private Text CreateText(RectTransform parent, string name, float x, float y, float width)
        {
            var text = CreateRect(parent, name, x, y, width, RowHeight).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = 18;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = 13;
            text.resizeTextMaxSize = 18;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.raycastTarget = false;
            return text;
        }

        /// <summary>按父节点左上角定位统计区元素。</summary>
        private static RectTransform CreateRect(RectTransform parent, string name, float x, float y, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = parent.gameObject.layer };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            return rect;
        }
    }
}
