using System;
using AuctionRemake.Gameplay.Board;

namespace AuctionRemake.UI
{
    /// <summary>合并阶段和各拍品的最后五秒提示，独立于界面重新绑定和网络快照刷新。</summary>
    public sealed class CountdownTicks
    {
        public const int Window = 5;

        /// <summary>记录单个计时器上次响铃的截止时间与秒数。</summary>
        private struct Timer
        {
            private double deadline;
            private int seconds;

            /// <summary>同一截止时间只在秒数递减时响铃，延时后允许重新从五秒开始。</summary>
            public bool Advance(double end, double now)
            {
                double left = end - now;
                if (left <= 0 || left > Window) return false;
                int next = (int)Math.Ceiling(left);
                if (deadline == end && next >= seconds) return false;
                deadline = end;
                seconds = next;
                return true;
            }
        }

        private int sequence;
        private Timer stage;
        private Timer[] lots = Array.Empty<Timer>();

        /// <summary>按服务端时钟采样所有可见倒计时，同帧同时跳秒只返回一次播放请求。</summary>
        public bool ShouldPlay(AuctionProgress progress, RareOffer[] offers, double now)
        {
            if (progress.Phase == AuctionPhase.Transition || progress.Phase == AuctionPhase.Waiting ||
                progress.Phase == AuctionPhase.Settlement || progress.Deadline <= 0) return false;
            if (sequence != progress.Sequence)
            {
                sequence = progress.Sequence;
                stage = default;
                Array.Clear(lots, 0, lots.Length);
            }

            bool play = stage.Advance(progress.Deadline, now);
            if (progress.Phase != AuctionPhase.RareClueAuction || offers == null) return play;
            if (lots.Length < offers.Length) Array.Resize(ref lots, offers.Length);
            for (int i = 0; i < offers.Length; i++)
            {
                var offer = offers[i];
                if (offer.state != AuctionLotState.Bidding || offer.deadline - now > offer.extensionSeconds) continue;
                // 即便顶部已触发也要推进所有拍品，避免下一帧重复播放。
                play |= lots[i].Advance(offer.deadline, now);
            }
            return play;
        }
    }
}
