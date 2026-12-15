using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI.Effects
{
    /// <summary>为按钮提供悬停放大与按压回弹手感，并自动补偿非居中轴心以保证视觉中心缩放。</summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class UIButtonJuice : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerDownHandler,
        IPointerUpHandler
    {
        [SerializeField] private float hoverScale = 1.035f;
        [SerializeField] private float pressedScale = 0.96f;
        [SerializeField] private float hoverDuration = 0.14f;
        [SerializeField] private float pressDuration = 0.08f;
        [SerializeField] private float releaseDuration = 0.18f;

        private RectTransform rectTransform;
        private Selectable selectable;
        private Vector2 baseAnchoredPosition;
        private Vector3 baseScale;
        private float currentScaleFactor = 1f;
        private bool isHovered;
        private bool isPressed;
        private bool initialized;
        private Tween scaleTween;

        /// <summary>缓存矩形变换、可交互组件与初始布局位置。</summary>
        private void Awake()
        {
            CacheBaseLayout();
        }

        /// <summary>每次界面重新显示时重置交互态与缩放，避免残留按压形变。</summary>
        private void OnEnable()
        {
            CacheBaseLayout();
            isHovered = false;
            isPressed = false;
            ApplyScaleFactor(1f);
        }

        /// <summary>隐藏时清理补间并还原到初始位置与缩放。</summary>
        private void OnDisable()
        {
            scaleTween?.Kill();
            scaleTween = null;
            if (initialized)
                ApplyScaleFactor(1f);
        }

        /// <summary>销毁时释放补间引用。</summary>
        private void OnDestroy()
        {
            scaleTween?.Kill();
            scaleTween = null;
        }

        /// <summary>指针移入时播放柔和放大动画。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (!IsInteractable())
                return;

            isHovered = true;
            if (!isPressed)
                AnimateTo(hoverScale, hoverDuration, Ease.OutQuad);
        }

        /// <summary>指针移出时平滑恢复默认尺寸。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            isHovered = false;
            if (!isPressed)
                AnimateTo(1f, hoverDuration, Ease.OutQuad);
        }

        /// <summary>指针按下时播放利落的按压缩放反馈。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (!IsInteractable())
                return;

            isPressed = true;
            AnimateTo(pressedScale, pressDuration, Ease.OutQuad);
        }

        /// <summary>指针抬起时按当前悬停状态弹性回弹。</summary>
        public void OnPointerUp(PointerEventData eventData)
        {
            isPressed = false;
            float target = isHovered && IsInteractable() ? hoverScale : 1f;
            AnimateTo(target, releaseDuration, Ease.OutBack);
        }

        /// <summary>按钮变为不可交互时立即平滑退回默认尺寸，避免禁用态停留在悬停放大状态。</summary>
        public void RefreshInteractableState()
        {
            if (!initialized || isPressed || IsInteractable())
                return;

            if (scaleTween != null || !Mathf.Approximately(currentScaleFactor, 1f))
                AnimateTo(1f, hoverDuration, Ease.OutQuad);
        }

        /// <summary>记录初始坐标与缩放，作为后续中心缩放补偿的基准。</summary>
        private void CacheBaseLayout()
        {
            if (initialized)
                return;

            rectTransform = (RectTransform)transform;
            selectable = GetComponent<Selectable>();
            baseAnchoredPosition = rectTransform.anchoredPosition;
            baseScale = rectTransform.localScale;
            initialized = true;
        }

        /// <summary>检查按钮当前是否可交互，避免禁用态仍触发按压反馈。</summary>
        private bool IsInteractable() => selectable == null || selectable.IsInteractable();

        /// <summary>使用 DOTween 插值缩放系数并同步更新中心偏移补偿。</summary>
        private void AnimateTo(float targetScale, float duration, Ease ease)
        {
            scaleTween?.Kill();
            scaleTween = DOTween.To(
                    () => currentScaleFactor,
                    ApplyScaleFactor,
                    targetScale,
                    duration)
                .SetEase(ease)
                .SetUpdate(true);
        }

        /// <summary>按当前轴心与几何中心差值补偿坐标，使任意轴心的按钮都围绕自身视觉中心缩放。</summary>
        private void ApplyScaleFactor(float factor)
        {
            currentScaleFactor = factor;
            rectTransform.localScale = baseScale * factor;

            Vector2 size = rectTransform.rect.size;
            Vector2 deltaPivot = new Vector2(0.5f, 0.5f) - rectTransform.pivot;
            Vector2 compensation = Vector2.Scale(deltaPivot, size) * (factor - 1f);
            rectTransform.anchoredPosition = baseAnchoredPosition - compensation;
        }
    }
}
