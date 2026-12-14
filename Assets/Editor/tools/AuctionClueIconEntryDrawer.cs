using AuctionRemake.Data;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace AuctionRemake.Editor
{
    /// <summary>在映射列表中直接显示效果选择、可替换的 Sprite 和透明图标预览。</summary>
    [CustomPropertyDrawer(typeof(AuctionClueIconMap.Entry))]
    internal sealed class AuctionClueIconEntryDrawer : PropertyDrawer
    {
        /// <summary>使用深色底预览未染色图标，拖入新资源后立即更新。</summary>
        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var sprite = property.FindPropertyRelative("sprite");
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            var preview = new Image { sprite = sprite.objectReferenceValue as Sprite, scaleMode = ScaleMode.ScaleToFit };
            preview.style.width = 40;
            preview.style.height = 40;
            preview.style.backgroundColor = new Color(0.1f, 0.1f, 0.1f);
            preview.TrackPropertyValue(sprite, current => preview.sprite = current.objectReferenceValue as Sprite);
            row.Add(preview);

            var fields = new VisualElement();
            fields.style.flexGrow = 1;
            fields.style.flexBasis = 0;
            fields.Add(new PropertyField(property.FindPropertyRelative("effects"), "揭示效果"));
            fields.Add(new PropertyField(sprite, "图标"));
            row.Add(fields);
            return row;
        }
    }
}
