# Design

## Context

动机见 `proposal.md`；行为契约见 `specs/board-generation/spec.md`。

当前代码现状与约束：

- `AuctionFlow`（`Assets/Scripts/Gameplay/Board/AuctionFlow.cs`）通过构造接收 `AuctionCollectibleCatalog` 与 `System.Random`，仅暴露 `StartRound(AuctionBoard)`，随后构建 `BoardDisclosure` 并向四个席位触发 `SnapshotReady`。
- `BoardDisclosureSync`（`Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`）是目前唯一的 `AuctionFlow` 装配点，在 `OnNetworkSpawn()` 的服务端分支创建 `ServerFlow`。
- `AuctionCollectibleCatalog.asset` 包含 355 条矩形藏品，按 `GridSize`（`X` 为列数、`Y` 为行数）分组的条目数为 `1×1:70`、`1×2:74`、`2×1:76`、`2×2:69`、`2×3:21`、`3×2:22`、`3×3:14`、`3×4:5`、`4×3:4`，与浏览器预览工具 `BoardPackingPreview.html` 的尺寸权重表完全一致。
- 项目当前未对 `Assets/Scripts` 拆分自定义 `.asmdef`，运行时代码均在 `Assembly-CSharp`，编辑器验证工具位于 `Assets/Editor/tools/` 并按约定挂在 `Tools/zzz-auction-remake/` 菜单下。

## Goals / Non-Goals

**Goals:**

- 以 `IBoardGenerator` 接口隔离棋盘生成策略与开局流程，`AuctionFlow` 源码层面零依赖具体生成器实现。
- 提供默认生成器 `GaplessBoardGenerator`，完整复刻 `BoardPackingPreview.html` 的无空洞扫描填充算法与确定性有种子随机流，并在相同目录与种子下产出一致的矩形布局。
- 保留 `AuctionFlow.StartRound(AuctionBoard)`，确保既有固定棋盘披露测试与同步协议无破坏性回归。
- 提供可重复执行的编辑器自动化验证入口，逐项核对边界条件、多种子无空洞覆盖、与 HTML 预览结果的一致性以及接口替换能力。

**Non-Goals:**

- 不在本期引入场次配置 SO、盲盒总价值区间预算、品质权重配比或线索候选可用性反查。
- 不修改 `AuctionBoard`、`BoardItem`、`BoardDisclosure`、`BoardWire` 或 `BoardView` 的数据结构与网络编码。
- 不在 `Assets/Scripts` 下拆分 `.asmdef`。

## Decisions

### 1. 生成契约：`IBoardGenerator` 与 `BoardGenerationRequest`

在 `Assets/Scripts/Gameplay/Board/IBoardGenerator.cs`（命名空间 `AuctionRemake.Gameplay.Board`）中定义：

```mermaid
classDiagram
    direction LR
    class BoardGenerationRequest {
        <<readonly struct>>
        +int Columns
        +int Rows
        +int TargetCells
        +int Seed
    }
    class IBoardGenerator {
        <<interface>>
        +Generate(request, catalog) AuctionBoard
    }
    class GaplessBoardGenerator {
        +Generate(request, catalog) AuctionBoard
    }
    class AuctionFlow {
        -IBoardGenerator boardGenerator
        +StartRound(request) AuctionBoard
        +StartRound(board) void
    }
    class BoardDisclosureSync {
        -IBoardGenerator boardGenerator
        +SetBoardGenerator(generator) void
    }
    IBoardGenerator <|.. GaplessBoardGenerator
    IBoardGenerator ..> BoardGenerationRequest
    AuctionFlow --> IBoardGenerator : 仅依赖接口
    BoardDisclosureSync ..> GaplessBoardGenerator : 默认装配
    BoardDisclosureSync --> AuctionFlow : 注入接口
```

- **`AuctionCollectibleCatalog` 作为 `Generate` 方法参数传入，而非保存在生成器构造中**。
  - 理由：保持生成器无状态，可跨多局或多线程/测试安全复用，同时由 `AuctionFlow` 保证生成所用的目录与后续 `StartRound(AuctionBoard)` 校验、`ClueResolver` 结算所用的目录始终是同一份。
  - 备选方案：把 `catalog` 注入具体生成器构造函数。未采用，因为会把目录所有权拆成两处，后续替换实现时容易出现生成器与流程持有不同目录的不一致风险。
- **`BoardGenerationRequest` 使用值类型结构封装四项输入**（`Columns`、`Rows`、`TargetCells`、`Seed`）。
  - 理由：与预览工具输入一一对应，调用点语义清晰；后续若需扩展场次或预算参数，可在请求结构或新的配置契约上演进而不影响 `AuctionFlow` 与接口的基本调用形态。

### 2. 默认实现：`GaplessBoardGenerator` 与双流 Mulberry32

在 `Assets/Scripts/Gameplay/Board/GaplessBoardGenerator.cs` 中实现 `IBoardGenerator`：

1. **输入与目录前置校验**：
   - 校验 `catalog != null`、`Columns` 与 `Rows` 在 `1..30` 之间、`TargetCells` 在 `0..(Columns * Rows)` 之间。
   - 遍历 `catalog.Entries`，校验每个条目满足 `GridSize.x > 0`、`GridSize.y > 0` 且 `GridSize.x * GridSize.y == OccupiedCells`，按 `GridSize` 分桶并按 `(width, height)` 升序排序（对应 `1×1, 1×2, 2×1, 2×2, 2×3, 3×2, 3×3, 3×4, 4×3`）。
   - 当 `TargetCells == 0` 时直接返回空 `AuctionBoard(Columns, Rows, Array.Empty<BoardItem>())`；当 `TargetCells > 0` 时要求目录中至少存在一件 `1×1` 藏品，否则立即抛出 `ArgumentException` / `InvalidOperationException`。
2. **目录驱动的尺寸权重**：
   - 每个尺寸桶的相对权重直接取该桶的条目数量。在当前 `AuctionCollectibleCatalog.asset` 上，桶顺序和权重与 `BoardPackingPreview.html` 的 `CATALOG_SIZE_WEIGHTS` 完全一致；在自定义测试目录上也能自动生效，无需硬编码频次。
3. **无空洞扫描与落子**：
   - 维护长度 `Columns * Rows` 的 `bool[] occupied` 与单调递增游标 `cursor`（`0 .. TargetCells - 1`）。
   - 每次跳过已占格，取 `x = cursor % Columns`、`y = cursor / Columns` 为新物品左上角。
   - 筛选满足不越棋盘边界、每行最右格索引 `< TargetCells` 且覆盖格全未占用的尺寸桶；按桶权重抽取尺寸，再从该桶中均匀抽取一件 `Entry`。
   - 分配从 `1` 递增的 `InstanceId`，填入 `Position = new Vector2Int(x, y)` 与所有占格坐标 `OccupiedCells`，标记 `occupied`，推进 `cursor`。
4. **双流确定性 Mulberry32 伪随机数**：
   - 在生成器内部实现与 `BoardPackingPreview.html` 逐位一致的 32 位种子混合（`normalizeSeed`）与 Mulberry32 算法（使用 `uint` 无符号运算，避免有符号右移差异）。
   - `layoutRng` 使用原始 `request.Seed`，**只用于抽取矩形尺寸**；`entryRng` 使用派生种子（如 `unchecked(request.Seed ^ 0x517cc1b7)`），**只用于在同一尺寸桶内抽取具体 `CollectibleId`**。
   - 理由：这样在使用 `AuctionCollectibleCatalog.asset` 时，相同 `(Columns, Rows, TargetCells, Seed)` 在 Unity 中生成的矩形摆放与 `BoardPackingPreview.html` **逐格完全一致**，方便直接肉眼比对和自动化对照；同时具体藏品 ID 的抽取也是完全确定性的，不会扰动几何随机流。
   - 备选方案：使用 `System.Random` 或单流共用。未采用，因为不同 .NET/Mono 运行时的 `System.Random` 序列与 JS 不同，无法与 HTML 工具同种子逐件对账。

### 3. `AuctionFlow` 解耦与 `BoardDisclosureSync` 装配

- **`AuctionFlow` 只引用 `IBoardGenerator`**：
  - 构造函数更新为 `public AuctionFlow(AuctionCollectibleCatalog catalog, System.Random random, IBoardGenerator boardGenerator)`，对 `catalog`、`random`、`boardGenerator` 做空值校验。
  - 新增 `public AuctionBoard StartRound(BoardGenerationRequest request)`：调用 `boardGenerator.Generate(request, catalog)` 得到 `board`，再委托给既有 `StartRound(board)` 执行目录 ID 合法性校验、递增局号与四席快照推送，最后返回该 `AuctionBoard`。
  - 若 `boardGenerator` 返回 `null` 或含非法目录 ID，`StartRound(board)` 抛出异常，`state` 与 `RoundId` 保持原值，不发送任何快照。
  - `AuctionFlow.cs` 不出现任何 `GaplessBoardGenerator` 符号引用。
- **`BoardDisclosureSync` 负责默认装配与可选替换**：
  - 增加 `private IBoardGenerator boardGenerator;` 字段及 `public void SetBoardGenerator(IBoardGenerator generator)`（在服务端生成 `ServerFlow` 前可由上层或测试注入替代策略；若未显式注入，`OnNetworkSpawn` 默认使用 `new GaplessBoardGenerator()`）。
  - 构造 `ServerFlow = new AuctionFlow(catalog, new System.Random(), boardGenerator ?? new GaplessBoardGenerator())`。

### 4. 自动化验证入口

- 在 `Assets/Editor/tools/BoardGeneration/BoardGenerationVerifier.cs` 下提供验证逻辑，并按项目规范注册 `[MenuItem("Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成")]`，同时覆盖：
  1. 默认参数（`12×10, 101 格, seed 42`）与 `BoardPackingPreview.html` 同种子（如 `seed = 42`）几何矩形序列一致性核对；
  2. 空盘（`0 格`）、满盘（`120 格`）、单行（`12×1` 满/部分）、单列（`1×10` 满/部分）、`1×1`、`30×30` 边界校验；
  3. 默认尺寸下连续至少 100 个种子（`1..100`）逐格覆盖检查、同种子复现检查与不同种子差异性检查；
  4. 非法参数与缺失 `1×1` 藏品目录的异常拒绝检查；
  5. `AuctionFlow` 注入自定义假 `IBoardGenerator` 的接口替换测试、非法返回值拒绝提交测试，以及开局四席快照发布测试。
- 所有新增和修改的 C# 类型与方法遵循项目规范，编写简洁的中文 XML 文档注释（`/// <summary>`）及关键逻辑中文注释。

## Risks / Trade-offs

- **风险：32 位浮点/无符号转换在 C# 与 JS 间产生微小舍入差异导致与 HTML 布局漂移** → 缓解：在 C# 中严格使用 `uint` 按位运算实现 Mulberry32（与 JS `>>> 0` 和 `Math.imul` 等价），并在验证脚本中把 `seed = 42` 的若干关键矩形坐标/尺寸与 HTML 实际输出做精确断言核对。
- **风险：未来目录中新增异形（非满矩形，`GridSize.x * GridSize.y != OccupiedCells`）藏品会触发校验拒绝** → 缓解：当前 `GaplessBoardGenerator` 明确以固定朝向满矩形为前提并快速失败报错；未来若支持异形藏品，可通过实现新的 `IBoardGenerator` 策略平滑替换，无需改动 `AuctionFlow`。
- **风险：`AuctionFlow` 构造签名变更影响外部调用点** → 缓解：经检索当前仓库仅 `BoardDisclosureSync.cs` 一处调用 `new AuctionFlow(...)`，同次修改同步更新并验证编译通过。
