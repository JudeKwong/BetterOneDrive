![BetterOneDrive](https://betteronedrive.JudeKwong.com/assets/github-social.png)

# BetterOneDrive

> 第三方 Microsoft OneDrive 客户端（非官方），采用 Liquid Glass 材质与 Emil Kowalski 的设计工程原则，默认跟随系统外观。当前交付 **Windows x64**，代码结构为 macOS 与 Android 预留。

当前版本：**1.0.7**（正式版，已发布 GitHub Releases）；上一个稳定版：**1.0.6**。

> 视觉方向参考 [emilkowalski/skills](https://github.com/emilkowalski/skills)：克制的层级、精确的字号与间距、可中断的按压反馈。
> Liquid Glass 材质实现自 [JudeKwong/LiquidGlass](https://github.com/JudeKwong/LiquidGlass)（MIT）的逐像素规范，
> 材质数学原始出处为 [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop)（MIT）；设计语言参考 [0kzh/glisse](https://github.com/0kzh/glisse)。
> 文件管理界面布局参考 [Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0，仅参考结构与尺寸，未复制源码或素材）。
> 早期设计规范参考 [ScreenBench](https://screenbench.dev/) 的 Relaydesk 桌面工作台（MIT）。

- 官网：[betteronedrive.JudeKwong.com](https://betteronedrive.JudeKwong.com/)
- 下载：[GitHub Releases](https://github.com/JudeKwong/BetterOneDrive/releases/latest)
- 源代码：[GitHub 仓库](https://github.com/JudeKwong/BetterOneDrive)

> **1.0.7 状态**
>
> 1.0.7 把界面换成真的液态玻璃：整窗实时抓取背后桌面，边沿按透镜截面位移、三通道色散、边沿高光与内侧柔光；侧边栏、内容板、登录卡片、设置窗口的侧栏与内容卡片各自是浮在同一帧桌面上的玻璃片。设置里可一键关闭（代价是开启期间窗口不出现在截图/录屏中，关掉即恢复）。
> 图片预览同时提速：共享并预热 WebView2 预览环境、选中即预取图片首块、预览时预热前后邻图、翻页改为页内换图与交叉淡入；并新增 WinIslands 灵动岛传输完成通知。
>
> 登录与文件管理仍沿用 1.0.6 的形态：Apple 风格界面、单列登录界面、浏览器账号检测与选择、连接进度/取消/内联重试。
> 登录仍是 **浏览器 Cookie 登录**：内嵌 Microsoft Edge WebView2 只负责 Microsoft 官方登录页和必要时的会话刷新。
> 登录完成后，BetterOneDrive 使用 **原生 Avalonia 文件管理器**读写 OneDrive，不把 OneDrive 网页作为主文件界面。
> 登录窗口会持续检测网页会话；检测到有效会话后自动关闭并进入文件管理器，无需手动点击“完成登录”。
> 令牌检测使用 WebView2 页面消息桥：登录页主动把 OneDrive 令牌推送给宿主，不再依赖会卡住的 `ExecuteScriptAsync` 轮询。
> 文件行悬停采用接近 Windows 资源管理器的 30ms 即时反馈，缩略图卡片使用独立内缩和圆角，快速扫过列表时不再出现拖尾。
>
> Microsoft Graph 不接受浏览器 Cookie，因此项目使用 Microsoft 官方 OneDrive 网页自身的同源文件接口
> `https://onedrive.live.com/_api/v2.0`。该接口不是稳定的公开 API，可能随网页更新而变化；
> BetterOneDrive 会明确提示错误，不会伪造成功。

## 核心特性

- **浏览器 Cookie 登录**：WebView2 打开 Microsoft 官方登录页，不接触密码；不需要应用程序 ID、租户或 Entra 注册。
- **浏览器会话复用**：启动后检测 Chrome、Edge、Brave、Chromium、Vivaldi、Opera、Opera GX 和 Firefox 中的 OneDrive / Microsoft Cookie；检测到账号时在独立登录面板中显示邮箱、浏览器和配置，由你选择“使用此账号”或“登录其他 Microsoft 账户”，不会直接跳到 OneDrive 网页。
- **可恢复的登录界面**：账号检测、连接、取消、失败重试都在同一面板完成；保留已检测到的账号，不用因为一次失败重新开始。
- **登录自动完成**：登录窗口持续检测 OneDrive 网页会话，检测到有效令牌与 Cookie 后自动关闭并进入文件管理器，无需手动点击“完成登录”。
- **原生文件管理**：我的文件、回收站、同步空间和传输任务。
- **多选与批量操作**：Ctrl / Shift 多选，批量下载、移动、复制、剪切、删除。
- **资源管理器式操作**：拖拽移动、上传文件/文件夹、右键菜单、剪切/复制/粘贴、重命名、删除、前进/后退和路径跳转。
- **目录预加载**：默认预热 64 个一级文件夹，使用 8 路并发，并继续预热第二层常用文件夹；可在设置中调整至 128。
- **全局搜索**：按 Enter 在整个 OneDrive 中搜索，并保留最近搜索记录。
- **缩略图与网格视图**：图片、视频和 PDF 缩略图，列表/网格随时切换。
- **完整预览**：文本/代码、图片、PDF、音频、视频、Office 在线预览和 ZIP 内容列表；RAR/7Z 等格式提示使用本地应用。
- **图片 / 视频查看器**：滚轮或按钮缩放、拖动、适应窗口，最大 64 倍缩放；同一窗口左右切换。
- **图片预览预加载**：选中一张图片就开始把它（含前后各一张）的第一个数据分块抓到本地缓存，打开时直接从磁盘读；预览窗口共用并预热 WebView2 浏览器环境，翻页在原页面内换图（不重建页面、交叉淡入），配合相邻图片预热，来回看片接近瞬时。
- **缓存设置**：预览缓存目录可配置，软件关闭时自动清理，设置中可手动清理。
- **传输中心**：上传/下载顶部切换，显示单任务与总速度、暂停/继续、全部暂停/继续、失败重试、自动重试、并发数、带宽限制和冲突策略。
- **文件夹传输**：文件夹递归下载、文件夹上传并保留目录结构。
- **回收站**：还原、永久删除、清空回收站（接口不支持时给出明确提示）。
- **分享管理**：创建查看/编辑/组织内链接，可选择有效期和访问密码，查看并取消权限。
- **版本历史**：查看文件历史版本并恢复。
- **标签与文件详情**：彩色标签、大小/时间/MIME/哈希详情、复制路径、计算文件夹大小和重复文件候选。
- **文件夹同步**：本地与 OneDrive 单向/双向同步、排除规则、定时执行、冲突保留副本；不会自动传播删除操作。
- **Windows 集成**：系统托盘、关闭到托盘（默认关闭）、开机启动、资源管理器右键“上传到 BetterOneDrive”和完成通知。
- **WinIslands 灵动岛通知**：上传完成、下载完成、文件夹下载和同步完成时推送灵动岛卡片，可配端口、Token 与停留时长（自由输入 1–3600 秒）；连续完成的多项任务会合并成一张卡片；WinIslands 未运行时自动回退为应用内通知。
- **网络与更新**：HTTP/HTTPS 代理；检查更新和诊断日志入口位于设置中。
- **安全存储**：网页令牌与 Cookie 快照使用 Windows DPAPI（当前用户作用域）加密保存。

## 界面与设计

- **外观**：默认跟随系统，浅色/深色主题使用同一组语义色板。
- **液态玻璃材质**：整窗是一块真的玻璃 —— 实时抓取窗口背后的桌面，边沿按透镜截面位移、三条彩色通道各偏一点做出色散，再补边沿高光、内侧柔光与 sheen。侧边栏、内容板与登录卡片各自是浮在窗口里的第二层玻璃，与窗口共用同一帧背景，所以边沿的折射连续。逐像素规范见 [SPEC 上游仓库](https://github.com/JudeKwong/LiquidGlass/blob/main/SPEC.md)，移植实现在 `src/BetterOneDrive.Core/Glass/`。
- **窗口**：无系统标题栏，外层 8px 圆角与 Windows 11 原生圆角对齐；窗口底为不透明环境渐变，避免圆角外露出透明方角。
- **层次**：玻璃之上再压一层很薄的纸质膜（侧栏 25–35%、内容板 55%），文件名在任何壁纸下都保持 4.5:1 以上的对比度；正文 13px、表头 10.5px、标题 22–24px。
- **图标**：按钮与导航使用 [Iconoir](https://github.com/iconoir-icons/iconoir)（MIT）线性图标，统一 1.5px 描边、圆端点和圆角连接。
- **文件详情**：选中单个文件后通过工具栏“详情”或右键菜单打开独立大窗口，不在普通选中时自动弹出右侧检查器。
- **登录窗口**：登录页由 Microsoft 官方提供；窗口运行在独立原生消息循环中，避免 Avalonia 原生宿主导致的 WebView2 启动失败；BetterOneDrive 约每秒检测会话状态，登录成功后自动关闭窗口并进入文件管理器。

## 液态玻璃材质

- **来源**：材质来自 [JudeKwong/LiquidGlass](https://github.com/JudeKwong/LiquidGlass)（MIT）的逐像素规范，数学原始出处是 [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop)（MIT）。本仓库把它从 WPF 移植到 Avalonia：抓屏、mip 链与逐像素合成在 `src/BetterOneDrive.Core/Glass/`（纯托管、零第三方依赖），呈现层在 `src/BetterOneDrive.UI/Glass/`。
- **逐像素一致性**：`tests/BetterOneDrive.Core.Tests/GlassGoldenTests.cs` 校验 SPEC §6 的基准哈希 `09268A4D…53B7FB`，以及四角完全透明、中心不透明、左右 alpha 镜像、子矩形采样等形状不变量。
- **一处已知修正**：上游参考实现在输出时把红蓝两色对调（基准哈希冻结了这个结果）。基准用例按上游顺序校验，运行时改用修正后的通道顺序，玻璃里的红还是红、蓝还是蓝。
- **代价**：为了让玻璃看到窗口背后的桌面，窗口会被设置 `WDA_EXCLUDEFROMCAPTURE` —— **开启期间该窗口不会出现在截图和录屏里**。可在 设置 → 通用 → 液态玻璃材质 关闭；关闭后窗口立即回到不透明外观，并重新出现在截图里。
- **性能**：一个窗口每帧只抓一次屏、只建一条 mip 链，喂给它内部的全部玻璃；合成在后台线程完成，超过 40 万像素的窗口按整数倍降采样再放大；桌面没变时按采样点比较直接跳过重算，窗口不在前台时降到约 4 fps。
- **回退**：抓屏失败、无法把窗口排除出屏幕捕获、或系统低于 Windows 10 2004 时，玻璃层自动隐藏，窗口回到原本的不透明外观（不留半透明残影）；抓屏失败会在 10 秒后自动重试一次。

## 登录方式（首次使用）

1. 启动 BetterOneDrive；如果没有可恢复的已保存会话，应用会自动检测本机主流浏览器的 OneDrive / Microsoft Cookie。
2. 如果找到账号，登录卡片会显示账号邮箱、浏览器配置和 Cookie 数量：
   - 点击“使用此账号”验证并复用该浏览器会话；
   - 点击“登录其他 Microsoft 账户”打开全新的 Microsoft 登录页。
3. 如果没有找到账号，显示“使用 Microsoft 账户登录”，点击后打开 Microsoft 官方登录页。
4. 在 Microsoft 官方页面完成登录（个人账户或工作 / 学校账户）。
5. 登录窗口在后台持续检测网页会话；检测到有效访问令牌与 Cookie 后，自动读取并用 DPAPI 加密保存。
6. 登录窗口自动关闭，直接进入原生文件管理器；不需要手动点击“完成登录”。

**不需要**：应用程序（客户端）ID、租户、客户端密钥、Entra 应用注册、管理员同意配置。

## 功能说明

| 功能 | 1.0.7 |
| --- | --- |
| 浏览文件夹 / 面包屑 / 前进后退 | ✅ |
| 当前目录筛选 / 全局搜索 | ✅ |
| 拖拽上传 / 文件上传 / 文件夹上传 | ✅ |
| 多选 / 批量下载、移动、复制、剪切、删除 | ✅ |
| 下载 / 文件夹递归下载 | ✅ |
| 新建文件夹 / 新建文本文件 | ✅ |
| 重命名 / 删除 / 回收站还原与清空 | ✅ |
| 文本 / 代码预览 | ✅ |
| 图片 / PDF / 音频 / 视频预览与媒体切换 | ✅ |
| Office 在线预览 | ✅ WebView2 内嵌 OneDrive 页面 |
| ZIP 在线查看 | ✅ |
| RAR / 7Z / TAR 在线查看 | ⚠️ 提示使用本地应用 |
| 标签 / 文件详情 / 版本历史 | ✅ |
| 分享链接、有效期、密码和权限管理 | ✅ 取决于 OneDrive 网页接口 |
| 文件夹同步 | ✅ 保守同步，不传播删除 |
| 系统托盘 / 开机启动 / 右键上传 / 通知 | ✅ |
| WinIslands 灵动岛完成通知 | ✅ 可开关，未运行时回退为应用内通知 |
| 设置自动保存 | ✅ 选项变更后即时生效 |
| 任务栏传输进度 | 不实现（按用户要求） |

> 文件管理调用 Microsoft 官方 OneDrive 网页的 `_api/v2.0` 同源接口。它不是 Graph，也不是稳定公开 API；
> 如果 Microsoft 调整接口，对应功能可能需要更新。

## 安全与隐私

- **Cookie 保留在 WebView2 Profile 中**，由 Edge/WebView2 的本机保护机制管理。
- **网页访问令牌与 Cookie 快照**保存到数据目录中的 `session.web`，使用 DPAPI `CurrentUser` 加密。
- **令牌只发往 OneDrive**：`Authorization: Bearer` 与 Cookie 头只用于 `onedrive.live.com`；下载直链使用 Microsoft 返回的临时授权 URL。
- **不保存密码**：应用不提供 OneDrive 登录密码输入框，也不拦截键盘输入。
- **不记录敏感值**：日志只记录会话是否存在、Cookie 数量、令牌过期时间等元数据，不记录 Cookie 值、令牌值或文件内容。
- **预览缓存**：本次运行的媒体分块缓存在本机独立目录，软件关闭时自动清理；Viewer 使用仅绑定 `127.0.0.1` 的本地临时服务。
- **预览浏览器 profile**：预览用的 WebView2 profile 固定在 `%LOCALAPPDATA%\BetterOneDrive\PreviewWebView2`，跨次启动复用（这是第二次打开图片变快的原因之一），里面会留有浏览器的 HTTP 缓存；关闭应用后整个文件夹可直接删除。
- **不包含遥测、广告或第三方分析 SDK**。
- **文件内容只在你的设备与 Microsoft 服务之间传输**。

## 系统要求

- Windows 10 1809 及以上，或 Windows 11（x64）；液态玻璃需要 Windows 10 2004（19041）及以上，低版本自动回退为不透明外观。
- 发布包为 **自包含单文件**，无需预先安装 .NET 运行时。
- 需要 **Microsoft Edge WebView2 Runtime**。
- 需要能访问 `onedrive.live.com`、`login.live.com`、`login.microsoftonline.com` 等 Microsoft 域名。
- 灵动岛通知为可选功能，需要本机安装并运行 [WinIslands](https://github.com/JudeKwong/WinIslands) 且启用“上岛 API”；不安装不影响其他功能。

## 构建与测试

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```powershell
dotnet build BetterOneDrive.sln -c Release -p:NuGetAudit=false
dotnet test tests\BetterOneDrive.Core.Tests\BetterOneDrive.Core.Tests.csproj -c Release --no-build
```

## Windows 单文件发布

```powershell
dotnet publish src\BetterOneDrive.Desktop\BetterOneDrive.Desktop.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:PublishTrimmed=false `
  -p:DebugType=embedded `
  -p:PublishDocumentationFiles=false `
  -o "$env:TEMP\BetterOneDrive-publish\1.0.7"
```

发布目录、命名、清理和校验步骤见 [docs/PUBLISHING.md](docs/PUBLISHING.md)。

## 目录结构

```text
BetterOneDrive/
├─ src/
│  ├─ BetterOneDrive.Core/       网页会话、OneDrive Web API 客户端、同步、更新与模型
│  ├─ BetterOneDrive.UI/         Avalonia 原生文件管理器、视图模型与主题
│  └─ BetterOneDrive.Desktop/    Windows 桌面壳、WebView2、托盘、分享、用户详情和设置窗口
├─ tests/                        Core 单元测试
├─ docs/                         架构、平台与发布文档
├─ licenses/                     第三方许可证文本
└─ releases/<版本号>/            本地最小编译产物
```

## 平台状态

| 平台 | 状态 | 说明 |
| --- | --- | --- |
| Windows x64 | ✅ 1.0.7 | 单文件自包含；WebView2 登录；原生文件管理；液态玻璃 |
| macOS | 🧩 预留 | 复用 Core/UI；需 WKWebView、Keychain 与签名公证 |
| Android | 🧩 预留 | 复用 Core/UI；需 Android WebView、Keystore 与移动端打包 |

## 已知限制

- 文件 API 使用 Microsoft 官方 OneDrive 网页的同源接口，不是稳定公开 API。
- 回收站、分享、版本历史等能力取决于当前网页接口；接口变化时会显示错误。
- 文件夹同步采用保守策略，不自动传播删除操作；双向同步冲突可保留副本。
- Office 预览依赖 WebView2 中的 OneDrive 官方页面；若会话过期需要在该窗口重新登录。
- 内置压缩包预览仅支持 ZIP；RAR/7Z/TAR 请下载后使用本地解压软件。
- 当前只发布 Windows x64；macOS 与 Android 尚未编译发布。
- 未做代码签名，Windows SmartScreen 可能提示未知发布者。
- 自动更新依赖用户配置 HTTPS 更新清单；正式版发布到 GitHub Releases。
- `session.web` 与 WebView2 Profile 等同于登录凭据，请勿共享。

## 免责声明

BetterOneDrive 是第三方客户端，**不隶属于 Microsoft**，也未获得 Microsoft 背书。OneDrive 和 Microsoft 是 Microsoft Corporation 的商标。

## 版本

当前版本：`1.0.7`（正式版，已发布 GitHub Releases）。

1.0.7 汇总：

- **液态玻璃材质**：全部窗口（主窗口、侧边栏、内容板、登录卡片、设置、文件详情、分享、版本历史、同步文件夹编辑、用户详情、压缩包预览与各类对话框）用同一份抓屏与合成器；逐像素基准哈希 `09268A4D…53B7FB` 有单元测试守着；修正了上游合成器输出时红蓝通道对调的问题，并去掉了标题栏搜索框在悬停/聚焦时的深色底框。
- **图片预览提速与预加载**：共享并预热 WebView2 预览环境、profile 持久化、选中即预取图片首块、预览时预热前后邻图、翻页改为页内换图与交叉淡入。
- **WinIslands 灵动岛传输完成通知**（自 1.0.6beta18 起）：上传/下载/文件夹下载/同步完成时推送卡片，卡片停留时长可自由输入（详见 [docs/ISLAND-NOTIFICATIONS.md](docs/ISLAND-NOTIFICATIONS.md)）。

`1.0.6beta18`–`1.0.6beta22` 是这一版的本地迭代记录，正式版 1.0.7 已发布到 GitHub Releases。
