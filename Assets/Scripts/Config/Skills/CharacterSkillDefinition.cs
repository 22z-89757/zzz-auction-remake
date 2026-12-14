using System;
using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>服务端可派发的生命周期和成功行为事件，过渡动画不派发阶段事件。</summary>
    public enum SkillHook
    {
        [InspectorName("对局开始")] MatchStart,
        [InspectorName("回合开始")] RoundStart,
        [InspectorName("阶段开始")] PhaseEnter,
        [InspectorName("阶段结束")] PhaseExit,
        [InspectorName("回合结束")] RoundEnd,
        [InspectorName("对局结束")] MatchEnd,
        [InspectorName("购买成功")] CluePurchased,
        [InspectorName("线索揭示")] ClueRevealed,
        [InspectorName("出价成功")] BidAccepted,
        [InspectorName("被超价")] Outbid,
        [InspectorName("获拍")] LotSold,
        [InspectorName("流拍")] LotUnsold,
        [InspectorName("抢拍成功")] RushTriggered
    }

    /// <summary>按线索来源拆分查看阶段，方便在配置中单独选择。</summary>
    public enum SkillStage
    {
        [InspectorName("不限")] Any,
        [InspectorName("个人线索购买")] Purchase,
        [InspectorName("已购线索查看")] PurchaseReview,
        [InspectorName("公共线索公示")] PublicReview,
        [InspectorName("珍贵线索拍卖")] RareAuction,
        [InspectorName("获拍线索查看")] RareReview,
        [InspectorName("最终拍卖")] FinalAuction,
        [InspectorName("结算")] Settlement,
        [InspectorName("抢拍线索查看")] RushReview
    }

    /// <summary>一条规则允许触发的线索回合，最终拍卖和结算沿用最后的回合号。</summary>
    [Flags]
    public enum SkillRounds
    {
        [InspectorName("第一回合")] First = 1,
        [InspectorName("第二回合")] Second = 2,
        [InspectorName("第三回合")] Third = 4,
        [InspectorName("第四回合")] Fourth = 8,
        [InspectorName("全部回合")] All = 15
    }

    /// <summary>对本人可见信息、交易权限或价格的变更。</summary>
    public enum SkillEffect
    {
        [InspectorName("私密揭示")] Reveal,
        [InspectorName("复制对手购买或获拍的线索")] CopyClue,
        [InspectorName("本轮候选最低星级")] MinimumLevel,
        [InspectorName("本轮额外付费次数")] ExtraPurchases,
        [InspectorName("本局额外免费次数")] FreePurchases,
        [InspectorName("本轮额外候选数")] ExtraCandidates,
        [InspectorName("本轮购买折扣百分比")] Discount,
        [InspectorName("最终拍卖额外出价次数")] ExtraBids,
        [InspectorName("获得随机私密线索")] GrantRandomClues
    }

    /// <summary>对符合品质、品类筛选条件的藏品进一步选取目标。</summary>
    public enum SkillSelection
    {
        [InspectorName("全部")] All,
        [InspectorName("仅已知品质")] KnownQuality,
        [InspectorName("随机一种品类")] RandomCategory,
        [InspectorName("随机一种未选过的品类")] NewCategory,
        [InspectorName("随机指定件数")] RandomItems,
        [InspectorName("随机三分之一")] Third
    }

    /// <summary>只读技能配置可被多名同角色玩家共用，次数和抽取历史归每席运行时所有。</summary>
    [CreateAssetMenu(menuName = "Auction/Character Skill", fileName = "CharacterSkill")]
    public sealed class CharacterSkillDefinition : ScriptableObject
    {
        /// <summary>同一技能可分回合配置多条触发规则，次数限制按规则独立计算。</summary>
        [Serializable]
        public sealed class Rule
        {
            [InspectorName("触发时机")] public SkillHook hook = SkillHook.RoundStart;
            [InspectorName("阶段筛选")] public SkillStage stage;
            [InspectorName("生效回合")] public SkillRounds rounds = SkillRounds.All;
            [InspectorName("优先级（高者先执行）")] public int priority;
            [Range(0, 1), InspectorName("触发概率")] public float chance = 1;
            [Min(0), InspectorName("每局上限（0 不限）")] public int matchLimit;
            [Min(0), InspectorName("每回合上限（0 不限）")] public int roundLimit;
            [InspectorName("技能效果")] public SkillEffect effect;
            [Min(1), InspectorName("效果数值或随机件数")] public int amount = 1;
            [Header("私密揭示")]
            [InspectorName("目标选择")] public SkillSelection selection;
            [InspectorName("指定品质")] public AuctionClueQuality quality;
            [InspectorName("指定品类")] public AuctionClueCategory category;
            [InspectorName("附加品类")] public AuctionClueCategory secondCategory;
            [InspectorName("揭示字段")] public AuctionClueRevealEffects fields;
            [InspectorName("记录说明")] public string detail;
        }

        [SerializeField, InspectorName("角色编号")] private int characterId;
        [SerializeField, InspectorName("技能名")] private string skillName;
        [SerializeField, TextArea(3, 8), InspectorName("大厅说明")] private string description;
        [SerializeField, InspectorName("触发规则")] private Rule[] rules = Array.Empty<Rule>();

        public int CharacterId => characterId;
        public string SkillName => skillName;
        public string Description => description;
        public System.Collections.Generic.IReadOnlyList<Rule> Rules => rules;
    }
}
