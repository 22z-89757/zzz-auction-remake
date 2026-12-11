# Proposal

## Why

目前服务端开局入口 `AuctionFlow.StartRound(AuctionBoard)` 只接收外部预先构造好的棋盘，游戏内尚无正式的盲盒棋盘生成逻辑；同时网络同步组件 `BoardDisclosureSync` 兼职在内部 `new AuctionFlow(...)`，将网络桥接层与业务流程及生成策略耦合在了一起。现已在独立浏览器预览工具中验证了「锁定前 `N` 格、从左上角逐格扫描、无空洞填充」的固定朝向矩形摆放算法，需要将其以可替换接口的方式接入游戏逻辑，并通过单局场景唯一装配根完成依赖注入与事件接线，使 `AuctionFlow` 仅依赖生成接口、`BoardDisclosureSync` 退回纯网络同步桥接，便于后续替换为带价值预算、品质权重或场次规则的生成策略并承接更多单局模块。

## What Changes

- 定义棋盘生成抽象接口 `IBoardGenerator` 及参数结构 `BoardGenerationRequest`，作为服务端开局生成盲盒布局的统一契约。
- 实现默认生成器 `GaplessBoardGenerator`，将浏览器预览工具 [BoardPackingPreview.html](file:///D:/unity/awk-unityproject/zzz-auction-remake/Assets/Editor/tools/HTMLBoardGeneratePreviewtool/BoardPackingPreview.html) 中已验证的摆放与有种子随机抽样逻辑移植到游戏中，依据 `AuctionCollectibleCatalog` 的实际尺寸分布生成无空洞的 `AuctionBoard`。
- 调整 `AuctionFlow` 通过构造注入持有 `IBoardGenerator` 接口（不直接引用任何具体生成器类型），新增按生成参数开局的入口 `StartRound(BoardGenerationRequest)`，内部只通过 `IBoardGenerator` 生成棋盘后再走既有开局与四席同步流程；同时保留既有 `StartRound(AuctionBoard)` 重载以兼容固定棋盘验收场景。
- **BREAKING（项目内部 C# 调用）** 净化 `BoardDisclosureSync` 为纯 NGO 同步桥接组件：移除 `ServerFlow` 属性及内部 `new AuctionFlow(...)`，对外暴露 `SendSnapshot`、`SendDelta` 发送方法以及 `SeatResyncRequested`、`ServerReady`、`ServerStopped` 事件，彻底解除对 `AuctionFlow` 与具体生成器的依赖。
- 新增单局场景唯一装配根 `AuctionMatchBootstrap`（位于 `Assets/Scripts/Gameplay/AuctionMatchBootstrap.cs`），负责在服务端就绪时组合 `IBoardGenerator`（默认 `GaplessBoardGenerator`，支持外部替换注入）、创建 `AuctionFlow` 并与 `BoardDisclosureSync` 完成双向事件接线与停服解绑；支持场景序列化引用与动态 Spawn 绑定两种用法。
- 新增自动化验证用例，覆盖默认参数、边界尺寸、连续多种子逐格无空洞校验、同种子可复现、与 HTML 预览工具同种子矩形布局一致性，以及自定义假生成器注入替换与装配接线验证。

## Capabilities

### New Capabilities

- `board-generation`：服务端通过抽象生成接口，按给定网格尺寸、目标占格数、随机种子与藏品目录生成无空洞盲盒棋盘，并驱动 `AuctionFlow` 开局同步。

### Modified Capabilities

<!-- 现有 `board-disclosure` 与 `network-session` 的外部需求不变，无需修改其规格。 -->

## Impact

- **受影响代码（均位于 `Assets/` 下）**：
  - 新增 `Assets/Scripts/Gameplay/Board/IBoardGenerator.cs` 与 `Assets/Scripts/Gameplay/Board/GaplessBoardGenerator.cs`。
  - 新增单局场景装配根 `Assets/Scripts/Gameplay/AuctionMatchBootstrap.cs`。
  - 修改 `Assets/Scripts/Gameplay/Board/AuctionFlow.cs`（注入 `IBoardGenerator` 接口并新增按参数开局方法）和 `Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`（净化为纯 NGO 同步桥接，移除对 `AuctionFlow` 的直接创建与持有）。
  - 新增 `Assets/Editor/tools/BoardGeneration/` 下的编辑器校验代码，验证生成逻辑、接口解耦与装配接线。
- **兼容性**：`AuctionFlow` 构造函数增加 `IBoardGenerator` 依赖，`BoardDisclosureSync` 移除 `ServerFlow` 属性（经检索当前仓库无外部脚本直接访问该属性，且已由 `AuctionMatchBootstrap` 统一接管装配）；既有 `StartRound(AuctionBoard)` 与 `board-disclosure` 同步协议保持兼容。
- **明确不在本期范围内**：场次价值区间预算、品质权重配比、多策略工厂层（待出现多种生产策略时于装配根内平滑嵌入）、线索候选与棋盘联动过滤、正式盲盒 UI 渲染，以及多策略运行时热切换界面。
