![BetterOneDrive](https://betteronedrive.JudeKwong.com/assets/github-social.png)

# BetterOneDrive

> 第三方 Microsoft OneDrive 客户端（非官方），默认深色模式。当前交付 **Windows x64**，代码结构为 macOS 与 Android 预留。

当前版本：**1.0.4**（正式版）。

> UI 设计参考：[ScreenBench](https://screenbench.dev/) 的 Relaydesk 桌面工作台规范（MIT）。

- 官网：[betteronedrive.JudeKwong.com](https://betteronedrive.JudeKwong.com/)
- 下载：[GitHub Releases](https://github.com/JudeKwong/BetterOneDrive/releases/latest)
- 源代码：[GitHub 仓库](https://github.com/JudeKwong/BetterOneDrive)

> **1.0.4 状态**
>
> 登录仍是 **浏览器 Cookie 登录**：内嵌 Microsoft Edge WebView2 只负责 Microsoft 官方登录页和必要时的会话刷新。
> 登录完成后，BetterOneDrive 使用 **原生 Avalonia 文件管理器**读写 OneDrive，不把 OneDrive 网页作为主文件界面。
>
> Microsoft Graph 不接受浏览器 Cookie，因此项目使用 Microsoft 官方 OneDrive 网页自身的同源文件接口
> `https://onedrive.live.com/_api/v2.0`。该接口不是稳定的公开 API，可能随网页更新而变化；
> BetterOneDrive 会明确提示错误，不会伪造成功。

## 核心特性

- **浏览器 Cookie 登录**：WebView2 打开 Microsoft 官方登录页，不接触密码；不需要应用程序 ID、租户或 Entra 注册。
- **原生文件管理**：我的文件、回收站、同步空间和传输任务。
- **多选与批量操作**：Ctrl / Shift 多选，批量下载、移动、复制、剪切、删除。
- **资源管理器式操作**：拖拽移动、上传文件/文件夹、右键菜单、剪切/复制/粘贴、重命名、删除、前进/后退和路径跳转。
- **目录预加载**：默认预热 64 个一级文件夹，使用 8 路并发，并继续预热第二层常用文件夹；可在设置中调整至 128。
- **全局搜索**：按 Enter 在整个 OneDrive 中搜索，并保留最近搜索记录。
- **缩略图与网格视图**：图片、视频和 PDF 缩略图，列表/网格随时切换。
- **完整预览**：文本/代码、图片、PDF、音频、视频、Office 在线预览和 ZIP 内容列表；RAR/7Z 等格式提示使用本地应用。
- **图片 / 视频查看器**：滚轮或按钮缩放、拖动、适应窗口，最大 64 倍缩放；同一窗口左右切换。
- **缓存设置**：预览缓存目录可配置，软件关闭时自动清理，设置中可手动清理。
- **传输中心**：上传/下载顶部切换，显示单任务与总速度、暂停/继续、全部暂停/继续、失败重试、自动重试、并发数、带宽限制和冲突策略。
- **文件夹传输**：文件夹递归下载、文件夹上传并保留目录结构。
- **回收站**：还原、永久删除、清空回收站（接口不支持时给出明确提示）。
- **分享管理**：创建查看/编辑/组织内链接，可选择有效期和访问密码，查看并取消权限。
- **版本历史**：查看文件历史版本并恢复。
- **标签与文件详情**：彩色标签、大小/时间/MIME/哈希详情、复制路径、计算文件夹大小和重复文件候选。
- **文件夹同步**：本地与 OneDrive 单向/双向同步、排除规则、定时执行、冲突保留副本；不会自动传播删除操作。
- **Windows 集成**：系统托盘、关闭到托盘（默认关闭）、开机启动、资源管理器右键“上传到 BetterOneDrive”和完成通知。
- **网络与更新**：HTTP/HTTPS 代理；检查更新和诊断日志入口位于设置中。
- **安全存储**：网页令牌与 Cookie 快照使用 Windows DPAPI（当前用户作用域）加密保存。

## 登录方式（首次使用）

1. 启动 BetterOneDrive，点击“使用 Microsoft 账户登录”。
2. 应用打开内嵌 Microsoft Edge WebView2 官方登录窗口。
3. 在 Microsoft 官方页面完成登录（个人账户或工作 / 学校账户）。
4. 登录完成后读取该网页会话的访问令牌与 Cookie，并使用 DPAPI 加密保存。
5. 登录窗口自动关闭，进入原生文件管理器。

**不需要**：应用程序（客户端）ID、租户、客户端密钥、Entra 应用注册、管理员同意配置。

## 功能说明

| 功能 | 1.0.4 |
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
- **预览缓存**：缓存在本机独立目录，软件关闭时自动清理；Viewer 使用仅绑定 `127.0.0.1` 的本地临时服务。
- **不包含遥测、广告或第三方分析 SDK**。
- **文件内容只在你的设备与 Microsoft 服务之间传输**。

## 系统要求

- Windows 10 1809 及以上，或 Windows 11（x64）。
- 发布包为 **自包含单文件**，无需预先安装 .NET 运行时。
- 需要 **Microsoft Edge WebView2 Runtime**。
- 需要能访问 `onedrive.live.com`、`login.live.com`、`login.microsoftonline.com` 等 Microsoft 域名。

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
  -o "$env:TEMP\BetterOneDrive-publish\1.0.4"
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
| Windows x64 | ✅ 1.0.4 | 单文件自包含；WebView2 登录；原生文件管理 |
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

当前版本：`1.0.4`（正式版）。