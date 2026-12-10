using System;
using UnityEditor;
using UnityEngine;

namespace AuctionRemake.Editor
{
    /// <summary>保存格子 Sprite 生成所用的索引文件、原图目录和输出目录。</summary>
    public sealed class AuctionGridSpriteSettings : ScriptableObject
    {
        public const string AssetPath = "Assets/Editor/tools/AuctionGridSpriteBuilder/AuctionGridSpriteSettings.asset";

        [SerializeField, InspectorName("索引文件"), Tooltip("拖入包含 item_id、rows、cols 和 file 的 JSON 索引文件。")]
        private TextAsset indexFile;

        [SerializeField, InspectorName("原图目录"), Tooltip("拖入 Assets 下存放原始道具 PNG 的文件夹。")]
        private DefaultAsset sourceFolder;

        [SerializeField, InspectorName("输出目录"), Tooltip("拖入 Assets 下用于存放生成版 Sprite 的文件夹。")]
        private DefaultAsset outputFolder;

        /// <summary>在 Project 和 Inspector 中定位生成设置。</summary>
        [MenuItem("Tools/zzz-auction-remake/AuctionGridSpriteBuilder/Grid Sprite Settings")]
        private static void OpenSettings()
        {
            var settings = Load();
            Selection.activeObject = settings;
            EditorGUIUtility.PingObject(settings);
        }

        /// <summary>读取索引和目录，避免将生成图覆盖到原图上。</summary>
        internal static (TextAsset index, string source, string output) GetInputs()
        {
            var settings = Load();
            if (settings.indexFile == null)
                throw new InvalidOperationException("请在格子 Sprite 设置中为「索引文件」选择 JSON 索引文件。");

            string source = GetFolderPath(settings.sourceFolder, "原图目录");
            string output = GetFolderPath(settings.outputFolder, "输出目录");
            if (string.Equals(source, output, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("原图目录和输出目录必须是不同的文件夹。");

            return (settings.indexFile, source, output);
        }

        /// <summary>加载项目中固定位置的设置资产。</summary>
        private static AuctionGridSpriteSettings Load()
        {
            var settings = AssetDatabase.LoadAssetAtPath<AuctionGridSpriteSettings>(AssetPath);
            if (settings == null)
                throw new InvalidOperationException($"找不到格子 Sprite 设置：{AssetPath}");

            return settings;
        }

        /// <summary>将 Inspector 中的文件夹引用转换为有效的项目路径。</summary>
        private static string GetFolderPath(DefaultAsset folder, string label)
        {
            string path = AssetDatabase.GetAssetPath(folder);
            if (string.IsNullOrEmpty(path) ||
                !path.StartsWith("Assets/", StringComparison.Ordinal) ||
                !AssetDatabase.IsValidFolder(path))
                throw new InvalidOperationException($"请在格子 Sprite 设置中为「{label}」选择 Assets 下的文件夹。");

            return path;
        }
    }
}
