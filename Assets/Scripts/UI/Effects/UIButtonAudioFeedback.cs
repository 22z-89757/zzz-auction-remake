using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.UI.Effects
{
    /// <summary>挂接在按钮上，按当前可交互状态区分播放常规点击音或不可点击 Nope 提示音。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Button))]
    public sealed class UIButtonAudioFeedback : MonoBehaviour, IPointerClickHandler
    {
        private Button button;
        private Action playClick;
        private Action playNope;
        private bool suppressClick;

        /// <summary>绑定点击与禁用提示回调；独立使用专属确认音的按钮可抑制常规点击音。</summary>
        internal void Configure(Action clickHandler, Action nopeHandler, bool suppressDefaultClick = false)
        {
            if (button == null)
                button = GetComponent<Button>();
            playClick = clickHandler;
            playNope = nopeHandler;
            suppressClick = suppressDefaultClick;
        }

        /// <summary>左键点击时按按钮的 interactable 状态分发常规点击音或不可点击 Nope 音。</summary>
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || button == null || !button.isActiveAndEnabled)
                return;

            if (button.interactable)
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
