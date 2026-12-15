using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Skills;
using UnityEngine;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>将真实阶段和交易事件连接到技能系统，所有效果只在服务端执行。</summary>
    public sealed partial class AuctionFlow
    {
        private readonly SkillSystem skills;
        private readonly System.Random skillRandom;
        private readonly SkillModifiers[] modifiers = Enumerable.Range(0, BoardDisclosure.SeatCount)
            .Select(_ => new SkillModifiers()).ToArray();
        private readonly List<ClueEntry> trades = new();
        private int skillGrant;
        private bool openingMatch;

        /// <summary>仅由网络层向对应的席位单发，不写入公开进度。</summary>
        public event Action<int, string> SkillNoticeReady;

        /// <summary>记录每个流程节点，便于调试和验证实际调用顺序。</summary>
        public event Action<SkillContext> HookReached;

        /// <summary>分开保存本轮修饰与可跨回合保留的免费购买额度。</summary>
        private sealed class SkillModifiers
        {
            public int MinimumLevel, PaidRemaining, ExtraCandidates, Discount;
            public int FreePurchases, ExtraBids;

            /// <summary>进入新线索回合时仅清理本轮变更。</summary>
            public void BeginRound()
            {
                MinimumLevel = ExtraCandidates = Discount = 0;
                PaidRemaining = 1;
            }
        }

        /// <summary>所有非过渡阶段统一从这里进入。先应用技能，再准备候选、时限内的操作和首个快照。</summary>
        private void BeginPhase(int round, AuctionPhase phase, int active, double now)
        {
            Progress = NewPhase(round, phase, active, now);
            if (phase == AuctionPhase.PersonalClue)
            {
                foreach (var modifier in modifiers) modifier.BeginRound();
                foreach (var purchases in bought) purchases.Clear();
                if (openingMatch) Trigger(SkillHook.MatchStart);
                Trigger(SkillHook.RoundStart);
            }
            Trigger(SkillHook.PhaseEnter);
            if (phase == AuctionPhase.FinalAuction) PrepareFinalAuction();
            else PrepareClues(Progress);
        }

        /// <summary>按当前阶段和查看渠道派发一次事件，席位变化、补发与计时刷新不走这里。</summary>
        private void Trigger(SkillHook hook, int actor = -1, int? active = null)
        {
            SkillStage stage = Progress.Phase switch
            {
                AuctionPhase.PersonalClue => SkillStage.Purchase,
                AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Buy => SkillStage.PurchaseReview,
                AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Given => SkillStage.PublicReview,
                AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Bid => SkillStage.RareReview,
                AuctionPhase.ClueReview => SkillStage.RushReview,
                AuctionPhase.RareClueAuction => SkillStage.RareAuction,
                AuctionPhase.FinalAuction => SkillStage.FinalAuction,
                AuctionPhase.Settlement => SkillStage.Settlement,
                _ => SkillStage.Any
            };
            var context = new SkillContext(hook, stage, Progress, active ?? Progress.ActiveSeats, actor);
            skills.Trigger(context);
            HookReached?.Invoke(context);
        }

        /// <summary>按效果修改所属席位。不能生效时返回空值，避免空提示和扣次数。</summary>
        private string ApplySkill(SkillRuntime skill)
        {
            var rule = skill.Rule;
            var modifier = modifiers[skill.Seat];
            int amount = Math.Max(1, rule.amount);
            switch (rule.effect)
            {
                case SkillEffect.MinimumLevel:
                    modifier.MinimumLevel = Math.Max(modifier.MinimumLevel, Math.Min(6, amount));
                    break;
                case SkillEffect.ExtraPurchases:
                    modifier.PaidRemaining += amount;
                    break;
                case SkillEffect.FreePurchases:
                    modifier.FreePurchases += amount;
                    break;
                case SkillEffect.ExtraCandidates:
                    modifier.ExtraCandidates += amount;
                    break;
                case SkillEffect.Discount:
                    modifier.Discount = Math.Min(100, modifier.Discount + amount);
                    break;
                case SkillEffect.ExtraBids:
                    modifier.ExtraBids += amount;
                    break;
                case SkillEffect.CopyClue:
                    return CopyOpponentClue(skill);
                case SkillEffect.Reveal:
                    return RevealSkill(skill);
                case SkillEffect.GrantRandomClues:
                    return GrantRandomCluesSkill(skill, amount);
                default:
                    return null;
            }
            return skill.Name;
        }

        /// <summary>为本席抽取指定数量的随机私密线索；抢拍触发时并入 8 秒抢拍揭晓批次，否则立即揭示。</summary>
        private string GrantRandomCluesSkill(SkillRuntime skill, int amount)
        {
            if (rushing)
                return ReserveRushClues(skill.Seat, amount) > 0 ? skill.Name : null;

            int granted = 0;
            var reserved = new HashSet<string>();
            foreach (var clue in Draw(AuctionClueChannel.Buy, skill.Seat, reserved))
            {
                if (usedRules.Contains(clue.RuleJson) || !state.TryReserve(clue)) continue;
                usedRules.Add(clue.RuleJson);
                var changes = state.RevealReserved(clue);
                if (!openingMatch) DeltaReady?.Invoke(skill.Seat, changes[skill.Seat]);
                if (++granted >= amount) break;
            }
            return granted > 0 ? skill.Name : null;
        }

        /// <summary>先等概率选择有交易的对手，再复制原始结果，不重新抽目标，也不把技能结果加入交易池。</summary>
        private string CopyOpponentClue(SkillRuntime skill)
        {
            if (bought[skill.Seat].Count == 0) return null;
            var groups = trades.Where(t => t.Audience != skill.Seat).GroupBy(t => t.Audience).ToArray();
            if (groups.Length == 0) return null;
            var entries = groups[skillRandom.Next(groups.Length)].ToArray();
            var original = entries[skillRandom.Next(entries.Length)];
            string text = JsonUtility.FromJson<AuctionClueCatalog.Entry>(original.RuleJson).Text;
            return GrantSkill(skill.Seat, skill.Name + " · " + text, original.Result) ? skill.Name : null;
        }

        /// <summary>从本局棋盘筛选技能目标，随机品类只在发放成功后记入去重集合。</summary>
        private string RevealSkill(SkillRuntime skill)
        {
            var rule = skill.Rule;
            if (rule.fields == Effect.None) return null;
            var fields = rule.fields & ClueResult.ItemFields;
            var pool = new List<(BoardItem item, AuctionCollectibleCatalog.Entry entry)>();
            foreach (var item in state.Board.BoardItems)
            {
                if (!catalog.TryGetById(item.CollectibleId, out var entry)) continue;
                if (rule.quality != 0 && (int)rule.quality != entry.Quality) continue;
                if (rule.category != 0 && (int)rule.category != entry.CategoryId &&
                    (int)rule.secondCategory != entry.CategoryId) continue;
                if (rule.selection == SkillSelection.KnownQuality &&
                    (state.GetKnownFields(skill.Seat, item.InstanceId) & Effect.Quality) == 0) continue;
                pool.Add((item, entry));
            }

            int category = 0;
            string detail = rule.detail;
            string notice = skill.Name;
            if (rule.selection == SkillSelection.RandomCategory || rule.selection == SkillSelection.NewCategory)
            {
                var options = pool.Where(c => fields == Effect.None ||
                        (fields & ~state.GetTargetedFields(skill.Seat, c.item.InstanceId)) != 0)
                    .Select(c => c.entry.CategoryId).Distinct()
                    .Where(id => rule.selection != SkillSelection.NewCategory || !skill.Categories.Contains(id)).ToArray();
                if (options.Length == 0) return null;
                category = options[skillRandom.Next(options.Length)];
                pool.RemoveAll(c => c.entry.CategoryId != category);
                string label = pool[0].entry.CategoryName;
                detail = label + " · " + detail;
                notice += " · " + label;
            }
            else if (rule.selection == SkillSelection.Third || rule.selection == SkillSelection.RandomItems)
            {
                // 三分之一按原始总数计算，技能沿用目标不足时发放剩余件数的规则。
                int amount = rule.selection == SkillSelection.Third ? (pool.Count + 2) / 3 : rule.amount;
                if (fields != Effect.None)
                    pool.RemoveAll(c => (fields & ~state.GetTargetedFields(skill.Seat, c.item.InstanceId)) == 0);
                resolver.TrySample(pool, Mathf.Clamp(amount, 0, pool.Count));
            }

            if (!ClueResolver.TryBuildResult(pool, rule.fields, out var result)) return null;
            if (!GrantSkill(skill.Seat, skill.Name + " · " + detail, result)) return null;
            if (category != 0) skill.Categories.Add(category);
            if (rule.fields == Effect.ItemCount) notice += $" · {result.Count}件";
            return notice;
        }

        /// <summary>技能写入本席历史。开局时由首份快照携带，避免客户端先收到尚无棋盘的增量。</summary>
        private bool GrantSkill(int seat, string label, ClueResult result)
        {
            while (state.TryGetGrant(skillGrant, out _)) skillGrant++;
            var rule = AuctionClueCatalog.Entry.FromSkill(label, result.Effects);
            var entry = new ClueEntry(skillGrant++, seat, JsonUtility.ToJson(rule), result);
            if (!state.TryReserve(entry)) return false;
            var changes = state.RevealReserved(entry);
            if (!openingMatch) DeltaReady?.Invoke(seat, changes[seat]);
            return true;
        }
    }
}
