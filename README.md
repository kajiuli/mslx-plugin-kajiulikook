# Kajiuli KOOK 互通

把 KOOK 频道和 MSLX 里的 Minecraft 服务器接起来。开服停服通知、玩家进退播报、聊天互通、跨服执行命令、KOOK 账号绑定、爱发电订单领奖，全部跑在插件里 —— 不用再单开 6298 面板，也不用挂一个 Node 常驻进程。

- 插件 ID：`mslx-plugin-kajiuli-kook`
- 菜单入口：左侧菜单「KOOK 互通」
- 接口前缀：`/api/plugin/mslx-plugin-kajiuli-kook/kook/`
- 最低 SDK：1.8.0（开发用 1.8.2）

## 安装

1. `dotnet build -c Release`（前端产物会作为嵌入资源打进 dll）。
2. 把 `bin/Release/net10.0/MSLX.Plugin.KajiuliKook.dll` 放进 `MSLXData/DaemonData/Plugins/`。
3. 重启 MSLX（宿主在启动时扫描插件目录，投放后不重启不会加载）。
4. 左侧菜单出现「KOOK 互通」，进去填机器人 Token 和服务器 ID。

数据目录：`MSLXData/DaemonData/PluginsData/mslx-plugin-kajiuli-kook/`
（`config.json`、`bindings.json`、`claimed-orders.json`，字段名与旧 Node 版兼容，旧配置可直接搬）

## 需要先配好的东西

| 项目 | 说明 |
| --- | --- |
| 机器人 Token | KOOK 开发者后台 → 机器人 → Token |
| 服务器 ID（Guild） | KOOK 服务器设置里复制 |
| 主人 ID | 你的 KOOK 用户 ID，拥有全部管理命令 |
| 频道 ID | 每个 MSLX 实例分别填：互通频道、通知频道、命令频道 |
| 机器人权限 | 至少要有「查看频道」「发送消息」「管理消息」（通知频道清玩家发言需要） |

## 三个频道的分工

- **通知频道**：只放系统播报（开服/停服/崩溃/进退服/在线人数）。玩家在这里发言会被机器人删除，保持公告区干净。和互通/命令频道填成同一个时不会删。
- **互通频道**：KOOK 消息转发进 MC（`[KOOK] 名字: 内容`），MC 聊天转发回 KOOK。
- **命令频道**：在这里发命令不用带 `/` 前缀，直接说 `状态` 就行。

## 命令

所有命令在互通频道用 `/` 前缀触发，或直接在命令频道裸写。

| 命令 | 别名 | 作用 |
| --- | --- | --- |
| `/help` | 帮助、? | 命令列表 |
| `/status` | 状态 | 各实例运行状态、在线人数 |
| `/list` | 玩家 | 当前在线玩家 |
| `/bind <正版ID>` | 绑定 | 把 KOOK 账号绑到 MC 通行证 |
| `/unbind` | 解绑 | 解除绑定 |
| `/whoami` | 我是谁 | 看自己的绑定信息 |
| `/say <内容>` | 说话 | 以机器人身份在 MC 里说话 |
| `/cmd <命令>` | 命令、执行 | 以控制台身份执行 MC 命令（白名单内） |
| `/start` | 开服 | 启动对应实例 |
| `/stop` | 停服、关服 | 停止对应实例 |
| `/restart` | 重启 | 重启对应实例 |
| `/msgtype` | 消息、格式 | 切换机器人消息格式（卡片/富文本/纯文字） |

批量命令支持 `xN` 写法，例如 `/say 你好 x3`。

## 消息格式

默认发卡片，卡片发不出去（权限或格式问题）自动降到富文本，再不行降纯文字；卡片连续失败会熔断 10 分钟，直接用富文本，避免刷屏报错。

外观在面板里可调：主题色（primary/success/warning/danger/info/secondary）、尺寸（sm/lg）、标题、自定义色值。

## 从旧 Node 版迁移

- `config.json`：`kook` 段和 `pcl` 段字段名一致，可以整段复制；`servers` 需要按 MSLX 实例（数字 ID）重建。
- `bindings.json`、`claimed-orders.json`：格式完全一致，直接拷进插件数据目录。
- 旧的 TCP 桥（5701）和 Bukkit 端插件可以退役，插件直接走 MSLX 的事件和控制台接口。

## 开发

```powershell
# 环境里若有全局 Version 变量会干扰 NuGet 解析，先清掉
Remove-Item Env:Version -ErrorAction SilentlyContinue

cd Frontend; npm install --legacy-peer-deps; npm run build
cd ..; dotnet build -c Release
```

改前端后必须重新 `dotnet build -c Release`，否则 dll 里还是旧的前端产物。

## 致谢

项目骨架来自 [MSLTeam/mslx-plugin-demo](https://github.com/MSLTeam/mslx-plugin-demo)，开发规范见 [MSLX 插件文档](https://mslx.mslmc.cn/plugin-dev/init/start/)。
