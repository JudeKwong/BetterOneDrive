# 架构说明

BetterOneDrive 采用“跨平台 Core + Avalonia UI + 平台壳”的分层结构。当前 1.0.7 使用 **浏览器 Cookie 登录 + 原生文件管理**：

- Windows 平台壳用内嵌 Microsoft Edge WebView2 打开 **Microsoft 官方 OneDrive 登录页**。
- 登录成功后，从官方页面读取其 `Identity.OAuth` 网页令牌及 `onedrive.live.com` Cookie。
- 原生 `OneDriveWebClient` 调用 Microsoft 官方 OneDrive 网页自身的同源接口 `_api/v2.0`。
- 文件列表和所有文件操作均由 Avalonia 原生界面完成；WebView2 **不再承载主文件界面**。
- 不需要应用程序 ID、租户、客户端密钥或 Entra 应用注册。

> Microsoft Graph 使用 OAuth 访问令牌，不接受浏览器 Cookie。因此 Cookie 登录下无法直接使用 Graph。
> 1.0.7 选择调用 Microsoft 官方网页自己的 `_api/v2.0` 同源接口。该接口不是稳定公开 API，是当前实现的主要兼容性风险。

## 1. 设计原则

- **浏览器 Cookie 登录**：用户在 Microsoft 官方页面完成登录，应用不接触密码。
- **原生文件管理**：原生列表、导航、上传、下载、新建文件夹、重命名和删除。
- **不是网页套壳**：WebView2 只用于登录和后台令牌刷新，不显示 OneDrive 网页作为主界面。
- **不把 Cookie 当 Graph 令牌**：Cookie 和网页令牌只用于 `onedrive.live.com` 的网页文件接口。
- **最小凭据暴露**：Cookie 头只发送到 `onedrive.live.com` 及子域；下载使用 Microsoft 返回的临时授权 URL；令牌不发送到非 Microsoft 域名。
- **本机加密**：网页令牌与 Cookie 快照使用 Windows DPAPI `CurrentUser` 加密。
- **失败可恢复**：WebView2 缺失、网络失败、令牌过期或接口变化都有明确错误提示，不伪造成功。

## 2. 项目结构

```text
┌────────────────────────────────────────────────────┐
│ BetterOneDrive.Desktop                             │
│ Avalonia 启动、WebView2 认证子进程、令牌刷新       │
│ Windows: DPAPI 加密；未来 macOS/Android 平台实现   │
└──────────────────────┬─────────────────────────────┘
                       │ 引用
┌──────────────────────▼─────────────────────────────┐
│ BetterOneDrive.UI                                  │
│ 原生文件列表、ViewModel、文件选择、主题与对话框    │
│ 只依赖 Core 的公开接口与模型                       │
└──────────────────────┬─────────────────────────────┘
                       │ 引用
┌──────────────────────▼─────────────────────────────┐
│ BetterOneDrive.Core                                │
│ WebAuthService、OneDriveWebClient、模型、DPAPI     │
│ 无 Avalonia 依赖                                   │
└────────────────────────────────────────────────────┘
```

| 项目 | 目标框架 | 职责 |
| --- | --- | --- |
| `BetterOneDrive.Core` | `net8.0` | 网页会话、OneDrive 文件 API、模型、DPAPI 存储 |
| `BetterOneDrive.UI` | `net8.0` | 原生文件管理器、ViewModel、对话框与主题 |
| `BetterOneDrive.Desktop` | `net8.0` | 桌面启动、WebView2 登录子进程与令牌刷新 |
| `BetterOneDrive.Core.Tests` | `net8.0` | Core 单元测试（xUnit v3） |

依赖方向：`Desktop → UI → Core`。

> 仓库保留早期 OAuth/Graph 代码仅用于历史兼容与测试参考；1.0.7 主程序不再使用它们。

## 3. 登录与令牌刷新

登录界面与认证后端完全分离。`LoginView` 只负责呈现，`LoginViewModel` 是唯一的状态机。

| 类型 | 作用 |
| --- | --- |
| `LoginViewModel` | 检测、选择、连接、取消、重试、错误与成功事件；不依赖窗口 |
| `LoginView` | 单列 Apple 风格登录面板；账号行、进度、内联错误 |
| `IWebAuthProvider` | 平台无关的浏览器登录/恢复/刷新接口 |
| `NativeWebView2AuthProvider` | Windows 实现；账号 Cookie 复用、可见/隐藏登录、刷新 |
| `BrowserCookieScanner` | 扫描 Chrome/Edge/Firefox 等浏览器配置与账号提示 |
| `WebViewAuthBroker` | 在独立子进程中运行 WebView2；管理员主程序经 `runas /trustlevel` 降权 |
| `NativeWebView2Session` | 原生 STA 线程、Win32 窗口、WebView2 控制器与页面令牌桥 |
| `WebView2SessionReader` | 从页面桥接收 `Identity.OAuth` 令牌并补齐 OneDrive Cookie |
| `WebTokenStore` | `session.web` 读写；Windows DPAPI 加密 |
| `WebAuthService` | 会话生命周期、缓存、持久化、退出登录 |

登录流程：

1. 启动时只尝试 `WebTokenStore` 中的加密会话；不做 WebView2 静默探测。
2. 没有可用会话时，`LoginViewModel` 扫描浏览器账号并显示邮箱、浏览器与配置。
3. 选择“使用此账号”后，`NativeWebView2AuthProvider` 在隐藏子进程中导入该配置的 Cookie。
4. 如果 Cookie 仍能产生有效令牌，直接完成；否则打开 Microsoft 官方登录页并预填账号。
5. 选择“登录其他 Microsoft 账户”时清空应用 WebView2 配置，打开 `login.live.com`。
6. 登录子进程安装页面消息桥：登录页脚本每 900 ms 检查 `Identity.OAuth...|https://api.onedrive.com||`，发现令牌后主动 `postMessage` 给宿主；宿主补齐 OneDrive Cookie 后自动关闭，父进程收到结果并切换到文件管理器。
   不再使用会在登录页导航时卡住的 `ExecuteScriptAsync` 轮询。若登录页仍停留在 `login.live.com` 但已出现 `FedAuth`/`RPSSecAuth`，宿主会主动导航到 OneDrive 完成令牌读取。
7. `WebAuthService` 将令牌、过期时间与 Cookie 快照交给 `WebTokenStore`，用 DPAPI 加密。
8. 后续请求由 `OneDriveWebClient` 使用 `Authorization: Bearer` + `Cookie` 调用 OneDrive 文件接口。
9. 令牌过期或 API 返回 401 时，`NativeWebView2AuthProvider.RefreshAsync` 在隐藏子进程中刷新；仍失败则回到登录面板。

> 登录 WebView2 不在 Avalonia 主窗口内创建。主窗口消息循环下控制器可能返回 `RPC_E_DISCONNECTED`，
> 因此认证始终通过短命子进程执行；子进程结束即释放 WebView2 环境。

## 4. 原生文件 API

`OneDriveWebClient` 使用以下官方网页同源接口：

```text
GET    /_api/v2.0/drive
GET    /_api/v2.0/drive/root/children
GET    /_api/v2.0/drive/root:/{path}:/children
GET    /_api/v2.0/drive/recent
GET    /_api/v2.0/drive/sharedWithMe
POST   /_api/v2.0/drive/root/children
POST   /_api/v2.0/drive/root:/{path}:/children
PUT    /_api/v2.0/drive/root:/{path}:/content
POST   /_api/v2.0/drive/root:/{path}:/createUploadSession
GET    /_api/v2.0/drive/items/{id}
PATCH  /_api/v2.0/drive/items/{id}
DELETE /_api/v2.0/drive/items/{id}
GET    /_api/v2.0/drive/items/{id}/content
```

实现要点：

- **分页**：跟随 `@odata.nextLink`，最多 100 页。
- **小文件上传**：≤4 MiB 使用 `PUT .../content`。
- **大文件上传**：`createUploadSession` + 10×320 KiB 分片；分片上传 URL 不携带令牌。
- **下载**：优先使用 `@content.downloadUrl`；不可用时使用 `items/{id}/content`。
- **重试**：401 时刷新一次令牌；429/5xx 进行有限退避重试。
- **主机校验**：访问令牌只发往允许的 Microsoft 域名；Cookie 头只发往 `onedrive.live.com` 及子域。

## 5. 原生 UI

`MainWindowViewModel` 负责：

- 登录/退出、会话恢复、主题与设置；
- 文件夹导航、面包屑、最近使用、与我共享；
- 当前文件夹名称筛选；
- 上传、下载、新建文件夹、重命名、删除；
- 传输进度与错误展示；
- 拖拽上传（`MainWindow.axaml.cs`）。

主界面不包含 WebView2 控件。登录 WebView2 只存在于短命认证子进程中；文件预览的 WebView2 在独立预览窗口内，使用独立 Profile。

## 5.1 缓存式文件预览

文件预览由 `IFilePreviewService` / `IPreviewCacheService` 提供，Desktop 实现为 `FilePreviewService` 与 `OneDrivePreviewServer`：

- **缓存目录**：`%LOCALAPPDATA%\BetterOneDrive\PreviewCache\session-<进程>-<随机值>`。
- **Range 缓存服务**：`OneDrivePreviewServer` 只监听 `127.0.0.1`，把 WebView2 的图片、PDF、音频、视频请求代理到 OneDrive，并按 4 MiB 对齐块缓存到本地文件。
- **文本 / 代码**：通过 Range 读取前 2 MiB，在原生只读文本窗口中显示。
- **图片**：HTML5 图片查看器，支持滚轮/按钮缩放、拖动移动、适应窗口重置。
- **视频**：HTML5 视频查看器，带播放/进度控件，并支持滚轮/按钮缩放、拖动移动。
- **PDF**：使用 Microsoft Edge 内置 PDF 查看器，支持页码、缩放和打印控件。
- **音频**：独立媒体预览窗口，使用 HTML5 音频控件。
- **Office / 压缩包等**：显示文件信息，并提供“在 OneDrive 中打开”入口；不在本版本内嵌解析。
- **缓存清理**：软件关闭时调用 `PreviewCacheService.Dispose()` 清理当前会话缓存；左侧“设置”可手动查看和清理全部预览缓存。
- **传输任务**：预览不创建下载任务；真正的上传/下载任务显示在左侧导航栏。

预览 WebView2 使用缓存会话目录下的独立 Profile，不复用登录 Profile，也不包含账号 Cookie。
## 6. 安全边界

- **Cookie**：保留在 WebView2 Profile；`session.web` 中保存加密快照。
- **网页令牌**：仅在内存与 DPAPI 加密文件中存在，不写日志。
- **日志**：只记录 Cookie 数量、令牌过期时间、操作类型和异常类型，不记录 Cookie/令牌值或文件内容。
- **退出登录**：删除 `session.web`，并清除 WebView2 Profile 数据。
- **发布目录**：不得包含 `session.web`、`session.cookies`、`WebView2/`、日志或用户数据。
- **文件内容**：只在用户设备与 Microsoft 服务之间传输，BetterOneDrive 不经过第三方中转服务器。

## 7. 已知限制

- `_api/v2.0` 是 OneDrive 官方网页使用的同源接口，不是 Microsoft 稳定的公开 API；Microsoft 更新网页后可能需要适配。
- 工作 / 学校账户与个人账户的网页接口行为可能不同；当前主要验证个人 OneDrive。
- “最近使用”和“与我共享”中的文件夹请在“我的文件”中打开。
- 回收站、移动、复制和共享链接等高级操作当前建议在 OneDrive 网页中完成。
- 需要 Microsoft Edge WebView2 Runtime。

## 8. 验证原则

- Beta 版本只保留本地，不上传远端。
- 每次发布至少验证：
  - Release 构建 0 错误；
  - Core 单元测试全部通过；
  - 登录窗口可打开 Microsoft 官方页面；
  - 登录后可加载原生文件列表；
  - 上传/下载/新建文件夹/重命名/删除路径正确；
  - 401 后能刷新一次令牌；
  - 发布目录不含 Cookie、令牌、WebView2 Profile 或日志。
