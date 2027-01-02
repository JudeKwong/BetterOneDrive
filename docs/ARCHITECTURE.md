# 架构说明

BetterOneDrive 采用“跨平台 Core + Avalonia UI + 平台壳”的分层结构。当前 1.0.9 在 1.0.8 基础上把 Windows 照片库升级为只读「照片库 2.0」（视频时间线、类型筛选、灯箱幻灯片、回忆、相似照片发现，详见 5.2 的“照片库 2.0（1.0.9）”小节），并优化 Android 手机版登录与令牌桥；1.0.8 的只读 OneDrive 照片库（beta4 完成 OneDrive Photos 风格界面，beta5 重写统一图片灯箱查看器，beta6 加入覆盖滚动条 / 惯性，beta7 统一可访问性与官网，beta8 用归一化视口中心重构缩放 / 平移，beta9 采用自然融合 Liquid Glass 完整重构桌面与官网 UI，beta10 以独立激活策略与渲染世代重构玻璃开关，beta11 重组设置信息架构与侧栏图标，beta12 以 Canvas 显式布局重写图片预览渲染层，beta13 加入传输续传与校验、网络感知、同步历史回滚、多账号及空间 / 效率 / 快捷入口功能）与文件管理能力保持不变：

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
| `BetterOneDrive.Core` | `net8.0` | 网页会话、OneDrive 文件 API、模型、DPAPI 存储；照片规则、SQLite 索引 / 收藏 / 相簿、只读增量扫描与缩略图磁盘缓存 |
| `BetterOneDrive.UI` | `net8.0` | 原生文件管理器、照片图库 View / ViewModel、对话框与主题 |
| `BetterOneDrive.Desktop` | `net8.0` | 桌面启动、WebView2 登录子进程与令牌刷新、照片缩略图解码、统一图片灯箱查看器与设置窗口 |
| `BetterOneDrive.Core.Tests` | `net8.0` | Core 单元测试（xUnit v3），含照片识别、扫描、失效清理、收藏相簿与兼容配置 |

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
- **照片只读调用**：`OneDriveWebClient.GetPhotoRootAsync()` 读取 `/drive/root`；`GetPhotoChildrenPageAsync()` 读取 `/drive/root/children`（或 `folderPath` 对应子目录）并显式返回 `@odata.nextLink`，供照片扫描器逐页提交断点。`GetThumbnailAsync()` 与现有下载 / Range 方法继续复用同一会话、令牌刷新与 `GraphException` 错误模型；照片模块没有任何写入调用。

## 5. 原生 UI

`MainWindowViewModel` 负责：

- 登录/退出、会话恢复、主题与设置；
- 文件夹导航、面包屑、最近使用、与我共享；
- 当前文件夹名称筛选；
- 上传、下载、新建文件夹、重命名、删除；
- 传输进度与错误展示；
- 拖拽上传（`MainWindow.axaml.cs`）。

主界面不包含 WebView2 控件。登录 WebView2 只存在于短命认证子进程中；图片预览使用原生 Avalonia 窗口，PDF/音频/视频的 WebView2 由独立 STA 线程与原生 Win32 顶层窗口承载，不再使用 Avalonia `NativeControlHost` 创建的 child HWND，避免主窗口消息循环下控制器返回 `RPC_E_DISCONNECTED`。

## 5.1 缓存式文件预览

文件预览由 `IFilePreviewService` / `IPreviewCacheService` 提供，Desktop 实现为 `FilePreviewService` 与 `OneDrivePreviewServer`：

- **缓存目录**：`%LOCALAPPDATA%\BetterOneDrive\PreviewCache\session-<进程>-<随机值>`。
- **Range 缓存服务**：`OneDrivePreviewServer` 只监听 `127.0.0.1`，把图片、PDF、音频、视频调用代理到 OneDrive，并按 4 MiB 对齐块缓存到本地文件。
- **文本 / 代码**：通过 Range 读取前 2 MiB，在原生只读文本窗口中显示。
- **图片**：`ImageViewerWindow` 统一原生 Avalonia 灯箱查看器，照片库与文件管理器共用；全幅中性不透明舞台，悬浮圆角顶部栏 / 缩放条 / 信息面板；支持指针锚定的滚轮与按钮缩放、拖动边界约束、双击缩放、缩放百分比、方向键切换与失败重试。文件管理器路径读取 `GetCompleteImageFileAsync` 返回的完整本地缓存文件（单分块图片直接复用，多分块大图拼接一次），打开过程不依赖 WebView2；旧的 `NativeImagePreviewWindow` 与 `PhotoLibraryViewerWindow` 已移除。
- **图片预加载**：`MainWindowViewModel` 选中变化后触发 `FilePreviewService.PrefetchAsync`，把当前及前后各一张图片按 4 MiB 分块完整缓存（单张 ≤64 MiB）；查看器翻页时继续预热新的邻图；预取、拼接与 Range 服务共用每会话缓存，不重复下载。
- **视频**：HTML5 视频查看器，带播放/进度控件，并支持滚轮/按钮缩放、拖动移动。
- **PDF**：使用 Microsoft Edge 内置 PDF 查看器，支持页码、缩放和打印控件。
- **音频**：独立媒体预览窗口，使用 HTML5 音频控件。
- **原生媒体宿主**：PDF/音频/视频使用 `NativeMediaPreviewWindow`，在独立 STA 线程上注册并创建顶层 Win32 窗口，拥有自己的消息循环、WebView2 环境和控制器；关闭时释放控制器、恢复主窗口可用状态。窗口菜单提供“在 OneDrive 中打开”、上一张/下一张和关闭。
- **Office / 压缩包等**：显示文件信息，并提供“在 OneDrive 中打开”入口；不在本版本内嵌解析。
- **缓存清理**：软件关闭时调用 `PreviewCacheService.Dispose()` 清理当前会话缓存；左侧“设置”可手动查看和清理全部预览缓存。
- **传输任务**：预览不创建下载任务；真正的上传/下载任务显示在左侧导航栏。

PDF/音频/视频预览的 WebView2 使用本次会话目录下的 `WebView2` Profile（`%LOCALAPPDATA%\BetterOneDrive\PreviewCache\session-<进程>-<随机值>\WebView2`），不复用登录 Profile，也不包含账号 Cookie；每个应用实例独立，避免与其他实例或旧版本的遗留浏览器进程争用。图片预览完全不创建 WebView2。

## 5.2 OneDrive 照片库（只读）

照片库是主窗口侧栏的「照片」入口（位于「我的文件」之后、「回收站」之前），不是独立应用，也不替代现有文件管理。它的唯一远端来源是当前登录 OneDrive 账号自己的 `/drive/root` 文件树。1.0.8 首版只读、只索引图片；**1.0.9 升级为照片库 2.0**：图片与视频统一时间线、类型筛选、灯箱幻灯片、回忆与相似照片发现，**仍保持只读**（不删除、不移动、不修改、不上传）。

### 分层

| 层 | 主要组件 | 职责 |
| --- | --- | --- |
| Core | `Photos/PhotoImageRules.cs`、`PhotoItem.cs`、`PhotoLibraryStore.cs`、`PhotoLibraryScanner.cs`、`PhotoThumbnailDiskCache.cs`、`PhotoMemories.cs`、`PhotoFingerprint.cs` | 媒体识别（MIME 优先、扩展名兜底：图片 + 视频）、视频时长 / 尺寸、时间回退、`driveId + itemId` 主键的 SQLite 索引、收藏 / 相簿、分页与断点、增量跳过、失效标记 / 清理、429 Retry-After 退避、有界缩略图缓存；回忆生成、64 位 dHash 与相似分组纯函数；不依赖 Avalonia |
| UI | `PhotoLibraryViewModel`、`PhotoItemViewModel`、`PhotoGridRow`、`PhotoAlbumViewModel`、`PhotoMemoryViewModel` 与 `MainWindow.axaml` 照片页 | OneDrive Photos 风格圆角方形缩略图流与月份标题、胶囊工具栏、独立「视图」菜单（大小 / 排序 / 类型）、虚拟化行网格、视频角标与时长、全部 / 仅照片 / 仅视频筛选、回忆卡片、相似组与阈值 / 进度 / 暂停、多选与批量操作、扫描状态与空 / 错误状态、查看器宿主接口、设置服务接口 |
| Desktop | `PhotoThumbnailService`、`PhotoFingerprintDecoder`、`PhotoViewerService`、`ImageViewerWindow`、`ImageViewerModels`、`PhotoAlbumPickerWindow`、`SettingsWindow` 照片页、`FilePreviewService` / `OneDrivePreviewServer` / `NativeMediaPreviewWindow` | Avalonia 位图解码、按需原图下载与临时目录、统一灯箱查看器（照片与文件预览共用，含幻灯片）、缩略图回退提示、SkiaSharp 解码缩略图为 9×8 灰度供 dHash、视频经流式媒体窗口播放、相簿选择与照片设置 UI |

`App` 复用 `DefaultAppPaths` / `SettingsStore`，创建 `PhotoLibraryStore`（`photos/photos.db`）、`PhotoThumbnailDiskCache`（`photos/thumbs`）与 `PhotoViewerService`（`photos/viewer-tmp`），并将同一 `OneDriveWebClient` 的只读照片源接口同时交给扫描器与缩略图缓存。

### 为什么用 SQLite

图库可能达到上万张照片，需要按 `driveId + itemId` 去重、每页扫描断点与 `nextLink` 原子提交、eTag 变化时更新、收藏 / 相簿持久化、失效条目标记与清理，以及崩溃 / 重启后的续扫。SQLite 的事务、唯一主键、索引查询与 WAL 适合这种增量更新，比每页重写大 JSON 更可靠；索引仅保留在本机 `%LOCALAPPDATA%\BetterOneDrive\photos\photos.db`，不写入任何 OneDrive 位置。

### 扫描与增量

- 扫描器只从 `/drive/root` 开始 BFS；忽略 `remoteItem` 共享快捷方式和 `parentReference.driveId` 不属于当前 driveId 的项目，不读取回收站或 `sharedWithMe`。非媒体忽略；`PhotoImageRules.Classify` 先看 MIME（`image/*` → 图片，`video/*` → 视频，MIME 优先于扩展名），MIME 缺失或为通用类型时再按扩展名兜底：图片 jpg / jpeg / png / webp / bmp / gif / tif / tiff / heic / heif，视频 mp4 / m4v / mov / webm / mkv / avi / wmv / 3gp / mpg / mpeg / flv（不把 .ts / .mts 当作视频扩展名，避免误收 TypeScript 源文件；明确的 video/mp2t 等 MIME 仍按视频处理）。
- 子项按 `@odata.nextLink` 分页；每页在一个 SQLite 事务中提交照片 upsert、发现的新文件夹队列、扫描计数与下一页 `nextLink`。取消或失败只把状态设为 `paused` / `failed`，不清理已扫描数据；下一次扫描从已提交页继续，未开始的目录不会重新请求。
- 新扫描先取 `/drive/root` 的 cTag；原地文件夹完成且 cTag 未变时整棵树跳过。否则逐项比较已索引文件夹的 `folder cTag`（没有 cTag 时退回 eTag）；cTag / eTag 未变且路径未变时跳过该子树并标记为“本次已见”。图片 eTag 未变时只更新当前路径 / 父目录和“已见”，不重写其时间、尺寸与 EXIF 元数据。
- 扫描完整完成后，未在本次扫描见到的活动照片或视频被标记 `invalid=1` 并记录失效时间，不参与图库 / 收藏 / 相簿 / 回忆 / 相似视图；对应失效条目可在设置 → 照片或索引清理入口删除，同时移除其本机收藏 / 相簿成员关系与孤立指纹。OneDrive 中的媒体本身从未被修改。
- 429 时保留 `Retry-After` 到 `GraphException`，扫描器按该值退避后重试；401 / 403 归为未登录或权限失效，`HttpRequestException` / 超时 / 5xx 归为网络或服务失败，`JsonException` 等归为接口变化，SQLite / 本地 IO 归为本地存储错误。UI 仅在扫描完成且没有错误且照片数为 0 时显示“没有找到照片”；回到离线时已有索引仍可浏览，错误以横幅或错误面板呈现。
- 扫描器最多用 3 个 worker 从 SQLite 队列原子领取 folder page（每条队列行保存 nextLink 与短期 in_flight 声明；取消 / 失败 / 进程重启时清除声明）；每页仍原子提交，写入本身由 SQLite 串行化。首次打开旧版开发库时会补齐 `scan_queue.next_link / in_flight` 列，并把旧的 `scan_state.current_folder + next_link` 迁入对应队列行后再续扫。缩略图下载最多 4 路并发，且仅由进入视口的网格单元触发，不预取原图。

### 图库与查看器

- 照片页用 `PhotoGridRow` 把当前筛选结果按月份分组，再按根据可用宽度重算的列数切成“行项”，由 `ListBox` + `VirtualizingStackPanel` 只实例化视口附近的行；每个行项内的单元数最多为当前列数。单元进入视觉树才请求缩略图，离开即释放位图；查看器返回时恢复 `ScrollViewer` 偏移，保留当前筛选 / 排序。
- 视觉上采用 OneDrive 网页照片流风格：缩略图为 6px 间距、12px 圆角、无外侧卡片边框的方形块，取消缩略图下方常驻文字，时间来源放在悬停提示与查看器信息中；顶部为胶囊子导航、搜索和独立「视图」弹出层，月份标题与数量分段显示。
- 时间来源顺序为 `photo.takenDateTime` → `createdDateTime` → `lastModifiedDateTime`，`PhotoItem.TimeSource` 和界面短标签明确区分“拍摄 / 创建 / 修改”，信息面板同时列出三个原始时间字段与来源；接口缺失的尺寸 / EXIF 显示“接口未提供”。
- 选择状态由 ViewModel 维护，支持 Ctrl 切换与 Shift 连续选择；批量收藏、加入相簿、从当前相簿移出都只操作本机索引。相簿以加入顺序保存成员，封面取第一张仍有效照片；删除相簿不访问 OneDrive。
- 统一查看器以 `ImageViewerItem`（照片或文件预览项）和惰性加载委托组成序列；照片库先显示已有缩略图，再调用现有 `IOneDriveClient.DownloadAsync` 按需下载当前原图；下载到 `photos/viewer-tmp/session-*` 后立即解码为 Avalonia 位图并删除临时文件。文件预览沿用既有本地缓存与相邻预取。下载 / 解码失败只显示可重试错误，不关闭窗口；本机无法解码 HEIC / TIFF 等格式时回退到 `GetThumbnailAsync(..., "large")` 的最大缩略图，并显示“不是原图”的提示。查看器不保存原图，不提供删除、移动、重命名或上传操作。
- 查看器与核心缩放模型使用纯 Core 的 `PhotoZoomModel`：缩放时保持指针下的图像点不动；根据 fit 尺寸与舞台尺寸计算居中留白，矩阵从显式设置的左上角原点进行缩放 / 平移到 `base*(1-scale)+pan`；拖动按图像真实边界约束；缩放标签显示当前实际像素百分比。整体布局为中性不透明全幅舞台加悬浮圆角控件，信息面板按需显示，避免遮挡默认视图。
- beta6 修复高倍平移可达性：缩放后的照片出现覆盖式水平 / 垂直 `ScrollBar`（不改变舞台几何），`PhotoZoomModel` 负责 `TryGetScrollInfo / GetScrollOffset / SetScrollOffset` 换算，滚动条拖到 0 时左边缘贴齐视口、拖到最大时右边缘贴齐；快速拖动松手后使用指数衰减的惯性平移并在图像边界停止。该设计参考 PhotoSwipe 的 PanBounds / 惯性投影、ImageGlass 的覆盖滚动条、OpenSeadragon 的视口约束与 Panzoom 的 zoom-to-point，只采用独立实现，未复制 GPL 代码。

### 设置

`AppSettings` 新增 `PhotoThumbnailSize`（默认 `medium`）、`PhotoSortOrder`（默认 `newest`）与 2.0 的 `PhotoMediaFilter`（`all` / `photos` / `videos`，默认 `all`）；旧 `settings.json` 缺失字段时由默认值补齐。设置 → 照片显示上次扫描时间、索引照片 / 失效数量、增量重新扫描、失效条目清理、有界缩略图缓存占用 / 清理，以及需要二次确认的重建索引（会清空照片索引并重新扫描，收藏与相簿保留）。

### 照片库 2.0（1.0.9）

- **媒体模型与迁移**：`PhotoItem` 增加 `MediaKind`（`PhotoMediaKind.Image / Video`）、`DurationMs` 与 `DurationText`；`DriveItemVideo` 映射 `video.duration / width / height`；`PhotoItemFactory` 对视频的宽高按 `image → photo → video` 回退，时间来源仍为拍摄 → 创建 → 修改。`photos` 表新增 `media_kind INTEGER NOT NULL DEFAULT 0` 与 `duration_ms INTEGER NULL`；`InitializeAsync` 通过 `PRAGMA table_info` 检测旧库并 `ALTER TABLE` 补齐。旧库首次迁移时一次性清空 `folders` 表的 `ctag / etag`，让下一次扫描重新列出每一层目录，以发现旧版从未索引、且可能位于 cTag 未变子目录中的视频；图片 eTag 未变仍只更新路径并跳过元数据重写。`PhotoLibraryStatistics` 增加 `ActiveImages / ActiveVideos`。
- **筛选、搜索与计数**：图库 / 收藏 / 相簿共用 `all / photos / videos` 媒体筛选（写入 `PhotoMediaFilter`）；搜索匹配名称、文件夹路径、媒体类型标签与相机 make / model；月份标题与图库摘要分别统计照片和视频。
- **视频播放**：照片灯箱仍只承载图片序列（`_filtered` 中只取图片），打开视频时 `PhotoLibraryViewModel` 取当前可见的同 drive 视频序列调用 `IPhotoViewerService.ShowVideoAsync`；`PhotoViewerService` 将其转换为 `FilePreviewRequest` 交给既有 `IFilePreviewService`。`FilePreviewService` 使用本机回环 `OneDrivePreviewServer`（4 MiB 对齐 Range 缓存）与 `NativeMediaPreviewWindow` 的 WebView2 播放器，不整段下载后再播放；`OneDrivePreviewServer.ResolveContentType` 对 `application/octet-stream` 回退到按扩展名解析，视频扩展名列表与 `PhotoImageRules.VideoExtensions` 对齐。`NativeMediaPreviewWindow` 的页内切换只用于图片；视频上一段 / 下一段改为重新加载对应会话的查看页，修复视频元素不触发图片预加载 `load` 事件导致画面停在旧视频的问题。
- **灯箱幻灯片**：`ImageViewerWindow` 顶部操作栏增加「幻灯片 / 停止幻灯片」，空格键切换；`DispatcherTimer` 每 4 秒前进一张，最后一张回到第一张；手动左右键仍首尾停止；关闭窗口时停止计时器。缩放、拖动、信息面板与收藏 / 相簿行为不变。
- **回忆**：`PhotoMemoryBuilder.Build(photos, now, timeZone, recentDays = 30, maxPerKind = 6)` 为纯函数，按指定时区取本地日期，只使用有效图片与 `EffectiveDateTime`：往年同月同日（那年今日，每年一张卡片）、往年同月（往年本月；若某年全部照片都在今天则跳过以免与那年今日重复）、最近 N 天（最近 30 天）。卡片按时间倒序取封面，`PhotoLibraryViewModel` 在内存中生成 `MemoryCards`，点击经灯箱打开该组图片（序列只含图片），不写入 OneDrive。
- **相似照片发现**：`PerceptualHash.TryComputeDHash` 对 9×8 行主序灰度样本计算 64 位差异哈希（亮度极差 < 8 的近纯色图返回不可用），`PerceptualHash.HammingDistance` 用 `BitOperations.PopCount`。`PhotoFingerprintDecoder` 在 Desktop 用 SkiaSharp 2.88.7 解码 `PhotoThumbnailDiskCache` 的缩略图字节，缩放为 9×8 RGBA（透明合成白底）后转灰度；`PhotoThumbnailService.ComputeFingerprintAsync` 是 UI 层 `IPhotoThumbnailService` 的入口。`photo_fingerprints` 表以 `photo_key` 为主键保存 `etag / hash_hex / computed_utc`；进入「相似」视图时 `PhotoLibraryViewModel` 读取本机指纹，仅对缺失或 eTag 已变化的图片以 4 路并发补算并批量 upsert；取消或失败时已算出的指纹仍保存，可再次进入或点「重新分析」继续。`SimilarPhotoGrouper.Group` 用单链接聚类（两两 Hamming 距离 ≤ 阈值即连通），阈值「严格 / 标准 / 宽松」= 6 / 10 / 14（上限 24），只输出 ≥ 2 张的组；组内保留输入顺序，组间按图片数降序、首次出现顺序排列；卡片标题显示 `最低相似度 = round((64 − 组内最差距离) × 100 / 64)`。该功能只做发现、灯箱查看与既有收藏 / 相簿操作，不提供删除；缩略图与指纹都不离开本机。
- **只读边界保持不变**：远端接口仍只有 `/drive/root`、children 分页、thumbnail、下载 / Range；照片库 2.0 不新增任何写接口调用。`AppPaths` 的 `DefaultAppPaths` 增加 `BETTERONEDRIVE_DATA_DIR` 环境变量覆盖，仅供隔离数据目录的本地冒烟测试使用。

## 5.3 1.0.8 扩展子系统

| 模块 | 主要组件 | 说明 |
| --- | --- | --- |
| 传输续传与校验 | `Services/TransferStateStore`、`Utilities/FileHash`、`Web/OneDriveWebClient`、`Models/TransferProgress` | 下载使用 `localPath + ".bod-part"` 与 `transfers/transfers.json` 中的 checkpoint（目标路径、itemId、eTag、总大小），发送 `Range: bytes=<已下载>-`，处理 206 / 200 / 416 与截断响应；完成后按 `file.hashes.sha1Hash` 校验，不一致抛 `TransferVerificationException` 并丢弃损坏下载。大文件上传创建会话后持久化 `uploadUrl` / 过期时间 / 大小 / 本地修改时间，续传前 `GET` 会话取 `nextExpectedRanges`，416 时重新对齐；分块遇 5xx / 429 / 网络异常按退避重试，暂停与带宽限制在分块间生效；未在分块中段取消会话，保留续传可能。`TransferProgress` 增加 `TransferPhase`（Transferring / Verifying / Completed）、`Verified` 与 `Message`。 |
| 网络条件感知 | `Network/NetworkCondition.cs`、`Network/NetworkRules.cs`、`Desktop/Services/WindowsNetworkMonitor.cs` | 平台无关的 `INetworkMonitor` / `NetworkPolicy` / `NetworkTransferGate`；Windows 用 WinRT `NetworkInformation` 读取 `NetworkCostType / Roaming / OverDataLimit` 与 WLAN / WWAN 类型，`NetworkChange` 事件刷新，失败回退网卡分类；`WindowsIdleProvider` 使用 `GetLastInputInfo`。传输入口 `EnsureTransferNetworkAsync` 等待门控，网络变化时对运行中传输调用 `Pause / Resume`；自动同步检查 `CanSyncByNetwork`。设置项：`PauseTransfersOnMetered`、`SyncOnlyOnWifi`、`SyncOnlyWhenIdle`。 |
| 同步历史与回滚 | `Sync/SyncHistoryStore`、`Sync/SyncBackupStore`、`Sync/SyncRollbackService`、`Web/FolderSyncService` | 每次同步在 `sync/sync.db` 建 `sync_runs` 与 `sync_operations`；上传新文件记录 `upload-new`，覆盖上传前读取版本历史记录 `previousVersionId`（`upload-overwrite`），下载新文件记录 `download-new`，覆盖下载前把本地文件复制到 `sync/backups/<runId>/<relative>`（`download-overwrite`），冲突副本记录 `conflict-copy`，单项失败也入日志。回滚按操作倒序执行并在每条操作上持久化 `rollback_state / rollback_message`；部分失败可重试，`Failed` 与无版本记录的覆盖标注不可回滚。`SyncManyAsync` 完成后按设置裁剪历史与备份。 |
| 多账号会话 | `Auth/WebAuthService`、`Auth/AccountCatalogStore`、`Auth/WebTokenStore`、`Models/SavedAccountInfo` | `WebAuthService` 新增账号目录与按账号创建的 provider / token store 工厂；默认账号沿用 `session.web` 与 `WebView2/` 目录，确保旧会话可在首次启动迁移；新账号使用 `accounts/session.<id>.web` 与 `WebView2-accounts/<id>`。`BeginAddAccount` 生成待提交账号，登录成功后写入 `accounts.json`；`SwitchAccountAsync` 加载目标会话文件；退出当前账号时自动选择最近使用的其他账号。按用户确认，本机设置、照片库、同步与离线数据不按账号隔离。 |
| 空间与清理 | `Storage/StorageAnalysisService`、`Storage/StorageModels`、`Desktop/Services/StorageAnalysisWindow`、`DuplicateCleanupWindow`、`ShareOverviewWindow`、`NotificationCenterWindow` | 递归 `GetChildrenAsync` 扫描当前账号文件树（跳过 `remoteItem` 共享快捷方式，限制 2 万文件夹 / 20 万文件并标记截断）；纯函数 `Analyze` 输出文件夹、类型、扩展名、按月份占用与大 / 陈旧文件；重复文件只在大小相同且 SHA-1 或 QuickXor 哈希相同且非空时分组，列表缺哈希时逐项 `GetItemAsync` 回读一次；页面可批量移入回收站。我的分享记录保存在 `AppSettings.ShareLinks`，由 `SharingWindow` 创建成功回调写入；通知记录保存在 `AppSettings.Notifications`。 |
| 搜索、重命名与文档 | `Search/SearchFilter`、`Utilities/BatchRenamePlanner`、`Archives/ArchiveService`、`Documents/OfficeTextExtractor`、`Documents/MarkdownParser`、`Documents/CodeHighlighter`、`Desktop/Services/TextDocumentWindow`、`ArchivePreviewWindow`、`BatchRenameDialog`、`CommandPaletteWindow`、`UploadDropWindow` | 搜索筛选为客户端纯函数并复用于保存的搜索；批量重命名先整批计算与校验再逐个 `RenameAsync`；压缩包用 SharpCompress 流式读取与解压（校验路径穿越、文件数与总大小）；Office 文本用 `ZipArchive + XDocument` 提取 `word/document.xml`、`xl/sharedStrings.xml` 与工作表、`ppt/slides/slideN.xml`；预览窗口以原生控件渲染 Markdown 与高亮代码，文本类可编辑并通过 `IOneDriveTextWriter.UpdateTextItemAsync`（`PUT /drive/items/{id}/content`）覆盖保存。 |
| 快捷入口与集成 | `Desktop/Services/DesktopUserDialogService`、`ScreenshotOverlayWindow`、`WindowsClipboardImage`、`UI/Services/GlobalHotkeyService`、`Views/MainWindow.axaml.cs` | 主屏截图用 System.Drawing `CopyFromScreen`，Avalonia 全屏覆盖层拖选区域后按 `RenderScaling` 裁剪为 PNG，经 `UploadQuickImageAsync` 上传到设置的 OneDrive 文件夹并可选创建分享链接、复制并记录；剪贴板图片先试注册格式 `PNG` 再试 `CF_DIB`；全局快捷键运行在独立 Win32 消息循环线程；命令面板 `Ctrl+K` 关闭后再派发命令，避免模态嵌套；任务栏进度用 `ITaskbarList3` COM 接口，托盘提示与任务栏状态由 VM 聚合的运行中传输进度驱动，分别受 `TaskbarProgressEnabled` / `TrayProgressEnabled` 控制。 |

> 新增设置字段均带默认值，旧 `settings.json` 缺失时自动补齐；`TransferStateStore`、`sync/`、`accounts/` 等只写入本机应用数据目录，不进入发布目录或 OneDrive。桌面壳目标框架为 `net8.0-windows10.0.19041.0`。

## 6. 安全边界

- **Cookie**：保留在 WebView2 Profile；`session.web` 中保存加密快照。
- **网页令牌**：仅在内存与 DPAPI 加密文件中存在，不写日志。
- **日志**：只记录 Cookie 数量、令牌过期时间、操作类型和异常类型，不记录 Cookie/令牌值或文件内容。
- **退出登录**：删除 `session.web`，并清除 WebView2 Profile 数据。
- **发布目录**：不得包含 `session.web`、`session.cookies`、`WebView2/`、日志或用户数据。
- **文件内容**：只在用户设备与 Microsoft 服务之间传输，BetterOneDrive 不经过第三方中转服务器。
- **照片库**：索引、缩略图、收藏、相簿与 2.0 的感知指纹（`photo_fingerprints`）只保存在 `%LOCALAPPDATA%\BetterOneDrive\photos\`，不得复制到 `releases/`；照片日志只记录异常类型、数量与操作类别，不记录文件名、完整路径、Cookie、令牌或照片内容。回忆卡片在内存中由时间戳生成，不落盘文件名。
- **照片只读**：照片模块的远端依赖只有 `/drive/root`、children 分页、thumbnail 与现有下载 / Range 只读接口；不调用上传、移动、重命名、删除、恢复或修改元数据接口。1.0.9 的视频播放复用本机回环 `OneDrivePreviewServer` 的 Range 只读流，不整段下载保存；相似照片只在本地比对 dHash 指纹，指纹与结果都不上传，不提供删除或清理。原图临时文件位于 `photos/viewer-tmp/`，解码后删除，缩略图磁盘缓存按容量上限修剪。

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
  - 照片库：图片识别、时间回退、去重、cTag / eTag 跳过、失效清理、收藏 / 相簿持久化、旧队列迁移续扫、可续扫描、受控并发、指针锚定缩放与滚动偏移边缘可达性测试通过；1.0.9 新增视频识别与工厂映射、视频索引与统计、旧库迁移与深层重扫、指纹存取与清理、dHash、相似分组、回忆生成共 8 项测试（当前 Core 测试 154/154 通过）。缩放状态只保存 `Scale` 与归一化 `CenterX / CenterY`，图片原点由 `GetContentOrigin` 统一交给 `ImageViewerWindow` 映射；本地索引 / 缩略图 / 指纹 / 原图临时目录不进入发布包，真实账号的可见窗口交互需由用户本机复核。
  - 1.0.9 另执行进程内 ViewModel 冒烟（扫描、类型筛选、搜索相机、回忆卡片与打开、相似分组 / 阈值 / 增量复用、视频播放列表、灯箱序列、选择与收藏、设置回读）与隔离数据目录启动冒烟（`BETTERONEDRIVE_DATA_DIR`，主窗口 XAML 加载、登录界面就绪）。
