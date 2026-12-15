using System;
using System.Collections.Generic;
using AuctionRemake.Networking;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI.Start
{
    /// <summary>管理直连房主全网卡监听时的独立候选 IP 下拉复制小面板；Steam 与单人模式不启用。</summary>
    public sealed class DirectIpCopyMenu
    {
        private const float PanelWidth = 316f;
        private const float PanelTopOffset = -408f;
        private const float HeaderHeight = 32f;
        private const float BottomPadding = 8f;
        private const float MaxPanelHeight = 232f;
        private const float ItemHeight = 48f;
        private const float ItemSpacing = 6f;

        private static readonly Color PanelBackgroundColor = new(0.065f, 0.068f, 0.078f, 0.98f);
        private static readonly Color AccentColor = new(1f, 0.87f, 0.18f, 1f);
        private static readonly Color ItemNormalColor = new(0.16f, 0.16f, 0.18f, 1f);
        private static readonly Color ItemHoverColor = new(0.24f, 0.25f, 0.29f, 1f);
        private static readonly Color ItemPressedColor = new(0.30f, 0.27f, 0.16f, 1f);
        private static readonly Color CloseNormalColor = new(0.20f, 0.20f, 0.23f, 1f);
        private static readonly Color SubtleTextColor = new(0.64f, 0.68f, 0.73f, 1f);
        private static readonly Color LocalLanTagColor = new(0.45f, 0.90f, 0.58f, 1f);
        private static readonly Color OtherTagColor = new(0.75f, 0.80f, 0.86f, 1f);
        private static readonly Color LowPriorityTagColor = new(0.54f, 0.57f, 0.61f, 1f);

        private readonly Button copyButton;
        private readonly Text copyLabel;
        private readonly Text roomAddress;
        private readonly Font font;
        private readonly Func<IReadOnlyList<DirectIpCandidate>> candidateProvider;
        private readonly Action<string> copyWriter;
        private readonly GameObject layoutRoot;
        private readonly RectTransform layoutRect;
        private readonly RectTransform listContent;
        private readonly ScrollRect scrollRect;
        private readonly List<GameObject> itemObjects = new();

        private bool active;
        private bool open;
        private int currentPort;
        private string lastCopiedEndpoint;

        /// <summary>独立小面板的辅助关闭监听，随父级抽屉隐藏或按 Esc 自动收起。</summary>
        [ExecuteAlways]
        private sealed class LayoutCloseGuard : MonoBehaviour
        {
            internal Action OnClosed;

            /// <summary>父级抽屉收起时同步关闭小面板，避免下次打开残留。</summary>
            private void OnDisable() => OnClosed?.Invoke();

            /// <summary>展开状态下按 Esc 快速收起候选列表。</summary>
            private void Update()
            {
                if (!Application.isPlaying) return;
                if (WasEscapePressedThisFrame())
                    OnClosed?.Invoke();
            }

            /// <summary>兼容项目输入系统配置，检测本帧是否按下 Esc。</summary>
            private static bool WasEscapePressedThisFrame()
            {
#if ENABLE_INPUT_SYSTEM
                return Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
#else
                return Input.GetKeyDown(KeyCode.Escape);
#endif
            }
        }

        /// <summary>获取独立候选 IP 小面板的根节点，供状态检查与测试验证。</summary>
        public GameObject LayoutRoot => layoutRoot;

        /// <summary>获取当前候选 IP 下拉复制列表是否处于展开状态。</summary>
        public bool IsOpen => open && layoutRoot != null && layoutRoot.activeSelf;

        /// <summary>获取最近一次通过本面板复制出的端点文本。</summary>
        public string LastCopiedEndpoint => lastCopiedEndpoint;

        /// <summary>在房间抽屉下创建独立的候选 IP 下拉复制小布局，初始处于隐藏状态。</summary>
        public DirectIpCopyMenu(
            Button copyButton,
            Text roomAddress,
            Func<IReadOnlyList<DirectIpCandidate>> candidateProvider = null,
            Action<string> copyWriter = null)
        {
            this.copyButton = copyButton;
            copyLabel = copyButton != null ? copyButton.GetComponentInChildren<Text>(true) : null;
            this.roomAddress = roomAddress;
            font = copyLabel != null && copyLabel.font != null
                ? copyLabel.font
                : roomAddress != null ? roomAddress.font : null;
            this.candidateProvider = candidateProvider ?? DirectIpCandidateResolver.CollectCandidates;
            this.copyWriter = copyWriter ?? (text => GUIUtility.systemCopyBuffer = text);

            Transform parent = copyButton != null ? copyButton.transform.parent : null;
            (layoutRoot, layoutRect, listContent, scrollRect) = BuildStandaloneLayout(parent);
        }

        /// <summary>根据当前会话模式同步启用状态；Steam 模式下仅确保隐藏，不修改任何按钮或文案。</summary>
        public void Refresh(bool enabled, int port, bool steamActive)
        {
            bool stateChanged = active != enabled || currentPort != port;
            active = enabled;
            currentPort = port;

            if (!enabled)
            {
                lastCopiedEndpoint = null;
                Close(restoreLabel: !steamActive);
                if (!steamActive && copyLabel != null)
                    copyLabel.text = "复制地址";
                return;
            }

            if (stateChanged)
            {
                lastCopiedEndpoint = null;
                Close(restoreLabel: false);
            }

            UpdateAddressHint();
            UpdateCopyButtonLabel();
        }

        /// <summary>处理「复制地址」按钮点击：单候选直接复制，多候选展开或收起下拉复制列表。</summary>
        public bool TryHandleCopy()
        {
            if (!active)
                return false;

            if (IsOpen)
            {
                Close(restoreLabel: true);
                return true;
            }

            IReadOnlyList<DirectIpCandidate> candidates = candidateProvider?.Invoke();
            if (candidates == null || candidates.Count == 0)
                candidates = DirectIpCandidateResolver.NormalizeCandidates(null);

            if (candidates.Count == 1)
            {
                CopyCandidate(candidates[0]);
                return true;
            }

            Open(candidates);
            return true;
        }

        /// <summary>收起独立候选 IP 下拉列表。</summary>
        public void Close(bool restoreLabel = true)
        {
            open = false;
            if (layoutRoot != null && layoutRoot.activeSelf)
                layoutRoot.SetActive(false);

            if (restoreLabel && active)
                UpdateCopyButtonLabel();
        }

        /// <summary>按当前候选列表重建条目并展开独立小面板。</summary>
        private void Open(IReadOnlyList<DirectIpCandidate> candidates)
        {
            if (layoutRoot == null || listContent == null)
                return;

            ClearItems();
            for (int i = 0; i < candidates.Count; i++)
                CreateCandidateButton(candidates[i]);

            float contentHeight = candidates.Count * ItemHeight
                + Mathf.Max(0, candidates.Count - 1) * ItemSpacing
                + 6f;
            float panelHeight = Mathf.Min(HeaderHeight + contentHeight + BottomPadding, MaxPanelHeight);
            layoutRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, panelHeight);

            open = true;
            layoutRoot.SetActive(true);
            layoutRoot.transform.SetAsLastSibling();
            LayoutRebuilder.ForceRebuildLayoutImmediate(listContent);
            if (scrollRect != null)
                scrollRect.verticalNormalizedPosition = 1f;
            UpdateCopyButtonLabel();
        }

        /// <summary>复制选中的候选端点到剪贴板，刷新提示文案并自动收起列表。</summary>
        private void CopyCandidate(DirectIpCandidate candidate)
        {
            string endpoint = candidate.FormatEndpoint(currentPort);
            copyWriter?.Invoke(endpoint);
            lastCopiedEndpoint = endpoint;
            UpdateAddressHint();
            Close(restoreLabel: true);
        }

        /// <summary>刷新房间抽屉地址区文本，避免暴露不可直接粘贴的 0.0.0.0。</summary>
        private void UpdateAddressHint()
        {
            if (roomAddress == null)
                return;

            roomAddress.text = string.IsNullOrEmpty(lastCopiedEndpoint)
                ? $"全网卡监听 :{currentPort}\n点击复制选可连地址"
                : $"已复制\n{lastCopiedEndpoint}";
        }

        /// <summary>按当前展开状态更新直连模式下的复制按钮文案。</summary>
        private void UpdateCopyButtonLabel()
        {
            if (copyLabel == null)
                return;

            copyLabel.resizeTextForBestFit = true;
            copyLabel.resizeTextMinSize = 11;
            copyLabel.resizeTextMaxSize = 15;
            copyLabel.text = IsOpen ? "收起列表" : "复制地址 ▾";
        }

        /// <summary>清空上一次展开创建的候选条目按钮。</summary>
        private void ClearItems()
        {
            for (int i = 0; i < itemObjects.Count; i++)
            {
                if (itemObjects[i] == null) continue;
                if (Application.isPlaying)
                    UnityEngine.Object.Destroy(itemObjects[i]);
                else
                    UnityEngine.Object.DestroyImmediate(itemObjects[i]);
            }
            itemObjects.Clear();
        }

        /// <summary>创建单条候选 IP 按钮：主行显示 IP:端口，副行显示网卡名称与点击提示。</summary>
        private void CreateCandidateButton(DirectIpCandidate candidate)
        {
            string endpoint = candidate.FormatEndpoint(currentPort);
            var itemObject = new GameObject($"Candidate_{candidate.Address}", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button), typeof(LayoutElement));
            itemObject.transform.SetParent(listContent, false);

            var layoutElement = itemObject.GetComponent<LayoutElement>();
            layoutElement.minHeight = ItemHeight;
            layoutElement.preferredHeight = ItemHeight;

            var image = itemObject.GetComponent<Image>();
            image.color = Color.white;

            var button = itemObject.GetComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = ItemNormalColor;
            colors.highlightedColor = ItemHoverColor;
            colors.pressedColor = ItemPressedColor;
            colors.selectedColor = ItemHoverColor;
            button.colors = colors;
            button.onClick.AddListener(() => CopyCandidate(candidate));

            bool hasTag = !string.IsNullOrEmpty(candidate.CategoryTag);
            float endpointRightInset = hasTag ? -76f : -10f;
            CreateItemText(
                itemObject.transform,
                "Endpoint",
                endpoint,
                Color.white,
                14,
                11,
                TextAnchor.MiddleLeft,
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(10f, -26f),
                new Vector2(endpointRightInset, -4f));

            if (hasTag)
            {
                CreateItemText(
                    itemObject.transform,
                    "Tag",
                    $"[{candidate.CategoryTag}]",
                    GetCategoryTagColor(candidate.Category),
                    11,
                    9,
                    TextAnchor.MiddleRight,
                    new Vector2(1f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(-72f, -26f),
                    new Vector2(-10f, -4f));
            }

            string subtitle = string.IsNullOrEmpty(candidate.AdapterName)
                ? "点击复制"
                : $"{candidate.AdapterName} · 点击复制";
            CreateItemText(
                itemObject.transform,
                "Adapter",
                subtitle,
                SubtleTextColor,
                11,
                9,
                TextAnchor.MiddleLeft,
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(10f, 4f),
                new Vector2(-10f, 22f));

            itemObjects.Add(itemObject);
        }

        /// <summary>按候选分组返回对应标签配色，突出推荐的组网与局域网条目。</summary>
        private static Color GetCategoryTagColor(DirectIpCandidateCategory category)
        {
            return category switch
            {
                DirectIpCandidateCategory.VirtualLan => AccentColor,
                DirectIpCandidateCategory.LocalLan => LocalLanTagColor,
                DirectIpCandidateCategory.Other => OtherTagColor,
                _ => LowPriorityTagColor
            };
        }

        /// <summary>创建候选条目内部的自适应单行文本。</summary>
        private void CreateItemText(
            Transform parent,
            string name,
            string content,
            Color color,
            int maxSize,
            int minSize,
            TextAnchor alignment,
            Vector2 anchorMin,
            Vector2 anchorMax,
            Vector2 offsetMin,
            Vector2 offsetMax)
        {
            var textObject = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            textObject.transform.SetParent(parent, false);
            var rect = (RectTransform)textObject.transform;
            rect.anchorMin = anchorMin;
            rect.anchorMax = anchorMax;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;

            var text = textObject.GetComponent<Text>();
            text.font = font;
            text.text = content;
            text.color = color;
            text.fontSize = maxSize;
            text.alignment = alignment;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Truncate;
            text.resizeTextForBestFit = true;
            text.resizeTextMinSize = minSize;
            text.resizeTextMaxSize = maxSize;
            text.raycastTarget = false;
        }

        /// <summary>构建与房间抽屉风格一致的独立下拉复制小面板节点结构。</summary>
        private (GameObject root, RectTransform rect, RectTransform content, ScrollRect scroll) BuildStandaloneLayout(Transform parent)
        {
            if (parent == null)
                return (null, null, null, null);

            var root = new GameObject("DirectIpCopyLayout", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutCloseGuard));
            root.transform.SetParent(parent, false);
            var rect = (RectTransform)root.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(0f, PanelTopOffset);
            rect.sizeDelta = new Vector2(PanelWidth, 136f);

            var bg = root.GetComponent<Image>();
            bg.color = PanelBackgroundColor;

            // 顶部金色细条用于明确区分独立弹层与上方抽屉主体。
            var accentObject = new GameObject("TopAccent", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            accentObject.transform.SetParent(root.transform, false);
            var accentRect = (RectTransform)accentObject.transform;
            accentRect.anchorMin = new Vector2(0f, 1f);
            accentRect.anchorMax = new Vector2(1f, 1f);
            accentRect.pivot = new Vector2(0.5f, 1f);
            accentRect.anchoredPosition = Vector2.zero;
            accentRect.sizeDelta = new Vector2(0f, 2f);
            accentObject.GetComponent<Image>().color = AccentColor;

            // 标题栏：左侧说明 + 右侧快捷关闭按钮。
            var titleObject = new GameObject("Title", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            titleObject.transform.SetParent(root.transform, false);
            var titleRect = (RectTransform)titleObject.transform;
            titleRect.anchorMin = new Vector2(0f, 1f);
            titleRect.anchorMax = new Vector2(1f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.offsetMin = new Vector2(10f, -HeaderHeight);
            titleRect.offsetMax = new Vector2(-34f, -4f);
            var titleText = titleObject.GetComponent<Text>();
            titleText.font = font;
            titleText.text = "点击复制可连地址";
            titleText.color = AccentColor;
            titleText.fontSize = 12;
            titleText.alignment = TextAnchor.MiddleLeft;
            titleText.raycastTarget = false;

            var closeObject = new GameObject("Close", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
            closeObject.transform.SetParent(root.transform, false);
            var closeRect = (RectTransform)closeObject.transform;
            closeRect.anchorMin = new Vector2(1f, 1f);
            closeRect.anchorMax = new Vector2(1f, 1f);
            closeRect.pivot = new Vector2(1f, 1f);
            closeRect.anchoredPosition = new Vector2(-6f, -5f);
            closeRect.sizeDelta = new Vector2(22f, 22f);
            closeObject.GetComponent<Image>().color = CloseNormalColor;
            var closeButton = closeObject.GetComponent<Button>();
            closeButton.onClick.AddListener(() => Close(restoreLabel: true));

            var closeLabelObject = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            closeLabelObject.transform.SetParent(closeObject.transform, false);
            var closeLabelRect = (RectTransform)closeLabelObject.transform;
            closeLabelRect.anchorMin = Vector2.zero;
            closeLabelRect.anchorMax = Vector2.one;
            closeLabelRect.offsetMin = Vector2.zero;
            closeLabelRect.offsetMax = Vector2.zero;
            var closeLabelText = closeLabelObject.GetComponent<Text>();
            closeLabelText.font = font;
            closeLabelText.text = "×";
            closeLabelText.color = Color.white;
            closeLabelText.fontSize = 14;
            closeLabelText.alignment = TextAnchor.MiddleCenter;
            closeLabelText.raycastTarget = false;

            // 滚动视口，保证多网卡环境下高度受控且不遮挡底部操作栏。
            var viewportObject = new GameObject("Viewport", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            viewportObject.transform.SetParent(root.transform, false);
            var viewportRect = (RectTransform)viewportObject.transform;
            viewportRect.anchorMin = Vector2.zero;
            viewportRect.anchorMax = Vector2.one;
            viewportRect.offsetMin = new Vector2(0f, BottomPadding);
            viewportRect.offsetMax = new Vector2(0f, -HeaderHeight);
            viewportObject.GetComponent<Image>().color = Color.clear;

            var contentObject = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentObject.transform.SetParent(viewportObject.transform, false);
            var contentRect = (RectTransform)contentObject.transform;
            contentRect.anchorMin = new Vector2(0f, 1f);
            contentRect.anchorMax = new Vector2(1f, 1f);
            contentRect.pivot = new Vector2(0.5f, 1f);
            contentRect.anchoredPosition = Vector2.zero;
            contentRect.sizeDelta = Vector2.zero;

            var layoutGroup = contentObject.GetComponent<VerticalLayoutGroup>();
            layoutGroup.padding = new RectOffset(10, 10, 2, 4);
            layoutGroup.spacing = ItemSpacing;
            layoutGroup.childControlWidth = true;
            layoutGroup.childControlHeight = true;
            layoutGroup.childForceExpandWidth = true;
            layoutGroup.childForceExpandHeight = false;

            var fitter = contentObject.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = viewportObject.GetComponent<ScrollRect>();
            scroll.viewport = viewportRect;
            scroll.content = contentRect;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 24f;

            var guard = root.GetComponent<LayoutCloseGuard>();
            guard.OnClosed = () =>
            {
                if (!open) return;
                open = false;
                if (root.activeSelf) root.SetActive(false);
                if (active) UpdateCopyButtonLabel();
            };

            root.SetActive(false);
            return (root, rect, contentRect, scroll);
        }
    }
}
