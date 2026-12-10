# 项目目录规则

- 项目文件的新增和修改原则上都应在 `Assets/` 目录下进行。
- 未经用户同意，不得在项目根目录新建文件夹。确实需要时，先向用户说明文件夹的用途，获得同意后再创建。

## 修改授权

- 只有用户明确要求执行操作或开始修改时，才可以实施相应改动。用户仅提出问题、征求意见或讨论方案时，只提供分析和建议，不修改任何文件、项目设置或场景。

## Unity MCP

- 本项目的 Unity MCP 地址为 `http://localhost:25014/p/e6d505d3`，对应 [Codex 项目配置](.codex/config.toml) 中的 `ai-game-developer`。
- 查询或操作 Unity 编辑器、场景和资源时，优先直接调用 Unity MCP 工具。当前会话未加载这些工具时，先检查编辑器连接和项目 MCP 配置。

## Unity 编辑器工具菜单

- 项目自制的 Unity 编辑器工具统一放在 `Tools → zzz-auction-remake` 下。使用 `[MenuItem]` 注册时，菜单路径以 `Tools/zzz-auction-remake/` 开头。
- 同一工具有多个操作时，可在该栏目下使用与 `Assets/Editor/tools/` 中工具目录同名的子菜单，例如 `Tools/zzz-auction-remake/AuctionGridSpriteBuilder/`。

## 玩法开发依据

- 后续玩法开发和验收以 [盲盒拍卖玩法规则](docs/auction-gameplay.md) 为准。

## 编码规范

- 编写代码时，使用简明的中文注释说明关键逻辑和设计意图。
- 每个 C# 类型和方法的头部都须用简洁的中文 XML 文档注释（`/// <summary>`）说明功能。数据来源、处理结果的去向或状态变化对功能流程比较重要或对理解功能有帮助时，简要说明。
