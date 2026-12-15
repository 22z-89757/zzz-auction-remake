using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.UI
{
    /// <summary>为阶段揭晓和历史记录生成本席可见的线索文字。</summary>
    internal static class AuctionClueText
    {
        /// <summary>按最新在前的顺序合并记录，长行交给界面按可用宽度折行。</summary>
        public static string FormatHistory(IReadOnlyList<ClueEntry> entries, IReadOnlyDictionary<int, VisibleBoardItem> items)
        {
            if (entries.Count == 0) return "暂无已获得的线索";
            var text = new StringBuilder();
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                var entry = entries[i];
                var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(entry.RuleJson);
                string source = entry.AuctionPrice > 0 ? $"珍贵 {NumberText.Format(entry.AuctionPrice)}" :
                    entry.Audience == BoardDisclosure.Public ? "公共" : "个人";
                string label = IsSkill(rule) ? "技能" : $"{source} {rule.Level}星";
                string description = string.IsNullOrWhiteSpace(rule.Text) ? TypeLabel(entry.Result.Effects) : rule.Text;
                // 结果已含件、格等单位，去掉目录问句末尾的占位符及对应单位。
                description = Regex.Replace(description.TrimEnd('。'), "为[?？][件格]?$", "");
                string answer = FormatResult(entry.Result, items, compact: true);
                if (text.Length > 0) text.Append('\n');
                text.Append($"<color=#9BC8E8>{label}</color>  {description}");
                if (answer.Length > 0) text.Append($"  <color=#FAC74B>{answer}</color>");
            }
            return text.ToString();
        }

        /// <summary>技能发放的线索快照没有星级和抽取渠道。</summary>
        public static bool IsSkill(AuctionClueCatalog.Entry rule) =>
            rule.Level == 0 && rule.Channels == AuctionClueChannel.None;

        /// <summary>目录没有填写作用描述时回退到效果名称。</summary>
        public static string TypeLabel(Effect effects)
        {
            if (effects.HasFlag(Effect.FullInformation)) return "完整信息";
            var names = new List<string>();
            if (effects.HasFlag(Effect.Outline)) names.Add("轮廓");
            if (effects.HasFlag(Effect.Quality)) names.Add("品质");
            if (effects.HasFlag(Effect.Category)) names.Add("品类");
            if (effects.HasFlag(Effect.Identity)) names.Add("身份");
            if (effects.HasFlag(Effect.Value)) names.Add("单件价值");
            if (effects.HasFlag(Effect.OccupiedCells)) names.Add("单件占格");
            if (effects.HasFlag(Effect.ItemCount)) names.Add("藏品件数");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) names.Add("总占格数");
            if (effects.HasFlag(Effect.TotalValue)) names.Add("总价值");
            if (effects.HasFlag(Effect.AverageValue)) names.Add("平均价值");
            if (effects.HasFlag(Effect.HighestQuality)) names.Add("最高品质");
            return string.Join(" · ", names);
        }

        /// <summary>按本条线索的效果掩码组织答案，不混入后来取得的其他字段。</summary>
        public static string FormatResult(ClueResult result, IReadOnlyDictionary<int, VisibleBoardItem> items, bool compact = false)
        {
            var effects = result.Effects;
            var parts = new List<string>();
            if (effects.HasFlag(Effect.ItemCount)) parts.Add($"{result.Count} 件");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) parts.Add($"{result.CellSum} 格");
            if (effects.HasFlag(Effect.TotalValue)) parts.Add(NumberText.Format(result.ValueSum));
            if (effects.HasFlag(Effect.AverageValue) && result.Count > 0)
                parts.Add(NumberText.Average((decimal)result.ValueSum / result.Count));
            if (effects.HasFlag(Effect.HighestQuality)) parts.Add($"{(AuctionClueQuality)result.HighestQuality} 级");
            if (effects.HasFlag(Effect.Outline))
                parts.Add(compact ? $"棋盘标出{result.ItemIds.Count}件" : $"棋盘已标出 {result.ItemIds.Count} 件藏品");
            else if (result.ItemIds.Count > 0)
            {
                var details = new List<string>();
                foreach (int id in result.ItemIds)
                {
                    if (!items.TryGetValue(id, out var item)) continue;
                    var labels = new List<string>();
                    if (effects.HasFlag(Effect.Identity)) labels.Add(item.Name);
                    if (effects.HasFlag(Effect.Quality)) labels.Add($"{(AuctionClueQuality)item.Quality.Value}级");
                    if (effects.HasFlag(Effect.Category)) labels.Add(item.CategoryName);
                    if (effects.HasFlag(Effect.Value)) labels.Add(item.Value.HasValue ? NumberText.Format(item.Value.Value) : "—");
                    if (effects.HasFlag(Effect.OccupiedCells)) labels.Add($"{item.OccupiedCells} 格");
                    details.Add(string.Join(" ", labels));
                }
                parts.AddRange(details.GroupBy(x => x).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ×{g.Count()}"));
            }
            return string.Join(compact ? "、" : "  /  ", parts);
        }
    }
}
