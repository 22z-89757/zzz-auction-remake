# Tasks

## 1. 提取连接配置

- [x] 1.1 新建 `NetworkConnectionAdapter` 抽象类与 `DirectIpConnectionAdapter` 子类，按现有规则校验 IPv4 和 UDP 端口，保留 Host、Client 和 Server 的 Unity Transport 配置。验证非法地址和端口被拒绝，`0.0.0.0` 只可作监听地址，校验过程中 Transport 配置不变。
- [x] 1.2 将 `NetworkSession` 的启动方法改为接收适配对象，保留原有事件、启动状态、重试流程及清理顺序。验证重复启动、适配器缺失或 Transport 不匹配时不会配置或启动 Transport，并验证启动通知中调用 `Stop` 会取消本次启动。检查新增和改动的类型与方法符合项目中文注释规范。

## 2. 迁移调用并验证联机

- [x] 2.1 新增可复用的 `DirectIpConnectionEntry`，持有会话与 Unity Transport 引用，按输入创建直连适配器并调用对应的会话启动方法。检查入口可独立于测试面板使用，且新增类型和方法符合中文注释规范。
- [x] 2.2 将 `NetworkSmokePanel` 的建房、加入和无界面启动接到直连入口，并通过入口获取会话状态。重新打开 `NetworkSmokeTest`，确认面板只绑定入口，且入口与 `NetworkManager` 指向同一个 Transport。编译并构建 `NetworkSmokeWindows`，确认操作和启动参数仍符合测试说明。
- [x] 2.3 用同一本机上的 Host 和 Client 验证 IP 直连、RPC 请求和计数同步。检查后加入能读取当前值、无效输入和端口占用后能重试，且关闭后可使用同一进程重新建房。
- [x] 2.4 用现有命令行参数启动无界面 Server，确认能监听指定 UDP 端口且没有本地客户端 ID。用两个 Client 加入并验证一个 Client 退出后另一位仍可发送请求和接收同步。
