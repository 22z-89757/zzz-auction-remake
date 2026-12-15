using System;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>为首次创建的玩家档案和未指定席位余额的测试对局提供初始资产。</summary>
    [CreateAssetMenu(menuName = "Auction/Player Profile Settings", fileName = "PlayerProfileSettings")]
    public sealed class PlayerProfileSettings : ScriptableObject
    {
        [SerializeField, InspectorName("新玩家初始余额"), Tooltip("仅用于首次建档及未指定余额的测试对局，不覆盖已有存档。")]
        private long initialBalance = 10_000_000L;

        public long InitialBalance => Math.Max(0L, initialBalance);

        /// <summary>限制余额非负，保留长整型金额的完整范围。</summary>
        private void OnValidate() => initialBalance = InitialBalance;
    }
}
