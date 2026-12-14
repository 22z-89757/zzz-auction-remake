using System;
using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;

namespace AuctionRemake.Gameplay.Skills
{
    /// <summary>一次真实流程事件的上下文，行为事件只允许当事席响应。</summary>
    public readonly struct SkillContext
    {
        public readonly SkillHook Hook;
        public readonly SkillStage Stage;
        public readonly int Sequence, Round, ActiveSeats, Actor;

        /// <summary>记录阶段与席位快照，未指定当事席时遍历所有在线席位。</summary>
        internal SkillContext(SkillHook hook, SkillStage stage, AuctionProgress progress, int active, int actor)
        {
            Hook = hook;
            Stage = stage;
            Sequence = progress.Sequence;
            Round = progress.Round;
            ActiveSeats = active;
            Actor = actor;
        }
    }

    /// <summary>独立保存每席每条规则的生效次数及不重复抽取记录。</summary>
    internal sealed class SkillRuntime
    {
        public readonly int Seat;
        public readonly string Name;
        public readonly CharacterSkillDefinition.Rule Rule;
        public readonly HashSet<int> Categories = new();
        private int matchCount, roundCount, lastRound;

        /// <summary>开局绑定所属席，不把运行状态写入共享配置。</summary>
        public SkillRuntime(int seat, string name, CharacterSkillDefinition.Rule rule)
        {
            Seat = seat;
            Name = name;
            Rule = rule;
        }

        /// <summary>先筛选时机、回合和使用次数，满足条件后才消耗随机数。</summary>
        public bool Matches(SkillContext context, Random random)
        {
            if (Rule.hook != context.Hook || (context.ActiveSeats & (1 << Seat)) == 0 ||
                (context.Actor >= 0 && context.Actor != Seat) ||
                (Rule.stage != SkillStage.Any && Rule.stage != context.Stage) ||
                ((int)Rule.rounds & (1 << (context.Round - 1))) == 0 ||
                (Rule.matchLimit > 0 && matchCount >= Rule.matchLimit) ||
                (lastRound == context.Round && Rule.roundLimit > 0 && roundCount >= Rule.roundLimit)) return false;
            return Rule.chance >= 1 || (Rule.chance > 0 && random.NextDouble() < Rule.chance);
        }

        /// <summary>仅在效果执行成功后计次。</summary>
        public void Record(int round)
        {
            if (lastRound != round) roundCount = 0;
            lastRound = round;
            roundCount++;
            matchCount++;
        }
    }

    /// <summary>服务端同步派发技能，优先级相同时按席号和配置顺序执行，不等待演出。</summary>
    internal sealed class SkillSystem
    {
        private readonly System.Random random;
        private readonly IReadOnlyList<CharacterSkillDefinition> definitions;
        private readonly Func<SkillRuntime, string> execute;
        private SkillRuntime[] skills = Array.Empty<SkillRuntime>();
        private readonly Queue<(int seat, string text)> notices = new();

        /// <summary>注入本局随机源、规则表和服务端效果入口。</summary>
        public SkillSystem(Random random, IReadOnlyList<CharacterSkillDefinition> definitions, Func<SkillRuntime, string> execute)
        {
            this.random = random;
            this.definitions = definitions ?? Array.Empty<CharacterSkillDefinition>();
            this.execute = execute;
        }

        /// <summary>重开时丢弃旧局提示和计数，重复角色各建独立实例。</summary>
        public void Reset(SeatCharacter[] characters)
        {
            notices.Clear();
            var active = new List<SkillRuntime>();
            for (int seat = 0; seat < characters.Length; seat++)
            {
                int id = characters[seat].id;
                if (id == 0) continue;
                foreach (var skill in definitions)
                    if (skill != null && skill.CharacterId == id)
                        foreach (var rule in skill.Rules)
                            if (rule != null) active.Add(new SkillRuntime(seat, skill.SkillName, rule));
            }
            skills = active.OrderByDescending(s => s.Rule.priority).ThenBy(s => s.Seat).ToArray();
        }

        /// <summary>效果返回空值表示无可用目标，跳过计次和提示。</summary>
        public void Trigger(SkillContext context)
        {
            foreach (var skill in skills)
            {
                if (!skill.Matches(context, random)) continue;
                string text = execute(skill);
                if (text == null) continue;
                skill.Record(context.Round);
                notices.Enqueue((skill.Seat, text));
            }
        }

        /// <summary>等本席阶段快照发送后再发送一次性提示，恢复快照不会调用此入口。</summary>
        public void Flush(Action<int, string> send)
        {
            while (notices.Count > 0)
            {
                var notice = notices.Dequeue();
                send?.Invoke(notice.seat, notice.text);
            }
        }
    }
}
