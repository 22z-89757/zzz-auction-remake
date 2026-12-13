using System;
using System.Collections.Generic;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>汇总藏品的基础属性、占格尺寸和图标。</summary>
    [CreateAssetMenu(menuName = "Auction/Collectible Catalog", fileName = "AuctionCollectibleCatalog")]
    public sealed class AuctionCollectibleCatalog : ScriptableObject
    {
        /// <summary>描述一种可出现在拍卖盲盒中的藏品。</summary>
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private int id;
            [SerializeField] private string displayName;
            [SerializeField] private string nameKey;
            [SerializeField] private int value;
            [SerializeField] private int quality;
            [SerializeField] private int categoryId;
            [SerializeField] private string categoryName;
            [SerializeField] private int shapeId;
            [SerializeField, Tooltip("X 为列数，Y 为行数。")] private Vector2Int gridSize;
            [SerializeField] private int occupiedCells;
            [SerializeField] private Sprite categoryIcon;
            [SerializeField] private Sprite originalIcon;
            [SerializeField] private Sprite gridIcon;

            public int Id => id;
            public string DisplayName => displayName;
            public string NameKey => nameKey;
            public int Value => value;
            public int Quality => quality;
            public int CategoryId => categoryId;
            public string CategoryName => categoryName;
            public int ShapeId => shapeId;
            public Vector2Int GridSize => gridSize;
            public int OccupiedCells => occupiedCells;
            public Sprite CategoryIcon => categoryIcon;
            public Sprite OriginalIcon => originalIcon;
            public Sprite GridIcon => gridIcon;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        public IReadOnlyList<Entry> Entries => entries;

        /// <summary>按藏品 ID 查询目录条目。</summary>
        public bool TryGetById(int id, out Entry entry)
        {
            foreach (Entry candidate in entries)
            {
                if (candidate.Id == id)
                {
                    entry = candidate;
                    return true;
                }
            }

            entry = null;
            return false;
        }
    }
}
