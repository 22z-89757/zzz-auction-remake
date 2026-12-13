using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>所有场次共用的阶段时长和线索交易参数。</summary>
    [CreateAssetMenu(menuName = "Auction/Phase Settings", fileName = "AuctionPhaseSettings")]
    public sealed class AuctionPhaseSettings : ScriptableObject
    {
        [SerializeField, Min(1), InspectorName("个人线索购买（秒）")] private int personalClue = 20;
        [SerializeField, Min(1), InspectorName("公共线索公示（秒）")] private int publicClue = 10;
        [SerializeField, Min(1), InspectorName("珍贵线索拍卖（秒）")] private int rareClueAuction = 15;
        [SerializeField, Min(0), InspectorName("珍贵线索延时（秒，0 关闭）")] private int rareExtensionSeconds = 5;
        [SerializeField, Min(1), InspectorName("最终拍卖（秒）")] private int finalAuction = 30;
        [SerializeField, Min(0.1f), InspectorName("阶段切换（秒）")] private float transition = 1.5f;

        [SerializeField, Min(0), InspectorName("开局余额")] private int openingBalance = 9510197;
        [SerializeField, Min(0), InspectorName("个人线索单价")] private int cluePrice = 6000;

        [SerializeField, Min(1), InspectorName("珍贵线索起拍价")] private int rareOpeningPrice = 6000;
        [SerializeField, Min(1), InspectorName("珍贵线索加价额")] private int rareIncrement = 1000;

        public int RareOpeningPrice => Mathf.Max(1, rareOpeningPrice);
        public int RareIncrement => Mathf.Max(1, rareIncrement);
        public int OpeningBalance => Mathf.Max(0, openingBalance);
        public int CluePrice => Mathf.Max(0, cluePrice);
        public int PersonalClue => Mathf.Max(1, personalClue);
        public int PublicClue => Mathf.Max(1, publicClue);
        public int RareClueAuction => Mathf.Max(1, rareClueAuction);
        public int RareExtensionSeconds => Mathf.Max(0, rareExtensionSeconds);
        public int FinalAuction => Mathf.Max(1, finalAuction);
        public float Transition => Mathf.Max(0.1f, transition);
    }
}
