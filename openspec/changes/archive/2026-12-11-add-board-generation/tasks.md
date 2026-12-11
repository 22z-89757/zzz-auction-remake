# Tasks

## 1. 定义棋盘生成接口与默认无空洞生成器

- [x] 1.1 在 `Assets/Scripts/Gameplay/Board/IBoardGenerator.cs` 中定义 `BoardGenerationRequest` 只读结构体与 `IBoardGenerator` 接口，并编写符合项目规范的中文 XML 文档注释。确认类型仅依赖 `AuctionCollectibleCatalog` 与 `AuctionBoard` 且 Unity 编译无错误。
- [x] 1.2 在 `Assets/Scripts/Gameplay/Board/GaplessBoardGenerator.cs` 中实现 `IBoardGenerator`，复刻 `BoardPackingPreview.html` 的前 N 格无空洞扫描逻辑、目录按 `GridSize` 分桶权重与双流 Mulberry32 确定性随机，并在生成前校验网格尺寸（1–30）、目标占格数（0 至容量）、目录完整性与 `1×1` 保底条目。编写完整中文 XML 文档注释与关键逻辑注释，确认 Unity 编译通过。
- [x] 1.3 在 `Assets/Editor/tools/BoardGeneration/BoardGenerationVerifier.cs` 中实现生成器单元测试逻辑并注册 `Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成` 菜单，覆盖默认参数（`12×10, 101 格, seed 42`）、空盘、满盘、单行、单列、`1×1`、`30×30`、连续 100 个种子逐格无空洞与同种子复现检查、不同种子差异检查，以及非法参数与缺失 `1×1` 目录异常拒绝检查；在 Unity 中运行验证并确认全部通过。

## 2. 通过接口接入 AuctionFlow、净化同步层并建立场景装配根

- [x] 2.1 修改 `Assets/Scripts/Gameplay/Board/AuctionFlow.cs`，在构造函数中注入 `IBoardGenerator`（做空值校验且不引用任何具体生成器类），新增 `StartRound(BoardGenerationRequest)` 方法通过接口生成棋盘并委托既有 `StartRound(AuctionBoard)` 完成校验、递增局号与四席快照发布，同时保留既有 `StartRound(AuctionBoard)` 重载并更新中文 XML 文档注释。确认 `AuctionFlow.cs` 中无具体生成器或 NGO 同步符号引用。
- [x] 2.2 净化 `Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs` 为纯 NGO 同步桥接：移除 `ServerFlow` 属性及内部 `new AuctionFlow(...)`，公开 `IsServerReady`、`SendSnapshot`、`SendDelta` 及 `SeatResyncRequested`、`ServerReady`、`ServerStopped` 事件，在 `BindSeat` 成功及 `RequestBoardSnapshotRpc` 命中已绑定席位时触发 `SeatResyncRequested`，补充中文 XML 文档注释。确认 `BoardDisclosureSync.cs` 中不再引用 `AuctionFlow`、`IBoardGenerator` 或 `GaplessBoardGenerator`。
- [x] 2.3 新建单局场景唯一装配根 `Assets/Scripts/Gameplay/AuctionMatchBootstrap.cs`，通过 `[SerializeField]` 支持场景显式绑定 `BoardDisclosureSync` 与 `AuctionCollectibleCatalog`，并提供 `AttachSync`、`SetBoardGenerator` 与 `ServerFlow` 访问入口；在服务端就绪时默认装配 `GaplessBoardGenerator` 构造 `AuctionFlow` 并连接 `SnapshotReady`/`DeltaReady`/`SeatResyncRequested` 三条事件线，在停服、停用或切换同步对象时成对反订阅并清空 `ServerFlow`，编写中文 XML 文档注释。确认全项目仅在装配根及验证代码中引用具体生成器，Unity 编译无错误。
- [x] 2.4 在 `BoardGenerationVerifier.cs` 中补充解耦与装配验证：注入自定义假 `IBoardGenerator` 验证无需修改 `AuctionFlow` 即可替换策略并发布四席快照；注入返回 `null` 与含非法目录 ID 的假生成器验证 `AuctionFlow` 拒绝提交且局号不变、不推送快照；验证 `AuctionMatchBootstrap` 的策略替换、事件接线（`SeatResyncRequested` 触发 `ResyncSeat`）与停用反订阅清理。在 Unity 中运行验证并确认全部通过。

## 3. 端到端一致性与开局集成验证

- [x] 3.1 使用项目真实资产 `Assets/Data/SOdata/AuctionCollectibleCatalog.asset` 运行 `Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成`，并对照 `BoardPackingPreview.html` 在 `12×10, 101 格, seed 42` 下的输出，确认 Unity 生成的 46 件物品矩形坐标与宽高顺序与 HTML 预览逐件完全一致，且经 `AuctionFlow.StartRound(request)` 触发的四席开局快照中布局、实例 ID 与目录 ID 均正确同步。
