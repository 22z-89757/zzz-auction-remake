using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI.Start
{
    /// <summary>开始界面可选的联机方式 UI 选项。</summary>
    public enum ConnectionModeOption
    {
        Local = 0,
        SteamTest = 1
    }

    /// <summary>管理开始界面的联机方式切换按钮与弹窗展示状态。</summary>
    [DisallowMultipleComponent]
    public sealed class ConnectionModePanel : MonoBehaviour
    {
        /// <summary>单张联机方式选项卡片的可视化引用，用于在选中与未选中态之间切换配色与徽标。</summary>
        [Serializable]
        private struct OptionCardView
        {
            public Button button;
            public Image border;
            public Image surface;
            public Image accentBar;
            public Image tagBackground;
            public Text tagLabel;
            public Image badgeBackground;
            public Text badgeLabel;
        }

        private static readonly Color SelectedBorderColor = new(0.98f, 0.78f, 0.29f, 1f);
        private static readonly Color UnselectedBorderColor = new(0.36f, 0.33f, 0.29f, 0.88f);
        private static readonly Color SelectedSurfaceColor = new(0.145f, 0.132f, 0.105f, 0.98f);
        private static readonly Color UnselectedSurfaceColor = new(0.065f, 0.063f, 0.078f, 0.96f);
        private static readonly Color SelectedAccentColor = new(0.98f, 0.78f, 0.29f, 1f);
        private static readonly Color UnselectedAccentColor = new(0.32f, 0.30f, 0.28f, 0.85f);
        private static readonly Color SelectedTagBgColor = new(0.98f, 0.78f, 0.29f, 1f);
        private static readonly Color UnselectedTagBgColor = new(0.22f, 0.20f, 0.24f, 0.95f);
        private static readonly Color SelectedTagTextColor = new(0.07f, 0.06f, 0.08f, 1f);
        private static readonly Color UnselectedTagTextColor = new(0.76f, 0.72f, 0.65f, 0.92f);
        private static readonly Color SelectedBadgeBgColor = new(0.98f, 0.78f, 0.29f, 1f);
        private static readonly Color UnselectedBadgeBgColor = new(0.16f, 0.15f, 0.19f, 0.92f);
        private static readonly Color SelectedBadgeTextColor = new(0.07f, 0.06f, 0.08f, 1f);
        private static readonly Color UnselectedBadgeTextColor = new(0.68f, 0.64f, 0.58f, 0.9f);

        [Header("入口按钮")]
        [SerializeField] private Button openButton;
        [SerializeField] private Text currentModeLabel;

        [Header("弹层节点")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private RectTransform dialogFrame;
        [SerializeField] private CanvasGroup backdropGroup;
        [SerializeField] private Button backdropButton;
        [SerializeField] private Button closeButton;
        [SerializeField] private Button confirmButton;

        [Header("联机方式选项卡片")]
        [SerializeField] private OptionCardView localOption;
        [SerializeField] private OptionCardView steamOption;

        [Header("动效参数")]
        [SerializeField] private float modalDuration = 0.22f;

        private ConnectionModeOption selectedMode = ConnectionModeOption.SteamTest;
        private ConnectionModeOption pendingMode = ConnectionModeOption.SteamTest;
        private CanvasGroup dialogGroup;
        private Sequence modalSequence;
        private Text steamDescription;
        private Func<string> checkSteam;

        /// <summary>绑定当前联机入口的 Steam 登录状态检查。</summary>
        internal void Initialize(Func<string> check)
        {
            checkSteam = check;
            var surface = steamOption.surface.transform;
            surface.Find("Title").GetComponent<Text>().text = "Steam 联机";
            steamDescription = surface.Find("Description").GetComponent<Text>();
            steamDescription.text = "通过房间号或好友邀请加入，选择后检查 Steam 登录状态。";
        }

        /// <summary>接受好友邀请时直接切到对应的联机方式。</summary>
        internal void AcceptSteamInvite()
        {
            pendingMode = ConnectionModeOption.SteamTest;
            Confirm();
        }

        /// <summary>连接开始后锁定模式，防止表单与会话选择不一致。</summary>
        internal void SetLocked(bool locked)
        {
            openButton.interactable = !locked;
            if (locked && panelRoot.activeSelf) Close();
        }

        /// <summary>确认后才提交本次选择，关闭弹层时丢弃未提交的选择。</summary>
        private void Confirm()
        {
            selectedMode = pendingMode;
            Close();
            RefreshVisuals();
        }

        /// <summary>获取当前 UI 选中的联机方式。</summary>
        public ConnectionModeOption SelectedMode => selectedMode;

        /// <summary>初始化弹层透明度组件并应用默认选中态。</summary>
        private void Awake()
        {
            if (dialogFrame != null)
            {
                dialogGroup = dialogFrame.GetComponent<CanvasGroup>();
                if (dialogGroup == null)
                    dialogGroup = dialogFrame.gameObject.AddComponent<CanvasGroup>();
            }
        }

        /// <summary>启用时绑定入口、关闭及选项按钮事件，并同步当前选中态文案与高亮。</summary>
        private void OnEnable()
        {
            if (openButton != null) openButton.onClick.AddListener(Open);
            if (backdropButton != null) backdropButton.onClick.AddListener(Close);
            if (closeButton != null) closeButton.onClick.AddListener(Close);
            if (confirmButton != null) confirmButton.onClick.AddListener(Confirm);
            if (localOption.button != null) localOption.button.onClick.AddListener(SelectLocal);
            if (steamOption.button != null) steamOption.button.onClick.AddListener(SelectSteamTest);
            RefreshVisuals();
        }

        /// <summary>停用时解绑按钮监听并清理正在运行的弹层补间。</summary>
        private void OnDisable()
        {
            if (openButton != null) openButton.onClick.RemoveListener(Open);
            if (backdropButton != null) backdropButton.onClick.RemoveListener(Close);
            if (closeButton != null) closeButton.onClick.RemoveListener(Close);
            if (confirmButton != null) confirmButton.onClick.RemoveListener(Confirm);
            if (localOption.button != null) localOption.button.onClick.RemoveListener(SelectLocal);
            if (steamOption.button != null) steamOption.button.onClick.RemoveListener(SelectSteamTest);
            KillModalTween();
        }

        /// <summary>销毁时释放补间引用。</summary>
        private void OnDestroy()
        {
            KillModalTween();
        }

        /// <summary>当联机方式弹层处于打开状态时，支持按 Esc 快捷关闭。</summary>
        private void Update()
        {
            if (panelRoot != null && panelRoot.activeSelf && WasEscapePressedThisFrame())
                Close();
        }

        /// <summary>打开联机方式切换弹层并播放弹出过渡动画。</summary>
        public void Open()
        {
            if (panelRoot == null)
                return;

            SetSelectedMode(selectedMode);
            panelRoot.SetActive(true);
            PlayModalPopIn();
        }

        /// <summary>关闭联机方式切换弹层。</summary>
        public void Close()
        {
            KillModalTween();
            if (panelRoot != null)
                panelRoot.SetActive(false);
        }

        /// <summary>将 UI 选中项切换为本地联机。</summary>
        public void SelectLocal() => SetSelectedMode(ConnectionModeOption.Local);

        /// <summary>将 UI 选中项切换为 Steam 联机。</summary>
        public void SelectSteamTest() => SetSelectedMode(ConnectionModeOption.SteamTest);

        /// <summary>更新当前选中的联机方式并刷新入口按钮与选项卡片视觉状态。</summary>
        public void SetSelectedMode(ConnectionModeOption mode)
        {
            pendingMode = mode;
            if (mode == ConnectionModeOption.SteamTest && steamDescription != null)
                steamDescription.text = checkSteam?.Invoke() ?? "Steam 已连接 · 支持房间号和好友邀请。";
            RefreshVisuals();
        }

        /// <summary>根据当前选中的联机方式同步入口文案和两张选项卡片的高亮样式。</summary>
        private void RefreshVisuals()
        {
            bool isLocal = pendingMode == ConnectionModeOption.Local;
            if (currentModeLabel != null)
                currentModeLabel.text = selectedMode == ConnectionModeOption.Local ? "本地联机" : "Steam 联机";

            ApplyOptionStyle(localOption, isLocal);
            ApplyOptionStyle(steamOption, !isLocal);
        }

        /// <summary>按是否选中更新单张选项卡片的边框、底板、色条和状态徽标。</summary>
        private static void ApplyOptionStyle(OptionCardView view, bool selected)
        {
            if (view.border != null)
                view.border.color = selected ? SelectedBorderColor : UnselectedBorderColor;
            if (view.surface != null)
                view.surface.color = selected ? SelectedSurfaceColor : UnselectedSurfaceColor;
            if (view.accentBar != null)
                view.accentBar.color = selected ? SelectedAccentColor : UnselectedAccentColor;
            if (view.tagBackground != null)
                view.tagBackground.color = selected ? SelectedTagBgColor : UnselectedTagBgColor;
            if (view.tagLabel != null)
                view.tagLabel.color = selected ? SelectedTagTextColor : UnselectedTagTextColor;
            if (view.badgeBackground != null)
                view.badgeBackground.color = selected ? SelectedBadgeBgColor : UnselectedBadgeBgColor;
            if (view.badgeLabel != null)
            {
                view.badgeLabel.text = selected ? "已选择" : "点击切换";
                view.badgeLabel.color = selected ? SelectedBadgeTextColor : UnselectedBadgeTextColor;
            }
        }

        /// <summary>播放与开始页联机表单一致的遮罩淡入与窗口弹性弹出动画。</summary>
        private void PlayModalPopIn()
        {
            KillModalTween();
            modalSequence = DOTween.Sequence().SetUpdate(true);

            if (backdropGroup != null)
            {
                backdropGroup.alpha = 0f;
                modalSequence.Join(backdropGroup.DOFade(1f, modalDuration * 0.85f).SetEase(Ease.OutQuad));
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

        /// <summary>终止并释放弹层弹出补间。</summary>
        private void KillModalTween()
        {
            modalSequence?.Kill();
            modalSequence = null;
            if (dialogFrame != null) dialogFrame.localScale = Vector3.one;
            if (dialogGroup != null) dialogGroup.alpha = 1f;
            if (backdropGroup != null) backdropGroup.alpha = 1f;
        }

        /// <summary>兼容项目输入系统配置，检测本帧是否按下 Esc 键。</summary>
        private static bool WasEscapePressedThisFrame()
        {
#if ENABLE_INPUT_SYSTEM
            return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
