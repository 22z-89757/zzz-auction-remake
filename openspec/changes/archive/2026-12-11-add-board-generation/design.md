# Design

## Context

动机见 `proposal.md`；行为契约见 `specs/board-generation/spec.md`。

当前代码现状与约束：

- `AuctionFlow`（`Assets/Scripts/Gameplay/Board/AuctionFlow.cs`）通过构造接收 `AuctionCollectibleCatalog` 与 `System.Random`，仅暴露 `StartRound(AuctionBoard)`，随后构建 `BoardDisclosure` 并向四个席位触发 `SnapshotReady`。
- `BoardDisclosureSync`（`Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`）目前在 `OnNetworkSpawn()` 服务端分支中兼职执行 `new AuctionFlow(...)` 并持有 `ServerFlow` 属性；除此之外全仓库无其他代码直接调用 `BoardDisclosureSync.ServerFlow`。`BoardDisclosureSync.prefab` 当前未预先放置于场景中（`InScenePlaced: 0`），运行期可能以场景物体或动态 `Spawn()` 预制体形式存在。
- 项目已有「场景组件显式接线 + 依赖注入」的工程风格（参考 `DirectIpConnectionEntry` 将具体连接适配器注入只认抽象基类的 `NetworkSession`）。
- `AuctionCollectibleCatalog.asset` 包含 355 条矩形藏品，按 `GridSize`（`X` 为列数、`Y` 为行数）分组的条目数为 `1×1:70`、`1×2:74`、`2×1:76`、`2×2:69`、`2×3:21`、`3×2:22`、`3×3:14`、`3×4:5`、`4×3:4`，与浏览器预览工具 `BoardPackingPreview.html` 的尺寸权重表完全一致。
- 项目当前未对 `Assets/Scripts` 拆分自定义 `.asmdef`，运行时代码均在 `Assembly-CSharp`，编辑器验证工具位于 `Assets/Editor/tools/` 并按约定挂在 `Tools/zzz-auction-remake/` 菜单下。

## Goals / Non-Goals

**Goals:**

- 以 `IBoardGenerator` 接口隔离棋盘生成策略与开局流程，`AuctionFlow` 源码层面零依赖具体生成器实现与 NGO 类型。
- 将 `BoardDisclosureSync` 净化为纯 NGO 同步桥接组件，源码层面零依赖 `AuctionFlow` 与任何棋盘生成器实现。
- 引入单局场景唯一的纯装配根 `AuctionMatchBootstrap`（Composition Root，仅负责依赖装配、事件接线与生命周期清理，不承载玩法规则），避免未来按小模块散落多个薄 Entry，也为后续接入回合状态机或嵌入多策略工厂提供统一装配点。
- 提供默认生成器 `GaplessBoardGenerator`，完整复刻 `BoardPackingPreview.html` 的无空洞扫描填充算法与确定性有种子随机流，并在相同目录与种子下产出一致的矩形布局。
- 保留 `AuctionFlow.StartRound(AuctionBoard)`，确保既有固定棋盘披露测试与同步协议无破坏性回归。
- 提供可重复执行的编辑器自动化验证入口，逐项核对边界条件、多种子无空洞覆盖、与 HTML 预览结果的一致性、接口替换能力以及装配接线清理。

**Non-Goals:**

- 不在本期引入场次配置 SO、盲盒总价值区间预算、品质权重配比、多策略工厂层或线索候选可用性反查。
- 不在 `AuctionMatchBootstrap` 中提前编写 4 回合线索购买、珍贵线索竞拍、抢拍或最终出价等业务状态机。
- 不修改 `AuctionBoard`、`BoardItem`、`BoardDisclosure`、`BoardWire` 或 `BoardView` 的数据结构与网络编码。
- 不引入第三方 DI 容器框架，不在 `Assets/Scripts` 下拆分 `.asmdef`。

## Decisions

### 1. 生成契约与整体依赖边界

在 `Assets/Scripts/Gameplay/Board/IBoardGenerator.cs`（命名空间 `AuctionRemake.Gameplay.Board`）中定义 `BoardGenerationRequest` 与 `IBoardGenerator`，由 `Assets/Scripts/Gameplay/AuctionMatchBootstrap.cs`（命名空间 `AuctionRemake.Gameplay`）作为单局场景唯一装配根连接各层：

```mermaid
classDiagram
    direction LR
    class AuctionMatchBootstrap {
        <<Composition Root>>
        -BoardDisclosureSync disclosureSync
        -AuctionCollectibleCatalog catalog
        -IBoardGenerator boardGenerator
        +AuctionFlow ServerFlow
        +SetBoardGenerator(generator) void
        +AttachSync(sync) void
    }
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
        +ResyncSeat(seat) void
        +event SnapshotReady
        +event DeltaReady
    }
    class BoardDisclosureSync {
        <<NetworkBehaviour / 纯同步>>
        +bool IsServerReady
        +SendSnapshot(seat, snapshot) void
        +SendDelta(seat, delta) void
        +event SeatResyncRequested
        +event ServerReady
        +event ServerStopped
    }
    IBoardGenerator <|.. GaplessBoardGenerator
    IBoardGenerator ..> BoardGenerationRequest
    AuctionFlow --> IBoardGenerator : 仅依赖接口
    AuctionMatchBootstrap ..> GaplessBoardGenerator : 默认装配
    AuctionMatchBootstrap --> AuctionFlow : 创建并注入
    AuctionMatchBootstrap --> BoardDisclosureSync : 监听生命周期并连事件
```

- **`AuctionCollectibleCatalog` 作为 `Generate` 方法参数传入，而非保存在生成器构造中**。
  - 理由：保持生成器无状态，可跨多局或测试安全复用，同时由 `AuctionFlow` 保证生成所用的目录与后续 `StartRound(AuctionBoard)` 校验、`ClueResolver` 结算所用的目录始终是同一份。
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
   - 理由：在使用 `AuctionCollectibleCatalog.asset` 时，相同 `(Columns, Rows, TargetCells, Seed)` 在 Unity 中生成的矩形摆放与 `BoardPackingPreview.html` **逐格完全一致**，方便直接对照验证；同时具体藏品 ID 抽取完全确定，不扰动几何随机流。
   - 备选方案：使用 `System.Random` 或单流共用。未采用，因为不同 .NET/Mono 运行时的 `System.Random` 序列与 JS 不同，无法与 HTML 工具同种子逐件对账。

### 3. `AuctionFlow`、纯同步 `BoardDisclosureSync` 与唯一场景装配根 `AuctionMatchBootstrap`

- **`AuctionFlow` 只引用 `IBoardGenerator`**（`Assets/Scripts/Gameplay/Board/AuctionFlow.cs`）：
  - 构造函数更新为 `public AuctionFlow(AuctionCollectibleCatalog catalog, System.Random random, IBoardGenerator boardGenerator)`，对 `catalog`、`random`、`boardGenerator` 做空值校验。
  - 新增 `public AuctionBoard StartRound(BoardGenerationRequest request)`：调用 `boardGenerator.Generate(request, catalog)` 得到 `board`，再委托给既有 `StartRound(board)` 执行目录 ID 合法性校验、递增局号与四席快照推送，最后返回该 `AuctionBoard`。
  - 若 `boardGenerator` 返回 `null` 或含非法目录 ID，`StartRound(board)` 抛出异常，`state` 与 `RoundId` 保持原值，不发送任何快照。
  - `AuctionFlow.cs` 不出现任何 `GaplessBoardGenerator` 或 `BoardDisclosureSync` / NGO 符号引用。
- **`BoardDisclosureSync` 退回纯 NGO 同步桥接**（`Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`）：
  - 移除 `ServerFlow` 属性及 `new AuctionFlow(...)`，源码中不引用 `AuctionFlow`、`IBoardGenerator` 或 `GaplessBoardGenerator`。
  - 新增只读属性 `public bool IsServerReady => IsSpawned && IsServer;`，并在 `OnNetworkSpawn` 服务端分支触发 `ServerReady`，在 `OnNetworkDespawn` 服务端分支触发 `ServerStopped`。
  - 将 `SendSnapshot(int seat, BoardSnapshot snapshot)` 与 `SendDelta(int seat, BoardDelta delta)` 设为 `public`（内部校验 `IsServerReady` 后再定向发送 RPC）。
  - 新增 `public event Action<int> SeatResyncRequested;`，在 `BindSeat` 成功绑定新席位后以及 `RequestBoardSnapshotRpc` 查到已绑定席位后触发，交由外部订阅者驱动补同步。
- **单局场景唯一装配根 `AuctionMatchBootstrap`**（`Assets/Scripts/Gameplay/AuctionMatchBootstrap.cs`）：
  - 采用 Pure DI（手写装配根）模式，**只做对象装配、事件连线和生命周期解绑，不写业务规则**。
  - 通过 `[SerializeField] private BoardDisclosureSync disclosureSync;` 与 `[SerializeField] private AuctionCollectibleCatalog catalog;` 支持场景直接拖拽接线；同时提供 `public void AttachSync(BoardDisclosureSync sync)` 支持动态 `Spawn()` 预制体接入，以及 `public void SetBoardGenerator(IBoardGenerator generator)` 供测试或上层替换策略。
  - 在 `OnEnable` 或 `AttachSync` 时订阅 `disclosureSync.ServerReady` 与 `disclosureSync.ServerStopped`；若此时 `disclosureSync.IsServerReady` 已为 `true`，立即执行服务端装配。
  - 服务端装配（`AssembleServer`）：使用 `boardGenerator ?? new GaplessBoardGenerator()` 构造 `ServerFlow = new AuctionFlow(catalog, new System.Random(), generator)`，并连接三条事件线：
    - `ServerFlow.SnapshotReady += disclosureSync.SendSnapshot;`
    - `ServerFlow.DeltaReady += disclosureSync.SendDelta;`
    - `disclosureSync.SeatResyncRequested += ServerFlow.ResyncSeat;`
  - 服务端停服或组件停用/切换同步对象时（`TeardownServer`）：成对反订阅上述三条事件并清空 `ServerFlow`，避免悬挂订阅与重复推送。
  - **为什么选择单一场景装配根，而非按功能拆多个薄 Entry 或让 `BoardDisclosureSync` 兼职装配**：
    - 备选方案 1（由 `BoardDisclosureSync` 兼职创建 `AuctionFlow` 并 `new GaplessBoardGenerator()`）：把网络同步层与业务生成策略耦在一起，后续加回合流程时会继续膨胀。
    - 备选方案 2（为棋盘、线索商店、出价各自建 `XxxEntry`）：同局玩法模块共享 `AuctionFlow` 与目录，多入口会造成入口间交叉依赖和初始化顺序失控。
    - 备选方案 3（本期即引入工厂模式或第三方 DI 容器）：当前仅有 1 种生产策略和少量对象，手写唯一装配根最轻量且编译期安全；未来出现多场次多策略时，只需在 `AuctionMatchBootstrap` 内将 `new GaplessBoardGenerator()` 替换为工厂调用（或迁移至 VContainer `LifetimeScope`），底层业务与同步代码零改动。

### 4. 自动化验证入口

- 在 `Assets/Editor/tools/BoardGeneration/BoardGenerationVerifier.cs` 下提供验证逻辑，并按项目规范注册 `[MenuItem("Tools/zzz-auction-remake/BoardGeneration/验证棋盘生成")]`，覆盖：
  1. 默认参数（`12×10, 101 格, seed 42`）与 `BoardPackingPreview.html` 同种子（`seed = 42`）几何矩形序列一致性核对；
  2. 空盘（`0 格`）、满盘（`120 格`）、单行（`12×1` 满/部分）、单列（`1×10` 满/部分）、`1×1`、`30×30` 边界校验；
  3. 默认尺寸下连续至少 100 个种子（`1..100`）逐格覆盖检查、同种子复现检查与不同种子差异性检查；
  4. 非法参数与缺失 `1×1` 藏品目录的异常拒绝检查；
  5. `AuctionFlow` 注入自定义假 `IBoardGenerator` 的接口替换测试、非法返回值拒绝提交测试，以及四席快照发布测试；
  6. `AuctionMatchBootstrap` 装配、策略替换、事件接线（含 `SeatResyncRequested` 路由到 `ResyncSeat`）及停用解绑清理验证。
- 所有新增和修改的 C# 类型与方法遵循项目规范，编写简洁的中文 XML 文档注释（`/// <summary>`）及关键逻辑中文注释。

## Risks / Trade-offs

- **风险：32 位浮点/无符号转换在 C# 与 JS 间产生微小舍入差异导致与 HTML 布局漂移** → 缓解：在 C# 中严格使用 `uint` 按位运算实现 Mulberry32（与 JS `>>> 0` 和 `Math.imul` 等价），并在验证脚本中把 `seed = 42` 的完整 46 件矩形坐标与尺寸序列与 HTML 实际输出做精确断言核对。
- **风险：移除 `BoardDisclosureSync.ServerFlow` 影响未登记的外部调用点或动态 Spawn 顺序** → 缓解：已检索全仓库，确认无外部脚本访问 `BoardDisclosureSync.ServerFlow`；`AuctionMatchBootstrap` 同时支持场景序列化引用与 `AttachSync` 动态绑定，并处理「先就绪后绑定」与「先绑定后就绪」两种时序。
- **风险：未来目录中新增异形（非满矩形，`GridSize.x * GridSize.y != OccupiedCells`）藏品会触发校验拒绝** → 缓解：当前 `GaplessBoardGenerator` 明确以固定朝向满矩形为前提并快速失败报错；未来若支持异形藏品，可通过实现新的 `IBoardGenerator` 策略并在 `AuctionMatchBootstrap` 中替换（或通过工厂按场次选择），无需改动 `AuctionFlow` 与 `BoardDisclosureSync`。
