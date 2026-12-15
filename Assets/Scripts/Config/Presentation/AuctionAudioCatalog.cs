using UnityEngine;

namespace AuctionRemake.Data
{
    /// <summary>集中配置拍卖界面使用的声音资源和单次播放增益。</summary>
    [CreateAssetMenu(menuName = "Auction/Audio Catalog", fileName = "AuctionAudioCatalog")]
    public sealed class AuctionAudioCatalog : ScriptableObject
    {
        [Header("界面交互音效")]
        [SerializeField, InspectorName("场次卡片悬停音")] private AudioClip hallHover;
        [SerializeField, Range(0, 1), InspectorName("悬停音量")] private float hallHoverVolume = 0.75f;
        [SerializeField, InspectorName("常规按钮点击音")] private AudioClip buttonClick;
        [SerializeField, Range(0, 1), InspectorName("按钮点击音量")] private float buttonClickVolume = 0.85f;
        [SerializeField, InspectorName("不可点击与锁定提示音")] private AudioClip nope;
        [SerializeField, Range(0, 1), InspectorName("不可点击音量")] private float nopeVolume = 0.8f;
        [SerializeField, InspectorName("弹窗与抽屉展开音")] private AudioClip panelOpen;
        [SerializeField, Range(0, 1), InspectorName("展开音量")] private float panelOpenVolume = 0.85f;
        [SerializeField, InspectorName("弹窗与抽屉收起音")] private AudioClip panelClose;
        [SerializeField, Range(0, 1), InspectorName("收起音量")] private float panelCloseVolume = 0.85f;

        [Header("对局与棋盘音效")]
        [SerializeField, InspectorName("本席技能发动音")] private AudioClip skill;
        [SerializeField, Range(0, 1), InspectorName("技能音量")] private float skillVolume = 0.8f;
        [SerializeField, InspectorName("对局开场入场音")] private AudioClip matchStart;
        [SerializeField, Range(0, 1), InspectorName("开场音量")] private float matchStartVolume = 0.95f;
        [SerializeField, InspectorName("阶段过渡彗星扫频音")] private AudioClip phaseTransition;
        [SerializeField, Range(0, 1), InspectorName("过渡音量")] private float phaseTransitionVolume = 0.9f;
        [SerializeField, InspectorName("发起抢拍锁局音")] private AudioClip rushTrigger;
        [SerializeField, Range(0, 1), InspectorName("抢拍音量")] private float rushTriggerVolume = 0.95f;
        [SerializeField, InspectorName("珍贵线索出价提示音")] private AudioClip rareClueBid;
        [SerializeField, Range(0, 1), InspectorName("线索出价音量")] private float rareClueBidVolume = 0.8f;
        [SerializeField, InspectorName("最终拍卖出价提示音")] private AudioClip finalBid;
        [SerializeField, Range(0, 1), InspectorName("最终拍卖出价音量")] private float finalBidVolume = 0.85f;
        [SerializeField, InspectorName("本局结算音效")] private AudioClip settleReveal;
        [SerializeField, Range(0, 1), InspectorName("结算音量")] private float settleRevealVolume = 0.95f;
        [SerializeField, InspectorName("棋盘地块检索图鉴音")] private AudioClip boardTileInspect;
        [SerializeField, Range(0, 1), InspectorName("地块检索音量")] private float boardTileInspectVolume = 0.9f;
        [SerializeField, InspectorName("各阶段最后五秒提示音")] private AudioClip countdownTick;
        [SerializeField, Range(0, 1), InspectorName("倒计时音量")] private float tickVolume = 1f;

        public AudioClip HallHover => hallHover;
        public float HallHoverVolume => hallHoverVolume;
        public AudioClip ButtonClick => buttonClick;
        public float ButtonClickVolume => buttonClickVolume;
        public AudioClip Nope => nope;
        public float NopeVolume => nopeVolume;
        public AudioClip PanelOpen => panelOpen;
        public float PanelOpenVolume => panelOpenVolume;
        public AudioClip PanelClose => panelClose;
        public float PanelCloseVolume => panelCloseVolume;
        public AudioClip Skill => skill;
        public float SkillVolume => skillVolume;
        public AudioClip MatchStart => matchStart;
        public float MatchStartVolume => matchStartVolume;
        public AudioClip PhaseTransition => phaseTransition;
        public float PhaseTransitionVolume => phaseTransitionVolume;
        public AudioClip RushTrigger => rushTrigger;
        public float RushTriggerVolume => rushTriggerVolume;
        public AudioClip RareClueBid => rareClueBid;
        public float RareClueBidVolume => rareClueBidVolume;
        public AudioClip FinalBid => finalBid;
        public float FinalBidVolume => finalBidVolume;
        public AudioClip SettleReveal => settleReveal;
        public float SettleRevealVolume => settleRevealVolume;
        public AudioClip BoardTileInspect => boardTileInspect;
        public float BoardTileInspectVolume => boardTileInspectVolume;
        public AudioClip CountdownTick => countdownTick;
        public float TickVolume => tickVolume;
    }
}
