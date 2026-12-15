using AuctionRemake.UI.Effects;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>为最终拍卖加减价按钮提供悬停微光、点击边框/底面/文字闪亮弹跳及禁用态灰暗反馈。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Button))]
    public sealed class AuctionAdjustButtonFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        private static readonly Color MinusHoverBorder = new Color32(198, 120, 102, 255);
        private static readonly Color PlusHoverBorder = new Color32(196, 166, 92, 255);
        private static readonly Color LargePlusHoverBorder = new Color32(224, 192, 102, 255);

        private static readonly Color MinusHoverSurface = new Color32(34, 21, 20, 255);
        private static readonly Color PlusHoverSurface = new Color32(34, 29, 18, 255);
        private static readonly Color LargePlusHoverSurface = new Color32(42, 35, 19, 255);

        private static readonly Color MinusFlashBorder = new Color32(236, 134, 108, 255);
        private static readonly Color PlusFlashBorder = new Color32(250, 199, 75, 255);
        private static readonly Color LargePlusFlashBorder = new Color32(255, 228, 128, 255);

        private static readonly Color MinusFlashSurface = new Color32(74, 34, 30, 255);
        private static readonly Color PlusFlashSurface = new Color32(78, 60, 24, 255);
        private static readonly Color LargePlusFlashSurface = new Color32(104, 79, 26, 255);

        private static readonly Color MinusFlashLabel = new Color32(255, 190, 174, 255);
        private static readonly Color PlusFlashLabel = new Color32(255, 234, 160, 255);
        private static readonly Color LargePlusFlashLabel = new Color32(255, 248, 204, 255);

        private const float HoverDuration = 0.12f;
        private const float FlashDuration = 0.24f;
        private const float PunchDuration = 0.18f;
        private const float DisabledLabelAlpha = 0.35f;
        private const float DisabledBorderAlpha = 0.45f;

        private Button button;
        private UIButtonJuice juice;
        private Image borderImage;
        private Image surfaceImage;
        private Text label;

        private Color baseBorderColor;
        private Color baseSurfaceColor;
        private Color baseLabelColor;

        private bool initialized;
        private bool isHovered;
        private bool isFlashing;
        private bool lastInteractable = true;
        private bool isNegative;
        private bool isLargeStep;

        private Tween borderTween;
        private Tween surfaceTween;
        private Tween labelColorTween;
        private Tween labelPunchTween;

        /// <summary>绑定按钮层级中的边框、底面、文字与缩放手感组件，并记录原始基准配色。</summary>
        public void Initialize(UIButtonJuice buttonJuice)
        {
            CacheReferences();
            juice = buttonJuice;
        }

        /// <summary>根据当前按钮对应的增减方向与档位更新高亮配色风格。</summary>
        public void ConfigureAccent(long delta, bool largeStep)
        {
            CacheReferences();
            isNegative = delta < 0;
            isLargeStep = delta > 0 && largeStep;
            if (!isFlashing)
                ApplyVisualState(true);
        }

        /// <summary>同步按钮禁用态与可用态的明暗表现，并让悬停缩放组件及时退回默认尺寸。</summary>
        public void SyncInteractable(bool interactable, bool immediate = false)
        {
            CacheReferences();
            juice?.RefreshInteractableState();
            bool changed = lastInteractable != interactable;
            lastInteractable = interactable;
            if (!immediate && !changed)
                return;

            KillTweens();
            isFlashing = false;
            ResetLabelScale();
            ApplyVisualState(immediate);
        }

        /// <summary>在有效点击时播放边框亮闪、底面微光回落与文字轻弹动画；连点时先重置再触发避免漂移。</summary>
        public void PlayClickFeedback(long delta, bool largeStep)
        {
            CacheReferences();
            isNegative = delta < 0;
            isLargeStep = delta > 0 && largeStep;
            lastInteractable = button == null || button.interactable;

            KillTweens();
            isFlashing = true;

            Color targetBorder = GetTargetBorderColor(lastInteractable);
            Color targetSurface = GetTargetSurfaceColor(lastInteractable);
            Color targetLabel = GetTargetLabelColor(lastInteractable);

            if (borderImage != null)
            {
                borderImage.color = GetFlashBorderColor();
                borderTween = borderImage.DOColor(targetBorder, FlashDuration)
                    .SetEase(Ease.OutQuad)
                    .SetUpdate(true)
                    .OnComplete(HandleFlashFinished);
            }
            else
            {
                isFlashing = false;
            }

            if (surfaceImage != null)
            {
                surfaceImage.color = GetFlashSurfaceColor();
                surfaceTween = surfaceImage.DOColor(targetSurface, FlashDuration)
                    .SetEase(Ease.OutQuad)
                    .SetUpdate(true);
            }

            if (label != null)
            {
                label.color = GetFlashLabelColor();
                labelColorTween = label.DOColor(targetLabel, FlashDuration)
                    .SetEase(Ease.OutQuad)
                    .SetUpdate(true);

                ResetLabelScale();
                float strength = isLargeStep ? 0.14f : 0.10f;
                labelPunchTween = label.rectTransform
                    .DOPunchScale(Vector3.one * strength, PunchDuration, 1, 0.4f)
                    .SetUpdate(true)
                    .OnComplete(ResetLabelScale);
            }
        }

        /// <summary>指针移入可点击按钮时轻微点亮边框与暗底，弥补深色按钮原本几乎无悬停反馈的问题。</summary>
        public void OnPointerEnter(PointerEventData eventData)
        {
            CacheReferences();
            isHovered = true;
            if (!IsInteractable() || isFlashing)
                return;

            TweenToTargetColors(HoverDuration);
        }

        /// <summary>指针移出时恢复常态配色。</summary>
        public void OnPointerExit(PointerEventData eventData)
        {
            isHovered = false;
            if (!initialized || isFlashing)
                return;

            TweenToTargetColors(HoverDuration);
        }

        /// <summary>面板隐藏时清理补间并还原到静止配色与缩放。</summary>
        private void OnDisable()
        {
            isHovered = false;
            isFlashing = false;
            KillTweens();
            if (!initialized)
                return;

            ResetLabelScale();
            ApplyVisualState(true);
        }

        /// <summary>销毁时释放全部补间引用。</summary>
        private void OnDestroy()
        {
            KillTweens();
        }

        /// <summary>缓存边框、底面、文字引用及其初始颜色，仅执行一次避免将高亮中间色当成基准色。</summary>
        private void CacheReferences()
        {
            if (initialized)
                return;

            button = GetComponent<Button>();
            borderImage = GetComponent<Image>();
            Transform surface = transform.Find("Surface");
            surfaceImage = surface != null ? surface.GetComponent<Image>() : button?.targetGraphic as Image;
            label = GetComponentInChildren<Text>(true);

            if (borderImage != null) baseBorderColor = borderImage.color;
            if (surfaceImage != null) baseSurfaceColor = surfaceImage.color;
            if (label != null) baseLabelColor = label.color;

            lastInteractable = button == null || button.interactable;
            initialized = true;
        }

        /// <summary>点击闪光结束后按当前悬停与可交互状态做一次轻量收口。</summary>
        private void HandleFlashFinished()
        {
            isFlashing = false;
            TweenToTargetColors(HoverDuration);
        }

        /// <summary>按当前交互与悬停状态直接或平滑刷新配色。</summary>
        private void ApplyVisualState(bool immediate)
        {
            if (immediate)
            {
                bool interactable = IsInteractable();
                if (borderImage != null) borderImage.color = GetTargetBorderColor(interactable);
                if (surfaceImage != null) surfaceImage.color = GetTargetSurfaceColor(interactable);
                if (label != null) label.color = GetTargetLabelColor(interactable);
                return;
            }

            TweenToTargetColors(HoverDuration);
        }

        /// <summary>将边框、底面与文字平滑过渡到当前目标状态配色。</summary>
        private void TweenToTargetColors(float duration)
        {
            bool interactable = IsInteractable();
            borderTween?.Kill();
            surfaceTween?.Kill();
            labelColorTween?.Kill();

            if (borderImage != null)
                borderTween = borderImage.DOColor(GetTargetBorderColor(interactable), duration).SetEase(Ease.OutQuad).SetUpdate(true);
            if (surfaceImage != null)
                surfaceTween = surfaceImage.DOColor(GetTargetSurfaceColor(interactable), duration).SetEase(Ease.OutQuad).SetUpdate(true);
            if (label != null)
                labelColorTween = label.DOColor(GetTargetLabelColor(interactable), duration).SetEase(Ease.OutQuad).SetUpdate(true);
        }

        /// <summary>返回当前静态/悬停/禁用下对应的边框目标色。</summary>
        private Color GetTargetBorderColor(bool interactable)
        {
            if (!interactable)
                return new Color(baseBorderColor.r, baseBorderColor.g, baseBorderColor.b, baseBorderColor.a * DisabledBorderAlpha);
            if (isHovered)
                return isNegative ? MinusHoverBorder : isLargeStep ? LargePlusHoverBorder : PlusHoverBorder;
            return baseBorderColor;
        }

        /// <summary>返回当前静态/悬停/禁用下对应的底面目标色。</summary>
        private Color GetTargetSurfaceColor(bool interactable)
        {
            if (interactable && isHovered)
                return isNegative ? MinusHoverSurface : isLargeStep ? LargePlusHoverSurface : PlusHoverSurface;
            return baseSurfaceColor;
        }

        /// <summary>返回当前静态/禁用下对应的文字目标色。</summary>
        private Color GetTargetLabelColor(bool interactable)
        {
            if (!interactable)
                return new Color(baseLabelColor.r, baseLabelColor.g, baseLabelColor.b, baseLabelColor.a * DisabledLabelAlpha);
            return baseLabelColor;
        }

        /// <summary>按增减方向与是否大额档位返回点击瞬间的边框亮色。</summary>
        private Color GetFlashBorderColor() =>
            isNegative ? MinusFlashBorder : isLargeStep ? LargePlusFlashBorder : PlusFlashBorder;

        /// <summary>按增减方向与是否大额档位返回点击瞬间的底面微光色。</summary>
        private Color GetFlashSurfaceColor() =>
            isNegative ? MinusFlashSurface : isLargeStep ? LargePlusFlashSurface : PlusFlashSurface;

        /// <summary>按增减方向与是否大额档位返回点击瞬间的文字高亮色。</summary>
        private Color GetFlashLabelColor() =>
            isNegative ? MinusFlashLabel : isLargeStep ? LargePlusFlashLabel : PlusFlashLabel;

        /// <summary>检查关联按钮当前是否允许交互。</summary>
        private bool IsInteractable() => button == null || button.IsInteractable();

        /// <summary>立即归零文字缩放，避免高速连点累计形变。</summary>
        private void ResetLabelScale()
        {
            if (label != null)
                label.rectTransform.localScale = Vector3.one;
        }

        /// <summary>中止全部进行中的反馈补间。</summary>
        private void KillTweens()
        {
            borderTween?.Kill();
            surfaceTween?.Kill();
            labelColorTween?.Kill();
            labelPunchTween?.Kill();
            borderTween = surfaceTween = labelColorTween = labelPunchTween = null;
        }
    }
}
