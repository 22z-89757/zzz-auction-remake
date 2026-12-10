using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AuctionRemake.Editor
{
    /// <summary>根据拍卖藏品的行列数据生成格子版图标。</summary>
    public static class AuctionGridSpriteBuilder
    {
        private const int PixelsPerCell = 64;
        private const int IconPadding = 4;

        /// <summary>记录索引中与格子图标相关的字段。</summary>
        [Serializable]
        private sealed class Entry
        {
            public int item_id;
            public string name;
            public int rows;
            public int cols;
            public string file;
        }

        /// <summary>为 Unity JSON 反序列化提供数组的根对象。</summary>
        [Serializable]
        private sealed class Index
        {
            public Entry[] items;
        }

        /// <summary>批量生成索引中的全部格子版图标。</summary>
        [MenuItem("Tools/zzz-auction-remake/AuctionGridSpriteBuilder/Rebuild Grid Sprites")]
        public static void Rebuild()
        {
            var (indexFile, sourceFolder, outputFolder) = AuctionGridSpriteSettings.GetInputs();
            Entry[] entries = LoadEntries(indexFile);
            Rebuild(entries, sourceFolder, outputFolder);
            Debug.Log($"已校验 {entries.Length} 张拍卖格子 Sprite。");
        }

        /// <summary>读取并验证藏品 ID、文件名和占格尺寸。</summary>
        private static Entry[] LoadEntries(TextAsset indexFile)
        {
            string indexPath = AssetDatabase.GetAssetPath(indexFile);
            Entry[] entries;
            try
            {
                entries = JsonUtility.FromJson<Index>("{\"items\":" + indexFile.text + "}")?.items;
            }
            catch (ArgumentException error)
            {
                throw new InvalidDataException($"无法读取格子图标索引，文件应包含 JSON 数组：{indexPath}", error);
            }

            if (entries == null || entries.Length == 0)
                throw new InvalidDataException($"拍卖藏品索引为空：{indexPath}");

            var ids = new HashSet<int>();
            foreach (Entry entry in entries)
            {
                if (entry == null || entry.item_id <= 0 || !ids.Add(entry.item_id) ||
                    entry.rows < 1 || entry.rows > 4 || entry.cols < 1 || entry.cols > 4 ||
                    entry.file != $"{entry.item_id}.png")
                    throw new InvalidDataException($"无效或重复的格子图标条目：{entry?.item_id}");
            }

            return entries;
        }

        /// <summary>生成指定图标，导入后校验 Sprite 的原始矩形。</summary>
        private static void Rebuild(IReadOnlyList<Entry> entries, string sourceFolder, string outputFolder)
        {
            // 先完成解码和缩放，避免一张坏图留下只更新了一部分的输出。
            byte[][] images = entries.Select(entry => BuildPng(entry, sourceFolder)).ToArray();

            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                string destination = $"{outputFolder}/{entry.file}";
                byte[] png = images[i];
                if (!File.Exists(destination) || !File.ReadAllBytes(destination).SequenceEqual(png))
                    File.WriteAllBytes(destination, png);
            }

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            using (new AssetDatabase.AssetEditingScope())
            {
                foreach (Entry entry in entries)
                    ConfigureSpriteImporter($"{outputFolder}/{entry.file}");
            }

            foreach (Entry entry in entries)
                ValidateSprite(entry, outputFolder);
        }

        /// <summary>检查生成的 Sprite 是否覆盖完整的格子画布。</summary>
        private static void ValidateSprite(Entry entry, string outputFolder)
        {
            string path = $"{outputFolder}/{entry.file}";
            Sprite sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null ||
                sprite.rect.width != entry.cols * PixelsPerCell ||
                sprite.rect.height != entry.rows * PixelsPerCell)
                throw new InvalidDataException($"Sprite 矩形与占格尺寸不符：{path}");
        }

        /// <summary>去掉原图空白，将可见像素等比缩放到透明格子画布上。</summary>
        private static byte[] BuildPng(Entry entry, string sourceFolder)
        {
            string sourcePath = $"{sourceFolder}/{entry.file}";
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException("找不到藏品图标。", sourcePath);

            int width = entry.cols * PixelsPerCell;
            int height = entry.rows * PixelsPerCell;
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var target = new Texture2D(width, height, TextureFormat.RGBA32, false);
            try
            {
                byte[] original = File.ReadAllBytes(sourcePath);
                if (!ImageConversion.LoadImage(source, original))
                    throw new InvalidDataException($"无法解码藏品 PNG：{entry.file}");

                Color32[] sourcePixels = source.GetPixels32();
                RectInt bounds = FindVisibleBounds(sourcePixels, source.width, source.height);
                Vector2 available = new Vector2(width - 2 * IconPadding, height - 2 * IconPadding);
                float scale = Mathf.Min(available.x / bounds.width, available.y / bounds.height);
                int artWidth = Mathf.Max(1, Mathf.RoundToInt(bounds.width * scale));
                int artHeight = Mathf.Max(1, Mathf.RoundToInt(bounds.height * scale));
                int left = (width - artWidth) / 2;
                int bottom = (height - artHeight) / 2;
                var targetPixels = new Color32[width * height];

                for (int y = 0; y < artHeight; y++)
                {
                    float sourceY = bounds.y + (y + 0.5f) * bounds.height / artHeight - 0.5f;
                    for (int x = 0; x < artWidth; x++)
                    {
                        float sourceX = bounds.x + (x + 0.5f) * bounds.width / artWidth - 0.5f;
                        targetPixels[(bottom + y) * width + left + x] =
                            Sample(sourcePixels, source.width, bounds, sourceX, sourceY);
                    }
                }

                target.SetPixels32(targetPixels);
                target.Apply();
                return ImageConversion.EncodeToPNG(target);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        /// <summary>查找所有可见像素的外接矩形。</summary>
        private static RectInt FindVisibleBounds(Color32[] pixels, int width, int height)
        {
            int left = width;
            int right = -1;
            int bottom = height;
            int top = -1;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (pixels[y * width + x].a == 0)
                        continue;

                    left = Mathf.Min(left, x);
                    right = Mathf.Max(right, x);
                    bottom = Mathf.Min(bottom, y);
                    top = Mathf.Max(top, y);
                }
            }

            if (right < left)
                throw new InvalidDataException("藏品图标没有可见像素。");

            return new RectInt(left, bottom, right - left + 1, top - bottom + 1);
        }

        /// <summary>预乘透明度后进行双线性采样，避免透明边出现杂色。</summary>
        private static Color32 Sample(Color32[] pixels, int stride, RectInt bounds, float x, float y)
        {
            x = Mathf.Clamp(x, bounds.xMin, bounds.xMax - 1);
            y = Mathf.Clamp(y, bounds.yMin, bounds.yMax - 1);
            int x0 = Mathf.FloorToInt(x);
            int y0 = Mathf.FloorToInt(y);
            int x1 = Mathf.Min(x0 + 1, bounds.xMax - 1);
            int y1 = Mathf.Min(y0 + 1, bounds.yMax - 1);
            Color bottom = Color.LerpUnclamped(Premultiply(pixels[y0 * stride + x0]),
                Premultiply(pixels[y0 * stride + x1]), x - x0);
            Color top = Color.LerpUnclamped(Premultiply(pixels[y1 * stride + x0]),
                Premultiply(pixels[y1 * stride + x1]), x - x0);
            Color result = Color.LerpUnclamped(bottom, top, y - y0);
            if (result.a > 0)
            {
                result.r /= result.a;
                result.g /= result.a;
                result.b /= result.a;
            }

            return result;
        }

        /// <summary>将像素颜色转换为预乘透明度的颜色。</summary>
        private static Color Premultiply(Color color)
        {
            return new Color(color.r * color.a, color.g * color.a, color.b * color.a, color.a);
        }

        /// <summary>将导入设置写到生成文件上，使其在任意输出目录下都能保留完整画布。</summary>
        private static void ConfigureSpriteImporter(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter importer))
                throw new InvalidDataException($"无法导入格子图标：{path}");

            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (importer.textureType == TextureImporterType.Sprite &&
                importer.spriteImportMode == SpriteImportMode.Single &&
                importer.spritePixelsPerUnit == PixelsPerCell &&
                !importer.mipmapEnabled && importer.alphaIsTransparency &&
                importer.npotScale == TextureImporterNPOTScale.None &&
                importer.textureCompression == TextureImporterCompression.Uncompressed &&
                importer.wrapMode == TextureWrapMode.Clamp &&
                settings.spriteMeshType == SpriteMeshType.FullRect &&
                !settings.spriteGenerateFallbackPhysicsShape)
                return;

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerCell;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.wrapMode = TextureWrapMode.Clamp;

            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            settings.spriteGenerateFallbackPhysicsShape = false;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
        }
    }
}
