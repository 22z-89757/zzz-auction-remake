# Design

## Context

线索 SO 定义选择条件、数量和揭示效果，藏品 SO 保存目录 ID 对应的品质、价值、尺寸和图标。会话由现有 `NetworkSession` 管理。

## Goals / Non-Goals

`AuctionFlow` 管理开局、授予线索和恢复同步的时机。第一版以固定布局作为输入，未来生成器通过同一个 `StartRound(board)` 入口交付棋盘。购买、竞拍、身份认证和正式 UI 留给后续流程接入。

## Decisions

### 1. 服务端授予线索，客户端维护本地棋盘

```mermaid
classDiagram
    direction LR
    class AuctionFlow {
        +StartRound(board)
        +GrantClue(grantId, clue, audience)
        +ResyncSeat(seat)
    }
    class AuctionBoard {
        +Width
        +Height
        +BoardItems
    }
    class BoardItem {
        +InstanceId
        +CollectibleId
        +Position
        +OccupiedCells
    }
    class ClueResolver {
        +TryResolve(board, clue, knownFields)
    }
    class ClueResult {
        +ItemReveals
        +Statistics
    }
    class BoardDisclosure {
        +GetKnownFields(audience)
        +Apply(grantId, audience, result)
        +CreateSnapshot(board, seat)
    }
    class BoardDisclosureSync {
        <<NetworkBehaviour>>
        -SendBoardSnapshotRpc(snapshot, rpcParams)
        -SendBoardDeltaRpc(delta, rpcParams)
        -RequestBoardSnapshotRpc()
    }
    class BoardSnapshot {
        +RoundId
        +Version
        +Width
        +Height
        +BoardItems
        +RevealedFieldsByItem
        +VisibleClueHistory
    }
    class BoardDelta {
        +RoundId
        +Version
        +AddedFieldsByItem
        +NewClueEntries
    }
    class BoardView {
        +ApplySnapshot(snapshot)
        +ApplyDelta(delta)
        +GetVisibleItems()
    }
    AuctionBoard "1" *-- "*" BoardItem
    AuctionFlow ..> AuctionBoard : 接收布局
    AuctionFlow ..> ClueResolver : 结算
    ClueResolver ..> ClueResult : 生成
    AuctionFlow ..> BoardDisclosure : 提交结果
    BoardDisclosure ..> ClueResult : 读取
    BoardDisclosure ..> BoardSnapshot : 生成
    BoardDisclosure ..> BoardDelta : 按席位生成
    AuctionFlow ..> BoardDisclosureSync : 指定接收者和消息
    BoardDisclosureSync ..> BoardView : 客户端应用
    BoardView --> AuctionBoard : 缓存本局布局
```

每局的实例 ID 在四端一致，允许同一目录 ID 出现多次。服务端持有权威布局、公共记录及四席私密记录。客户端分别保存完整布局、自己的有效标记、已获线索历史和版本。有效标记为公开标记与该席位私密标记的并集。UI 通过 `BoardView` 获取已揭示字段，位置和网格轮廓随 `Outline` 显示，名称和图标随 `Identity` 显示。

### 2. 一个线索结果先结算再提交

服务端通过 `AuctionFlow` 授予线索，接收发放 ID、`AuctionClueCatalog.Entry`、公开范围及私密席位。验证入口可以用同样的接口发放。`ClueResolver` 使用受控随机源选取一次。`Channels` 描述候选渠道，实际公开范围由发放流程决定。

1. `AuctionFlow` 向 `BoardDisclosure` 查询发放 ID，已提交的相同发放直接读取历史。本局内同一个 ID 绑定同一条授予指令。重复使用 ID 且参数不一致时报错。新发放交给 `ClueResolver` 校验规则并计算结果。
2. 先按品类、品质、占格和 `KnownQuality` 筛选。`KnownQuality` 对私密授予使用该席位的有效掩码，对公示使用公开掩码。「最高」或「最多」的阈值都基于同一批筛选候选求值。组合多个极值时取交集，等值候选保留到抽取阶段。
3. 无随机标记时取全部候选。`RandomItems` 抽取不同实例，`RandomCategories` 抽取不同品类并保留该品类中全部合格实例。仅在随机模式读取 `Count`。
4. 对这批目标计算所有效果，并将要增加的逐件标记和已算出的汇总值写入 `ClueResult`。金额总和用 64 位整数，平均值保留总和和件数，显示时再格式化。零目标的件数和总和为零，逐件效果、平均值、最高品质及不足额随机抽取会使整条授予失败。
5. `BoardDisclosure` 一次提交结果、揭示标记及历史，随后由 `AuctionFlow` 通知推送。公示写入公共状态，私密结果写入指定席位。最终披露由服务端调用单独的全盘揭示入口，通过同一增量链路发送全盘揭示标记。

服务端按结构化规则工作。SO 的正文可作为展示提示，发放结果包含真实值，历史回看直接读取已提交的结果，避免重抽和重新统计。现阶段通过同步授予入口完成结算与提交，交易模块接入时可以在同一服务端处理流程内使用试算与提交。

### 3. 三种同步时机

| 时机 | 主机操作 | 客户端操作 |
|---|---|---|
| 开局 | `AuctionFlow.StartRound(board)` 为本局分配局号，在席位绑定且网络对象就绪时向各席发送一次 `BoardSnapshot`。快照含宽高、全体藏品的实例 ID、目录 ID、位置、实际占格，以及本席初始标记和历史。 | `ApplySnapshot` 建立本地布局。静态属性和图标按目录 ID 查本地藏品 SO。未获揭示时 UI 只画空网格。 |
| 正常授予 | 成功提交后，为受影响席位生成 `BoardDelta`。每条逐件变化只有实例 ID 和新增效果标记，同时附上本次新增的线索记录及统计结果。私密授予仅推给获得者，公共授予对同一批目标计算一次，再按各席已有状态和版本发放。 | `ApplyDelta` 按 ID 对标记做按位或，追加本次历史，再通知 UI。纯统计线索可只有一条历史记录；最终全盘揭示可只有逐件标记。 |
| 主动刷新、补同步或重新绑定席位 | `AuctionFlow.ResyncSeat` 发送最新快照，含同一完整布局及该席累计的标记和历史。断开的旧连接解除绑定，新连接由服务端确认席位后才能取得快照。 | 原子替换本局布局、标记、历史与版本，恢复断线期间已提交的结果。 |

`BoardDisclosureSync` 位于 `Assets/Scripts/Gameplay/Board/BoardDisclosureSync.cs`，挂在服务端生成的 `NetworkObject` 上。`SendBoardSnapshotRpc` 与 `SendBoardDeltaRpc` 均由服务端调用，通过 `SendTo.SpecifiedInParams`、`RpcInvokePermission.Server` 和 `RpcTarget.Single` 可靠定向发送，在目标客户端分别调用 `BoardView.ApplySnapshot`、`BoardView.ApplyDelta`。主机本地玩家也使用同一接收路径。

`RequestBoardSnapshotRpc` 用于恢复或手动刷新，采用 `SendTo.Server`。服务端用 `rpcParams.Receive.SenderClientId` 查已绑定席位，然后将请求交给 `AuctionFlow`。开局推送和授予后的推送均由主机主动发起。

### 4. 版本属于局和席位

每次成功提交使每个受影响席位的版本递增一次。公示按各席自己的版本发送，即使某席已知道所有字段，新增的线索历史仍推进其版本。私密授予只推进获得者的版本。

同局增量版本等于本地版本加一时才应用。重复版本及旧局消息直接忽略。缺少初始布局、版本跳号或实例 ID 无法解析时，整条增量暂停应用并请求恢复快照。补同步期间记录已见到的最高版本，若返回的快照仍落后于该版本则继续请求最新状态。局号在本次会话内单调递增，只有快照能建立新局。同局恢复快照可替换同版本状态，早于本地状态的快照丢弃。会话结束清空本地缓存。

## Risks / Trade-offs

- **真实布局可从客户端内存读取。** 这是开局同步全部实例 ID、目录 ID 和位置的直接代价。主机负责随机抽取和结果提交，正常 UI 依照本席标记披露信息。
- **布局依赖一致的本地目录。** 验证各端使用相同藏品资产，相同目录 ID 解析到相同属性。
- **恢复快照可能较大。** 用预计最大布局和线索历史检验可靠传输，记录序列化字节数；正常授予验收时另查增量只包含本次变化。

## Migration Plan

现有 JSON、CSV 和 SO 继续作为配置输入。先用固定棋盘验证开局、增量和恢复三条路径，再由盲盒生成与正式拍卖流程接入。
