# NGO 联机测试

打开 `Assets/Scenes/NetworkSmokeTest.unity` 后进入 Play Mode，即可操作测试面板。在 Unity 的 Build Profiles 中选择 `NetworkSmokeWindows`，构建 Windows Player 到项目外的目录。同一台电脑可同时运行 Editor 和 Player，也可打开多个 Player。

## 监听服务器

1. 两个实例的地址都填 `127.0.0.1`，UDP 端口都填 `7777`。第一个实例点 **Create Host**，第二个点 **Join**。
2. 界面显示 `Active` 后，任一端点 **Add 1**，两端应显示相同的共享计数和各自的连接 ID。此时再开一个实例加入，应直接看到当前计数。
3. 客户端点 **Disconnect** 后，其他端可继续同步。Host 点 **Disconnect** 后，所有客户端回到 `Offline`。同一个 Host 再次开房时，共享计数从零开始。

## 无界面服务器

将下方的 `NetworkSmoke.exe` 替换为构建时指定的文件名。在构建输出目录运行以下 PowerShell 命令。

```powershell
.\NetworkSmoke.exe -batchmode -nographics --network-server --network-listen-address 127.0.0.1 --network-port 7780 -logFile NetworkSmokeServer.log
```

`--network-server` 启用独立服务器。省略监听地址和端口时，默认使用 `127.0.0.1:7777`。日志中出现 `Server Active local=none` 后，用两个普通 Player 通过 `127.0.0.1:7780` 加入。两端可以提交计数请求。退出其中一个客户端后，另一端仍能更新计数。

## 局域网验收

同一局域网的两台设备上，在 Host 面板的地址栏填写 `0.0.0.0` 后创建会话，或者用该地址启动无界面服务器。客户端填写服务器设备的局域网 IPv4 地址，双方使用同一 UDP 端口。检查两端都进入 `Active`，客户端点 **Add 1** 后，双方显示同一计数。无界面服务器可通过日志核对加入与离开事件。

## 本次验证结果

- Windows 本机使用回环地址完成 Host 和两个 Client 的验证，涵盖无效地址、无效端口、端口占用、重复启动、连接失败后重试、后加入同步、关闭和再次开房。重新开房后计数归零，连接事件未重复。
- Windows 本机使用另一个 UDP 端口运行无界面 Server 和两个 Client。服务器自身没有本地客户端 ID。一个 Client 退出后，另一位仍能将计数更新到 2。
- 双设备局域网待验证。当前环境只有一台可用于测试的设备。
