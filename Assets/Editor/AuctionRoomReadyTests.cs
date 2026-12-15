using AuctionRemake.Networking;
using NUnit.Framework;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证房间全员准备判定规则：仅房主可开局，其余已入座成员须全部准备。</summary>
    public sealed class AuctionRoomReadyTests
    {
        private const ulong Host = 0;

        /// <summary>仅房主一人在房时无需等待其他成员准备，可直接开局。</summary>
        [Test]
        public void HostAloneCountsAsReady()
        {
            var seats = new[] { Host, AuctionRoom.Empty, AuctionRoom.Empty, AuctionRoom.Empty };
            var ready = new[] { false, false, false, false };

            Assert.AreEqual((0, 0), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsTrue(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));
        }

        /// <summary>只要存在未准备的非房主成员，房主不得开始游戏；全部准备后允许开局。</summary>
        [Test]
        public void RequiresEveryOtherMemberToBeReady()
        {
            var seats = new[] { Host, 1UL, 2UL, AuctionRoom.Empty };
            var ready = new[] { false, true, false, false };

            Assert.AreEqual((1, 2), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsFalse(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));

            ready[2] = true;
            Assert.AreEqual((2, 2), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsTrue(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));

            // 成员取消准备后立即重新阻断房主开局。
            ready[1] = false;
            Assert.AreEqual((1, 2), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsFalse(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));
        }

        /// <summary>未准备成员离开空出席位且空位残留标记不干扰判定。</summary>
        [Test]
        public void LeavingUnreadyMemberUnblocksHostAndEmptySlotsAreIgnored()
        {
            var seats = new[] { Host, 1UL, AuctionRoom.Empty, 3UL };
            var ready = new[] { false, true, true, false };

            Assert.AreEqual((1, 2), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsFalse(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));

            // 3 号位未准备成员离开后，剩余非房主成员均已准备。
            seats[3] = AuctionRoom.Empty;
            Assert.AreEqual((1, 1), AuctionRoom.CountOtherMembersReady(seats, ready, Host));
            Assert.IsTrue(AuctionRoom.AreAllOtherMembersReady(seats, ready, Host));
        }

        /// <summary>本地入场费校验在余额不足时阻止准备与开局，余额等于或高于入场费时放行。</summary>
        [Test]
        public void EntryFeeBalanceCheckBlocksInsufficientFundsLocally()
        {
            Assert.IsTrue(AuctionRoom.HasSufficientEntryFee(0, 0));
            Assert.IsFalse(AuctionRoom.HasSufficientEntryFee(0, 50000));
            Assert.IsFalse(AuctionRoom.HasSufficientEntryFee(49999, 50000));
            Assert.IsTrue(AuctionRoom.HasSufficientEntryFee(50000, 50000));
            Assert.IsTrue(AuctionRoom.HasSufficientEntryFee(300000, 50000));
        }
    }
}
