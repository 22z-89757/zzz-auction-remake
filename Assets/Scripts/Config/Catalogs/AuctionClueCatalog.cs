using System;
using System.Collections.Generic;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>标记一条线索可出现的玩法渠道。</summary>
    [Flags]
    public enum AuctionClueChannel
    {
        None = 0,
        Buy = 1 << 0,
        Bid = 1 << 1,
        Given = 1 << 2
    }

    /// <summary>配置目标筛选和抽取方式。没有随机标记时，选中筛选后的全部藏品。</summary>
    [Flags]
    public enum AuctionClueSelectionMode
    {
        [InspectorName("全部藏品")] None = 0,
        [InspectorName("指定品类")] ByCategory = 1 << 0,
        [InspectorName("指定品质")] ByQuality = 1 << 1,
        [InspectorName("指定占格数")] ByOccupiedCells = 1 << 2,
        [InspectorName("品质已知")] KnownQuality = 1 << 3,
        [InspectorName("占格最多")] MostOccupiedCells = 1 << 4,
        [InspectorName("品质最高")] HighestQuality = 1 << 5,
        [InspectorName("价值最高")] HighestValue = 1 << 6,
        [InspectorName("随机抽藏品")] RandomItems = 1 << 7,
        [InspectorName("随机抽品类")] RandomCategories = 1 << 8
    }

    /// <summary>标记对同一组目标揭示的逐件信息和汇总信息。</summary>
    [Flags]
    public enum AuctionClueRevealEffects
    {
        [InspectorName("无")] None = 0,
        [InspectorName("轮廓")] Outline = 1 << 0,
        [InspectorName("品质")] Quality = 1 << 1,
        [InspectorName("品类")] Category = 1 << 2,
        [InspectorName("名称和图标")] Identity = 1 << 3,
        [InspectorName("单件价值")] Value = 1 << 4,
        [InspectorName("单件占格数")] OccupiedCells = 1 << 5,
        [InspectorName("藏品件数")] ItemCount = 1 << 6,
        [InspectorName("总占格数")] TotalOccupiedCells = 1 << 7,
        [InspectorName("总价值")] TotalValue = 1 << 8,
        [InspectorName("平均单件价值")] AverageValue = 1 << 9,
        [InspectorName("最高品质")] HighestQuality = 1 << 10,
        [InspectorName("完整信息")] FullInformation = Outline | Quality | Category | Identity | Value
    }

    /// <summary>记录线索筛选所用的藏品品类，数值对应藏品目录的品类 ID。</summary>
    public enum AuctionClueCategory
    {
        [InspectorName("未指定")] None = 0,
        [InspectorName("战术装备")] TacticalEquipment = 1,
        [InspectorName("工业物资")] IndustrialSupplies = 2,
        [InspectorName("珠宝饰品")] Jewelry = 3,
        [InspectorName("音像文件")] Media = 4,
        [InspectorName("收藏纪念")] Memorabilia = 5,
        [InspectorName("日用服饰")] Clothing = 6
    }

    /// <summary>记录线索筛选所用的藏品品质，数值与藏品目录的品质值对应。</summary>
    public enum AuctionClueQuality
    {
        [InspectorName("未指定")] None = 0,
        C = 1,
        B = 2,
        A = 3,
        S = 4,
        Z = 5
    }

    /// <summary>保存拍卖线索的发放条件、目标选择和揭示效果。</summary>
    [CreateAssetMenu(menuName = "Auction/Clue Catalog", fileName = "AuctionClueCatalog")]
    public sealed class AuctionClueCatalog : ScriptableObject
    {
        /// <summary>描述一条可供拍卖玩法选取的线索。</summary>
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private int level;
            [SerializeField, TextArea, Tooltip("可选，用于对照或展示。")] private string text;
            [SerializeField] private AuctionClueChannel channels;
            [SerializeField, Tooltip("未选择随机抽取时，选中筛选后的全部藏品。")]
            private AuctionClueSelectionMode selectionMode;
            [SerializeField] private AuctionClueCategory category;
            [SerializeField] private AuctionClueQuality quality;
            [SerializeField, Min(1)] private int occupiedCells = 1;
            [SerializeField, Min(1)] private int count = 1;
            [SerializeField] private AuctionClueRevealEffects revealEffects;

            /// <summary>技能记录用零星和空渠道标识来源，不参与普通线索抽取。</summary>
            internal static Entry FromSkill(string label, AuctionClueRevealEffects effects) =>
                new Entry { text = label, revealEffects = effects };

            public int Level => level;
            public string Text => text;
            public AuctionClueChannel Channels => channels;
            public AuctionClueSelectionMode SelectionMode => selectionMode;
            public AuctionClueCategory Category => category;
            public AuctionClueQuality Quality => quality;
            public int OccupiedCells => occupiedCells;
            public int Count => count;
            public AuctionClueRevealEffects RevealEffects => revealEffects;

            public bool HasValidRule =>
                revealEffects != AuctionClueRevealEffects.None &&
                (selectionMode & RandomSelectionModes) != RandomSelectionModes &&
                ((selectionMode & RandomSelectionModes) == 0 || count > 0) &&
                ((selectionMode & AuctionClueSelectionMode.ByCategory) == 0 || category != AuctionClueCategory.None) &&
                ((selectionMode & AuctionClueSelectionMode.ByQuality) == 0 || quality != AuctionClueQuality.None) &&
                ((selectionMode & AuctionClueSelectionMode.ByOccupiedCells) == 0 || occupiedCells > 0);

            private const AuctionClueSelectionMode RandomSelectionModes =
                AuctionClueSelectionMode.RandomItems | AuctionClueSelectionMode.RandomCategories;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        public IReadOnlyList<Entry> Entries => entries;
    }
}
