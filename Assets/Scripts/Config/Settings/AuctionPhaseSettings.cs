using System.Collections.Generic;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>管理所有场次共用的阶段时长与规则，并以列表形式持有各场次的独立配置 SO。</summary>
    [CreateAssetMenu(menuName = "Auction/Phase Settings", fileName = "AuctionPhaseSettings")]
    public sealed class AuctionPhaseSettings : ScriptableObject
    {
        private static readonly int[] DefaultRushFees = { 30000, 20000 };

        [Header("阶段时长")]
        [SerializeField, Min(1), InspectorName("个人线索购买（秒）")] private int personalClue = 20;
        [SerializeField, Min(1), InspectorName("线索查看（秒）")] private int clueReview = 8;
        [SerializeField, Min(1), InspectorName("珍贵线索拍卖（秒）")] private int rareClueAuction = 15;
        [SerializeField, Min(0), InspectorName("珍贵线索延时（秒，0 关闭）")] private int rareExtensionSeconds = 5;
        [SerializeField, Min(1), InspectorName("最终拍卖（秒）")] private int finalAuction = 30;
        [SerializeField, Min(0), InspectorName("最终拍卖延时（秒）")] private int finalExtensionSeconds = 5;
        [SerializeField, Min(1), InspectorName("最终拍卖每人出价次数")] private int finalBidLimit = 5;
        [SerializeField, Min(0.1f), InspectorName("阶段切换（秒）")] private float transition = 1.5f;

        [Header("玩家档案")]
        [SerializeField, InspectorName("玩家初始配置")] private PlayerProfileSettings playerProfile;

        [Header("各场次数值配置（按大厅顺序扩展）")]
        [SerializeField, InspectorName("场次配置列表")] private List<AuctionHallSettings> halls = new();

        public IReadOnlyList<AuctionHallSettings> Halls => halls;
        public int FinalExtensionSeconds => Mathf.Max(0, finalExtensionSeconds);
        public int FinalBidLimit => Mathf.Max(1, finalBidLimit);
        public PlayerProfileSettings PlayerProfile => playerProfile != null ? playerProfile :
            throw new System.InvalidOperationException("请在 AuctionPhaseSettings 中绑定玩家初始配置 PlayerProfileSettings。");
        public int PersonalClue => Mathf.Max(1, personalClue);
        public int ClueReview => Mathf.Max(1, clueReview);
        public int RareClueAuction => Mathf.Max(1, rareClueAuction);
        public int RareExtensionSeconds => Mathf.Max(0, rareExtensionSeconds);
        public int FinalAuction => Mathf.Max(1, finalAuction);
        public float Transition => Mathf.Max(0.1f, transition);

        /// <summary>精确按场次下标读取对应的场次 SO；未配置或下标越界时返回 false。</summary>
        public bool TryGetHall(int hall, out AuctionHallSettings hallSettings)
        {
            if (halls != null && hall >= 0 && hall < halls.Count && halls[hall] != null)
            {
                hallSettings = halls[hall];
                return true;
            }
            hallSettings = null;
            return false;
        }

        /// <summary>按场次下标读取对应的场次 SO；当前仅开放单场时自动回退至列表中首个有效场次。</summary>
        public AuctionHallSettings GetHall(int hall)
        {
            if (TryGetHall(hall, out var exact)) return exact;
            if (halls != null)
            {
                for (int i = 0; i < halls.Count; i++)
                    if (halls[i] != null) return halls[i];
            }
            return null;
        }

        /// <summary>按场次读取入场费。</summary>
        public int EntryFee(int hall = 0) => GetHall(hall)?.EntryFee ?? 0;

        /// <summary>按场次读取推荐本金。</summary>
        public int RecommendedCapital(int hall = 0) => GetHall(hall)?.RecommendedCapital ?? 300000;

        /// <summary>按场次读取个人线索单价。</summary>
        public int CluePriceForHall(int hall) => GetHall(hall)?.CluePrice ?? 6000;

        /// <summary>按场次读取珍贵线索起拍价。</summary>
        public int RareOpeningPriceForHall(int hall) => GetHall(hall)?.RareOpeningPrice ?? 6000;

        /// <summary>按场次读取珍贵线索加价额。</summary>
        public int RareIncrementForHall(int hall) => GetHall(hall)?.RareIncrement ?? 1000;

        /// <summary>按场次读取最终拍卖起拍价。</summary>
        public int FinalOpeningPrice(int hall = 0) => GetHall(hall)?.FinalOpeningPrice ?? 60000;

        /// <summary>按场次读取最终拍卖最小加价额。</summary>
        public int FinalIncrement(int hall = 0) => GetHall(hall)?.FinalIncrement ?? 1000;

        /// <summary>按场次读取最终拍卖基础调整额。</summary>
        public int FinalAdjustStep(int hall = 0) => GetHall(hall)?.FinalAdjustStep ?? 20000;

        /// <summary>按场次读取最终拍卖大额调整倍数。</summary>
        public int FinalAdjustLargeMultiplier(int hall = 0) => GetHall(hall)?.FinalAdjustLargeMultiplier ?? 5;

        /// <summary>按场次生成最终拍卖三个调整值（-step、+step、+step × 倍数）。</summary>
        public long[] FinalAdjustDeltas(int hall = 0) => GetHall(hall)?.FinalAdjustDeltas() ?? new long[] { -20000, 20000, 100000 };

        /// <summary>按回合和场次读取抢拍费用；前两回合不可抢拍返回 0。</summary>
        public int RushFee(int round, int hall = 0)
        {
            var config = GetHall(hall);
            if (config != null) return config.RushFee(round);
            int index = round - 3;
            if (index < 0) return 0;
            return index < DefaultRushFees.Length ? DefaultRushFees[index] : DefaultRushFees[^1];
        }

        /// <summary>默认场次（下标 0）的个人线索单价，方便测试与单场调用。</summary>
        public int CluePrice => CluePriceForHall(0);

        /// <summary>默认场次（下标 0）的珍贵线索起拍价，方便测试与单场调用。</summary>
        public int RareOpeningPrice => RareOpeningPriceForHall(0);

        /// <summary>默认场次（下标 0）的珍贵线索加价额，方便测试与单场调用。</summary>
        public int RareIncrement => RareIncrementForHall(0);
    }
}
