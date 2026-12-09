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

    /// <summary>保存拍卖线索的等级、正文模板和出现渠道。</summary>
    [CreateAssetMenu(menuName = "Auction/Clue Catalog", fileName = "AuctionClueCatalog")]
    public sealed class AuctionClueCatalog : ScriptableObject
    {
        /// <summary>描述一条可供拍卖玩法选取的线索。</summary>
        [Serializable]
        public sealed class Entry
        {
            [SerializeField] private int level;
            [SerializeField, TextArea] private string text;
            [SerializeField] private AuctionClueChannel channels;

            public int Level => level;
            public string Text => text;
            public AuctionClueChannel Channels => channels;
        }

        [SerializeField] private Entry[] entries = Array.Empty<Entry>();

        public IReadOnlyList<Entry> Entries => entries;
    }
}
