using System.Collections.Generic;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI
{
    /// <summary>结算棋盘点击藏品格子时，在格子正上方弹出的浮动价格小窗，支持品质配色、防越界贴边与点击空白自动关闭。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(RectTransform))]
    public sealed class SettlementItemPricePopup : MonoBehaviour
    {
        private static readonly Color DefaultBorderColor = new Color32(250, 199, 75, 255);
        private static readonly Color PriceGoldColor = new Color32(250, 199, 75, 255);

        [Header("视觉节点引用")]
        [SerializeField] private RectTransform cardRect;
        [SerializeField] private RectTransform pointerRect;
        [SerializeField] private Image borderImage;
        [SerializeField] private Image pointerImage;
        [SerializeField] private Image qualityBadgeImage;
        [SerializeField] private Text qualityLabel;
        [SerializeField] private Text nameLabel;
        [SerializeField] private Text priceLabel;
        [SerializeField] private CanvasGroup canvasGroup;

        [Header("定位与动效参数")]
        [SerializeField, Min(0f)] private float verticalGap = 12f;
        [SerializeField, Min(0f)] private float edgePadding = 16f;
        [SerializeField, Min(0.05f)] private float showDuration = 0.16f;
        [SerializeField] private float showRiseOffset = 8f;

        private readonly Vector3[] tileCorners = new Vector3[4];
        private readonly List<RaycastResult> raycastResults = new();
        private Sequence showSequence;
        private int currentInstanceId = -1;
        private float pointerBaseY;
        private bool pointerBaseCached;

        /// <summary>获取当前浮窗是否处于可见展示状态。</summary>
        public bool IsShowing => gameObject.activeSelf && currentInstanceId >= 0;

        /// <summary>获取当前浮窗正在展示的藏品实例编号；未展示时为 -1。</summary>
        public int CurrentInstanceId => currentInstanceId;

        /// <summary>获取当前展示的物品价格文本，便于测试与状态验证。</summary>
        public string DisplayedPriceText => priceLabel != null ? priceLabel.text : string.Empty;

        /// <summary>获取当前展示的物品名称文本，便于测试与状态验证。</summary>
        public string DisplayedNameText => nameLabel != null ? nameLabel.text : string.Empty;

        /// <summary>在目标棋盘格上方展示该藏品的价格与品质信息；重复点击同一格子时自动收起。</summary>
        public bool ToggleOrShow(AuctionBoardItemTile tile, AuctionQualityPalette palette)
        {
            if (tile == null || tile.BoundItem == null || !tile.BoundItem.Value.HasValue)
            {
                Hide(true);
                return false;
            }

            if (IsShowing && currentInstanceId == tile.InstanceId)
            {
                Hide(false);
                return false;
            }

            Show(tile, palette);
            return true;
        }

        /// <summary>刷新藏品价格与品质配色，并将小窗定位在目标格子正上方后播放弹出动效。</summary>
        public void Show(AuctionBoardItemTile tile, AuctionQualityPalette palette)
        {
            if (tile == null || tile.BoundItem == null || !tile.BoundItem.Value.HasValue)
            {
                Hide(true);
                return;
            }

            CachePointerBase();
            VisibleBoardItem item = tile.BoundItem;
            currentInstanceId = item.InstanceId;

            ApplyContent(item, palette);
            gameObject.SetActive(true);
            transform.SetAsLastSibling();

            Vector2 targetPosition = ComputeAnchoredPosition((RectTransform)tile.transform, out bool placedBelow);
            PlayShowAnimation(targetPosition, placedBelow);
        }

        /// <summary>收起浮窗并清空当前关联的藏品编号。</summary>
        public void Hide(bool immediate = false)
        {
            currentInstanceId = -1;
            KillSequence();

            if (!gameObject.activeSelf)
                return;

            if (immediate || !Application.isPlaying || canvasGroup == null)
            {
                gameObject.SetActive(false);
                return;
            }

            showSequence = DOTween.Sequence().SetUpdate(true);
            showSequence.Join(canvasGroup.DOFade(0f, 0.1f).SetEase(Ease.OutQuad));
            if (cardRect != null)
                showSequence.Join(cardRect.DOScale(0.92f, 0.1f).SetEase(Ease.InQuad));
            showSequence.OnComplete(() => gameObject.SetActive(false));
        }

        /// <summary>打开期间监听空白区域点击或 Esc 键，自动收起价格浮窗；点击棋盘格时交给地块事件无缝切换。</summary>
        private void Update()
        {
            if (!Application.isPlaying || !IsShowing)
                return;

            if (WasEscapePressedThisFrame())
            {
                Hide(false);
                return;
            }

            if (TryGetPrimaryPressPosition(out Vector2 screenPosition) && !IsPointerOverBoardTile(screenPosition))
                Hide(false);
        }

        /// <summary>节点隐藏或销毁时释放补间引用，防止残留状态。</summary>
        private void OnDisable()
        {
            KillSequence();
            currentInstanceId = -1;
        }

        /// <summary>销毁时彻底清理补间。</summary>
        private void OnDestroy()
        {
            KillSequence();
        }

        /// <summary>按藏品信息与品质配色刷新小窗文本、徽标及边框高光色。</summary>
        private void ApplyContent(VisibleBoardItem item, AuctionQualityPalette palette)
        {
            Color accent = DefaultBorderColor;
            string qualityText = string.Empty;
            if (item.Quality.HasValue && palette != null && palette.TryGetStyle(item.Quality.Value, out var style))
            {
                accent = style.BoardBorderColor;
                qualityText = style.Label;
            }
            else if (item.Quality.HasValue)
            {
                qualityText = item.Quality.Value switch { 1 => "C", 2 => "B", 3 => "A", 4 => "S", 5 => "Z", _ => "?" };
            }

            if (borderImage != null) borderImage.color = accent;
            if (pointerImage != null) pointerImage.color = accent;

            bool hasQuality = !string.IsNullOrEmpty(qualityText);
            if (qualityBadgeImage != null) qualityBadgeImage.gameObject.SetActive(hasQuality);
            if (qualityLabel != null)
            {
                qualityLabel.text = qualityText;
                qualityLabel.color = accent;
            }

            if (nameLabel != null)
                nameLabel.text = string.IsNullOrEmpty(item.Name) ? "藏品" : item.Name;

            if (priceLabel != null)
            {
                NumberText.Set(priceLabel, item.Value.HasValue ? NumberText.Format(item.Value.Value) : "—");
                priceLabel.color = PriceGoldColor;
            }
        }

        /// <summary>将目标地块顶部中点映射到父容器本地坐标，优先放在格子正上方并在越界时自动钳制或下翻。</summary>
        private Vector2 ComputeAnchoredPosition(RectTransform tileRect, out bool placedBelow)
        {
            placedBelow = false;
            var selfRect = (RectTransform)transform;
            var parentRect = transform.parent as RectTransform;
            if (tileRect == null || parentRect == null)
                return selfRect.anchoredPosition;

            tileRect.GetWorldCorners(tileCorners);
            Vector3 topCenterWorld = (tileCorners[1] + tileCorners[2]) * 0.5f;
            Vector3 bottomCenterWorld = (tileCorners[0] + tileCorners[3]) * 0.5f;

            Vector2 topLocal = parentRect.InverseTransformPoint(topCenterWorld);
            Vector2 bottomLocal = parentRect.InverseTransformPoint(bottomCenterWorld);

            Vector2 size = selfRect.rect.size;
            if (size.x <= 0f || size.y <= 0f)
                size = selfRect.sizeDelta;

            Rect bounds = parentRect.rect;
            float halfWidth = size.x * 0.5f;
            float desiredX = topLocal.x;
            float minX = bounds.xMin + edgePadding + halfWidth;
            float maxX = bounds.xMax - edgePadding - halfWidth;
            float clampedX = minX <= maxX ? Mathf.Clamp(desiredX, minX, maxX) : bounds.center.x;

            float aboveY = topLocal.y + verticalGap;
            float finalY = aboveY;
            if (bounds.height > 0f && aboveY + size.y > bounds.yMax - edgePadding)
            {
                float belowY = bottomLocal.y - verticalGap - size.y;
                if (belowY >= bounds.yMin + edgePadding)
                {
                    placedBelow = true;
                    finalY = belowY;
                }
                else
                {
                    finalY = Mathf.Clamp(aboveY, bounds.yMin + edgePadding, bounds.yMax - edgePadding - size.y);
                }
            }

            // 浮窗贴边钳制后反向偏移小尖角，确保尖角仍准确指向被点击的格子中心；下翻时竖向镜像。
            if (pointerRect != null)
            {
                float maxPointerOffset = Mathf.Max(0f, halfWidth - 20f);
                float pointerX = Mathf.Clamp(desiredX - clampedX, -maxPointerOffset, maxPointerOffset);
                float pointerY = placedBelow ? size.y - pointerBaseY : pointerBaseY;
                pointerRect.anchoredPosition = new Vector2(pointerX, pointerY);
                pointerRect.localScale = new Vector3(1f, placedBelow ? -1f : 1f, 1f);
            }

            // 锚点统一居中，使 anchoredPosition 直接对应父容器本地坐标系。
            selfRect.anchorMin = new Vector2(0.5f, 0.5f);
            selfRect.anchorMax = new Vector2(0.5f, 0.5f);
            selfRect.pivot = new Vector2(0.5f, 0f);
            Vector2 anchored = new Vector2(clampedX, finalY) - bounds.center;
            selfRect.anchoredPosition = anchored;
            return anchored;
        }

        /// <summary>播放从格子方向轻微浮起并缩放淡入的弹出动效；编辑态测试直接落至终态。</summary>
        private void PlayShowAnimation(Vector2 targetPosition, bool placedBelow)
        {
            KillSequence();
            var selfRect = (RectTransform)transform;
            RectTransform animatedRect = cardRect != null ? cardRect : selfRect;

            if (!Application.isPlaying)
            {
                selfRect.anchoredPosition = targetPosition;
                animatedRect.localScale = Vector3.one;
                if (canvasGroup != null) canvasGroup.alpha = 1f;
                return;
            }

            float startOffsetY = placedBelow ? showRiseOffset : -showRiseOffset;
            selfRect.anchoredPosition = targetPosition + new Vector2(0f, startOffsetY);
            animatedRect.localScale = Vector3.one * 0.88f;
            if (canvasGroup != null) canvasGroup.alpha = 0f;

            showSequence = DOTween.Sequence().SetUpdate(true);
            showSequence.Join(selfRect.DOAnchorPos(targetPosition, showDuration).SetEase(Ease.OutCubic));
            showSequence.Join(animatedRect.DOScale(1f, showDuration).SetEase(Ease.OutBack));
            if (canvasGroup != null)
                showSequence.Join(canvasGroup.DOFade(1f, showDuration * 0.75f).SetEase(Ease.OutQuad));
        }

        /// <summary>缓存指向小尖角在预制体中的初始垂直偏移，便于上下翻转定位。</summary>
        private void CachePointerBase()
        {
            if (pointerBaseCached) return;
            pointerBaseY = pointerRect != null ? pointerRect.anchoredPosition.y : 0f;
            pointerBaseCached = true;
        }

        /// <summary>安全停止并清空当前显隐补间序列。</summary>
        private void KillSequence()
        {
            showSequence?.Kill();
            showSequence = null;
        }

        /// <summary>检测指针射线是否命中了任意棋盘藏品格，命中时不提前拦截以便平滑切换目标。</summary>
        private bool IsPointerOverBoardTile(Vector2 screenPosition)
        {
            EventSystem current = EventSystem.current;
            if (current == null) return false;
            var pointerData = new PointerEventData(current) { position = screenPosition };
            raycastResults.Clear();
            current.RaycastAll(pointerData, raycastResults);
            for (int i = 0; i < raycastResults.Count; i++)
            {
                GameObject hit = raycastResults[i].gameObject;
                if (hit != null && hit.GetComponentInParent<AuctionBoardItemTile>() != null)
                    return true;
            }
            return false;
        }

        /// <summary>兼容新旧输入系统检测本帧主指针（鼠标左键/触控）按下位置。</summary>
        private static bool TryGetPrimaryPressPosition(out Vector2 position)
        {
#if ENABLE_INPUT_SYSTEM
            if (Pointer.current != null && Pointer.current.press.wasPressedThisFrame)
            {
                position = Pointer.current.position.ReadValue();
                return true;
            }
            position = default;
            return false;
#else
            if (Input.GetMouseButtonDown(0))
            {
                position = Input.mousePosition;
                return true;
            }
            position = default;
            return false;
#endif
        }

        /// <summary>兼容新旧输入系统检测本帧是否按下 Esc。</summary>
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
