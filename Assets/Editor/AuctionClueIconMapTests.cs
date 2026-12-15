using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using AuctionRemake.UI;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.EditorTests
{
    /// <summary>检查线索图标映射、缺省回退和卡片复用。</summary>
    public sealed class AuctionClueIconMapTests
    {
        /// <summary>目录中每种实际效果都应存在明确映射，不能靠默认图标掩盖漏配。</summary>
        [Test]
        public void CatalogEffectsHaveExplicitSprites()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<AuctionClueCatalog>("Assets/Data/SOdata/AuctionClueCatalog.asset");
            var map = AssetDatabase.LoadAssetAtPath<AuctionClueIconMap>("Assets/Data/SOdata/AuctionClueIconMap.asset");
            var prefab = AssetDatabase.LoadAssetAtPath<AuctionClueTile>("Assets/Prefab/UI/AuctionClueTile.prefab");
            using var tileData = new SerializedObject(prefab);
            Assert.AreEqual(map, tileData.FindProperty("iconMap").objectReferenceValue);
            var copy = Object.Instantiate(map);
            try
            {
                using var data = new SerializedObject(copy);
                data.FindProperty("fallback").objectReferenceValue = null;
                data.ApplyModifiedPropertiesWithoutUndo();
                foreach (var effects in catalog.Entries.Select(entry => entry.RevealEffects).Distinct())
                    Assert.IsNotNull(copy.GetIcon(effects), effects.ToString());
            }
            finally
            {
                Object.DestroyImmediate(copy);
            }
        }

        /// <summary>使用内存副本替换组合效果，验证同一张卡片切换类型时不会沿用旧图标。</summary>
        [Test]
        public void ReusedTileReadsReplacementAndFallsBackForMissingEffects()
        {
            var source = AssetDatabase.LoadAssetAtPath<AuctionClueIconMap>("Assets/Data/SOdata/AuctionClueIconMap.asset");
            var copy = Object.Instantiate(source);
            var tile = Object.Instantiate(AssetDatabase.LoadAssetAtPath<AuctionClueTile>("Assets/Prefab/UI/AuctionClueTile.prefab"));
            try
            {
                using var data = new SerializedObject(copy);
                var entries = data.FindProperty("entries");
                entries.arraySize = 1;
                var first = entries.GetArrayElementAtIndex(0);
                const Effect combined = Effect.Outline | Effect.Quality;
                first.FindPropertyRelative("effects").intValue = (int)combined;
                var replacement = source.GetIcon(Effect.Category);
                var fallback = source.GetIcon(Effect.Value);
                first.FindPropertyRelative("sprite").objectReferenceValue = replacement;
                data.FindProperty("fallback").objectReferenceValue = fallback;
                data.ApplyModifiedPropertiesWithoutUndo();
                using var tileData = new SerializedObject(tile);
                tileData.FindProperty("iconMap").objectReferenceValue = copy;
                tileData.ApplyModifiedPropertiesWithoutUndo();
                var image = (Image)tileData.FindProperty("icon").objectReferenceValue;
                var offer = new RareOffer { effects = combined, level = 2, leader = -1 };
                tile.PlaceInList(0);
                tile.ShowBid(offer, 0, "", false, false, 1000, () => { });
                Assert.AreEqual(replacement, image.sprite);
                var tint = image.color;
                tile.PlaceInList(0);
                offer.effects = Effect.Outline;
                offer.level = 6;
                tile.ShowBid(offer, 0, "", false, false, 1000, () => { });
                Assert.AreEqual(fallback, image.sprite);
                Assert.AreNotEqual(tint, image.color);
            }
            finally
            {
                Object.DestroyImmediate(tile.gameObject);
                Object.DestroyImmediate(copy);
            }
        }
    }
}
