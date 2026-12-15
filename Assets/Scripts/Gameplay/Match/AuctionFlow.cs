using System;
using System.Collections.Generic;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Skills;
using UnityEngine;

namespace AuctionRemake.Gameplay.Board
{
    /// <summary>统一管理服务端单局阶段、线索授予、结算公开和席位恢复。</summary>
    public sealed partial class AuctionFlow
    {
        public const int MaxRounds = 4;
        private const int AllSeats = (1 << BoardDisclosure.SeatCount) - 1;
        private readonly AuctionPhaseSettings phaseSettings;
        public AuctionProgress Progress { get; private set; }
        public event Action<int, AuctionProgress> ProgressReady;
        private readonly AuctionCollectibleCatalog catalog;
        private readonly ClueResolver resolver;
        private readonly IBoardGenerator boardGenerator;
        private BoardDisclosure state;
        // 开局参拍名单固定，不能用后续在线状态判断某席是否参加过本局。
        private int participantSeats;
        public event Action<int, BoardSnapshot> SnapshotReady;
        public event Action<int, BoardDelta> DeltaReady;

        /// <summary>由服务端装配根注入藏品目录、随机源、棋盘生成接口及阶段时长配置。</summary>
        public AuctionFlow(AuctionCollectibleCatalog catalog, System.Random random, IBoardGenerator boardGenerator,
            AuctionPhaseSettings phaseSettings, AuctionClueCatalog clues = null, ClueDrawSettings drawSettings = null,
            IReadOnlyList<CharacterSkillDefinition> skillDefinitions = null)
        {
            this.phaseSettings = phaseSettings ?? throw new ArgumentNullException(nameof(phaseSettings));
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            if (random == null) throw new ArgumentNullException(nameof(random));
            this.boardGenerator = boardGenerator ?? throw new ArgumentNullException(nameof(boardGenerator));
            resolver = new ClueResolver(this.catalog, random);
            skillRandom = random;
            skills = new SkillSystem(random, skillDefinitions, ApplySkill);
            if (clues != null) generator = new ClueGenerator(clues, drawSettings, resolver, random);
        }

        /// <summary>按实际在线席位开局。整局只生成一次棋盘，线索回合切换保留全部揭示记录。</summary>
        public AuctionBoard StartMatch(BoardGenerationRequest request, int activeSeats, double now, IReadOnlyList<long> balances = null, int hallIndex = 0)
        {
            AuctionBoard board = boardGenerator.Generate(request, catalog);
            StartMatch(board, activeSeats, now, balances, hallIndex);
            return board;
        }

        /// <summary>保留棋盘验证工具的开局入口，使用四席和从零开始的模拟时钟。</summary>
        public AuctionBoard StartRound(BoardGenerationRequest request) => StartMatch(request, AllSeats, 0);

        /// <summary>供棋盘验证工具从固定布局开局。</summary>
        public void StartRound(AuctionBoard board) => StartMatch(board, AllSeats, 0);

        /// <summary>先校验布局与席位，再替换本局状态并向各席推送首批快照。</summary>
        private void StartMatch(AuctionBoard board, int activeSeats, double now, IReadOnlyList<long> balances = null, int hallIndex = 0)
        {
            if (activeSeats <= 0 || activeSeats > AllSeats) throw new ArgumentOutOfRangeException(nameof(activeSeats));
            if (board == null) throw new ArgumentNullException(nameof(board));
            foreach (var item in board.BoardItems)
                if (!catalog.TryGetById(item.CollectibleId, out _))
                    throw new ArgumentException("布局含有未配置的藏品目录 ID。", nameof(board));
            if (balances != null && balances.Count != BoardDisclosure.SeatCount)
                throw new ArgumentException("缺少席位余额。", nameof(balances));
            state = new BoardDisclosure(checked((state?.RoundId ?? 0) + 1), board);
            participantSeats = activeSeats;
            usedRules.Clear();
            reviewBatch.Clear();
            Array.Clear(spent, 0, spent.Length);
            int entryFee = phaseSettings.EntryFee(hallIndex);
            for (int i = 0; i < openingBalances.Length; i++)
            {
                if ((participantSeats & (1 << i)) == 0)
                {
                    openingBalances[i] = 0;
                    continue;
                }
                // 正常对局保留各席实际余额（包括零），无余额快照的测试局共用建档配置。
                openingBalances[i] = balances?[i] ?? phaseSettings.PlayerProfile.InitialBalance;
                spent[i] = Math.Min(openingBalances[i], entryFee);
            }
            lots.Clear();
            passedSeats = 0;
            lastAuction = "";
            completed = false;
            finalHall = hallIndex;
            finalLot = null;
            finalAdjustDeltas = null;
            finalValue = 0;
            ResetRush();
            generator?.Reset();
            trades.Clear();
            skillGrant = int.MinValue;
            foreach (var modifier in modifiers) modifier.FreePurchases = modifier.ExtraBids = 0;
            skills.Reset(playerCharacters);
            openingMatch = true;
            try { BeginPhase(1, AuctionPhase.PersonalClue, activeSeats, now); }
            finally { openingMatch = false; }
            for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++) ResyncSeat(seat);
            skills.Flush(SkillNoticeReady);
        }

        /// <summary>只由服务端时钟推进，每个新阶段从实际进入时刻开始计时。</summary>
        public void Tick(double now)
        {
            if (Progress.Phase == AuctionPhase.RareClueAuction && generator != null)
                TickRareAuction(now);
            else if (Progress.Phase == AuctionPhase.FinalAuction)
                TickFinalAuction(now);
            else if (Progress.Deadline > 0 && now >= Progress.Deadline)
                Advance(Progress.ActiveSeats, now);
        }

        /// <summary>校验发起席位和阶段序号，拒绝旧阶段滞留请求、重复确认及超时操作。</summary>
        public bool TryContinue(int seat, int sequence, double now)
        {
            if (sequence != Progress.Sequence || now >= Progress.Deadline || !Progress.CanContinue(seat))
                return false;
            UpdateSeats(Progress.ActiveSeats, Progress.ReadySeats | (1 << seat), now);
            return true;
        }

        /// <summary>断线只移除该席的确认要求，保留其棋盘与线索记录。</summary>
        public void RemoveSeat(int seat, double now)
        {
            if (seat < 0 || seat >= BoardDisclosure.SeatCount) return;
            int active = Progress.ActiveSeats & ~(1 << seat);
            if (active == Progress.ActiveSeats) return;
            if (Progress.Phase == AuctionPhase.RareClueAuction)
            {
                // 到期成交先于撤标，避免延时期间断线影响其他拍品。
                SettleRareLots(now, false);
                foreach (var lot in lots) lot.Auction.TryWithdraw(seat, now);
            }
            UpdateSeats(active, Progress.ReadySeats & active, now);
            if (Progress.Phase == AuctionPhase.RareClueAuction && generator != null) CheckAuctionEnd(now);
        }

        /// <summary>在席位变化或确认后重新判定是否满足全员继续。</summary>
        private void UpdateSeats(int active, int ready, double now)
        {
            if (Progress.AllowsContinue && active != 0 && active == ready)
            {
                Advance(active, now);
                return;
            }
            Publish(new AuctionProgress(Progress.Sequence, Progress.Round, Progress.Phase, Progress.Deadline,
                active, ready, Progress.NextPhase, Progress.TransitionDuration));
        }

        /// <summary>个人购买和珍贵拍卖收尾后直接查看，公共线索沿用原有的阶段过渡。</summary>
        private void Advance(int active, double now)
        {
            int round = Progress.Round;
            if (Progress.Phase != AuctionPhase.Transition) Trigger(SkillHook.PhaseExit, active: active);
            if (Progress.Phase == AuctionPhase.ClueReview) reviewBatch.Clear();
            if (Progress.Phase == AuctionPhase.RareClueAuction) FinishRareAuction();
            if (TryInterceptAdvance(active, now)) return;
            AuctionPhase next;
            switch (Progress.Phase)
            {
                case AuctionPhase.Transition:
                    // 过渡结束才启动下一阶段的完整倒计时。
                    if (Progress.NextPhase == AuctionPhase.ClueReview)
                        EnterReview(AuctionClueChannel.Given, active, now);
                    else
                    {
                        BeginPhase(round, Progress.NextPhase, active, now);
                        Publish(Progress);
                        if (Progress.Phase == AuctionPhase.RareClueAuction && generator != null)
                            CheckAuctionEnd(now);
                    }
                    return;
                case AuctionPhase.PersonalClue when reviewBatch.Count > 0:
                    EnterReview(AuctionClueChannel.Buy, active, now);
                    return;
                case AuctionPhase.PersonalClue:
                case AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Buy:
                    next = PreparePublicClue() ? AuctionPhase.ClueReview : AuctionPhase.RareClueAuction;
                    break;
                case AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Given:
                    next = AuctionPhase.RareClueAuction;
                    break;
                case AuctionPhase.RareClueAuction when reviewBatch.Count > 0:
                    EnterReview(AuctionClueChannel.Bid, active, now);
                    return;
                case AuctionPhase.RareClueAuction:
                case AuctionPhase.ClueReview when reviewChannel == AuctionClueChannel.Bid:
                    Trigger(SkillHook.RoundEnd, active: active);
                    next = round < MaxRounds ? AuctionPhase.PersonalClue : AuctionPhase.FinalAuction;
                    if (next == AuctionPhase.PersonalClue) round++;
                    break;
                case AuctionPhase.FinalAuction:
                    // 最终拍卖结束直接进入结算揭晓，不再播放阶段过渡。
                    completed = true;
                    RevealAll();
                    return;
                default:
                    return;
            }
            float duration = phaseSettings.Transition;
            Publish(new AuctionProgress(Progress.Sequence + 1, round, AuctionPhase.Transition,
                now + duration, active, 0, next, duration));
        }

        /// <summary>新阶段重置确认位，结算停留至房主返回大厅。</summary>
        private AuctionProgress NewPhase(int round, AuctionPhase phase, int active, double now)
        {
            // 进入阶段时只读取一次，后续调参不改变已同步的截止时间。
            int seconds = phase switch
            {
                AuctionPhase.PersonalClue => phaseSettings.PersonalClue,
                AuctionPhase.ClueReview => phaseSettings.ClueReview,
                AuctionPhase.RareClueAuction => phaseSettings.RareClueAuction,
                AuctionPhase.FinalAuction => phaseSettings.FinalAuction,
                _ => 0
            };
            return new AuctionProgress(Progress.Sequence + 1, round, phase, seconds > 0 ? now + seconds : 0, active, 0);
        }

        /// <summary>只在公开状态变化时推送，客户端用同步时钟推算剩余秒数。</summary>
        private void Publish(AuctionProgress progress)
        {
            Progress = progress;
            for (int seat = 0; seat < BoardDisclosure.SeatCount; seat++)
                if ((progress.ActiveSeats & (1 << seat)) != 0)
                    ProgressReady?.Invoke(seat, progress);
            skills.Flush(SkillNoticeReady);
        }

        /// <summary>调试工具即时发放指定线索，不干扰正常对局的待查看批次。</summary>
        public bool GrantClue(int grantId, AuctionClueCatalog.Entry clue, int audience, out ClueEntry entry)
        {
            entry = null;
            if (state == null || clue == null || audience < BoardDisclosure.Public || audience >= BoardDisclosure.SeatCount)
                return false;
            string rule = JsonUtility.ToJson(clue);
            if (state.TryGetGrant(grantId, out var previous))
            {
                if (previous.Audience != audience || previous.RuleJson != rule) return false;
                entry = previous;
                return true;
            }

            if (!resolver.TryResolve(state.Board, clue, id => state.GetKnownFields(audience, id), out var result))
                return false;
            var resolved = new ClueEntry(grantId, audience, rule, result);
            if (!state.TryReserve(resolved)) return false;
            var changes = state.RevealReserved(resolved);
            usedRules.Add(rule);
            entry = resolved;
            foreach (var change in changes)
                DeltaReady?.Invoke(change.Key, change.Value);
            return true;
        }

        /// <summary>仅在服务端重新授权绑定后恢复在线资格，不恢复断线前的报价。</summary>
        public void RestoreSeat(int seat)
        {
            if (state == null || seat < 0 || seat >= BoardDisclosure.SeatCount) return;
            if ((participantSeats & (1 << seat)) == 0) return;
            int active = Progress.ActiveSeats | (1 << seat);
            if (active == Progress.ActiveSeats) return;
            Publish(new AuctionProgress(Progress.Sequence, Progress.Round, Progress.Phase, Progress.Deadline,
                active, Progress.ReadySeats, Progress.NextPhase, Progress.TransitionDuration));
        }

        /// <summary>发布指定席位的当前快照。</summary>
        public void ResyncSeat(int seat)
        {
            if (state != null && seat >= 0 && seat < BoardDisclosure.SeatCount)
            {
                // 结算补发也要先切页，开局则先清空上一局布局再显示主棋盘。
                bool settled = Progress.Phase == AuctionPhase.Settlement;
                if (settled) ProgressReady?.Invoke(seat, Progress);
                SnapshotReady?.Invoke(seat, state.CreateSnapshot(seat));
                if (!settled) ProgressReady?.Invoke(seat, Progress);
            }
        }

        /// <summary>结束本局并揭晓藏品，正常拍卖与调试入口共用同一结算顺序。</summary>
        public void RevealAll()
        {
            if (state == null || Progress.Phase == AuctionPhase.Settlement) return;
            // 同一网络对象按序投递，先让各席切到无倒计时的结算页，再发送完整藏品。
            if (completed) BeginPhase(Progress.Round, AuctionPhase.Settlement, Progress.ActiveSeats, 0);
            else Progress = NewPhase(Progress.Round, AuctionPhase.Settlement, Progress.ActiveSeats, 0);
            Publish(Progress);
            foreach (var change in state.RevealAll())
                DeltaReady?.Invoke(change.Key, change.Value);
            // 以结算提交完成为对局结束，客户端停留在结算页不会重复触发。
            if (completed)
            {
                Trigger(SkillHook.PhaseExit);
                Trigger(SkillHook.MatchEnd);
                skills.Flush(SkillNoticeReady);
            }
        }
    }
}
