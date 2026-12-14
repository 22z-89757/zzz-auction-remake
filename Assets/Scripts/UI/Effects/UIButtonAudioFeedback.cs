using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI.Effects
{
    /// <summary>挂接在按钮上，按按下时的可交互状态区分播放常规点击音或不可点击 Nope 提示音。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Button))]
    public sealed class UIButtonAudioFeedback : MonoBehaviour, IPointerDownHandler, IPointerClickHandler
    {
        private Button button;
        private Action playClick;
        private Action playNope;
        private bool suppressClick;
        private bool hasPressedState;
        private int pressedPointerId;
        private bool pressedActive;
        private bool pressedInteractable;

        /// <summary>绑定点击与禁用提示回调；独立使用专属确认音的按钮可抑制常规点击音。</summary>
        public void Configure(Action clickHandler, Action nopeHandler, bool suppressDefaultClick = false)
        {
            if (button == null)
                button = GetComponent<Button>();
            playClick = clickHandler;
            playNope = nopeHandler;
            suppressClick = suppressDefaultClick;
        }

        /// <summary>在按钮 onClick 隐藏弹窗或禁用自身前，先记录按下时的真实可交互状态。</summary>
        public void OnPointerDown(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || button == null)
                return;

            hasPressedState = true;
            pressedPointerId = eventData.pointerId;
            pressedActive = button.isActiveAndEnabled;
            pressedInteractable = pressedActive && button.IsInteractable();
        }

        /// <summary>左键点击时按按下前的可交互状态分发常规点击音或不可点击 Nope 音。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || button == null)
                return;

            bool active;
            bool interactable;
            if (hasPressedState && pressedPointerId == eventData.pointerId)
            {
                active = pressedActive;
                interactable = pressedInteractable;
                hasPressedState = false;
            }
            else
            {
                active = button.isActiveAndEnabled;
                interactable = active && button.IsInteractable();
            }

            if (!active)
                return;

            if (interactable)
            {
                if (!suppressClick)
                    playClick?.Invoke();
            }
            else
            {
                playNope?.Invoke();
            }
        }
    }
}
