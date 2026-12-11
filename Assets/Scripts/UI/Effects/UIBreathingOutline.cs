using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI.Effects
{
    /// <summary>为选中态 UI 描边提供色彩呼吸与同步外发光光晕动画，可按选中状态动态启停。</summary>
    public sealed class UIBreathingOutline : MonoBehaviour
    {
        [Header("目标组件")]
        [SerializeField] private Graphic borderGraphic;
        [SerializeField] private Graphic outerGlowGraphic;

        [Header("描边呼吸色彩")]
        [SerializeField] private Color inactiveColor = new(0.368627f, 0.345098f, 0.309804f, 1f);
        [SerializeField] private Color dimColor = new(0.62f, 0.44f, 0.12f, 1f);
        [SerializeField] private Color brightColor = new(1f, 0.93f, 0.56f, 1f);

        [Header("外发光参数")]
        [SerializeField] private Color glowColor = new(1f, 0.80f, 0.26f, 1f);
        [SerializeField] [Range(0f, 1f)] private float glowMinAlpha = 0.14f;
        [SerializeField] [Range(0f, 1f)] private float glowMaxAlpha = 0.92f;
        [SerializeField] private float glowMinScale = 1.0f;
        [SerializeField] private float glowMaxScale = 1.028f;

        [Header("节奏")]
        [SerializeField] private float halfCycleDuration = 1.15f;
        [SerializeField] private float transitionDuration = 0.22f;
        [SerializeField] private bool startActive = true;

        private bool isBreathingActive;
        private Sequence breathSequence;
        private Tween transitionTween;
        private Tween glowFadeTween;

        /// <summary>当前是否处于激活的呼吸高亮状态。</summary>
        public bool IsBreathingActive => isBreathingActive;

        /// <summary>在首次激活前补齐默认描边引用，并初始化呼吸状态标志。</summary>
        private void Awake()
        {
            if (borderGraphic == null)
                borderGraphic = GetComponent<Graphic>();

            isBreathingActive = startActive;
        }

        /// <summary>节点重新启用时，按当前选中态恢复呼吸动画或静默外观。</summary>
        private void OnEnable()
        {
            ApplyState(isBreathingActive, instant: true);
        }

        /// <summary>节点隐藏时清理正在运行的补间，避免隐藏对象持续占用补间更新。</summary>
        private void OnDisable()
        {
            KillTweens();
        }

        /// <summary>销毁时彻底释放所有关联补间。</summary>
        private void OnDestroy()
        {
            KillTweens();
        }

        /// <summary>切换描边呼吸的激活状态，控制描边高亮循环与外发光光晕显隐。</summary>
        public void SetBreathingActive(bool active, bool instant = false)
        {
            isBreathingActive = active;
            if (!isActiveAndEnabled)
                return;

            ApplyState(active, instant);
        }

        /// <summary>执行呼吸激活或关闭的视觉切换，统一管理颜色过渡与循环补间。</summary>
        private void ApplyState(bool active, bool instant)
        {
            KillTweens();

            if (active)
            {
                if (outerGlowGraphic != null)
                {
                    outerGlowGraphic.gameObject.SetActive(true);
                    outerGlowGraphic.rectTransform.localScale = Vector3.one * glowMinScale;
                }

                if (instant || transitionDuration <= 0f)
                {
                    if (borderGraphic != null)
                        borderGraphic.color = dimColor;
                    if (outerGlowGraphic != null)
                        outerGlowGraphic.color = WithAlpha(glowColor, glowMinAlpha);
                    StartBreathingLoop();
                }
                else
                {
                    // 先平滑过渡到呼吸起点色，再进入周期呼吸，避免切换场次时颜色突跳
                    var enterSeq = DOTween.Sequence().SetUpdate(true);
                    if (borderGraphic != null)
                        enterSeq.Join(borderGraphic.DOColor(brightColor, transitionDuration).SetEase(Ease.OutQuad));
                    if (outerGlowGraphic != null)
                    {
                        outerGlowGraphic.color = WithAlpha(glowColor, 0f);
                        enterSeq.Join(outerGlowGraphic.DOColor(WithAlpha(glowColor, glowMaxAlpha), transitionDuration)
                            .SetEase(Ease.OutQuad));
                    }

                    transitionTween = enterSeq.OnComplete(() => StartBreathingLoop(startFromPeak: true));
                }
            }
            else
            {
                if (instant || transitionDuration <= 0f)
                {
                    if (borderGraphic != null)
                        borderGraphic.color = inactiveColor;
                    if (outerGlowGraphic != null)
                    {
                        outerGlowGraphic.color = WithAlpha(glowColor, 0f);
                        outerGlowGraphic.rectTransform.localScale = Vector3.one;
                        outerGlowGraphic.gameObject.SetActive(false);
                    }
                }
                else
                {
                    if (borderGraphic != null)
                        transitionTween = borderGraphic.DOColor(inactiveColor, transitionDuration)
                            .SetEase(Ease.OutQuad)
                            .SetUpdate(true);

                    if (outerGlowGraphic != null)
                    {
                        glowFadeTween = outerGlowGraphic.DOFade(0f, transitionDuration * 0.85f)
                            .SetEase(Ease.OutQuad)
                            .SetUpdate(true)
                            .OnComplete(() =>
                            {
                                if (outerGlowGraphic != null)
                                {
                                    outerGlowGraphic.rectTransform.localScale = Vector3.one;
                                    outerGlowGraphic.gameObject.SetActive(false);
                                }
                            });
                    }
                }
            }
        }

        /// <summary>启动描边颜色与外发光强度/微扩张同步的往返呼吸循环。</summary>
        private void StartBreathingLoop(bool startFromPeak = false)
        {
            KillTweens();

            Color firstBorder = startFromPeak ? dimColor : brightColor;
            float firstGlowAlpha = startFromPeak ? glowMinAlpha : glowMaxAlpha;
            float firstGlowScale = startFromPeak ? glowMinScale : glowMaxScale;

            if (outerGlowGraphic != null)
            {
                outerGlowGraphic.color = WithAlpha(glowColor, startFromPeak ? glowMaxAlpha : glowMinAlpha);
                outerGlowGraphic.rectTransform.localScale = Vector3.one * (startFromPeak ? glowMaxScale : glowMinScale);
            }

            breathSequence = DOTween.Sequence().SetUpdate(true);
            if (borderGraphic != null)
            {
                breathSequence.Join(borderGraphic.DOColor(firstBorder, halfCycleDuration)
                    .SetEase(Ease.InOutSine));
            }

            if (outerGlowGraphic != null)
            {
                breathSequence.Join(outerGlowGraphic.DOColor(WithAlpha(glowColor, firstGlowAlpha), halfCycleDuration)
                    .SetEase(Ease.InOutSine));
                breathSequence.Join(outerGlowGraphic.rectTransform.DOScale(firstGlowScale, halfCycleDuration)
                    .SetEase(Ease.InOutSine));
            }

            breathSequence.SetLoops(-1, LoopType.Yoyo);
        }

        /// <summary>安全停止当前实例创建的全部 DOTween 补间。</summary>
        private void KillTweens()
        {
            breathSequence?.Kill();
            breathSequence = null;
            transitionTween?.Kill();
            transitionTween = null;
            glowFadeTween?.Kill();
            glowFadeTween = null;
        }

        /// <summary>返回保留 RGB 并替换为指定透明度的颜色副本。</summary>
        private static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }
    }
}
