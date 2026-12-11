# Proposal

## Why

现有拍卖图鉴以十张场景样例卡展示版式，藏品目录中的全部条目还没有接入，左侧筛选选项也需要驱动列表。玩家需要在拍卖准备和竞拍时按已知特征快速查阅名称、价值和占格形式。

## What Changes

- 让现有拍卖图鉴从 `AuctionCollectibleCatalog` 动态展示全量条目。沿用两列卡片样式，使用一个通用 Prefab 绑定名称、图标、稀有度底色、价值和占格图。
- 左侧按占格形状、稀有度和品类进行多选组合筛选（每组使用 Flag 位掩码，支持组内多选与「全部」复位）。切换时即时更新列表、选中状态和结果平均价值，并提供空结果反馈。
- 为目录预提取紧凑的位掩码筛选表并复用查询结果缓冲，滚动区按可见范围复用卡片，分别控制筛选计算与界面更新开销。

## Capabilities

### New Capabilities

- `auction-catalog` — 拍卖藏品资料浏览、组合筛选与结果统计。

### Modified Capabilities

## Impact

- 涉及 `MainLogicScene` 中的 `AuctionCatalogUI`、左侧 `CatalogFilterUI`、图鉴运行时脚本及一个通用卡片 Prefab。
- 藏品定义沿用现有目录资产。拍卖图鉴作为估价参考，按完整目录显示。玩家实际带出后才解锁的「迷宫诡域」个人收藏进度属于独立玩法。
