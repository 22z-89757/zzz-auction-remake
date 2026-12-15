using AuctionRemake.Data;
using DG.Tweening;
using UnityEngine;

namespace AuctionRemake.UI.Lobby
{
    /// <summary>统筹拍卖大厅的视觉表现：管理三张场次卡片的费用展示、选中切换、黄色描边呼吸以及入场错峰动效。</summary>
    public sealed class AuctionLobbyVisualController : MonoBehaviour
    {
        [Header("场次数值配置")]
        [SerializeField] private AuctionPhaseSettings phaseSettings;

        [Header("场次卡片（按左到右顺序配置）")]
        [SerializeField] private AuctionLobbyHallCard[] hallCards;
        [SerializeField] private int defaultSelectedIndex;

        [Header("统计栏入场")]
        [SerializeField] private RectTransform statisticsBar;

        [Header("入场动效参数")]
        [SerializeField] private bool playEntranceOnEnable = true;
        [SerializeField] private float cardSlideDistance = 26f;
        [SerializeField] private float cardEntranceDuration = 0.34f;
        [SerializeField] private float cardStaggerDelay = 0.06f;

        private CanvasGroup statisticsCanvasGroup;
        private Tween statisticsTween;
        public bool CanSelectHall { get; set; } = true;
        public event System.Action<int> HallSelected;
        public event System.Action HallClicked;
        public event System.Action HallHovered;
        public event System.Action HallLockedClicked;
        private int selectedIndex = -1;

        /// <summary>当前选中的场次索引（默认 0 为大众场）。</summary>
        public int SelectedIndex => selectedIndex;

        /// <summary>大厅引用的场次与阶段数值配置，供房间本地校验入场费。</summary>
        public AuctionPhaseSettings PhaseSettings => phaseSettings;

        /// <summary>绑定场次卡片点击与悬停事件并准备统计栏淡入组件。</summary>
        private void Awake()
        {
            if (hallCards != null)
            {
                for (int i = 0; i < hallCards.Length; i++)
                {
                    if (hallCards[i] != null)
                    {
                        hallCards[i].Clicked += HandleCardClicked;
                        hallCards[i].Hovered += HandleCardHovered;
                        hallCards[i].LockedClicked += HandleCardLockedClicked;
                    }
                }
            }

            if (statisticsBar != null)
            {
                statisticsCanvasGroup = statisticsBar.GetComponent<CanvasGroup>();
                if (statisticsCanvasGroup == null)
                    statisticsCanvasGroup = statisticsBar.gameObject.AddComponent<CanvasGroup>();
            }

            RefreshHallFees();
        }

        /// <summary>大厅每次显示时确保默认选中态生效、同步 SO 费用文本，并触发错峰入场动画。</summary>
        private void OnEnable()
        {
            RefreshHallFees();
            int targetIndex = selectedIndex >= 0 ? selectedIndex : defaultSelectedIndex;
            SelectHall(targetIndex, instant: true);

            if (playEntranceOnEnable)
                PlayEntrance();
        }

        /// <summary>根据场次配置列表刷新已配置场次卡片上的入场费与推荐本金文本；尚未开放的开发中场次保留原展示。</summary>
        public void RefreshHallFees()
        {
            if (phaseSettings == null || hallCards == null)
                return;

            for (int i = 0; i < hallCards.Length; i++)
            {
                if (hallCards[i] != null && phaseSettings.TryGetHall(i, out var hall))
                    hallCards[i].SetFeeDisplay(hall.EntryFee, hall.RecommendedCapital);
            }
        }

        /// <summary>大厅隐藏时清理统计栏入场补间并恢复透明度。</summary>
        private void OnDisable()
        {
            statisticsTween?.Kill();
            statisticsTween = null;
            if (statisticsCanvasGroup != null)
                statisticsCanvasGroup.alpha = 1f;
        }

        /// <summary>销毁时解除卡片点击事件订阅并清理补间。</summary>
        private void OnDestroy()
        {
            statisticsTween?.Kill();
            statisticsTween = null;

            if (hallCards == null)
                return;

            for (int i = 0; i < hallCards.Length; i++)
            {
                if (hallCards[i] != null)
                {
                    hallCards[i].Clicked -= HandleCardClicked;
                    hallCards[i].Hovered -= HandleCardHovered;
                    hallCards[i].LockedClicked -= HandleCardLockedClicked;
                }
            }
        }

        /// <summary>切换指定索引的未锁定场次为当前选中态，仅让选中卡片开启黄色呼吸描边与高亮按钮。</summary>
        public void SelectHall(int index, bool instant = false)
        {
            if (hallCards == null || hallCards.Length == 0)
                return;

            int clamped = Mathf.Clamp(index, 0, hallCards.Length - 1);
            if (hallCards[clamped] != null && hallCards[clamped].IsLocked)
                return;

            selectedIndex = clamped;

            for (int i = 0; i < hallCards.Length; i++)
            {
                if (hallCards[i] != null)
                    hallCards[i].SetSelected(i == selectedIndex, instant);
            }
        }

        /// <summary>响应单张场次卡片的点击事件，将呼吸高亮切换至对应场次。</summary>
        private void HandleCardClicked(AuctionLobbyHallCard card)
        {
            if (hallCards == null)
                return;

            for (int i = 0; i < hallCards.Length; i++)
            {
                if (hallCards[i] == card)
                {
                    if (!CanSelectHall)
                    {
                        HallLockedClicked?.Invoke();
                        return;
                    }
                    HallClicked?.Invoke();
                    if (selectedIndex != i)
                    {
                        SelectHall(i, instant: false);
                        HallSelected?.Invoke(selectedIndex);
                    }
                    return;
                }
            }
        }

        /// <summary>转发单张未锁定场次卡片的指针移入事件，供大厅播放卡片悬停音效。</summary>
        private void HandleCardHovered(AuctionLobbyHallCard card) => HallHovered?.Invoke();

        /// <summary>转发锁定场次卡片的点击事件，供大厅播放不可点击提示音。</summary>
        private void HandleCardLockedClicked(AuctionLobbyHallCard card) => HallLockedClicked?.Invoke();

        /// <summary>播放统计栏淡入与三张场次卡片的交错滑入动效。</summary>
        private void PlayEntrance()
        {
            if (statisticsCanvasGroup != null)
            {
                statisticsTween?.Kill();
                statisticsCanvasGroup.alpha = 0f;
                statisticsTween = statisticsCanvasGroup.DOFade(1f, 0.26f)
                    .SetEase(Ease.OutQuad)
                    .SetUpdate(true);
            }

            if (hallCards == null)
                return;

            for (int i = 0; i < hallCards.Length; i++)
            {
                if (hallCards[i] != null)
                    hallCards[i].PlayEntrance(i * cardStaggerDelay, cardSlideDistance, cardEntranceDuration);
            }
        }
    }
}
