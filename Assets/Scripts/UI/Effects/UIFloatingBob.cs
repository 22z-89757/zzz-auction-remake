using DG.Tweening;
using UnityEngine;

namespace AuctionRemake.UI.Effects
{
    /// <summary>驱动徽章等装饰图标在垂直方向做细腻的悬浮呼吸，支持按选中状态平滑启停并回正。</summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class UIFloatingBob : MonoBehaviour
    {
        [SerializeField] private float amplitude = 3.2f;
        [SerializeField] private float cycleDuration = 2.8f;
        [SerializeField] [Range(0f, 1f)] private float phaseOffset;
        [SerializeField] private float returnDuration = 0.2f;
        [SerializeField] private bool startFloating = true;

        private RectTransform rectTransform;
        private Vector2 baseAnchoredPosition;
        private float elapsed;
        private float currentOffsetY;
        private bool isFloatingActive;
        private bool initialized;
        private Tween returnTween;

        /// <summary>当前是否处于激活的悬浮浮动状态。</summary>
        public bool IsFloatingActive => isFloatingActive;

        /// <summary>缓存初始锚点坐标并初始化默认浮动状态。</summary>
        private void Awake()
        {
            CacheBasePosition();
            isFloatingActive = startFloating;
        }

        /// <summary>每次重新显示时按当前激活状态启动浮动或停在基准位置。</summary>
        private void OnEnable()
        {
            CacheBasePosition();
            ApplyFloatingState(isFloatingActive, instant: true);
        }

        /// <summary>隐藏时清理回正补间并还原到初始坐标，防止下次显示产生位置漂移。</summary>
        private void OnDisable()
        {
            returnTween?.Kill();
            returnTween = null;
            if (initialized)
                ApplyOffset(0f);
        }

        /// <summary>销毁时释放关联补间。</summary>
        private void OnDestroy()
        {
            returnTween?.Kill();
            returnTween = null;
        }

        /// <summary>仅在激活状态下按不受时间缩放影响的帧间隔计算正弦悬浮位移。</summary>
        private void Update()
        {
            if (!isFloatingActive)
                return;

            float duration = Mathf.Max(0.1f, cycleDuration);
            elapsed += Time.unscaledDeltaTime;
            float radians = (elapsed / duration) * Mathf.PI * 2f;
            ApplyOffset(Mathf.Sin(radians) * amplitude);
        }

        /// <summary>切换悬浮动效的启停状态；关闭时平滑回落到基准位置。</summary>
        public void SetFloatingActive(bool active, bool instant = false)
        {
            CacheBasePosition();
            isFloatingActive = active;
            if (!isActiveAndEnabled)
                return;

            ApplyFloatingState(active, instant);
        }

        /// <summary>执行启用或停止悬浮时的位置衔接，避免切换场次时徽章位置突跳。</summary>
        private void ApplyFloatingState(bool active, bool instant)
        {
            returnTween?.Kill();
            returnTween = null;

            if (active)
            {
                // 首次无相位偏移或切换激活时从 0 位移起振，保证过渡丝滑无跳变
                elapsed = instant ? phaseOffset * Mathf.Max(0.1f, cycleDuration) : 0f;
                if (instant)
                    ApplyOffset(0f);
                return;
            }

            if (instant || returnDuration <= 0f || Mathf.Approximately(currentOffsetY, 0f))
            {
                ApplyOffset(0f);
                return;
            }

            returnTween = DOTween.To(
                    () => currentOffsetY,
                    ApplyOffset,
                    0f,
                    returnDuration)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true);
        }

        /// <summary>初始化 RectTransform 引用并记录原始位置。</summary>
        private void CacheBasePosition()
        {
            if (initialized)
                return;

            rectTransform = (RectTransform)transform;
            baseAnchoredPosition = rectTransform.anchoredPosition;
            initialized = true;
        }

        /// <summary>将垂直位移叠加到初始锚点坐标上并记录当前偏移量。</summary>
        private void ApplyOffset(float offsetY)
        {
            currentOffsetY = offsetY;
            rectTransform.anchoredPosition = new Vector2(baseAnchoredPosition.x, baseAnchoredPosition.y + offsetY);
        }
    }
}
