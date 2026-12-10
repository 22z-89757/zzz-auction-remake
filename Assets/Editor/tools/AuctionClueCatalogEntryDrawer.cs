using AuctionRemake.Data;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace AuctionRemake.Editor
{
    /// <summary>根据线索的选择标记动态显示对应的筛选和抽取参数。</summary>
    [CustomPropertyDrawer(typeof(AuctionClueCatalog.Entry))]
    internal sealed class AuctionCluecatalogEntryDrawer : PropertyDrawer
    {
        /// <summary>绘制可折叠的条目，并在选择标记改变时更新参数。</summary>
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var level = property.FindPropertyRelative("level");
            var text = property.FindPropertyRelative("text");
            var mode = property.FindPropertyRelative("selectionMode");
            var effects = property.FindPropertyRelative("revealEffects");
            var foldout = new Foldout { text = property.displayName, value = property.isExpanded };
            foldout.RegisterValueChangedCallback(change =>
            {
                if (change.target == foldout)
                    property.isExpanded = change.newValue;
            });
            foldout.Add(new PropertyField(level, "等级"));
            foldout.Add(new PropertyField(property.FindPropertyRelative("channels"), "出现渠道"));
            var selectionField = new PropertyField(mode, "选择标记");
            foldout.Add(selectionField);

            var category = new PropertyField(property.FindPropertyRelative("category"), "指定品类");
            var quality = new PropertyField(property.FindPropertyRelative("quality"), "指定品质");
            var occupiedCells = new PropertyField(property.FindPropertyRelative("occupiedCells"), "指定占格数");
            var count = new PropertyField(property.FindPropertyRelative("count"));
            var randomWarning = new HelpBox("随机抽藏品和随机抽品类只能选择一种。", HelpBoxMessageType.Error);
            var effectWarning = new HelpBox("请选择至少一种揭示效果。", HelpBoxMessageType.Warning);
            foldout.Add(category);
            foldout.Add(quality);
            foldout.Add(occupiedCells);
            foldout.Add(count);
            foldout.Add(randomWarning);
            var effectsField = new PropertyField(effects, "揭示效果");
            foldout.Add(effectsField);
            foldout.Add(effectWarning);
            var textField = new PropertyField(text, "原文（可选）");
            foldout.Add(textField);

            /// <summary>按当前标记更新字段的显示状态和标签。</summary>
            void UpdateFields()
            {
                var selection = (AuctionClueSelectionMode)mode.intValue;
                bool randomItems = (selection & AuctionClueSelectionMode.RandomItems) != 0;
                bool randomCategories = (selection & AuctionClueSelectionMode.RandomCategories) != 0;
                category.style.display = (selection & AuctionClueSelectionMode.ByCategory) != 0 ? DisplayStyle.Flex : DisplayStyle.None;
                quality.style.display = (selection & AuctionClueSelectionMode.ByQuality) != 0 ? DisplayStyle.Flex : DisplayStyle.None;
                occupiedCells.style.display = (selection & AuctionClueSelectionMode.ByOccupiedCells) != 0 ? DisplayStyle.Flex : DisplayStyle.None;
                count.style.display = randomItems ^ randomCategories ? DisplayStyle.Flex : DisplayStyle.None;
                count.label = randomCategories ? "抽取品类数" : "抽取件数";
                randomWarning.style.display = randomItems && randomCategories ? DisplayStyle.Flex : DisplayStyle.None;
                effectWarning.style.display = effects.intValue == 0 ? DisplayStyle.Flex : DisplayStyle.None;
                foldout.text = string.IsNullOrWhiteSpace(text.stringValue) ? property.displayName : text.stringValue;
            }

            selectionField.TrackPropertyValue(mode, _ => UpdateFields());
            effectsField.TrackPropertyValue(effects, _ => UpdateFields());
            textField.TrackPropertyValue(text, _ => UpdateFields());
            UpdateFields();
            return foldout;
        }
    }
}
