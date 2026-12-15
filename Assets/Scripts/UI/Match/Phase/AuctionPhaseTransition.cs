using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>
    /// 复用阶段过渡条的三个节点，按服务端过渡时间轴确定性采样播报条展开、
    /// 连线进度条填充、彗星前端光斑、目标节点点亮冲击环与退场动画。
    /// </summary>
    [System.Serializable]
    public sealed class AuctionPhaseTransition
    {
        [Header("主舞台与边框")]
        [SerializeField] private Image backdrop;
        [SerializeField] private RectTransform strip;
        [SerializeField] private RectTransform upperEdge;
        [SerializeField] private RectTransform lowerEdge;

        [Header("标题与副标题")]
        [SerializeField] private Text title;
        [SerializeField] private Text subtitle;
        [SerializeField] private RectTransform titleLeftAccent;
        [SerializeField] private RectTransform titleRightAccent;

        [Header("连线进度条")]
        [SerializeField] private RectTransform connectionFill;
        [SerializeField] private RectTransform connectionGlow;
        [SerializeField] private RectTransform connectionSpark;
        [SerializeField] private Image connectionSparkImage;

        [Header("阶段节点（左中右三枚）")]
        [SerializeField] private Image[] nodes;
        [SerializeField] private Image[] nodeIcons;
        [SerializeField] private Image[] nodeAuras;
        [SerializeField] private Image[] nodePulses;
        [SerializeField] private Text[] labels;
        [SerializeField] private Button previewContinue;

        private const float FinalNodeHalfSpan = 190f;
        private static readonly string[] FinalLabels = { "线索收集", "", "最终拍卖" };

        private static readonly Color GoldHighlight = new(0.980f, 0.780f, 0.294f, 1f);
        private static readonly Color FlashCore = new(1.000f, 0.955f, 0.780f, 1f);
        private static readonly Color CompletedRing = new(0.765f, 0.600f, 0.245f, 1f);
        private static readonly Color MutedRing = new(0.320f, 0.298f, 0.268f, 1f);
        private static readonly Color CompletedText = new(0.840f, 0.805f, 0.735f, 1f);
        private static readonly Color MutedText = new(0.540f, 0.515f, 0.475f, 1f);
        private static readonly Color ActiveIconTint = Color.white;
        private static readonly Color CompletedIconTint = new(0.860f, 0.825f, 0.755f, 0.92f);
        private static readonly Color MutedIconTint = new(0.470f, 0.445f, 0.415f, 0.78f);

        private CanvasGroup stripGroup;
        private RectTransform connectionTrack;
        private float connectionTrackWidth;
        private Vector2 stripOrigin;
        private Vector2 titleOrigin;
        private Vector2 subtitleOrigin;
        private Vector2[] nodeOrigins;
        private Vector2[] auraOrigins;
        private Vector2[] pulseOrigins;
        private Vector2[] labelOrigins;
        private Vector2[] activeLabelOrigins;
        private float backdropMaxAlpha;
        private Color highlightColor;
        private string[] clueLabels;
        private bool initialized;

        // 当前过渡快照派生出的起止节点与连线填充区间
        private int fromIndex;
        private int targetIndex;
        private float startFill;
        private float targetFill;
        private bool isRoundReset;
        private bool isFinalStage;

        /// <summary>记录场景初始布局、配色与默认节点文案，并在联机模式下隐藏演示用继续按钮。</summary>
        public void Initialize(GameObject overlay)
        {
            if (initialized)
                return;

            stripGroup = strip.GetComponent<CanvasGroup>();
            if (stripGroup == null)
                stripGroup = strip.gameObject.AddComponent<CanvasGroup>();

            connectionTrack = connectionFill != null ? connectionFill.parent as RectTransform : null;
            connectionTrackWidth = connectionTrack != null ? connectionTrack.sizeDelta.x : 532f;

            stripOrigin = strip.anchoredPosition;
            titleOrigin = title.rectTransform.anchoredPosition;
            subtitleOrigin = subtitle.rectTransform.anchoredPosition;
            backdropMaxAlpha = backdrop != null ? Mathf.Clamp(backdrop.color.a, 0.55f, 0.85f) : 0.74f;
            highlightColor = nodes != null && nodes.Length > 0 && nodes[0] != null ? nodes[0].color : GoldHighlight;

            nodeOrigins = CapturePositions(nodes);
            auraOrigins = CapturePositions(nodeAuras);
            pulseOrigins = CapturePositions(nodePulses);

            labelOrigins = new Vector2[labels.Length];
            activeLabelOrigins = new Vector2[labels.Length];
            clueLabels = new string[labels.Length];
            for (int i = 0; i < labels.Length; i++)
            {
                labelOrigins[i] = labels[i].rectTransform.anchoredPosition;
                activeLabelOrigins[i] = labelOrigins[i];
                clueLabels[i] = labels[i].text;
            }

            if (previewContinue != null)
                previewContinue.gameObject.SetActive(false);

            initialized = true;
        }

        /// <summary>根据即将进入的阶段配置文案、节点数量（线索回合三点、最终拍卖两点）以及连线起止填充比例。</summary>
        public void Show(AuctionProgress progress)
        {
            isFinalStage = progress.NextPhase == AuctionPhase.FinalAuction;

            switch (progress.NextPhase)
            {
                case AuctionPhase.PersonalClue:
                    // 进入新一轮线索收集：连线从末端快速回扫归零并点亮首节点
                    fromIndex = 2;
                    targetIndex = 0;
                    startFill = 1f;
                    targetFill = 0f;
                    isRoundReset = true;
                    title.text = $"第 {progress.Round} / {AuctionFlow.MaxRounds} 回合";
                    subtitle.text = "新回合开启  ·  个人线索购买";
                    break;
                case AuctionPhase.ClueReview:
                    fromIndex = 0;
                    targetIndex = 1;
                    startFill = 0f;
                    targetFill = 0.5f;
                    isRoundReset = false;
                    title.text = $"第 {progress.Round} / {AuctionFlow.MaxRounds} 回合";
                    subtitle.text = "即将发放  ·  公共线索";
                    break;
                case AuctionPhase.RareClueAuction:
                    fromIndex = 1;
                    targetIndex = 2;
                    startFill = 0.5f;
                    targetFill = 1f;
                    isRoundReset = false;
                    title.text = $"第 {progress.Round} / {AuctionFlow.MaxRounds} 回合";
                    subtitle.text = "即将进入  ·  珍贵线索拍卖";
                    break;
                default:
                    // 进入最终拍卖时仅保留左右两点（线索收集 → 最终拍卖），连线一次填满全程。
                    fromIndex = 0;
                    targetIndex = nodes != null && nodes.Length > 0 ? nodes.Length - 1 : 2;
                    startFill = 0f;
                    targetFill = 1f;
                    isRoundReset = false;
                    title.text = "线索收集完成";
                    subtitle.text = "即将开启  ·  最终拍卖";
                    break;
            }

            ApplyNodeLayout(isFinalStage);
        }

        /// <summary>按三点或两点模式切换节点显隐、对称间距、连线长度与标签文案。</summary>
        private void ApplyNodeLayout(bool twoNodeMode)
        {
            bool hideMiddle = twoNodeMode && nodes != null && nodes.Length == 3;

            if (connectionTrack != null)
            {
                float targetWidth = hideMiddle ? FinalNodeHalfSpan * 2f : connectionTrackWidth;
                connectionTrack.sizeDelta = new Vector2(targetWidth, connectionTrack.sizeDelta.y);
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                bool visible = !hideMiddle || i != 1;
                SetSlotActive(i, visible);

                if (!initialized) continue;
                float? overrideX = hideMiddle
                    ? (i == 0 ? -FinalNodeHalfSpan : i == 2 ? FinalNodeHalfSpan : (float?)null)
                    : null;

                ApplySlotPosition(nodes, nodeOrigins, i, overrideX);
                ApplySlotPosition(nodeAuras, auraOrigins, i, overrideX);
                ApplySlotPosition(nodePulses, pulseOrigins, i, overrideX);

                if (i < labels.Length && labels[i] != null)
                {
                    Vector2 pos = labelOrigins[i];
                    if (overrideX.HasValue) pos.x = overrideX.Value;
                    activeLabelOrigins[i] = pos;
                    labels[i].rectTransform.anchoredPosition = pos;
                    labels[i].text = twoNodeMode ? FinalLabels[i] : clueLabels[i];
                }
            }
        }

        /// <summary>同步切换单个节点及其光晕、冲击环和下方文案的显隐状态。</summary>
        private void SetSlotActive(int index, bool active)
        {
            if (nodes != null && index < nodes.Length && nodes[index] != null)
                nodes[index].gameObject.SetActive(active);
            if (nodeAuras != null && index < nodeAuras.Length && nodeAuras[index] != null)
                nodeAuras[index].gameObject.SetActive(active);
            if (nodePulses != null && index < nodePulses.Length && nodePulses[index] != null)
                nodePulses[index].gameObject.SetActive(active);
            if (labels != null && index < labels.Length && labels[index] != null)
                labels[index].gameObject.SetActive(active);
        }

        /// <summary>记录一组图像组件的初始锚点坐标，便于在两点与三点模式间无损还原。</summary>
        private static Vector2[] CapturePositions(Image[] graphics)
        {
            if (graphics == null) return System.Array.Empty<Vector2>();
            var positions = new Vector2[graphics.Length];
            for (int i = 0; i < graphics.Length; i++)
                if (graphics[i] != null) positions[i] = graphics[i].rectTransform.anchoredPosition;
            return positions;
        }

        /// <summary>按原始坐标或两点对称横坐标更新单个槽位的锚点位置。</summary>
        private static void ApplySlotPosition(Image[] graphics, Vector2[] origins, int index, float? overrideX)
        {
            if (graphics == null || origins == null || index >= graphics.Length || index >= origins.Length || graphics[index] == null)
                return;
            Vector2 pos = origins[index];
            if (overrideX.HasValue) pos.x = overrideX.Value;
            graphics[index].rectTransform.anchoredPosition = pos;
        }

        /// <summary>按服务端剩余时间确定性采样整段过渡动画，断线重连或补同步时可直接定位到对应帧。</summary>
        public void Render(AuctionProgress progress, double now)
        {
            if (!initialized)
                return;

            float duration = Mathf.Max(0.1f, progress.TransitionDuration);
            float remaining = (float)(progress.Deadline - now);
            float u = Mathf.Clamp01(1f - remaining / duration);

            // 1. 入场与退场时间包络
            float enter = EaseOutCubic(Remap01(u, 0.00f, 0.18f));
            float enterSoft = EaseOutQuart(Remap01(u, 0.00f, 0.22f));
            float exit = EaseInCubic(Remap01(u, 0.84f, 1.00f));

            // 2. 全屏暗角遮罩平滑淡入淡出
            if (backdrop != null)
            {
                float bgEnter = SmoothStep01(Remap01(u, 0.00f, 0.16f));
                float bgExit = SmoothStep01(Remap01(u, 0.85f, 1.00f));
                Color bgColor = backdrop.color;
                bgColor.a = backdropMaxAlpha * bgEnter * (1f - bgExit);
                backdrop.color = bgColor;
            }

            // 3. 播报条快门式纵向展开与轻幅位移
            stripGroup.alpha = enter * (1f - exit);
            float stripScaleY = Mathf.Lerp(0.14f, 1f, enterSoft) * Mathf.Lerp(1f, 0.86f, exit);
            strip.localScale = new Vector3(1f, stripScaleY, 1f);
            strip.anchoredPosition = stripOrigin + Vector2.up * (-10f * (1f - enterSoft) + 14f * exit);

            // 4. 上下金色边轨由中央向两侧展开并随退场收拢
            float railScaleX = EaseOutExpo(Remap01(u, 0.03f, 0.24f)) * (1f - 0.55f * EaseInCubic(Remap01(u, 0.82f, 0.98f)));
            if (upperEdge != null) upperEdge.localScale = new Vector3(railScaleX, 1f, 1f);
            if (lowerEdge != null) lowerEdge.localScale = new Vector3(railScaleX, 1f, 1f);

            // 5. 连线进度条填充与前端彗星光斑
            float fillStartU = isRoundReset ? 0.16f : 0.20f;
            float fillEndU = isRoundReset ? 0.52f : 0.58f;
            float fillRaw = Remap01(u, fillStartU, fillEndU);
            float fillT = EaseInOutCubic(fillRaw);
            float currentFill = Mathf.Lerp(startFill, targetFill, fillT);

            if (connectionFill != null)
            {
                connectionFill.anchorMin = Vector2.zero;
                connectionFill.anchorMax = new Vector2(currentFill, 1f);
                connectionFill.offsetMin = Vector2.zero;
                connectionFill.offsetMax = Vector2.zero;
            }

            if (connectionGlow != null)
            {
                connectionGlow.anchorMin = new Vector2(0f, 0.5f);
                connectionGlow.anchorMax = new Vector2(currentFill, 0.5f);
                connectionGlow.offsetMin = new Vector2(0f, connectionGlow.offsetMin.y);
                connectionGlow.offsetMax = new Vector2(0f, connectionGlow.offsetMax.y);
            }

            if (connectionSpark != null && connectionSparkImage != null)
            {
                connectionSpark.anchorMin = new Vector2(currentFill, 0.5f);
                connectionSpark.anchorMax = new Vector2(currentFill, 0.5f);
                connectionSpark.anchoredPosition = Vector2.zero;

                float sparkEnv = Mathf.Sin(Mathf.PI * Remap01(u, fillStartU - 0.02f, fillEndU + 0.09f));
                float sparkScale = Mathf.Lerp(0.55f, isFinalStage ? 1.35f : 1.15f, sparkEnv);
                connectionSpark.localScale = Vector3.one * sparkScale;

                Color sparkCol = connectionSparkImage.color;
                sparkCol.a = sparkEnv * (isFinalStage ? 1.0f : 0.90f);
                connectionSparkImage.color = sparkCol;
            }

            // 6. 目标节点到达瞬间点亮：弹性放大 + 闪白高光 + 扩散冲击光环 + 柔和呼吸光晕
            float igniteU = fillEndU - 0.03f;
            float arriveT = Remap01(u, igniteU, igniteU + 0.24f);
            float colorBlend = EaseOutCubic(Remap01(u, igniteU, igniteU + 0.14f));
            float impactFlash = Mathf.Sin(Mathf.PI * Remap01(u, igniteU, igniteU + 0.17f));
            float pulseT = Remap01(u, igniteU, igniteU + 0.32f);
            float breathe = 0.86f + 0.14f * Mathf.Sin(u * Mathf.PI * 5f);

            for (int i = 0; i < nodes.Length; i++)
            {
                if (isFinalStage && nodes.Length == 3 && i == 1)
                    continue;

                int visualOrder = isFinalStage && nodes.Length == 3 && i == 2 ? 1 : i;
                float nodeStagger = EaseOutCubic(Remap01(u, 0.04f + visualOrder * 0.03f, 0.20f + visualOrder * 0.03f));
                bool isTarget = i == targetIndex;
                bool isFrom = i == fromIndex;
                bool isAlreadyCompleted = !isRoundReset && i < targetIndex && !isFrom;

                Color ringColor;
                Color labelColor;
                Color iconColor;
                float nodeScale;
                float iconScale = 1f;
                float auraAlpha;
                float labelLift = 0f;

                if (isTarget)
                {
                    Color baseRing = Color.Lerp(MutedRing, highlightColor, colorBlend);
                    ringColor = Color.Lerp(baseRing, FlashCore, impactFlash * 0.72f);
                    labelColor = Color.Lerp(MutedText, highlightColor, colorBlend);
                    iconColor = Color.Lerp(MutedIconTint, ActiveIconTint, colorBlend);

                    float popScale = arriveT > 0f
                        ? Mathf.Lerp(0.95f, 1.08f, EaseOutBack(arriveT, 2.35f))
                        : 0.95f;
                    nodeScale = Mathf.Lerp(0.82f, popScale, nodeStagger);
                    iconScale = arriveT > 0f ? 1f + 0.10f * Mathf.Sin(Mathf.PI * arriveT) : 1f;
                    auraAlpha = colorBlend * (isFinalStage ? 0.72f : 0.56f) * breathe;
                    labelLift = 5f * Mathf.Sin(Mathf.PI * arriveT);
                }
                else if (isRoundReset)
                {
                    // 跨回合复位时，节点随回扫光斑自右向左依次熄灭，最终汇聚点亮首节点
                    float nodeFillPos = nodes.Length > 1 ? (float)i / (nodes.Length - 1) : 0f;
                    float sweepPast = Remap01(nodeFillPos - currentFill, -0.04f, 0.22f);
                    Color startRing = isFrom ? highlightColor : CompletedRing;
                    Color startText = isFrom ? highlightColor : CompletedText;
                    Color startIcon = isFrom ? ActiveIconTint : CompletedIconTint;

                    ringColor = Color.Lerp(startRing, MutedRing, sweepPast);
                    labelColor = Color.Lerp(startText, MutedText, sweepPast);
                    iconColor = Color.Lerp(startIcon, MutedIconTint, sweepPast);
                    nodeScale = Mathf.Lerp(0.84f, Mathf.Lerp(isFrom ? 1.03f : 0.97f, 0.94f, sweepPast), nodeStagger);
                    auraAlpha = Mathf.Lerp(isFrom ? 0.40f : 0.14f, 0f, sweepPast);
                }
                else if (isFrom)
                {
                    // 上一阶段节点随连线离开平滑过渡为已完成态
                    float coolT = EaseInOutQuad(fillRaw);
                    ringColor = Color.Lerp(highlightColor, CompletedRing, coolT);
                    labelColor = Color.Lerp(highlightColor, CompletedText, coolT);
                    iconColor = Color.Lerp(ActiveIconTint, CompletedIconTint, coolT);
                    nodeScale = Mathf.Lerp(0.84f, Mathf.Lerp(1.04f, 0.97f, coolT), nodeStagger);
                    auraAlpha = Mathf.Lerp(0.42f, 0.14f, coolT);
                }
                else if (isAlreadyCompleted)
                {
                    ringColor = CompletedRing;
                    labelColor = CompletedText;
                    iconColor = CompletedIconTint;
                    nodeScale = Mathf.Lerp(0.84f, 0.97f, nodeStagger);
                    auraAlpha = 0.14f;
                }
                else
                {
                    ringColor = MutedRing;
                    labelColor = MutedText;
                    iconColor = MutedIconTint;
                    nodeScale = Mathf.Lerp(0.84f, 0.94f, nodeStagger);
                    auraAlpha = 0f;
                }

                nodes[i].color = ringColor;
                nodes[i].rectTransform.localScale = Vector3.one * nodeScale;

                if (nodeIcons != null && i < nodeIcons.Length && nodeIcons[i] != null)
                {
                    nodeIcons[i].color = iconColor;
                    nodeIcons[i].rectTransform.localScale = Vector3.one * iconScale;
                }

                if (nodeAuras != null && i < nodeAuras.Length && nodeAuras[i] != null)
                {
                    Color auraCol = nodeAuras[i].color;
                    auraCol.a = auraAlpha;
                    nodeAuras[i].color = auraCol;
                }

                if (nodePulses != null && i < nodePulses.Length && nodePulses[i] != null)
                {
                    if (isTarget && pulseT > 0f && pulseT < 1f)
                    {
                        float maxRingScale = isFinalStage ? 2.08f : 1.88f;
                        float ringScale = Mathf.Lerp(0.98f, maxRingScale, EaseOutCubic(pulseT));
                        nodePulses[i].rectTransform.localScale = Vector3.one * ringScale;

                        Color pulseCol = nodePulses[i].color;
                        pulseCol.a = 0.92f * (1f - EaseOutQuad(pulseT));
                        nodePulses[i].color = pulseCol;
                    }
                    else
                    {
                        Color pulseCol = nodePulses[i].color;
                        pulseCol.a = 0f;
                        nodePulses[i].color = pulseCol;
                    }
                }

                labels[i].color = labelColor;
                labels[i].rectTransform.anchoredPosition = activeLabelOrigins[i] + Vector2.up * labelLift;
            }

            // 7. 标题、侧翼金线与副标题同步律动
            float titleEnter = EaseOutCubic(Remap01(u, 0.05f, 0.22f));
            title.rectTransform.anchoredPosition = titleOrigin + Vector2.up * (8f * (1f - titleEnter));
            float titlePunch = isRoundReset ? 1f + 0.07f * Mathf.Sin(Mathf.PI * arriveT) : 1f;
            title.rectTransform.localScale = Vector3.one * titlePunch;

            float accentScale = EaseOutExpo(Remap01(u, 0.08f, 0.28f)) * (1f - 0.5f * exit);
            if (titleLeftAccent != null) titleLeftAccent.localScale = new Vector3(accentScale, 1f, 1f);
            if (titleRightAccent != null) titleRightAccent.localScale = new Vector3(accentScale, 1f, 1f);

            if (subtitle != null)
            {
                float subEnter = EaseOutCubic(Remap01(u, 0.10f, 0.28f));
                subtitle.rectTransform.anchoredPosition = subtitleOrigin + Vector2.up * (-6f * (1f - subEnter) + 3f * Mathf.Sin(Mathf.PI * arriveT));
                Color subColor = Color.Lerp(CompletedText, highlightColor, 0.35f + 0.65f * colorBlend);
                subColor.a = subEnter;
                subtitle.color = subColor;
            }
        }

        /// <summary>将进度值从区间 [a, b] 线性归一化并钳制到 [0, 1]。</summary>
        private static float Remap01(float value, float a, float b) =>
            b > a ? Mathf.Clamp01((value - a) / (b - a)) : (value >= b ? 1f : 0f);

        /// <summary>三次平滑插值。</summary>
        private static float SmoothStep01(float t) => t * t * (3f - 2f * t);

        /// <summary>二次缓出。</summary>
        private static float EaseOutQuad(float t) => 1f - (1f - t) * (1f - t);

        /// <summary>三次缓出。</summary>
        private static float EaseOutCubic(float t)
        {
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        /// <summary>四次缓出。</summary>
        private static float EaseOutQuart(float t)
        {
            float inv = 1f - t;
            float sq = inv * inv;
            return 1f - sq * sq;
        }

        /// <summary>指数缓出，用于边轨快速抽拉展开。</summary>
        private static float EaseOutExpo(float t) => t >= 1f ? 1f : 1f - Mathf.Pow(2f, -10f * t);

        /// <summary>三次缓入，用于干净收束退场。</summary>
        private static float EaseInCubic(float t) => t * t * t;

        /// <summary>二次缓入缓出。</summary>
        private static float EaseInOutQuad(float t) =>
            t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) * 0.5f;

        /// <summary>三次缓入缓出，用于连线进度条加速起跑并平稳停靠。</summary>
        private static float EaseInOutCubic(float t) =>
            t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;

        /// <summary>带回弹过冲的缓出曲线，用于目标节点点亮瞬间的弹性放大。</summary>
        private static float EaseOutBack(float t, float overshoot)
        {
            float c3 = overshoot + 1f;
            float inv = t - 1f;
            return 1f + c3 * inv * inv * inv + overshoot * inv * inv;
        }
    }
}
