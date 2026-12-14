using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>所有场次共用的阶段时长和线索交易参数。</summary>
    [CreateAssetMenu(menuName = "Auction/Phase Settings", fileName = "AuctionPhaseSettings")]
    public sealed class AuctionPhaseSettings : ScriptableObject
    {
        [SerializeField, Min(1), InspectorName("个人线索购买（秒）")] private int personalClue = 20;
        [SerializeField, Min(1), InspectorName("线索查看（秒）")] private int clueReview = 8;
        [SerializeField, Min(1), InspectorName("珍贵线索拍卖（秒）")] private int rareClueAuction = 15;
        [SerializeField, Min(0), InspectorName("珍贵线索延时（秒，0 关闭）")] private int rareExtensionSeconds = 5;
        [SerializeField, Min(1), InspectorName("最终拍卖（秒）")] private int finalAuction = 30;
        [SerializeField, Min(0.1f), InspectorName("阶段切换（秒）")] private float transition = 1.5f;

        [SerializeField, Min(0), InspectorName("开局余额")] private int openingBalance = 9510197;
        [SerializeField, Min(0), InspectorName("个人线索单价")] private int cluePrice = 6000;

        [SerializeField, Min(1), InspectorName("珍贵线索起拍价")] private int rareOpeningPrice = 6000;
        [SerializeField, Min(1), InspectorName("珍贵线索加价额")] private int rareIncrement = 1000;

        [SerializeField, Min(0), InspectorName("最终拍卖延时（秒）")] private int finalExtensionSeconds = 5;
        [SerializeField, Min(1), InspectorName("最终拍卖每人出价次数")] private int finalBidLimit = 5;
        [SerializeField, InspectorName("各场起拍价（大众、新贵、富豪）")] private int[] finalPrices = { 60000, 120000, 240000 };
        [SerializeField, InspectorName("各场最小加价额")] private int[] finalSteps = { 1000, 5000, 10000 };
        [SerializeField, InspectorName("抢拍基础费（第3、4回合）")] private int[] rushFees = { 20000, 10000 };

        public int FinalExtensionSeconds => Mathf.Max(0, finalExtensionSeconds);
        public int FinalBidLimit => Mathf.Max(1, finalBidLimit);

        /// <summary>按场次读取起拍价，缺失配置时使用大众场默认值。</summary>
        public int FinalOpeningPrice(int hall) => hall >= 0 && hall < finalPrices.Length ? Mathf.Max(1, finalPrices[hall]) : 60000;

        /// <summary>按场次读取最小加价额。</summary>
        public int FinalIncrement(int hall) => hall >= 0 && hall < finalSteps.Length ? Mathf.Max(1, finalSteps[hall]) : 1000;

        /// <summary>按回合和场次读取抢拍费用；前两回合不可抢拍返回 0，新贵/富豪场按 2 倍/4 倍缩放。</summary>
        public int RushFee(int round, int hall = 0)
        {
            int index = round - 3;
            if (index < 0) return 0;
            int[] defaults = { 20000, 10000 };
            int baseFee = rushFees != null && index < rushFees.Length ? Mathf.Max(0, rushFees[index])
                : index < defaults.Length ? defaults[index] : defaults[^1];
            int scale = hall <= 0 ? 1 : hall == 1 ? 2 : 4;
            return baseFee * scale;
        }

        public int RareOpeningPrice => Mathf.Max(1, rareOpeningPrice);
        public int RareIncrement => Mathf.Max(1, rareIncrement);
        public int OpeningBalance => Mathf.Max(0, openingBalance);
        public int CluePrice => Mathf.Max(0, cluePrice);
        public int PersonalClue => Mathf.Max(1, personalClue);
        public int ClueReview => Mathf.Max(1, clueReview);
        public int RareClueAuction => Mathf.Max(1, rareClueAuction);
        public int RareExtensionSeconds => Mathf.Max(0, rareExtensionSeconds);
        public int FinalAuction => Mathf.Max(1, finalAuction);
        public float Transition => Mathf.Max(0.1f, transition);
    }
}
