namespace AuctionRemake.Gameplay.Board
{
    /// <summary>单局的公开阶段，等待状态用于尚未收到开局数据的客户端。</summary>
    public enum AuctionPhase : byte
    {
        Waiting, PersonalClue, PublicClue, RareClueAuction, FinalAuction, Settlement, Transition
    }

    /// <summary>单局公开快照。阶段序号跨调试重开递增，席位掩码按固定席号记录。</summary>
    public readonly struct AuctionProgress
    {
        public readonly int Sequence;
        public readonly int Round;
        public readonly AuctionPhase Phase;
        public readonly double Deadline;
        public readonly int ActiveSeats;
        public readonly int ReadySeats;
        // 过渡期间 Round 指向即将进入的回合，客户端依据截止时间还原动画进度。
        public readonly AuctionPhase NextPhase;
        public readonly float TransitionDuration;

        public bool AllowsContinue => Phase == AuctionPhase.PersonalClue || Phase == AuctionPhase.PublicClue;

        /// <summary>保存服务端决定的回合、阶段、截止时间和确认状态。</summary>
        public AuctionProgress(int sequence, int round, AuctionPhase phase, double deadline, int activeSeats, int readySeats,
            AuctionPhase nextPhase = AuctionPhase.Waiting, float transitionDuration = 0)
        {
            Sequence = sequence;
            Round = round;
            Phase = phase;
            Deadline = deadline;
            ActiveSeats = activeSeats;
            ReadySeats = readySeats;
            NextPhase = nextPhase;
            TransitionDuration = transitionDuration;
        }

        /// <summary>只允许在场且本阶段尚未确认的席位提交继续。</summary>
        public bool CanContinue(int seat) => AllowsContinue && seat >= 0 && seat < BoardDisclosure.SeatCount &&
            (ActiveSeats & ~ReadySeats & (1 << seat)) != 0;
    }
}
