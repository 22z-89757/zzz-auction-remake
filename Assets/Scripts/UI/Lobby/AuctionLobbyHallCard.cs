using System;
using AuctionRemake.UI.Effects;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI.Lobby
{
    /// <summary>管理单张拍卖场次卡片的选中高亮、呼吸描边、锁定封条、悬停抬升与入场位移动画。</summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class AuctionLobbyHallCard : MonoBehaviour,
        IPointerEnterHandler,
        IPointerExitHandler,
        IPointerClickHandler
    {
        [Header("卡片组件")]
        [SerializeField] private RectTransform visualRoot;
        [SerializeField] private UIBreathingOutline breathingOutline;
        [SerializeField] private UIFloatingBob badgeFloatingBob;
        [SerializeField] private Image enterButtonBorder;
        [SerializeField] private Image enterButtonSurface;
        [SerializeField] private Text enterButtonLabel;
        [SerializeField] private GameObject enterButtonSheen;

        [Header("场次费用显示")]
        [SerializeField] private Text entryFeeLabel;
        [SerializeField] private Text recommendedCapitalLabel;

        [Header("开发锁定封条")]
        [SerializeField] private bool isLocked;
        [SerializeField] private GameObject lockedOverlay;
        [SerializeField] private RectTransform lockedBadgeTransform;
        [SerializeField] private float lockedShakeStrength = 6f;
        [SerializeField] private float lockedShakeDuration = 0.24f;

        [Header("选中与未选中按钮配色")]
        [SerializeField] private Color selectedAccentColor = new(0.980392f, 0.780392f, 0.294118f, 1f);
        [SerializeField] private Color unselectedBorderColor = new(0.368627f, 0.345098f, 0.309804f, 1f);
        [SerializeField] private Color unselectedSurfaceColor = new(0.0588235f, 0.0588235f, 0.0666667f, 1f);
        [SerializeField] private Color selectedLabelColor = new(0.0588235f, 0.0588235f, 0.0666667f, 1f);
        [SerializeField] private Color unselectedLabelColor = new(0.960784f, 0.94902f, 0.913725f, 1f);

        [Header("悬停微抬升")]
        [SerializeField] private float hoverLiftY = 8f;
        [SerializeField] private float hoverScale = 1.018f;
        [SerializeField] private float hoverDuration = 0.18f;
        [SerializeField] private float colorTransitionDuration = 0.2f;

        private RectTransform targetRectTransform;
        private CanvasGroup canvasGroup;
        private Vector2 baseAnchoredPosition;
        private Vector3 baseScale;
        private Vector2 baseLockedBadgePosition;
        private bool initialized;
        private bool isSelected;
        private float currentHoverLift;
        private float currentHoverScale = 1f;
        private float currentEntranceOffsetY;
        private Tween hoverTween;
        private Tween entranceTween;
        private Tween lockedShakeTween;
        private Sequence buttonColorSequence;

        /// <summary>当前场次卡片是否处于开发中锁定状态。</summary>
        public bool IsLocked => isLocked;

        /// <summary>当玩家点击未锁定的场次卡片主体区域时触发，通知大厅控制器切换选中场次。</summary>
        public event Action<AuctionLobbyHallCard> Clicked;

        /// <summary>当指针移入未锁定的场次卡片时触发，供大厅音效播放悬停反馈。</summary>
        public event Action<AuctionLobbyHallCard> Hovered;

        /// <summary>当玩家点击已锁定的场次卡片时触发，供大厅播放不可点击提示音。</summary>
        public event Action<AuctionLobbyHallCard> LockedClicked;

        /// <summary>缓存卡片变换、锁定封签初始位置与 CanvasGroup，并应用初始锁定表现。</summary>
        private void Awake()
        {
            EnsureInitialized();
            ApplyLockedOverlay();
        }

        /// <summary>隐藏时清理补间并还原位置和透明度，避免重新打开时残留中间态。</summary>
        private void OnDisable()
        {
            KillLocalTweens();
            if (initialized)
            {
                currentHoverLift = 0f;
                currentHoverScale = 1f;
                currentEntranceOffsetY = 0f;
                canvasGroup.alpha = 1f;
                ApplyVisualTransform();
                if (lockedBadgeTransform != null)
                    lockedBadgeTransform.anchoredPosition = baseLockedBadgePosition;
            }
        }

        /// <summary>销毁时释放全部关联补间。</summary>
        private void OnDestroy()
        {
            KillLocalTweens();
        }

        /// <summary>按配置刷新卡片上的入场费与推荐本金文本，避免硬编码在大厅场景中。</summary>
        public void SetFeeDisplay(int entryFee, int recommendedCapital)
        {
            if (entryFeeLabel != null)
                NumberText.Set(entryFeeLabel, NumberText.Format(entryFee));
            if (recommendedCapitalLabel != null)
                NumberText.Set(recommendedCapitalLabel, NumberText.Format(recommendedCapital));
        }

        /// <summary>切换卡片的锁定封存状态；锁定时自动关闭选中高亮、徽章浮动与悬停抬升。</summary>
        public void SetLocked(bool locked)
        {
            EnsureInitialized();
            isLocked = locked;
            ApplyLockedOverlay();

            if (locked)
            {
                SetSelected(false, instant: true);
                AnimateHover(0f, 1f);
            }
        }

        /// <summary>设置该场次卡片的选中视觉状态，同步驱动描边呼吸、徽章浮动、底部按钮配色及按钮扫光。</summary>
        public void SetSelected(bool selected, bool instant = false)
        {
            EnsureInitialized();
            bool effectiveSelected = selected && !isLocked;
            isSelected = effectiveSelected;

            if (breathingOutline != null)
                breathingOutline.SetBreathingActive(effectiveSelected, instant);

            if (badgeFloatingBob != null)
                badgeFloatingBob.SetFloatingActive(effectiveSelected, instant);

            if (enterButtonSheen != null)
                enterButtonSheen.SetActive(effectiveSelected);

            Color targetBorder = effectiveSelected ? selectedAccentColor : unselectedBorderColor;
            Color targetSurface = effectiveSelected ? selectedAccentColor : unselectedSurfaceColor;
            Color targetLabel = effectiveSelected ? selectedLabelColor : unselectedLabelColor;

            buttonColorSequence?.Kill();
            buttonColorSequence = null;

            if (instant || !isActiveAndEnabled || colorTransitionDuration <= 0f)
            {
                if (enterButtonBorder != null)
                    enterButtonBorder.color = targetBorder;
                if (enterButtonSurface != null)
                    enterButtonSurface.color = targetSurface;
                if (enterButtonLabel != null)
                    enterButtonLabel.color = targetLabel;
                return;
            }

            buttonColorSequence = DOTween.Sequence().SetUpdate(true);
            if (enterButtonBorder != null)
                buttonColorSequence.Join(enterButtonBorder.DOColor(targetBorder, colorTransitionDuration).SetEase(Ease.OutQuad));
            if (enterButtonSurface != null)
                buttonColorSequence.Join(enterButtonSurface.DOColor(targetSurface, colorTransitionDuration).SetEase(Ease.OutQuad));
            if (enterButtonLabel != null)
                buttonColorSequence.Join(enterButtonLabel.DOColor(targetLabel, colorTransitionDuration).SetEase(Ease.OutQuad));
        }

        /// <summary>播放卡片从下方轻柔淡入滑上的入场动画，支持由大厅控制器传入错峰延迟。</summary>
        public void PlayEntrance(float delay, float slideDistance, float duration)
        {
            EnsureInitialized();
            entranceTween?.Kill();

            currentEntranceOffsetY = -Mathf.Abs(slideDistance);
            canvasGroup.alpha = 0f;
            ApplyVisualTransform();

            var seq = DOTween.Sequence().SetUpdate(true);
            if (delay > 0f)
                seq.AppendInterval(delay);

            seq.Append(DOTween.To(
                    () => currentEntranceOffsetY,
                    value =>
                    {
                        currentEntranceOffsetY = value;
                        ApplyVisualTransform();
                    },
                    0f,
                    duration)
                .SetEase(Ease.OutCubic));
            seq.Join(canvasGroup.DOFade(1f, duration * 0.85f).SetEase(Ease.OutQuad));
            entranceTween = seq;
        }

        /// <summary>指针移入未锁定卡片时平滑上浮并轻微放大；锁定卡片保持静止。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (isLocked)
                return;

            AnimateHover(hoverLiftY, hoverScale);
            Hovered?.Invoke(this);
        }

        /// <summary>指针移出卡片时平滑回落至基准位置。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            if (isLocked)
                return;

            AnimateHover(0f, 1f);
        }

        /// <summary>点击未锁定卡片时触发选中切换；点击锁定卡片时轻震封签提示「开发中」。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
                return;

            if (isLocked)
            {
                PlayLockedShake();
                LockedClicked?.Invoke(this);
                return;
            }

            Clicked?.Invoke(this);
        }

        /// <summary>初始化基础引用，优先绑定独立的 Visual 视觉层，使根节点保持静止作为固定判定区。</summary>
        private void EnsureInitialized()
        {
            if (initialized)
                return;

            targetRectTransform = visualRoot != null ? visualRoot : (RectTransform)transform;
            if (breathingOutline == null)
                breathingOutline = GetComponent<UIBreathingOutline>();

            canvasGroup = targetRectTransform.GetComponent<CanvasGroup>();
            if (canvasGroup == null)
                canvasGroup = targetRectTransform.gameObject.AddComponent<CanvasGroup>();

            baseAnchoredPosition = targetRectTransform.anchoredPosition;
            baseScale = targetRectTransform.localScale;
            if (lockedBadgeTransform != null)
                baseLockedBadgePosition = lockedBadgeTransform.anchoredPosition;

            initialized = true;
        }

        /// <summary>按当前锁定状态显隐封条遮罩节点。</summary>
        private void ApplyLockedOverlay()
        {
            if (lockedOverlay != null)
                lockedOverlay.SetActive(isLocked);
        }

        /// <summary>玩家点击被封住的卡片时，对居中「开发中」封签播放轻微水平震动反馈。</summary>
        private void PlayLockedShake()
        {
            if (lockedBadgeTransform == null)
                return;

            lockedShakeTween?.Kill();
            lockedBadgeTransform.anchoredPosition = baseLockedBadgePosition;
            lockedShakeTween = lockedBadgeTransform.DOShakeAnchorPos(
                    lockedShakeDuration,
                    new Vector2(lockedShakeStrength, 0f),
                    vibrato: 18,
                    randomness: 0f,
                    snapping: false,
                    fadeOut: true)
                .SetUpdate(true)
                .OnComplete(() => lockedBadgeTransform.anchoredPosition = baseLockedBadgePosition);
        }

        /// <summary>用单一进度补间同步插值悬停抬升与中心缩放，避免位移与缩放不同步。</summary>
        private void AnimateHover(float targetLift, float targetScale)
        {
            EnsureInitialized();
            hoverTween?.Kill();

            float startLift = currentHoverLift;
            float startScale = currentHoverScale;
            float t = 0f;

            hoverTween = DOTween.To(
                    () => t,
                    value =>
                    {
                        t = value;
                        currentHoverLift = Mathf.Lerp(startLift, targetLift, value);
                        currentHoverScale = Mathf.Lerp(startScale, targetScale, value);
                        ApplyVisualTransform();
                    },
                    1f,
                    hoverDuration)
                .SetEase(Ease.OutQuad)
                .SetUpdate(true);
        }

        /// <summary>统一合成视觉层的基准坐标、入场位移、悬停抬升以及非居中轴心的中心缩放补偿。</summary>
        private void ApplyVisualTransform()
        {
            targetRectTransform.localScale = baseScale * currentHoverScale;

            Vector2 size = targetRectTransform.rect.size;
            Vector2 deltaPivot = new Vector2(0.5f, 0.5f) - targetRectTransform.pivot;
            Vector2 centerCompensation = Vector2.Scale(deltaPivot, size) * (currentHoverScale - 1f);

            targetRectTransform.anchoredPosition = new Vector2(
                baseAnchoredPosition.x - centerCompensation.x,
                baseAnchoredPosition.y - centerCompensation.y + currentHoverLift + currentEntranceOffsetY);
        }

        /// <summary>清理卡片自身持有的悬停、入场、锁定震动及按钮配色补间。</summary>
        private void KillLocalTweens()
        {
            hoverTween?.Kill();
            hoverTween = null;
            entranceTween?.Kill();
            entranceTween = null;
            lockedShakeTween?.Kill();
            lockedShakeTween = null;
            buttonColorSequence?.Kill();
            buttonColorSequence = null;
        }
    }
}
