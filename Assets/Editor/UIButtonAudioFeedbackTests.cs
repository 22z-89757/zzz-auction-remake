using AuctionRemake.UI.Effects;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AuctionRemake.EditorTests
{
    /// <summary>验证按钮点击在隐藏面板、立即禁用自身或原本禁用时均播放正确的确认音或 Nope 音。</summary>
    public sealed class UIButtonAudioFeedbackTests
    {
        /// <summary>确认按钮在 onClick 关闭父面板或将自身置灰时仍播放点击音，原本禁用的按钮播放 Nope 音。</summary>
        [Test]
        public void FeedbackUsesPressedStateBeforeOnClickMutatesButton()
        {
            var panel = new GameObject("Panel");
            var buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(panel.transform);
            try
            {
                var button = buttonObject.AddComponent<Button>();
                var feedback = buttonObject.AddComponent<UIButtonAudioFeedback>();
                int clicks = 0, nopes = 0;
                feedback.Configure(() => clicks++, () => nopes++);
                var pointer = new PointerEventData(null)
                {
                    button = PointerEventData.InputButton.Left,
                    pointerId = -1
                };

                // 1. 点击后关闭父面板（如弹窗确定/关闭按钮）仍须播放确认点击音
                button.onClick.AddListener(() => panel.SetActive(false));
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1, clicks);
                Assert.AreEqual(0, nopes);

                // 2. 点击后立即禁用自身（如开始游戏/重置/继续按钮）仍须播放确认点击音而非 Nope
                panel.SetActive(true);
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => button.interactable = false);
                clicks = nopes = 0;
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(1, clicks);
                Assert.AreEqual(0, nopes);

                // 3. 原本已禁用的按钮被点击时播放 Nope 提示音
                clicks = nopes = 0;
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerDownHandler);
                ExecuteEvents.Execute(buttonObject, pointer, ExecuteEvents.pointerClickHandler);
                Assert.AreEqual(0, clicks);
                Assert.AreEqual(1, nopes);
            }
            finally
            {
                Object.DestroyImmediate(panel);
            }
        }
    }
}
