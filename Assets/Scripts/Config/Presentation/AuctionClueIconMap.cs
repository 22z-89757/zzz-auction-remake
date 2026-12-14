using System;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>按完整的线索效果组合选择独立图标，星级配色由棋盘调色板提供。</summary>
    [CreateAssetMenu(menuName = "Auction/Clue Icon Map", fileName = "AuctionClueIconMap")]
    public sealed class AuctionClueIconMap : ScriptableObject
    {
        /// <summary>一组揭示效果对应一张可替换的透明图标。</summary>
        [Serializable]
        public struct Entry
        {
            [InspectorName("揭示效果")] public AuctionClueRevealEffects effects;
            [InspectorName("图标")] public Sprite sprite;
        }

        [SerializeField, InspectorName("默认图标")] private Sprite fallback;
        [SerializeField, InspectorName("效果与图标"), Tooltip("按完整效果组合匹配，重复时使用第一张有效图标。")]
        private Entry[] entries = Array.Empty<Entry>();

        /// <summary>组合效果单独匹配，未配置或资源缺失时返回默认图标。</summary>
        public Sprite GetIcon(AuctionClueRevealEffects effects)
        {
            foreach (var entry in entries)
                if (entry.effects == effects && entry.sprite != null) return entry.sprite;
            return fallback;
        }
    }
}
