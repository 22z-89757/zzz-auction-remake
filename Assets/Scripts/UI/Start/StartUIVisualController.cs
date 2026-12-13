using AuctionRemake.Networking;
using DG.Tweening;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI.Start
{
    /// <summary>负责开始界面的入场错峰动效、联机弹层弹出过渡以及 Esc 快捷返回。</summary>
    public sealed class StartUIVisualController : MonoBehaviour
    {
        [Header("引用")]
        [SerializeField] private DirectIpConnectionPanel connectionPanel;
        [SerializeField] private GameObject connectionForm;
        [SerializeField] private RectTransform dialogFrame;
        [SerializeField] private CanvasGroup dialogBackdropGroup;

        [Header("封面入场元素")]
        [SerializeField] private RectTransform heroShowcase;
        [SerializeField] private RectTransform titleBlock;
        [SerializeField] private RectTransform topLeftBadge;
        [SerializeField] private RectTransform[] actionButtons;

        [Header("动效参数")]
        [SerializeField] private float heroSlideX = 32f;
        [SerializeField] private float titleSlideX = 36f;
        [SerializeField] private float buttonSlideY = 22f;
        [SerializeField] private float entranceDuration = 0.36f;
        [SerializeField] private float buttonStagger = 0.055f;
        [SerializeField] private float modalDuration = 0.22f;

        private bool layoutCached;
        private bool hasStarted;
        private bool lastFormActive;
        private Vector2 heroBasePos;
        private Vector2 titleBasePos;
        private Vector2 topLeftBasePos;
        private Vector2[] buttonBasePositions;
        private CanvasGroup heroGroup;
        private CanvasGroup titleGroup;
        private CanvasGroup topLeftGroup;
        private CanvasGroup[] buttonGroups;
        private CanvasGroup dialogGroup;
        private Sequence entranceSequence;
        private Sequence modalSequence;

        /// <summary>缓存初始锚点并补齐所需的 CanvasGroup，避免重复播放入场动画时发生坐标漂移。</summary>
        private void Awake()
        {
            CacheLayout();
        }

        /// <summary>每次开始界面重新显示时同步弹层状态；首次入场延后至 Start，避免干扰子节点 UIButtonJuice 缓存初始坐标。</summary>
        private void OnEnable()
        {
            CacheLayout();
            lastFormActive = connectionForm != null && connectionForm.activeSelf;
            if (hasStarted)
                PlayCoverEntrance();
        }

        /// <summary>在所有子节点 Awake 缓存完原始布局后，再播放首次封面错峰入场动画。</summary>
        private void Start()
        {
            hasStarted = true;
            PlayCoverEntrance();
        }

        /// <summary>界面隐藏时清理所有补间并还原到基准坐标与透明度。</summary>
        private void OnDisable()
        {
            KillTweens();
            RestoreBaseState();
        }

        /// <summary>销毁时释放关联补间，防止引用泄漏。</summary>
        private void OnDestroy()
        {
            KillTweens();
        }

        /// <summary>监测联机弹层显隐切换以触发弹出动效，并在弹层开启时响应 Esc 返回。</summary>
        private void Update()
        {
            bool formActive = connectionForm != null && connectionForm.activeSelf;
            if (formActive != lastFormActive)
            {
                lastFormActive = formActive;
                if (formActive)
                    PlayModalPopIn();
            }

            if (formActive && connectionPanel != null && WasEscapePressedThisFrame())
                connectionPanel.Back();
        }

        /// <summary>兼容项目当前输入系统配置，检测本帧是否按下了 Esc 键。</summary>
        private static bool WasEscapePressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        /// <summary>记录各动效节点的基准位置，并按需附加 CanvasGroup 控制透明度过渡。</summary>
        private void CacheLayout()
        {
            if (layoutCached)
                return;

            if (heroShowcase != null)
            {
                heroBasePos = heroShowcase.anchoredPosition;
                heroGroup = EnsureCanvasGroup(heroShowcase.gameObject);
            }

            if (titleBlock != null)
            {
                titleBasePos = titleBlock.anchoredPosition;
                titleGroup = EnsureCanvasGroup(titleBlock.gameObject);
            }

            if (topLeftBadge != null)
            {
                topLeftBasePos = topLeftBadge.anchoredPosition;
                topLeftGroup = EnsureCanvasGroup(topLeftBadge.gameObject);
            }

            if (actionButtons != null && actionButtons.Length > 0)
            {
                buttonBasePositions = new Vector2[actionButtons.Length];
                buttonGroups = new CanvasGroup[actionButtons.Length];
                for (int i = 0; i < actionButtons.Length; i++)
                {
                    if (actionButtons[i] == null)
                        continue;

                    buttonBasePositions[i] = actionButtons[i].anchoredPosition;
                    buttonGroups[i] = EnsureCanvasGroup(actionButtons[i].gameObject);
                }
            }

            if (dialogFrame != null)
                dialogGroup = EnsureCanvasGroup(dialogFrame.gameObject);

            layoutCached = true;
        }

        /// <summary>播放标题右入与右下角浮层按钮依次上浮的入场动效。</summary>
        private void PlayCoverEntrance()
        {
            entranceSequence?.Kill();
            entranceSequence = DOTween.Sequence().SetUpdate(true);

            if (heroShowcase != null && heroGroup != null)
            {
                heroShowcase.anchoredPosition = heroBasePos - new Vector2(heroSlideX, 0f);
                heroGroup.alpha = 0f;
                entranceSequence.Insert(0.02f, heroShowcase.DOAnchorPos(heroBasePos, entranceDuration * 1.05f).SetEase(Ease.OutCubic));
                entranceSequence.Insert(0.02f, heroGroup.DOFade(1f, entranceDuration * 0.85f).SetEase(Ease.OutQuad));
            }

            if (titleBlock != null && titleGroup != null)
            {
                titleBlock.anchoredPosition = titleBasePos + new Vector2(titleSlideX, 0f);
                titleGroup.alpha = 0f;
                entranceSequence.Insert(0.03f, titleBlock.DOAnchorPos(titleBasePos, entranceDuration).SetEase(Ease.OutCubic));
                entranceSequence.Insert(0.03f, titleGroup.DOFade(1f, entranceDuration * 0.85f).SetEase(Ease.OutQuad));
            }

            if (topLeftBadge != null && topLeftGroup != null)
            {
                topLeftBadge.anchoredPosition = topLeftBasePos + new Vector2(-18f, 0f);
                topLeftGroup.alpha = 0f;
                entranceSequence.Insert(0.04f, topLeftBadge.DOAnchorPos(topLeftBasePos, entranceDuration * 0.9f).SetEase(Ease.OutCubic));
                entranceSequence.Insert(0.04f, topLeftGroup.DOFade(1f, entranceDuration * 0.8f).SetEase(Ease.OutQuad));
            }

            if (actionButtons != null && buttonBasePositions != null)
            {
                for (int i = 0; i < actionButtons.Length; i++)
                {
                    var btn = actionButtons[i];
                    var group = buttonGroups[i];
                    if (btn == null || group == null)
                        continue;

                    float delay = 0.08f + i * buttonStagger;
                    btn.anchoredPosition = buttonBasePositions[i] - new Vector2(0f, buttonSlideY);
                    group.alpha = 0f;
                    entranceSequence.Insert(delay, btn.DOAnchorPos(buttonBasePositions[i], entranceDuration).SetEase(Ease.OutCubic));
                    entranceSequence.Insert(delay, group.DOFade(1f, entranceDuration * 0.8f).SetEase(Ease.OutQuad));
                }
            }
        }

        /// <summary>在联机表单打开时播放遮罩淡入与窗口弹性放大过渡。</summary>
        private void PlayModalPopIn()
        {
            modalSequence?.Kill();
            modalSequence = DOTween.Sequence().SetUpdate(true);

            if (dialogBackdropGroup != null)
            {
                dialogBackdropGroup.alpha = 0f;
                modalSequence.Join(dialogBackdropGroup.DOFade(1f, modalDuration * 0.85f).SetEase(Ease.OutQuad));
            }

            if (dialogFrame != null)
            {
                dialogFrame.localScale = Vector3.one * 0.93f;
                modalSequence.Join(dialogFrame.DOScale(Vector3.one, modalDuration).SetEase(Ease.OutBack));
            }

            if (dialogGroup != null)
            {
                dialogGroup.alpha = 0f;
                modalSequence.Join(dialogGroup.DOFade(1f, modalDuration * 0.75f).SetEase(Ease.OutQuad));
            }
        }

        /// <summary>终止正在运行的入场与弹层补间。</summary>
        private void KillTweens()
        {
            entranceSequence?.Kill();
            entranceSequence = null;
            modalSequence?.Kill();
            modalSequence = null;
        }

        /// <summary>将各动效节点还原到初始坐标、缩放与不透明状态。</summary>
        private void RestoreBaseState()
        {
            if (!layoutCached)
                return;

            if (heroShowcase != null)
            {
                heroBasePos = heroShowcase.anchoredPosition;
                heroGroup = EnsureCanvasGroup(heroShowcase.gameObject);
            }

            if (heroShowcase != null) heroShowcase.anchoredPosition = heroBasePos;
            if (heroGroup != null) heroGroup.alpha = 1f;
            if (titleBlock != null) titleBlock.anchoredPosition = titleBasePos;
            if (titleGroup != null) titleGroup.alpha = 1f;
            if (topLeftBadge != null) topLeftBadge.anchoredPosition = topLeftBasePos;
            if (topLeftGroup != null) topLeftGroup.alpha = 1f;

            if (actionButtons != null && buttonBasePositions != null)
            {
                for (int i = 0; i < actionButtons.Length; i++)
                {
                    if (actionButtons[i] != null) actionButtons[i].anchoredPosition = buttonBasePositions[i];
                    if (buttonGroups[i] != null) buttonGroups[i].alpha = 1f;
                }
            }

            if (dialogFrame != null) dialogFrame.localScale = Vector3.one;
            if (dialogGroup != null) dialogGroup.alpha = 1f;
            if (dialogBackdropGroup != null) dialogBackdropGroup.alpha = 1f;
        }

        /// <summary>获取目标对象上的 CanvasGroup，不存在时自动补充。</summary>
        private static CanvasGroup EnsureCanvasGroup(GameObject target)
        {
            var group = target.GetComponent<CanvasGroup>();
            return group != null ? group : target.AddComponent<CanvasGroup>();
        }
    }
}
