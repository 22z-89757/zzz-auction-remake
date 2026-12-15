using System;
using DG.Tweening;
using UnityEngine;

namespace AuctionRemake.UI
{
    /// <summary>复用预制体中的提示行，显示抢拍通知和本席技能提示。</summary>
    [RequireComponent(typeof(Canvas))]
    public sealed class SkillNotificationPanel : MonoBehaviour
    {
        [SerializeField] private SkillNotificationRow template;
        [SerializeField, Min(1)] private int capacity = 3;
        [SerializeField, Min(0)] private float spacing = 8;
        [SerializeField] private float slideOffset = -26;
        [SerializeField, Min(0)] private float holdSeconds = 1.5f;

        private SkillNotificationRow[] rows;
        private Action playSound;
        private Vector2 origin;
        private float step;
        private int count;
        public bool HasRoom => count < rows.Length;

        /// <summary>挂入主界面后启用独立排序，按模板高度和间距准备可复用的提示行。</summary>
        public void Initialize(Action sound)
        {
            playSound = sound;
            GetComponent<Canvas>().overrideSorting = true;
            origin = template.Root.anchoredPosition;
            step = template.Root.rect.height + spacing;
            rows = new SkillNotificationRow[capacity];
            template.gameObject.SetActive(false);
            rows[0] = template;
            for (int i = 1; i < rows.Length; i++)
                rows[i] = Instantiate(template, template.transform.parent, false);
        }

        /// <summary>按真实时间滑入并淡出。抢拍有独立音效，可关闭技能提示音。</summary>
        public void Show(Sprite portrait, string text, bool playSkillSound = true)
        {
            var row = rows[count];
            row.Bind(portrait, text);
            row.Root.anchoredPosition = origin + new Vector2(slideOffset, -step * count++);
            row.Group.alpha = 0;
            row.gameObject.SetActive(true);
            row.Animation = DOTween.Sequence().SetUpdate(true).SetLink(row.gameObject)
                .Append(row.Root.DOAnchorPosX(origin.x, 0.2f).SetEase(Ease.OutCubic))
                .Join(row.Group.DOFade(1, 0.2f))
                .AppendInterval(holdSeconds)
                .Append(row.Root.DOAnchorPosX(origin.x + slideOffset, 0.2f).SetEase(Ease.InCubic))
                .Join(row.Group.DOFade(0, 0.2f))
                .OnComplete(() => Retire(row));
            if (playSkillSound) playSound?.Invoke();
        }

        /// <summary>释放显示位，其余行依次上移。</summary>
        private void Retire(SkillNotificationRow row)
        {
            int index = Array.IndexOf(rows, row);
            row.gameObject.SetActive(false);
            row.Animation = null;
            row.Root.DOKill();
            count--;
            for (int i = index; i < count; i++)
            {
                rows[i] = rows[i + 1];
                var rect = rows[i].Root;
                rect.DOKill();
                rect.DOAnchorPosY(origin.y - step * i, 0.14f).SetUpdate(true).SetLink(rect.gameObject);
            }
            rows[count] = row;
        }

        /// <summary>调试重开或卸载时停止未完成的动画，避免旧提示进入下一局。</summary>
        public void Clear()
        {
            count = 0;
            foreach (var row in rows)
            {
                if (row == null) continue;
                row.Animation?.Kill();
                row.Animation = null;
                row.Root.DOKill();
                row.gameObject.SetActive(false);
            }
        }
    }
}
