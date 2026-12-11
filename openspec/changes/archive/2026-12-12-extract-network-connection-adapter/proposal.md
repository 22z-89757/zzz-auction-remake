# Proposal

## Why

目前 `NetworkSession` 同时管理 NGO 会话和 IPv4 直连配置。提取连接适配层后，后续可以在同一套会话生命周期上接入其他连接方式。

## What Changes

- 引入一个抽象连接适配类，用一个 IP 直连子类承接 IPv4、UDP 端口校验和 Unity Transport 配置。
- 让 `NetworkSession` 通过适配类准备连接，再统一启动 Host、Client 或 Server 并处理连接事件、服务器时间、退出和重试。
- 提供可复用的 IP 直连入口，集中持有 Unity Transport 引用和创建适配对象。测试面板向入口提交地址、端口和启动操作，并读取会话状态。
- 保留测试面板的 IP 与端口输入、无界面服务器启动参数和现有同步流程。本轮实现范围为 IP 直连。

## Capabilities

### New Capabilities

### Modified Capabilities

现有 `network-session` 主规范继续作为验收依据。本次为内部重构，使用 `skip_specs: true`。

## Impact

- **BREAKING（项目内部 C# 调用）** `NetworkSession` 的三个启动方法将从接收地址和端口改为接收连接适配对象。测试面板的建房、加入和无界面启动改为调用直连入口。
- 测试场景将把现有的 Unity Transport 绑定到直连入口，并让测试面板引用该入口。构建配置和现有依赖可直接复用。
