using DG.Tweening;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace AuctionRemake.UI
{
    /// <summary>保存棋盘场景内的导航按钮，管理退出对局二次确认弹窗，并随单局加载连接到大厅的共用界面。</summary>
    public sealed class AuctionBoardNavigation : MonoBehaviour
    {
        [Header("主导航按钮")]
        [SerializeField] private Button backButton;
        [SerializeField] private Button rewardConfirmButton;
        [SerializeField] private Text rewardConfirmLabel;
        [SerializeField] private Button tutorialButton;
        [SerializeField] private Button catalogButton;

        [Header("退出确认弹窗")]
        [SerializeField] private GameObject exitConfirmDialog;
        [SerializeField] private RectTransform exitConfirmFrame;
        [SerializeField] private Text exitMessage;
        [SerializeField] private Text exitSubMessage;
        [SerializeField] private CanvasGroup exitConfirmBackdropGroup;
        [SerializeField] private Button exitConfirmButton;
        [SerializeField] private Button[] exitCancelButtons;

        private CanvasGroup frameGroup;
        private Sequence modalSequence;
        private UnityAction confirmedExit;

        /// <summary>只有房主能从奖励页带队返回。普通玩家仅可通过左上角二次确认单独离房。</summary>
        public void Bind(bool isHost, UnityAction returnToLobby, UnityAction leaveRoom,
            UnityAction openTutorial, UnityAction openCatalog)
        {
            confirmedExit = isHost ? returnToLobby : leaveRoom;
            rewardConfirmButton.interactable = isHost;
            if (isHost)
            {
                rewardConfirmButton.onClick.AddListener(returnToLobby);
            }
            else
            {
                rewardConfirmLabel.text = "等待房主返回";
                exitMessage.text = "你不是房主，会直接退出房间回到开始菜单，\n确认退出吗？";
                exitMessage.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 78f);
                exitSubMessage.gameObject.SetActive(false);
            }

            if (exitConfirmDialog != null)
            {
                exitConfirmDialog.SetActive(false);
                if (exitConfirmFrame != null)
                {
                    frameGroup = exitConfirmFrame.GetComponent<CanvasGroup>();
                    if (frameGroup == null)
                        frameGroup = exitConfirmFrame.gameObject.AddComponent<CanvasGroup>();
                }

                backButton.onClick.AddListener(ShowExitConfirm);
                if (exitConfirmButton != null)
                    exitConfirmButton.onClick.AddListener(ConfirmExit);

                if (exitCancelButtons != null)
                {
                    for (int i = 0; i < exitCancelButtons.Length; i++)
                    {
                        if (exitCancelButtons[i] != null)
                            exitCancelButtons[i].onClick.AddListener(HideExitConfirm);
                    }
                }
            }
            tutorialButton.onClick.AddListener(openTutorial);
            catalogButton.onClick.AddListener(openCatalog);
        }

        /// <summary>退出确认弹窗开启时允许按 Esc 取消并返回对局。</summary>
        private void Update()
        {
            if (exitConfirmDialog != null && exitConfirmDialog.activeSelf && WasEscapePressedThisFrame())
                HideExitConfirm();
        }

        /// <summary>销毁时清理弹窗补间，防止卸载棋盘场景时残留补间回调。</summary>
        private void OnDestroy()
        {
            modalSequence?.Kill();
            modalSequence = null;
        }

        /// <summary>显示与本地身份对应的退出提示并播放弹窗过渡。</summary>
        public void ShowExitConfirm()
        {
            if (exitConfirmDialog == null)
                return;

            exitConfirmDialog.SetActive(true);
            modalSequence?.Kill();
            modalSequence = DOTween.Sequence().SetUpdate(true);

            if (exitConfirmBackdropGroup != null)
            {
                exitConfirmBackdropGroup.alpha = 0f;
                modalSequence.Join(exitConfirmBackdropGroup.DOFade(1f, 0.18f).SetEase(Ease.OutQuad));
            }

            if (exitConfirmFrame != null)
            {
                exitConfirmFrame.localScale = Vector3.one * 0.93f;
                modalSequence.Join(exitConfirmFrame.DOScale(Vector3.one, 0.22f).SetEase(Ease.OutBack));
            }

            if (frameGroup != null)
            {
                frameGroup.alpha = 0f;
                modalSequence.Join(frameGroup.DOFade(1f, 0.16f).SetEase(Ease.OutQuad));
            }
        }

        /// <summary>关闭退出确认弹窗，继续当前对局。</summary>
        public void HideExitConfirm()
        {
            modalSequence?.Kill();
            modalSequence = null;
            if (exitConfirmDialog != null)
                exitConfirmDialog.SetActive(false);
        }

        /// <summary>仅在弹窗打开时接受确认，房主带队回大厅，其他玩家单独退出。</summary>
        private void ConfirmExit()
        {
            if (!exitConfirmDialog.activeSelf) return;
            HideExitConfirm();
            confirmedExit?.Invoke();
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
    }
}
