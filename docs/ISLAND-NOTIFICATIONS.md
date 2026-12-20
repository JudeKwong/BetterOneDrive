# WinIslands 灵动岛通知

BetterOneDrive 在**传输成功**时把一条卡片推送到本机的 WinIslands 灵动岛。功能可选，默认开启；WinIslands 未运行时自动回退为应用内通知，不会丢提醒，也不会报错。

## 1. 触发时机

| 事件 | 卡片标题 | 说明 |
| --- | --- | --- |
| 单文件上传完成 | 上传完成 | 副标题为文件名，正文为大小与目标目录 |
| 单文件下载完成 | 下载完成 | 带“打开文件夹”按钮（可在设置中关闭） |
| 文件夹递归下载完成 | 文件夹下载完成 | 正文为文件数与总大小 |
| 离线副本更新完成 | 下载完成 | 与普通下载同一通道 |
| 文件夹同步完成 | 同步完成 | 正文为上传 / 下载 / 跳过数量 |

只有成功事件会上岛；失败仍在应用内以错误条提示，不上岛，避免误以为成功。

**合并规则**：800 毫秒内完成的多个任务合并为一张卡片（例如批量下载 20 个文件只弹一次“20 项传输完成”），避免灵动岛被逐条刷新。

## 2. 配置

WinIslands 侧（它自己的设置窗口）：

1. 打开设置 → “上岛 API”；
2. 勾选“启用上岛 API”；
3. 记下端口（默认 `9840`）；如果设置了 Token，记下 Token。

BetterOneDrive 侧（设置 → 传输 → WinIslands 灵动岛）：

| 选项 | 默认值 | 说明 |
| --- | --- | --- |
| 传输完成后在灵动岛弹出卡片 | 开 | 关闭后恢复为只使用应用内通知 |
| 上岛 API 端口 | 9840 | 必须与 WinIslands 一致 |
| 访问 Token | 空 | WinIslands 设置了 Token 时填写同一个值 |
| 卡片显示时长（秒） | 8 | 直接输入秒数，范围 1–3600；留空或超出范围会回落到默认值 / 边界值。实际停留时间受 WinIslands 的 2–30 秒限制（见下） |
| 下载完成卡片提供“打开文件夹”按钮 | 开 | 通过 `explorer.exe` 打开下载目录 |

点击“发送测试卡片”可以在不传输文件的情况下验证端口、Token 和 WinIslands 是否在运行；卡片会使用当前输入的显示时长。

> **时长会被 WinIslands 收窄**：WinIslands 3.2.3 的 `NotificationPolicy` 把通知停留时间夹在
> **2–30 秒**（`ResolveDurationSeconds`）。因此输入 1 秒会按 2 秒显示、输入 60 秒会按 30 秒显示。
> `duration_seconds` 本身按输入原样发送，`GET /v1/island/active` 回读的也是 WinIslands 归一后的值。
> 这是客户端的显示策略，不会报错，也不需要 BetterOneDrive 额外截断。

## 3. 实现位置

| 文件 | 职责 |
| --- | --- |
| `src/BetterOneDrive.Core/Island/IslandPushRequest.cs` | 上岛卡片模型与传输接口（字段名与 WinIslands 契约一致） |
| `src/BetterOneDrive.Core/Island/IslandPushClient.cs` | `POST http://127.0.0.1:{port}/v1/island/push`，回环专用 `HttpClient`（不走代理），5 秒超时，`X-WinIslands-Token` 头 |
| `src/BetterOneDrive.Core/Island/IslandCardBuilder.cs` | 单条 / 合并卡片的文案与按钮组装（纯函数，可单测） |
| `src/BetterOneDrive.Core/Island/IslandTransferNotifier.cs` | 800 毫秒合并窗口、失败回退回调、退出前尽力投递 |
| `src/BetterOneDrive.UI/ViewModels/MainWindowViewModel.cs` | 在传输/同步完成点上报，并接管原应用内通知 |
| `src/BetterOneDrive.Desktop/Services/SettingsWindow.cs` | “WinIslands 灵动岛”设置分组与测试按钮 |

## 4. 接口约束（来自 WinIslands `docs/IslandAPI.md`）

- 仅监听 `127.0.0.1`，外部网络无法访问；设置了 Token 时请求必须带 `X-WinIslands-Token`。
- `title` 为空会返回 `400`，因此正文/副标题允许为空但标题必填。
- 字段名固定：`duration_seconds` 等 v3 字段为 snake_case，其余为小写单词。
- 同 `id` 重复推送会**更新**原卡片且不续期；BetterOneDrive 每次生成新 `id`，合并已在客户端完成。
- 推送**不会**改变灵动岛宽度，长文件名在固定宽度内截断。

## 5. 验证

```powershell
dotnet test tests\BetterOneDrive.Core.Tests\BetterOneDrive.Core.Tests.csproj -c Release
```

`IslandPushTests` 覆盖：字段名与 JSON 形状、合并文案、超长名称截断、端口归一、Token 头、401 / 连接拒绝状态、合并窗口计时，以及一个真实回环 socket 的端到端投递测试。

真实 WinIslands 验证（需要它正在运行）：在“设置 → 传输”点击“发送测试卡片”，或用 `GET /v1/island/active` 确认卡片已进入队列。

## 6. 隐私

- 卡片只包含文件名、大小、目录路径和同步计数，不包含令牌、Cookie 或文件内容。
- 请求只发往 `127.0.0.1`，不经过任何外部网络。
- 目录路径会显示在卡片正文（上传为远端目录，下载为本地目录），只在本机可见；如需隐藏路径，可关闭整个灵动岛通知，或只保留应用内通知。
