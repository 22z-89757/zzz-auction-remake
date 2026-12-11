# Design

## Context

`NetworkSession.StartSession` 目前先校验 IPv4 和端口，再订阅 NGO 回调并发布启动状态，最后配置 Unity Transport 并启动 NGO。配置提取后要保持这一顺序。`NetworkSmokePanel` 是当前唯一的启动调用方，负责从界面或命令行读取地址与端口。`NetworkSmokeTest` 已在 Inspector 中把 Unity Transport 配给 NGO 的 `NetworkManager`。

## Goals / Non-Goals

- 让连接方案只负责提供和配置 NGO Transport。会话层继续负责角色、事件、服务器时间和清理。
- 由可复用的连接入口装配适配器。场景通过序列化引用接线，测试面板和正式场景可以使用同一套连接代码。
- 扩展边界限于当前连接启动流程。异步服务请求、额外资源释放、运行中切换方案，以及 Steam 和 Relay 的实现由未来接入它们的变更设计。

## Decisions

### 一个抽象类，一个直连子类

在 `Assets/Scripts/Networking/` 下新增普通 C# 抽象类 `NetworkConnectionAdapter` 与 `DirectIpConnectionAdapter`。基类提供通用的 `NetworkTransport` 引用、按 `NetworkSessionRole` 校验配置并返回失败原因的方法，以及按角色应用连接配置的方法。校验阶段只读，配置阶段同步执行。`DirectIpConnectionAdapter` 用构造参数保存本次尝试的 Unity Transport、地址和端口。

直连入口按每次启动的参数构造一个适配对象。所有新增 C# 类型和方法使用简洁的中文 XML 文档注释，关键流程补充简明中文注释。

### 直连参数与 Unity Transport 配置归直连子类

- 移入现有地址校验规则。地址先去除首尾空白，要求标准点分十进制 IPv4。Host 和 Server 可填 `0.0.0.0` 监听所有接口，Client 需填写实际 IPv4 地址。端口范围为 `1–65535`。
- 配置时保留 `SetConnectionData(true, ...)` 语义。Client 使用输入的目标地址和端口。Host 和 Server 使用 `127.0.0.1` 作为传输配置中的目标地址，并显式传入用户指定的监听地址。

### NetworkSession 驱动会话

1. `StartHost(adapter)`、`Connect(adapter)`、`StartServer(adapter)` 进入同一启动流程。先检查本进程没有活跃或正在清理的会话，再确认适配器提供的 Transport 与 `NetworkManager` 当前配置一致。
2. 先校验连接配置。校验失败时返回可读错误，保留离线状态，也不修改 Transport。校验通过后占用会话并订阅回调，再发布 `Starting` 或 `Connecting`。
3. 如果状态监听者此时取消启动，按既有流程清理。否则由适配器应用配置，由 `NetworkManager` 启动对应角色。`NetworkSession` 继续通过 NGO 回调确认就绪。配置异常或启动失败仍进入统一清理流程，完成后允许重试。会话通用的错误提示使用 Transport 和连接术语，IP、UDP 输入错误由直连适配器提供。

`NetworkSession` 只引用抽象基类和 NGO 通用类型。适配器对象仅用于本次启动，不持有活动会话，也不订阅 NGO 回调。这样仍有一个位置负责启停和成员事件。

### 由可复用的直连入口组装连接

- 在 `Assets/Scripts/Networking/` 下新增 `DirectIpConnectionEntry` 组件，通过序列化字段接入 `NetworkSession` 和已有的 Unity Transport。入口接收地址与端口，创建 `DirectIpConnectionAdapter`，再调用对应的会话启动方法。连接参数校验和 Transport 配置仍由适配器完成。
- `NetworkSmokePanel` 把界面或无界面命令行解析出的地址与端口交给入口。面板通过入口提供的会话引用读取状态、订阅事件和请求退出，继续用现有计数器验证同步。面板只需引用入口，适配器与 Transport 的具体类型由连接代码负责。
- `NetworkSmokeTest` 把现有 Unity Transport 绑定给直连入口和 `NetworkManager`，再把入口绑定给测试面板。同一个入口组件可装配到其他场景，所需依赖均通过引用提供。测试面板和场景路径只出现在测试代码或资产中。

## Risks / Trade-offs

- **场景引用迁移遗漏。** 保存并重新打开测试场景，核对面板引用直连入口，入口与 `NetworkManager` 使用同一个 Transport，并从 Windows Player 验证两种服务端启动入口。
- **前置校验改变失败后的会话状态。** 回归无效地址、非法端口、错误 Transport 引用、端口占用和取消。验证调用失败后仍能用正确配置启动。
- **公共启动签名需要迁移。** 同次修改让三处旧调用经直连入口启动，编译验证所有调用点。
