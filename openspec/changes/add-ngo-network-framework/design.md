# Design

## Context

项目使用 Unity 6000.3.26f1，已安装 NGO 2.14.0，锁文件解析到 Unity Transport 2.7.4。`Assets/Scenes/SampleScene.unity` 为模板场景，项目当前没有通用会话脚本。ElderCogPlay 的 `PlatformRoomSession` 提供参考，其建房和加入入口负责配置 Transport、启动 NGO、处理连接回调。

## Goals / Non-Goals

**Goals**

- 让监听服务器和独立服务器共用一套会话组件，运行模式由启动入口决定。
- 给调用方提供明确的连接状态与生命周期，使会话可以在同一进程内关闭并重新建立。

**Non-Goals**

- 玩法数据格式、玩家身份与席位、正式大厅和公网服务见后续变更。本轮测试场景围绕消息与状态同步编写。

## Decisions

### 一个场景会话组件管理一个 NetworkManager

- 在 `Assets/Scripts/Networking/` 实现 `NetworkSession`，通过序列化引用取得 `NetworkManager` 和 `UnityTransport`。对使用方提供 `StartHost`、`Connect`、`StartServer` 和 `Stop`，以及当前角色、状态、错误、连接 ID 和服务器时间查询。连接 ID 用于当前会话内标识客户端。
- 向调用方提供状态变化通知，以及仅服务端使用的连接加入和离开事件。订阅状态后可以读取当前快照进行首帧显示。只有在本地客户端已连接时才提供本地连接 ID。只有在服务器可用或本地客户端已连接时才返回服务器时间 `NetworkManager.ServerTime.Time`。
- 会话组件拥有 Transport 配置和 NGO 启停。ElderCogPlay 的连接管理方式适合复用其职责边界。本项目目前只有一个测试入口，使用场景组件即可，跨场景常驻与公共模块注册表留到出现相应需求时设计。

### 用 NGO 回调确认生命周期

- 区分 `Offline`、`Starting`、`Connecting`、`Active`、`Stopping`。在启动 NGO 前完成参数验证、订阅回调并记录当前角色，以覆盖 Host 在启动调用中同步触发回调的情况。服务端通过 `OnServerStarted` 确认监听，Host 同时等本地客户端连接完成，客户端根据本地 `ClientConnected` 事件进入 `Active`。
- 用 `OnConnectionEvent` 接收连接变化。服务端根据客户端 ID 维护本次会话的已连接集合。Host 的本地客户端是一个有效成员，独立服务器本身没有成员 ID。客户端侧只用其本地连接或断开事件驱动会话状态。
- `StartClient()` 返回成功后保持连接中。失败优先报告 NGO 提供的原因，缺少具体信息时根据启动失败、Transport 故障、连接超时或断开提供可识别的结果。客户端连接等待受 NGO 和 Transport 的超时约束。
- `Stop`、启动失败和非预期断开走同一清理流程。通过停止回调或在后续帧检查 `IsListening` 与 `ShutdownInProgress` 确认本次会话已关闭，随后移除本次订阅、清空连接集合，再开放重启。状态仍在启动、连接、运行或关闭时，重复启动返回可识别结果。

### 直连与无界面使用同一启动入口

- `UnityTransport.SetConnectionData` 接收经校验的 IPv4 地址与 UDP 端口。测试默认用 `127.0.0.1:7777`。同一局域网测试时，服务端可显式指定可接收局域网流量的监听地址，客户端填写服务端的实际 IPv4 地址并使用同一端口。
- 测试界面的建房按钮进入 Host 模式，加入按钮进入 Client 模式。测试 Player 通过显式 `--network-server` 进入独立服务器模式，可带 `--network-listen-address` 和 `--network-port` 覆盖默认值，支持 Unity 批处理无图形运行。启动和连接结果可从日志读取。普通启动保留界面选择。
- 一个测试 Player 即可验证 Host、Client 和无界面 Server 的入口。Unity Dedicated Server 构建目标和部署编排可在需要发布时接入，同一会话组件可继续使用。

### 在独立测试场景验证原生同步

- 新建 `Assets/Scenes/NetworkSmokeTest.unity`，把连接面板和探针脚本放到测试场景专用目录。测试 Player 可使用保存在 `Assets/` 下的测试构建配置，用其场景列表包含该测试场景。
- 探针是场景内的 `NetworkObject`，附带 `NetworkBehaviour`。它在服务端生成时将测试计数初始化为零，接收已连接客户端发来的无参数 `[Rpc(SendTo.Server)]`，由服务端递增一个所有客户端可读、仅服务端可写的 `NetworkVariable<int>`。客户端在 `OnNetworkSpawn` 读取当前值，在 `OnValueChanged` 刷新显示，在 `OnNetworkDespawn` 解绑。
- 测试界面负责输入地址和端口、显示状态和测试计数、发起操作。无界面实例通过启动参数运行相同的会话和探针。服务端处理依赖 `IsServer` 和连接状态，Host 与独立服务器共享这条路径。
- 后续玩法可以直接用 NGO 的 RPC 和网络变量。当前只有一项同步探针，原生 API 足以覆盖验收。

## Risks / Trade-offs

- **连接启动和连接完成发生在不同时间。** 保持明确的中间状态，并实际验证失败后重试和同一进程第二次启动。
- **监听服务器退出会结束会话。** 客户端收到断开或超时后回到离线。随后可连接新开的会话，也可以连接持续运行的独立服务器实例。
- **测试依赖端口可用及双方地址可达。** 先用回环地址验证，再在同一局域网用显式监听地址验证。记录角色、状态、端口和断开原因以便定位。
