using System.Collections.Generic;
using System.Linq;
using AuctionRemake.Data;
using AuctionRemake.Gameplay.Board;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Effect = AuctionRemake.Data.AuctionClueRevealEffects;

namespace AuctionRemake.UI
{
    /// <summary>个人候选、公示和历史共用的线索格，仅展示本席已获授权的信息。</summary>
    public sealed class AuctionClueTile : MonoBehaviour
    {
        private static readonly Color LocalLeadBorder = new(0.98f, 0.78f, 0.29f, 1f);
        private static readonly Color LocalLeadSurface = new(0.21f, 0.17f, 0.08f, 1f);
        private static readonly Color LocalLeadText = new(0.99f, 0.96f, 0.88f, 1f);

        private static readonly Color OpponentLeadBorder = new(0.38f, 0.73f, 0.98f, 1f);
        private static readonly Color OpponentLeadSurface = new(0.10f, 0.16f, 0.22f, 1f);
        private static readonly Color OpponentLeadText = new(0.95f, 0.97f, 1f, 1f);

        private static readonly Color LocalWonBorder = new(0.40f, 0.78f, 0.56f, 1f);
        private static readonly Color LocalWonSurface = new(0.09f, 0.19f, 0.14f, 1f);
        private static readonly Color LocalWonText = new(0.95f, 0.99f, 0.96f, 1f);

        private static readonly Color OpponentWonBorder = new(0.58f, 0.55f, 0.50f, 1f);
        private static readonly Color OpponentWonSurface = new(0.12f, 0.12f, 0.13f, 1f);
        private static readonly Color OpponentWonBadge = new(0.36f, 0.35f, 0.33f, 1f);

        private static readonly Color EmptyBidBorder = new(0.36f, 0.34f, 0.32f, 1f);
        private static readonly Color EmptyBidSurface = new(0.10f, 0.10f, 0.11f, 1f);
        private static readonly Color EmptyBidBadge = new(0.24f, 0.23f, 0.22f, 1f);
        private static readonly Color EmptyBidText = new(0.68f, 0.66f, 0.63f, 1f);

        private static readonly Color DarkInk = new(0.08f, 0.08f, 0.09f, 1f);
        private static readonly Color PriceBoxSurface = new(0.07f, 0.07f, 0.09f, 0.96f);
        private static readonly Color PriceCaptionColor = new(0.75f, 0.73f, 0.69f, 1f);
        private static readonly Color PriceGoldColor = new(0.99f, 0.82f, 0.34f, 1f);

        [SerializeField] private Text stars;
        [SerializeField] private AuctionQualityPalette palette;
        [SerializeField] private Image ring;
        [SerializeField] private AuctionClueIconMap iconMap;
        [SerializeField] private Image icon;
        [SerializeField] private Text description;
        [SerializeField] private Text price;
        [SerializeField] private GameObject cost;
        [SerializeField] private Button buy;
        [SerializeField] private Text actionLabel;
        [SerializeField] private Text answer;
        [SerializeField] private Text auctionTimer;
        private int shownSeconds;

        // 珍贵线索拍卖阶段动态生成的领先者与当前价独立展示框，不干扰购买与历史模式。
        private RectTransform bidStatusBox;
        private Image bidBorderImage;
        private Image bidSurfaceImage;
        private Image bidAccentBar;
        private Image bidBadgeBackground;
        private Text bidBadgeLabel;
        private Text bidderNameLabel;
        private RectTransform bidPriceBox;
        private Image bidPriceBorder;
        private Text bidPriceCaption;
        private Text bidPriceValue;
        private Sequence bidPulseSequence;
        private bool hasBidSnapshot;
        private int lastBidLeader = -1;
        private long lastBidPrice;

        /// <summary>按列表位置复用格子，用于手动定位的历史记录容器。</summary>
        public void Place(int index, float left)
        {
            ((RectTransform)transform).anchoredPosition = new Vector2(left, -10 - index * 173);
            ResetForDisplay();
        }

        /// <summary>按顺序复用格子，由父级 VerticalLayoutGroup 从顶部自动排布。</summary>
        public void PlaceInList(int siblingIndex)
        {
            transform.SetSiblingIndex(siblingIndex);
            ResetForDisplay();
        }

        /// <summary>清理上次绑定的按钮监听和临时状态，恢复默认展示区域。</summary>
        private void ResetForDisplay()
        {
            buy.onClick.RemoveAllListeners();
            auctionTimer.gameObject.SetActive(false);
            if (bidStatusBox != null) bidStatusBox.gameObject.SetActive(false);
            shownSeconds = -1;
            description.resizeTextForBestFit = true;
            description.rectTransform.sizeDelta = new Vector2(410, 65);
            answer.rectTransform.anchoredPosition = new Vector2(151, -79);
            answer.rectTransform.sizeDelta = new Vector2(410, 76);
            gameObject.SetActive(true);
        }

        /// <summary>卡片隐藏时清理竞价高亮补间与历史对比快照。</summary>
        private void OnDisable()
        {
            KillBidPulse();
            hasBidSnapshot = false;
        }

        /// <summary>销毁时释放关联补间。</summary>
        private void OnDestroy()
        {
            KillBidPulse();
        }

        /// <summary>一、二星共用 C 级绿，其余依次使用棋盘 B、A、S、Z 级边框色。</summary>
        private void SetIcon(int level, Effect effects)
        {
            int count = Mathf.Clamp(level, 1, 6);
            palette.GetBoardColors(Mathf.Max(1, count - 1), out var tint, out _);
            stars.text = new string('★', count);
            stars.color = ring.color = tint;
            icon.sprite = iconMap != null ? iconMap.GetIcon(effects) : null;
            icon.enabled = icon.sprite != null;
            icon.color = tint;
        }

        /// <summary>在阶段截止时禁用购买按钮。</summary>
        public void DisablePurchase() => buy.interactable = false;

        /// <summary>候选只显示规则、品级、价格和可操作状态。</summary>
        public void Offer(ClueSheet sheet, int index, bool canBuy, UnityAction purchase)
        {
            hasBidSnapshot = false;
            KillBidPulse();
            SetIcon(sheet.levels[index], sheet.effects[index]);
            description.text = sheet.descriptions[index];
            answer.gameObject.SetActive(false);
            bool owned = sheet.purchasedIndices.Contains(index);
            // 免费次数用完后，只给未购买的候选显示新价格。
            cost.SetActive(!owned);
            bool exhausted = sheet.purchasedIndices.Length >= sheet.purchaseLimit;
            price.text = sheet.price == 0 ? "免费" : sheet.price.ToString("N0");
            buy.gameObject.SetActive(true);
            buy.interactable = canBuy && !owned && !exhausted && sheet.balance >= sheet.price;
            actionLabel.text = owned ? "已购买" : exhausted ? "已达上限" :
                !canBuy ? "已结束" : sheet.balance < sheet.price ? "余额不足" : "购买";
            if (buy.interactable) buy.onClick.AddListener(purchase);
        }

        /// <summary>显示公开的规则说明和带框的领先者/当前价横栏，实际目标和统计答案仅在获拍后展示。</summary>
        public void ShowBid(RareOffer offer, int seat, string leaderName, bool locked, bool passed, long balance, UnityAction submit)
        {
            SetIcon(offer.level, offer.effects);
            bool closed = offer.state != AuctionLotState.Bidding;
            // 固定两行正文并为下方领先者与当前价横框留出清晰间距。
            description.resizeTextForBestFit = false;
            description.fontSize = 20;
            description.rectTransform.sizeDelta = new Vector2(305, 56);
            description.text = string.IsNullOrWhiteSpace(offer.description) ? TypeLabel(offer.effects) : offer.description;

            answer.gameObject.SetActive(false);
            bool bidChanged = hasBidSnapshot && offer.leader >= 0 &&
                (offer.leader != lastBidLeader || offer.current != lastBidPrice);
            UpdateBidStatusBox(offer, seat, leaderName, closed, bidChanged);
            hasBidSnapshot = true;
            lastBidLeader = offer.leader;
            lastBidPrice = offer.current;

            cost.SetActive(true);
            if (closed)
            {
                bool sold = offer.state == AuctionLotState.Sold;
                auctionTimer.gameObject.SetActive(true);
                auctionTimer.text = sold ? "已成交" : "已流拍";
                price.text = sold ? offer.current.ToString("N0") : "—";
                buy.gameObject.SetActive(true);
                buy.interactable = false;
                actionLabel.text = sold && offer.leader == seat ? "已获拍" : "已结束";
                return;
            }
            price.text = (offer.leader == seat ? offer.current : offer.next).ToString("N0");
            buy.gameObject.SetActive(true);
            buy.interactable = !locked && !passed && balance >= offer.next;
            actionLabel.text = passed ? "已放弃" : offer.leader == seat ? "领先中" : locked ? "已锁定" :
                balance < offer.next ? "余额不足" : offer.leader < 0 ? "出价" : "加价";
            if (buy.interactable) buy.onClick.AddListener(submit);
        }

        /// <summary>更新领先者身份徽标、昵称与当前价内框的配色与内容，报价变动时播放轻量强调动效。</summary>
        private void UpdateBidStatusBox(RareOffer offer, int seat, string leaderName, bool closed, bool pulse)
        {
            EnsureBidStatusBox();
            bidStatusBox.gameObject.SetActive(true);

            bool hasLeader = offer.leader >= 0;
            bool isLocal = hasLeader && offer.leader == seat;
            bool sold = closed && offer.state == AuctionLotState.Sold && hasLeader;

            Color borderColor;
            Color surfaceColor;
            Color badgeColor;
            Color badgeTextColor;
            Color nameColor;
            string badgeText;

            if (!hasLeader)
            {
                borderColor = EmptyBidBorder;
                surfaceColor = EmptyBidSurface;
                badgeColor = EmptyBidBadge;
                badgeTextColor = new Color(0.76f, 0.73f, 0.69f, 1f);
                nameColor = EmptyBidText;
                badgeText = closed ? "已流拍" : "待出价";
            }
            else if (sold)
            {
                borderColor = isLocal ? LocalWonBorder : OpponentWonBorder;
                surfaceColor = isLocal ? LocalWonSurface : OpponentWonSurface;
                badgeColor = isLocal ? LocalWonBorder : OpponentWonBadge;
                badgeTextColor = isLocal ? DarkInk : new Color(0.92f, 0.90f, 0.86f, 1f);
                nameColor = isLocal ? LocalWonText : new Color(0.90f, 0.88f, 0.85f, 1f);
                badgeText = isLocal ? "你获拍" : "已获拍";
            }
            else if (isLocal)
            {
                borderColor = LocalLeadBorder;
                surfaceColor = LocalLeadSurface;
                badgeColor = LocalLeadBorder;
                badgeTextColor = DarkInk;
                nameColor = LocalLeadText;
                badgeText = "你领先";
            }
            else
            {
                borderColor = OpponentLeadBorder;
                surfaceColor = OpponentLeadSurface;
                badgeColor = OpponentLeadBorder;
                badgeTextColor = DarkInk;
                nameColor = OpponentLeadText;
                badgeText = "领先中";
            }

            bidBorderImage.color = borderColor;
            bidSurfaceImage.color = surfaceColor;
            bidAccentBar.color = borderColor;
            bidBadgeBackground.color = badgeColor;
            bidBadgeLabel.color = badgeTextColor;
            bidBadgeLabel.text = badgeText;

            bidderNameLabel.color = nameColor;
            bidderNameLabel.rectTransform.sizeDelta = new Vector2(hasLeader ? 162f : 316f, 0f);
            bidderNameLabel.text = hasLeader
                ? (string.IsNullOrWhiteSpace(leaderName) ? (isLocal ? "你" : "竞拍者") : leaderName)
                : (closed ? "无人出价，本条线索流拍" : "暂无出价");

            bidPriceBox.gameObject.SetActive(hasLeader);
            if (hasLeader)
            {
                Color priceBorderColor = borderColor;
                priceBorderColor.a = 0.75f;
                bidPriceBorder.color = priceBorderColor;
                bidPriceCaption.text = sold ? "成交" : "当前";
                bidPriceValue.text = offer.current.ToString("N0");
                bidPriceValue.color = isLocal && !sold ? LocalLeadBorder : PriceGoldColor;
            }

            if (pulse && Application.isPlaying)
                PlayBidPulse(borderColor);
        }

        /// <summary>按需在卡片中间区域构建带边框的领先者与当前价横栏，复用卡片原有圆角贴图与字体。</summary>
        private void EnsureBidStatusBox()
        {
            if (bidStatusBox != null) return;

            Transform parent = answer.transform.parent;
            Image styleSource = cost != null ? cost.GetComponent<Image>() : null;
            Sprite frameSprite = styleSource != null ? styleSource.sprite : null;
            float ppu = styleSource != null ? styleSource.pixelsPerUnitMultiplier : 1.4f;
            Font uiFont = answer.font;
            int layer = gameObject.layer;

            var rootGo = new GameObject("BidStatusBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            rootGo.layer = layer;
            bidStatusBox = (RectTransform)rootGo.transform;
            bidStatusBox.SetParent(parent, false);
            // 与下方 Cost 左边缘（151）和按钮右边缘（563）对齐，使用中心轴心方便脉冲微缩放。
            bidStatusBox.anchorMin = new Vector2(0f, 1f);
            bidStatusBox.anchorMax = new Vector2(0f, 1f);
            bidStatusBox.pivot = new Vector2(0.5f, 0.5f);
            bidStatusBox.anchoredPosition = new Vector2(357f, -86f);
            bidStatusBox.sizeDelta = new Vector2(412f, 34f);

            bidBorderImage = rootGo.GetComponent<Image>();
            ApplyFrameImage(bidBorderImage, frameSprite, ppu);

            var surfaceGo = new GameObject("Surface", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            surfaceGo.layer = layer;
            var surfaceRect = (RectTransform)surfaceGo.transform;
            surfaceRect.SetParent(bidStatusBox, false);
            surfaceRect.anchorMin = Vector2.zero;
            surfaceRect.anchorMax = Vector2.one;
            surfaceRect.pivot = new Vector2(0.5f, 0.5f);
            surfaceRect.anchoredPosition = Vector2.zero;
            surfaceRect.sizeDelta = new Vector2(-3f, -3f);
            bidSurfaceImage = surfaceGo.GetComponent<Image>();
            ApplyFrameImage(bidSurfaceImage, frameSprite, ppu);

            var accentGo = new GameObject("AccentBar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            accentGo.layer = layer;
            var accentRect = (RectTransform)accentGo.transform;
            accentRect.SetParent(surfaceRect, false);
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.anchoredPosition = new Vector2(1f, 0f);
            accentRect.sizeDelta = new Vector2(4f, -4f);
            bidAccentBar = accentGo.GetComponent<Image>();
            bidAccentBar.raycastTarget = false;

            var badgeGo = new GameObject("StatusBadge", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            badgeGo.layer = layer;
            var badgeRect = (RectTransform)badgeGo.transform;
            badgeRect.SetParent(surfaceRect, false);
            badgeRect.anchorMin = new Vector2(0f, 0.5f);
            badgeRect.anchorMax = new Vector2(0f, 0.5f);
            badgeRect.pivot = new Vector2(0f, 0.5f);
            badgeRect.anchoredPosition = new Vector2(10f, 0f);
            badgeRect.sizeDelta = new Vector2(66f, 22f);
            bidBadgeBackground = badgeGo.GetComponent<Image>();
            ApplyFrameImage(bidBadgeBackground, frameSprite, ppu);

            bidBadgeLabel = CreateUiText("Label", badgeRect, uiFont, 13, 10, 13, TextAnchor.MiddleCenter);
            bidBadgeLabel.rectTransform.anchorMin = Vector2.zero;
            bidBadgeLabel.rectTransform.anchorMax = Vector2.one;
            bidBadgeLabel.rectTransform.sizeDelta = new Vector2(-4f, 0f);

            bidderNameLabel = CreateUiText("BidderName", surfaceRect, uiFont, 18, 12, 18, TextAnchor.MiddleLeft);
            bidderNameLabel.rectTransform.anchorMin = new Vector2(0f, 0f);
            bidderNameLabel.rectTransform.anchorMax = new Vector2(0f, 1f);
            bidderNameLabel.rectTransform.pivot = new Vector2(0f, 0.5f);
            bidderNameLabel.rectTransform.anchoredPosition = new Vector2(83f, 0f);
            bidderNameLabel.rectTransform.sizeDelta = new Vector2(162f, 0f);
            bidderNameLabel.horizontalOverflow = HorizontalWrapMode.Wrap;
            bidderNameLabel.verticalOverflow = VerticalWrapMode.Truncate;

            var priceGo = new GameObject("PriceBox", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            priceGo.layer = layer;
            bidPriceBox = (RectTransform)priceGo.transform;
            bidPriceBox.SetParent(surfaceRect, false);
            bidPriceBox.anchorMin = new Vector2(1f, 0.5f);
            bidPriceBox.anchorMax = new Vector2(1f, 0.5f);
            bidPriceBox.pivot = new Vector2(1f, 0.5f);
            bidPriceBox.anchoredPosition = new Vector2(-6f, 0f);
            bidPriceBox.sizeDelta = new Vector2(152f, 24f);
            bidPriceBorder = priceGo.GetComponent<Image>();
            ApplyFrameImage(bidPriceBorder, frameSprite, ppu);

            var priceInnerGo = new GameObject("Inner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            priceInnerGo.layer = layer;
            var priceInnerRect = (RectTransform)priceInnerGo.transform;
            priceInnerRect.SetParent(bidPriceBox, false);
            priceInnerRect.anchorMin = Vector2.zero;
            priceInnerRect.anchorMax = Vector2.one;
            priceInnerRect.pivot = new Vector2(0.5f, 0.5f);
            priceInnerRect.anchoredPosition = Vector2.zero;
            priceInnerRect.sizeDelta = new Vector2(-2f, -2f);
            var priceInnerImage = priceInnerGo.GetComponent<Image>();
            ApplyFrameImage(priceInnerImage, frameSprite, ppu);
            priceInnerImage.color = PriceBoxSurface;

            bidPriceCaption = CreateUiText("Caption", priceInnerRect, uiFont, 12, 10, 12, TextAnchor.MiddleLeft);
            bidPriceCaption.fontStyle = FontStyle.Normal;
            bidPriceCaption.color = PriceCaptionColor;
            bidPriceCaption.rectTransform.anchorMin = new Vector2(0f, 0f);
            bidPriceCaption.rectTransform.anchorMax = new Vector2(0f, 1f);
            bidPriceCaption.rectTransform.pivot = new Vector2(0f, 0.5f);
            bidPriceCaption.rectTransform.anchoredPosition = new Vector2(8f, 0f);
            bidPriceCaption.rectTransform.sizeDelta = new Vector2(36f, 0f);

            bidPriceValue = CreateUiText("Value", priceInnerRect, uiFont, 18, 12, 18, TextAnchor.MiddleRight);
            bidPriceValue.color = PriceGoldColor;
            bidPriceValue.rectTransform.anchorMin = new Vector2(0f, 0f);
            bidPriceValue.rectTransform.anchorMax = new Vector2(1f, 1f);
            bidPriceValue.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            bidPriceValue.rectTransform.offsetMin = new Vector2(44f, 0f);
            bidPriceValue.rectTransform.offsetMax = new Vector2(-8f, 0f);
        }

        /// <summary>在最新报价到达时为横栏播放一次利落的亮边与微缩放脉冲，提示当前领先者或价格变化。</summary>
        private void PlayBidPulse(Color targetBorderColor)
        {
            KillBidPulse();
            bidStatusBox.localScale = Vector3.one;
            Color flashColor = Color.Lerp(targetBorderColor, Color.white, 0.65f);
            bidBorderImage.color = flashColor;

            bidPulseSequence = DOTween.Sequence().SetUpdate(true);
            bidPulseSequence.Append(bidStatusBox.DOScale(new Vector3(1.025f, 1.06f, 1f), 0.09f).SetEase(Ease.OutQuad));
            bidPulseSequence.Append(bidStatusBox.DOScale(Vector3.one, 0.2f).SetEase(Ease.OutCubic));
            bidPulseSequence.Join(bidBorderImage.DOColor(targetBorderColor, 0.24f).SetEase(Ease.OutQuad));
        }

        /// <summary>终止报价脉冲补间并恢复横栏默认缩放。</summary>
        private void KillBidPulse()
        {
            bidPulseSequence?.Kill();
            bidPulseSequence = null;
            if (bidStatusBox != null)
                bidStatusBox.localScale = Vector3.one;
        }

        /// <summary>配置圆角切片边框图并禁用射线拦截。</summary>
        private static void ApplyFrameImage(Image image, Sprite sprite, float pixelsPerUnitMultiplier)
        {
            image.sprite = sprite;
            image.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            image.pixelsPerUnitMultiplier = pixelsPerUnitMultiplier;
            image.raycastTarget = false;
        }

        /// <summary>创建与卡片风格一致的非射线自适应文本节点。</summary>
        private Text CreateUiText(string objectName, RectTransform parent, Font font, int fontSize, int minSize, int maxSize, TextAnchor alignment)
        {
            var go = new GameObject(objectName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            go.layer = gameObject.layer;
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchoredPosition = Vector2.zero;
            rect.localScale = Vector3.one;

            var label = go.GetComponent<Text>();
            label.font = font;
            label.fontSize = fontSize;
            label.fontStyle = FontStyle.Bold;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = minSize;
            label.resizeTextMaxSize = maxSize;
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }

        /// <summary>本地只控制数字和到期禁用，最终结果等待服务端快照。</summary>
        public void RefreshTimer(RareOffer offer, double now)
        {
            if (offer.state != AuctionLotState.Bidding) return;
            double left = offer.deadline - now;
            if (left > offer.extensionSeconds) return;
            int seconds = (int)System.Math.Ceiling(System.Math.Max(0, left));
            if (shownSeconds == seconds) return;
            shownSeconds = seconds;
            auctionTimer.gameObject.SetActive(true);
            auctionTimer.text = $"{seconds} 秒";
            if (seconds > 0) return;
            buy.interactable = false;
            actionLabel.text = "结拍中";
        }

        /// <summary>目录没有填写作用描述时回退到效果名称。</summary>
        private static string TypeLabel(Effect effects)
        {
            if (effects.HasFlag(Effect.FullInformation)) return "完整信息";
            var names = new List<string>();
            if (effects.HasFlag(Effect.Outline)) names.Add("轮廓");
            if (effects.HasFlag(Effect.Quality)) names.Add("品质");
            if (effects.HasFlag(Effect.Category)) names.Add("品类");
            if (effects.HasFlag(Effect.Identity)) names.Add("身份");
            if (effects.HasFlag(Effect.Value)) names.Add("单件价值");
            if (effects.HasFlag(Effect.OccupiedCells)) names.Add("单件占格");
            if (effects.HasFlag(Effect.ItemCount)) names.Add("藏品件数");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) names.Add("总占格数");
            if (effects.HasFlag(Effect.TotalValue)) names.Add("总价值");
            if (effects.HasFlag(Effect.AverageValue)) names.Add("平均价值");
            if (effects.HasFlag(Effect.HighestQuality)) names.Add("最高品质");
            return string.Join(" · ", names);
        }

        /// <summary>显示已获得的线索，统计值使用发放时的结果，逐件信息从本地可见视图读取。</summary>
        public void Reveal(ClueEntry entry, BoardView view)
        {
            hasBidSnapshot = false;
            KillBidPulse();
            var rule = JsonUtility.FromJson<AuctionClueCatalog.Entry>(entry.RuleJson);
            SetIcon(rule.Level, rule.RevealEffects);
            cost.SetActive(false);
            buy.gameObject.SetActive(false);
            answer.gameObject.SetActive(true);
            string source = entry.AuctionPrice > 0 ? $"珍贵线索 {entry.AuctionPrice:N0}" : entry.Audience == BoardDisclosure.Public ? "公共线索" : "个人线索";
            if (rule.Level == 0 && rule.Channels == AuctionClueChannel.None)
            {
                source = "技能";
                stars.text = "技能";
                palette.GetBoardColors(null, out var tint, out _);
                stars.color = ring.color = icon.color = tint;
            }
            description.text = source + "  ·  " + rule.Text;
            answer.text = FormatResult(entry.Result, view);
        }

        /// <summary>按本条线索的效果掩码组织答案，不混入后来取得的其他字段。</summary>
        private static string FormatResult(ClueResult result, BoardView view)
        {
            var effects = result.Effects;
            var parts = new List<string>();
            if (effects.HasFlag(Effect.ItemCount)) parts.Add($"{result.Count} 件");
            if (effects.HasFlag(Effect.TotalOccupiedCells)) parts.Add($"{result.CellSum} 格");
            if (effects.HasFlag(Effect.TotalValue)) parts.Add($"{result.ValueSum:N0}");
            if (effects.HasFlag(Effect.AverageValue) && result.Count > 0)
                parts.Add($"{(double)result.ValueSum / result.Count:#,0.##}");
            if (effects.HasFlag(Effect.HighestQuality)) parts.Add($"{(AuctionClueQuality)result.HighestQuality} 级");
            if (effects.HasFlag(Effect.Outline)) parts.Add($"棋盘已标出 {result.ItemIds.Count} 件藏品");
            else if (result.ItemIds.Count > 0)
            {
                var items = view.GetVisibleItems().ToDictionary(item => item.InstanceId);
                var details = new List<string>();
                foreach (int id in result.ItemIds)
                {
                    if (!items.TryGetValue(id, out var item)) continue;
                    var labels = new List<string>();
                    if (effects.HasFlag(Effect.Identity)) labels.Add(item.Name);
                    if (effects.HasFlag(Effect.Quality)) labels.Add($"{(AuctionClueQuality)item.Quality.Value}级");
                    if (effects.HasFlag(Effect.Category)) labels.Add(item.CategoryName);
                    if (effects.HasFlag(Effect.Value)) labels.Add($"{item.Value:N0}");
                    if (effects.HasFlag(Effect.OccupiedCells)) labels.Add($"{item.OccupiedCells} 格");
                    details.Add(string.Join(" ", labels));
                }
                parts.AddRange(details.GroupBy(x => x).Select(g => g.Count() == 1 ? g.Key : $"{g.Key} ×{g.Count()}"));
            }
            return string.Join("  /  ", parts);
        }
    }
}
