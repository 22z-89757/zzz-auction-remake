using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using NUnit.Framework;

namespace AuctionRemake.EditorTests
{
    /// <summary>用模拟服务端时钟检查各阶段提示音的触发和去重。</summary>
    public sealed class CountdownTicksTests
    {
        /// <summary>仅最后五次跳秒发声，同秒快照、提前阶段和零秒均保持安静。</summary>
        [TestCase(AuctionPhase.PersonalClue)]
        [TestCase(AuctionPhase.ClueReview)]
        [TestCase(AuctionPhase.RareClueAuction)]
        [TestCase(AuctionPhase.FinalAuction)]
        public void PlaysOncePerSecond(AuctionPhase phase)
        {
            var ticks = new CountdownTicks();
            var progress = new AuctionProgress(1, 1, phase, 10, 15, 0);
            Assert.IsFalse(ticks.ShouldPlay(progress, null, 4.99));
            for (int now = 5; now < 10; now++)
            {
                Assert.IsTrue(ticks.ShouldPlay(progress, null, now));
                Assert.IsFalse(ticks.ShouldPlay(progress, null, now + 0.5));
            }
            Assert.IsFalse(ticks.ShouldPlay(progress, null, 10));
        }

        /// <summary>三张卡与顶部同秒只响一次，延时卡独立继续，成交后立即静音。</summary>
        [Test]
        public void MergesRareTimersAndFollowsExtensions()
        {
            var ticks = new CountdownTicks();
            var progress = new AuctionProgress(7, 1, AuctionPhase.RareClueAuction, 10, 15, 0);
            var offers = new RareOffer[3];
            for (int i = 0; i < offers.Length; i++)
                offers[i] = new RareOffer { deadline = 10, extensionSeconds = 5 };
            Assert.IsTrue(ticks.ShouldPlay(progress, offers, 5));
            Assert.IsFalse(ticks.ShouldPlay(progress, offers, 5.01));
            Assert.IsTrue(ticks.ShouldPlay(progress, offers, 9));
            offers[1].deadline = 14.25;
            Assert.IsTrue(ticks.ShouldPlay(progress, offers, 9.25));
            Assert.IsFalse(ticks.ShouldPlay(progress, offers, 10));
            Assert.IsTrue(ticks.ShouldPlay(progress, offers, 10.25));
            offers[1].state = AuctionLotState.Sold;
            Assert.IsFalse(ticks.ShouldPlay(progress, offers, 11.25));
        }

        /// <summary>过渡不响铃，阶段切换与最终拍卖延时都重新计时。</summary>
        [Test]
        public void RestartsForNewPhaseOrDeadline()
        {
            var ticks = new CountdownTicks();
            Assert.IsFalse(ticks.ShouldPlay(new AuctionProgress(1, 1, AuctionPhase.Transition, 8, 15, 0), null, 6));
            Assert.IsTrue(ticks.ShouldPlay(new AuctionProgress(2, 1, AuctionPhase.ClueReview, 12, 15, 0), null, 7));
            Assert.IsTrue(ticks.ShouldPlay(new AuctionProgress(3, 1, AuctionPhase.FinalAuction, 12, 15, 0), null, 7));
            Assert.IsTrue(ticks.ShouldPlay(new AuctionProgress(3, 1, AuctionPhase.FinalAuction, 12.5, 15, 0), null, 7.5));
        }
    }
}
