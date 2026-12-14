using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>分渠道配置各星级的相对抽取权重，同星级规则数量不影响其总权重。</summary>
    [CreateAssetMenu(menuName = "Auction/Clue Draw Settings", fileName = "ClueDrawSettings")]
    public sealed class ClueDrawSettings : ScriptableObject
    {
        /// <summary>零权重禁用对应星级，所有可抽星级按剩余权重重新归一化。</summary>
        [System.Serializable]
        private sealed class Weights
        {
            [Min(0), InspectorName("1 星")] public int one = 1;
            [Min(0), InspectorName("2 星")] public int two = 1;
            [Min(0), InspectorName("3 星")] public int three = 1;
            [Min(0), InspectorName("4 星")] public int four = 1;
            [Min(0), InspectorName("5 星")] public int five = 1;
            [Min(0), InspectorName("6 星")] public int six = 1;

            /// <summary>按一到六星读取配置，越界星级不入池。</summary>
            public int Get(int level) => level switch
            {
                1 => one, 2 => two, 3 => three, 4 => four, 5 => five, 6 => six, _ => 0
            };
        }

        [Header("相对权重（无需合计为 100，0 表示禁用）")]
        [SerializeField, InspectorName("个人线索购买")] private Weights buy = new();
        [SerializeField, InspectorName("公共线索公示")] private Weights given = new();
        [SerializeField, InspectorName("珍贵线索拍卖")] private Weights bid = new();

        /// <summary>获取指定渠道和星级的非负权重。</summary>
        public int Weight(AuctionClueChannel channel, int level)
        {
            var weights = channel switch
            {
                AuctionClueChannel.Buy => buy, AuctionClueChannel.Given => given,
                AuctionClueChannel.Bid => bid, _ => null
            };
            return Mathf.Max(0, weights?.Get(level) ?? 0);
        }
    }
}
