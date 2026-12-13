using AuctionRemake.Gameplay.Board;
using NUnit.Framework;

namespace AuctionRemake.EditorTests
{
    /// <summary>使用模拟绝对时间验证通用拍品，不依赖网络时钟。</summary>
    public sealed class AuctionLotTests
    {
        /// <summary>只有有效报价能延长当前拍品，窗口边界不额外加时。</summary>
        [Test]
        public void ExtendOnlyValidBids()
        {
            var a = new AuctionLot(100, 10, 115, 5);
            var b = new AuctionLot(100, 10, 115, 5);
            Assert.AreEqual(15, a.GetRemainingTime(100));
            Assert.IsFalse(a.IsInExtensionWindow(105));
            Assert.IsTrue(a.TryBid(0, 100, 105));
            Assert.AreEqual(115, a.Deadline);
            Assert.IsTrue(a.IsInExtensionWindow(110));
            Assert.IsTrue(a.TryBid(1, 110, 110));
            Assert.AreEqual(115, a.Deadline);
            Assert.IsTrue(a.TryBid(0, 120, 111));
            Assert.IsFalse(a.TryBid(1, 129, 113));
            Assert.AreEqual(116, a.Deadline);
            Assert.IsTrue(a.TryBid(1, 150, 114));
            Assert.AreEqual(119, a.Deadline);
            Assert.AreEqual(115, b.Deadline);
            Assert.IsTrue(b.TryClose(115));
            Assert.AreEqual(AuctionLotState.Unsold, b.State);
            Assert.IsFalse(a.TryClose(118));
            Assert.IsFalse(a.TryBid(0, 160, 119));
            Assert.IsFalse(a.TryWithdraw(1, 119));
            Assert.IsTrue(a.TryClose(119));
            Assert.AreEqual(AuctionLotState.Sold, a.State);
            Assert.IsFalse(a.TryClose(120));
            Assert.IsFalse(a.TryBid(0, 160, 120));
        }

        /// <summary>撤标保持当前截止时间，零延时配置不改变原始时间。</summary>
        [TestCase(0, 15)]
        [TestCase(5, 19)]
        public void WithdrawKeepsDeadline(int window, int deadline)
        {
            var lot = new AuctionLot(100, 10, 15, window);
            Assert.IsFalse(lot.TryBid(0, 99, 14));
            Assert.IsTrue(lot.TryBid(0, 100, 14));
            Assert.IsFalse(lot.TryWithdraw(1, 14));
            Assert.IsTrue(lot.TryWithdraw(0, 14));
            Assert.AreEqual(100, lot.NextPrice);
            Assert.AreEqual(deadline, lot.Deadline);
            Assert.IsTrue(lot.TryClose(deadline));
            Assert.AreEqual(AuctionLotState.Unsold, lot.State);
        }
    }
}
