# Tasks

## 1. 定义棋盘生成接口与默认无空洞生成器

- [ ] 1.1 在 `Assets/Scripts/Gameplay/Board/IBoardGenerator.cs` 中定义 `BoardGenerationRequest` 只读结构体与 `IBoardGenerator` 接口，并编写符合项目规范的中文 XML 文档注释。确认类型仅依赖 `AuctionCollectibleCatalog` 与 `AuctionBoard` 且 Unity 编译无错误。
- [ ] 1.2 在 `Assets/Scripts/Gameplay/Board/GaplessBoardGenerator.cs` 中实现 `IBoardGenerator`，复刻 `BoardPackingPreview.html` 的前 N 格无空洞扫描逻辑、目录按 `GridSize` 分桶权重与双流 Mulberry32 确定性随机，并在生成前校验网格尺寸（1–30）、目标占格数（0 至容量）、目录完整性与 `1×1` 保底条目。编写完整中文 XML 文档注释与关键逻辑注释，确认 Unity 编译通过。
- [ ] 1.3 在 `Assets/Editor/tools/BoardGeneration/BoardGenerationVerifier.cs` 中实现生成器单元测试逻辑并注册 `Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成` 菜单，覆盖默认参数（`12×10, 101 格, seed 42`）、空盘、满盘、单行、单列、`1×1`、`30×30`、连续 100 个种子逐格无空洞与同种子复现检查、不同种子差异检查，以及非法参数与缺失 `1×1` 目录异常拒绝检查；在 Unity 中运行验证并确认全部通过。

## 2. 通过接口接入 AuctionFlow 与服务端装配点

- [ ] 2.1 修改 `Assets/Scripts/Gameplay/Board/AuctionFlow.cs`，在构造函数中注入 `IBoardGenerator`（做空值校验且不引用任何具体生成器类），新增 `StartRound(BoardGenerationRequest)` 方法通过接口生成棋盘并委托既有 `StartRound(AuctionBoard)` 完成校验、递增局号与四席快照发布，同时保留既有 `StartRound(AuctionBoard)` 重载并更新中文 XML 文档注释。确认 `AuctionFlow.cs` 中无具体生成器符号引用。
- [ ] 2.2 修改 `Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`，增加可替换的 `IBoardGenerator` 注入入口（如 `SetBoardGenerator`），在 `OnNetworkSpawn` 服务端分支中默认装配 `GaplessBoardGenerator` 并注入 `AuctionFlow`，补充中文 XML 文档注释。确认全项目仅在装配点及测试中引用具体生成器，Unity 编译无错误。
- [ ] 2.3 在 `BoardGenerationVerifier.cs` 中补充 `AuctionFlow` 接口解耦验证：注入自定义假 `IBoardGenerator` 验证无需改 `AuctionFlow` 即可替换生成策略并向四席发布快照；注入返回 `null` 与含非法目录 ID 的假生成器验证 `AuctionFlow` 拒绝提交且局号不变、不推送快照。在 Unity 中运行验证并确认全部通过。

## 3. 端到端一致性与联机开局集成验证

- [ ] 3.1 使用项目真实资产 `Assets/Data/SOdata/AuctionCollectibleCatalog.asset` 运行 `Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成`，并对照 `BoardPackingPreview.html` 在 `12×10, 101 格, seed 42` 下的输出，确认 Unity 生成的 46 件物品矩形坐标与宽高顺序与 HTML 预览逐件完全一致，且经 `AuctionFlow.StartRound(request)` 触发的四席开局快照中布局、实例 ID 与目录 ID 均正确同步。
