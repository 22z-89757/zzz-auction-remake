using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>保存单条技能提示的预制体引用和本次播放动画。</summary>
    [RequireComponent(typeof(RectTransform), typeof(CanvasGroup))]
    public sealed class SkillNotificationRow : MonoBehaviour
    {
        [SerializeField] private Image portrait;
        [SerializeField] private Text label;
        public RectTransform Root => (RectTransform)transform;
        public CanvasGroup Group => GetComponent<CanvasGroup>();
        public Sequence Animation { get; set; }

        /// <summary>复用时替换头像和技能说明，未提供头像时隐藏图片。</summary>
        public void Bind(Sprite sprite, string text)
        {
            portrait.sprite = sprite;
            portrait.enabled = sprite != null;
            label.text = text;
        }
    }
}
