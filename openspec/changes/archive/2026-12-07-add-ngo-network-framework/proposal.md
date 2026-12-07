# Proposal

## Why

项目已引入 Netcode for GameObjects（NGO），需要一套可独立运行和验证的联机基础。先验证房主建房、客户端直连和服务端同步，后续玩法可沿用同一套会话接口接入监听服务器或独立服务器。

## What Changes

- 用 NGO 和 Unity Transport 提供单会话的启动与停止，支持监听服务器、直连客户端和无界面的独立服务器启动。
- 提供连接状态、本地连接 ID、服务端加入与离开通知，以及已建立会话的服务器时间。
- 在独立的网络测试场景中验证客户端 RPC、服务端写入同步状态和后加入客户端读取当前状态。
- 本轮框架范围限于网络会话和测试。竞价、回合、游戏席位、经济与结算属于后续玩法模块。房间发现、Relay、账号、断线恢复和公网部署留待各自的变更。

## Capabilities

### New Capabilities

- `network-session` 提供 NGO 会话的启动、直连、连接状态、服务器时间和生命周期，涵盖两种服务端运行模式。

### Modified Capabilities

## Impact

- Unity 6000.3 项目已有 NGO 2.14.0 和 Unity Transport，直接复用。
- 网络运行时和独立的连接测试场景位于 `Assets/`。未来玩法模块可在其基础上使用 NGO 的 RPC 和状态同步。
