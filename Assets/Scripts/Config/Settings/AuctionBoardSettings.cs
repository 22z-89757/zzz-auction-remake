using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>所有场次共用的棋盘尺寸和目标占格区间，上下限均可取到。</summary>
    [CreateAssetMenu(menuName = "Auction/Board Settings", fileName = "AuctionBoardSettings")]
    public sealed class AuctionBoardSettings : ScriptableObject
    {
        [SerializeField, Range(1, 30)] private int columns = 12;
        [SerializeField, Range(1, 30)] private int rows = 10;
        [SerializeField, Min(0)] private int minTargetCells = 90;
        [SerializeField, Min(0)] private int maxTargetCells = 120;

        public int Columns => columns;
        public int Rows => rows;
        public int MinTargetCells => minTargetCells;
        public int MaxTargetCells => maxTargetCells;

        /// <summary>调整尺寸或上下限时，将占格区间限制在当前棋盘容量内。</summary>
        private void OnValidate()
        {
            maxTargetCells = Mathf.Clamp(maxTargetCells, 0, columns * rows);
            minTargetCells = Mathf.Clamp(minTargetCells, 0, maxTargetCells);
        }
    }
}
