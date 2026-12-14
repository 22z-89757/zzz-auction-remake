using System;
using System.Linq;
using AuctionRemake.Gameplay.Board;
using UnityEngine;
using UnityEngine.UI;

namespace AuctionRemake.UI
{
    /// <summary>将真实成交、流拍和收支填入现有结算与奖励页。</summary>
    [Serializable]
    public sealed class AuctionFinalResult
    {
        [SerializeField] private Text value, cost, profit, subtitle, rewardAmount;
        [SerializeField] private Text[] others;
        [SerializeField] private Text rewardHeading, winnerTitle, costTitle, profitTitle;
        [SerializeField] private GameObject wonBanner;

        private Text resultTitle;

        /// <summary>按净收益的正负统一金额颜色。</summary>
        private static void SetProfit(Text label, long amount)
        {
            label.text = amount.ToString("+#,0;-#,0;0");
            label.color = amount > 0 ? new Color32(124, 215, 146, 255) :
                amount < 0 ? new Color32(255, 110, 86, 255) : new Color32(210, 200, 190, 255);
        }

        /// <summary>获拍者占上方大头像，流拍时用该位置展示本席。</summary>
        public void Display(ClueSheet sheet, int seat, Text[] names, Image[] portraits)
        {
            var offer = sheet.finalOffer;
            bool sold = offer.leader >= 0;
            int first = sold ? offer.leader : seat;
            wonBanner.SetActive(sheet.won);
            if (!sheet.won && resultTitle == null)
            {
                var title = resultTitle = UnityEngine.Object.Instantiate(subtitle, wonBanner.transform.parent);
                title.name = "Settlement Title";
                title.rectTransform.anchoredPosition = new Vector2(676, -109);
                title.rectTransform.sizeDelta = new Vector2(248, 56);
                title.fontSize = 38;
                title.alignment = TextAnchor.MiddleCenter;
            }
            if (resultTitle != null)
            {
                resultTitle.gameObject.SetActive(!sheet.won);
                resultTitle.text = sold ? "拍卖结束" : "盲盒流拍";
            }
            subtitle.text = !sold ? "无人出价" : sheet.won ? "竞拍成功" : "未获拍";
            winnerTitle.text = sold ? "获拍者" : "本席";
            costTitle.text = "成交价";
            profitTitle.text = sold ? "获拍者收益" : "本席收益";
            rewardHeading.text = "本局净收益";
            value.text = offer.value.ToString("N0");
            cost.text = sold ? offer.current.ToString("N0") : "—";
            SetProfit(profit, offer.profits[first]);
            SetProfit(rewardAmount, sheet.netProfit);
            int slot = 2 * BoardDisclosure.SeatCount;
            foreach (int i in Enumerable.Range(0, BoardDisclosure.SeatCount).OrderByDescending(i => i == first))
            {
                names[slot].text = sheet.names[i];
                portraits[slot].sprite = portraits[i].sprite;
                portraits[slot].enabled = portraits[i].enabled;
                if (i != first) SetProfit(others[slot - 2 * BoardDisclosure.SeatCount - 1], offer.profits[i]);
                slot++;
            }
        }
    }
}
