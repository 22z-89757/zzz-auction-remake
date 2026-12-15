using System;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>最终拍卖的唯一时间显示，按服务端截止时间绘制最后五秒和延时反馈。</summary>
    internal sealed class AuctionCountdown
    {
        private const float Window = CountdownTicks.Window;
        private static readonly Color Gold = new Color32(250, 199, 75, 255);
        private static readonly Color Orange = new Color32(255, 120, 50, 255);
        private static readonly Color Red = new Color32(255, 71, 52, 255);
        private readonly GameObject regular;
        private readonly Image frame, bar;
        private readonly Text number, title;
        private int shown = -1;
        private double previousDeadline;
        private float flashUntil;

        /// <summary>挂在原顶部布局下，独立排序使线索遮罩不会盖住计时。</summary>
        public AuctionCountdown(Text phase)
        {
            regular = phase.transform.parent.parent.gameObject;
            frame = Block(regular.transform.parent, "Final Countdown", 520, 86);
            frame.rectTransform.anchoredPosition = new Vector2(0, 2);
            var canvas = frame.gameObject.AddComponent<Canvas>();
            canvas.overrideSorting = true;
            canvas.sortingOrder = 46;
            var face = Block(frame.transform, "Face", 514, 80);
            face.color = new Color32(19, 19, 23, 255);
            title = Caption(phase, "Final Phase", -69, 250);
            title.text = "最终拍卖";
            title.fontSize = 32;
            number = Caption(phase, "Seconds", 102, 144);
            bar = Block(frame.transform, "Remaining", 514, 6);
            bar.rectTransform.pivot = new Vector2(0, 0.5f);
            bar.rectTransform.anchoredPosition = new Vector2(-257, -37);
            SetVisible(false);
        }

        /// <summary>创建无交互的居中色块。</summary>
        private static Image Block(Transform parent, string name, float width, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.rectTransform.sizeDelta = new Vector2(width, height);
            image.raycastTarget = false;
            return image;
        }

        /// <summary>沿用顶部字体，固定字号避免跳秒时布局抖动。</summary>
        private Text Caption(Text source, string name, float x, float width)
        {
            var label = UnityEngine.Object.Instantiate(source, frame.transform);
            label.name = name;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontStyle = FontStyle.Bold;
            label.resizeTextForBestFit = false;
            label.raycastTarget = false;
            var rect = label.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * 0.5f;
            rect.sizeDelta = new Vector2(width, 82);
            rect.anchoredPosition = new Vector2(x, 3);
            return label;
        }

        /// <summary>阶段切换时与常规顶部互斥。</summary>
        public void SetVisible(bool visible)
        {
            regular.SetActive(!visible);
            frame.gameObject.SetActive(visible);
            if (visible) return;
            shown = -1;
            previousDeadline = 0;
            flashUntil = 0;
        }

        /// <summary>延时即使仍显示同一秒，也重新填充进度条并闪亮边框。</summary>
        public void Render(double deadline, double now)
        {
            double left = Math.Max(0, deadline - now);
            int seconds = (int)Math.Ceiling(left);
            bool urgent = left <= Window;
            bool extended = previousDeadline > 0 && deadline > previousDeadline;
            previousDeadline = deadline;
            if (extended) flashUntil = Time.unscaledTime + 0.32f;
            if (seconds != shown || extended)
            {
                shown = seconds;
                number.fontSize = urgent ? 64 : 46;
                NumberText.Set(number, seconds.ToString("00"));
            }
            float flash = Mathf.Clamp01((flashUntil - Time.unscaledTime) / 0.32f);
            float pulse = urgent ? Mathf.Clamp01(1 - (float)(seconds - left) * 5) : 0;
            number.transform.localScale = Vector3.one * (1 + 0.11f * pulse);
            number.color = urgent ? (seconds <= 3 ? Red : Orange) : Color.white;
            title.color = Gold;
            bar.gameObject.SetActive(urgent);
            bar.rectTransform.localScale = new Vector3(Mathf.Clamp01((float)left / Window), 1, 1);
            frame.color = bar.color = Color.Lerp(urgent ? number.color : Gold, Gold, flash);
        }
    }
}
