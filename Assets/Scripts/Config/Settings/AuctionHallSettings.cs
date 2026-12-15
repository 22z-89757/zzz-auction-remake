using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>单个拍卖场次的经济与竞价参数配置，供场次列表按顺序引用与扩展。</summary>
    [CreateAssetMenu(menuName = "Auction/Hall Settings", fileName = "Hall_新场次")]
    public sealed class AuctionHallSettings : ScriptableObject
    {
        private static readonly int[] DefaultRushFees = { 30000, 20000 };

        [Header("场次信息与门槛")]
        [SerializeField, InspectorName("场次名称")] private string hallName = "大众场";
        [SerializeField, Min(0), InspectorName("入场费")] private int entryFee;
        [SerializeField, Min(0), InspectorName("推荐本金")] private int recommendedCapital = 300000;

        [Header("线索与抢拍价格")]
        [SerializeField, Min(0), InspectorName("个人线索单价")] private int cluePrice = 6000;
        [SerializeField, Min(1), InspectorName("珍贵线索起拍价")] private int rareOpeningPrice = 6000;
        [SerializeField, Min(1), InspectorName("珍贵线索加价额")] private int rareIncrement = 1000;
        [SerializeField, InspectorName("抢拍费用（第3、4回合）")] private int[] rushFees = { 30000, 20000 };

        [Header("最终拍卖价格与调整值")]
        [SerializeField, Min(1), InspectorName("最终拍卖起拍价")] private int finalOpeningPrice = 60000;
        [SerializeField, Min(1), InspectorName("最终拍卖最小加价额")] private int finalIncrement = 1000;
        [SerializeField, Min(1), InspectorName("最终拍卖基础调整额")] private int finalAdjustStep = 20000;
        [SerializeField, Min(1), InspectorName("最终拍卖大额调整倍数")] private int finalAdjustLargeMultiplier = 5;

        public string HallName => string.IsNullOrWhiteSpace(hallName) ? name : hallName;
        public int EntryFee => Mathf.Max(0, entryFee);
        public int RecommendedCapital => Mathf.Max(0, recommendedCapital);
        public int CluePrice => Mathf.Max(0, cluePrice);
        public int RareOpeningPrice => Mathf.Max(1, rareOpeningPrice);
        public int RareIncrement => Mathf.Max(1, rareIncrement);
        public int FinalOpeningPrice => Mathf.Max(1, finalOpeningPrice);
        public int FinalIncrement => Mathf.Max(1, finalIncrement);
        public int FinalAdjustStep => Mathf.Max(1, finalAdjustStep);
        public int FinalAdjustLargeMultiplier => Mathf.Max(1, finalAdjustLargeMultiplier);

        /// <summary>生成最终拍卖的三个调整值：前两个互为相反数（-step、+step），最后一个为基础值的正整数倍（+step × 倍数）。</summary>
        public long[] FinalAdjustDeltas()
        {
            long step = FinalAdjustStep;
            return new[] { -step, step, step * FinalAdjustLargeMultiplier };
        }

        /// <summary>按线索回合读取本场抢拍费用；前两回合不可抢拍返回 0。</summary>
        public int RushFee(int round)
        {
            int index = round - 3;
            if (index < 0) return 0;
            if (rushFees != null && rushFees.Length > 0)
            {
                int value = index < rushFees.Length ? rushFees[index] : rushFees[^1];
                return Mathf.Max(0, value);
            }
            return index < DefaultRushFees.Length ? DefaultRushFees[index] : DefaultRushFees[^1];
        }

        /// <summary>在 Inspector 修改参数时钳制下限，确保数值配置始终合法。</summary>
        private void OnValidate()
        {
            entryFee = Mathf.Max(0, entryFee);
            recommendedCapital = Mathf.Max(0, recommendedCapital);
            cluePrice = Mathf.Max(0, cluePrice);
            rareOpeningPrice = Mathf.Max(1, rareOpeningPrice);
            rareIncrement = Mathf.Max(1, rareIncrement);
            finalOpeningPrice = Mathf.Max(1, finalOpeningPrice);
            finalIncrement = Mathf.Max(1, finalIncrement);
            finalAdjustStep = Mathf.Max(1, finalAdjustStep);
            finalAdjustLargeMultiplier = Mathf.Max(1, finalAdjustLargeMultiplier);
            if (rushFees != null)
            {
                for (int i = 0; i < rushFees.Length; i++)
                    if (rushFees[i] < 0) rushFees[i] = 0;
            }
        }
    }
}
