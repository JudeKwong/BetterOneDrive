# 平台说明

## 1. 当前状态

| 平台 | 状态 | 文件管理方式 |
| --- | --- | --- |
| Windows x64 | ✅ 1.0.8 正式版 | WebView2 登录 + 原生 Avalonia 文件管理器 + 1.0.8 全部新功能 |
| macOS | 🚧 基础版（1.0.8，未实机验证、未签名） | 独立 Avalonia 应用：系统浏览器 OAuth PKCE（自填 Entra 客户端 ID）+ Microsoft Graph |
| Android | 🚧 基础版（1.0.8，真机启动冒烟通过） | 原生 Android 应用：系统 WebView 登录 + Core `OneDriveWebClient`，Keystore AES-GCM 会话、多账号、回收站、仅 Wi-Fi 传输、照片缩略图列表 |

## 2. Windows x64

### 已实现

- 使用 Microsoft Edge WebView2 打开 Microsoft 官方 OneDrive 登录页。
- 登录面板会先检测 Chrome、Edge、Firefox 等浏览器中的 Microsoft 账号，再让你选择复用或登录其他账号。
- 登录后读取官方页面自己的 `Identity.OAuth` 网页令牌与 Cookie。
- 网页令牌与 Cookie 快照使用 Windows DPAPI `CurrentUser` 加密保存到 `session.web`。
- 原生文件管理器：
  - 我的文件 / 回收站 / 同步空间 / 传输任务；
  - 文件夹导航、面包屑、前进后退和路径跳转；
  - 多选、批量下载、移动、复制、剪切和删除；
  - 文件上传、文件夹上传、文件夹递归下载；
  - 新建文件夹、新建文本文件、重命名和回收站；
  - 全局搜索、彩色标签、文件详情和版本历史；
  - 图片/PDF/音频/视频预览，Office 在线预览和 ZIP 内容列表；
  - 图片/视频查看器支持最大 64 倍缩放、拖动和适应窗口；
  - 传输中心支持速度、暂停/继续、重试、并发、限速和冲突策略；
  - 文件夹同步、离线文件、双栏文件管理；
  - 系统托盘、关闭到托盘、开机启动、右键上传和完成通知；
  - 代理设置；检查更新位于设置中。- 令牌过期时使用离屏 WebView2 自动刷新；失败时提示重新登录。
- 支持深色 / 浅色主题。
- 单文件、自包含、win-x64 发布。

### 依赖

- Windows 10 1809+ / Windows 11。
- Microsoft Edge WebView2 Runtime。
- 能访问 `onedrive.live.com`、`login.live.com`、`login.microsoftonline.com` 等 Microsoft 域名。

### 已知限制

- 文件 API 使用 OneDrive 官方网页的 `_api/v2.0` 同源接口，不是稳定公开 API。
- 回收站、分享和版本历史依赖 OneDrive 网页接口，接口变化时会显示错误。
- Office 预览依赖 WebView2 中的 OneDrive 官方页面，可能需要在该窗口重新登录。
- 文件夹同步不传播删除操作；内置压缩包预览仅支持 ZIP。
- 自动更新依赖用户配置 HTTPS 更新清单，当前 Beta 不包含远端发布源。
- 多账户通过独立账户窗口实现，不是单窗口内即时切换。
- `session.web` 与 WebView2 Profile 等同于登录凭据，必须视为敏感数据。
- 无代码签名，可能出现 SmartScreen 提示。

## 3. macOS 预留

计划实现：

1. 新增 macOS 桌面壳，复用 `BetterOneDrive.Core` 与 `BetterOneDrive.UI`。
2. 用 WKWebView 打开 Microsoft 官方登录页。
3. 通过 WKWebView 的网页存储读取 OneDrive 网页令牌与 `WKHTTPCookieStore` Cookie。
4. 用 Keychain 加密保存网页会话。
5. 原生文件管理器复用 `OneDriveWebClient`；按 macOS 实际网页接口差异适配。
6. 在 `.app` 签名与公证后发布。

约束：

- 不接触用户密码。
- Cookie 与令牌不能写入明文文件。
- 必须处理 App Sandbox、网络权限与 Keychain 访问组。

建议运行时标识：

```text
osx-x64
osx-arm64
```

## 4. Android 预留

计划实现：

1. 新增 Android 头项目，复用 Core；UI 需要 Avalonia Android 适配或独立原生界面。
2. 用 Android WebView 打开 Microsoft 官方登录页。
3. 读取网页会话令牌与 `CookieManager` Cookie。
4. 用 Android Keystore 加密保存会话。
5. 原生文件管理器复用 `OneDriveWebClient`。
6. 处理进程重建、网络切换与会话迁移。

约束：

- 不接触用户密码。
- Cookie 与令牌不能写入外部存储或日志。
- 发布前必须验证登录、会话恢复与文件操作。

建议目标：

```text
android-arm64
android-x64（模拟器）
```

## 5. 平台接口边界

### 浏览器认证

```csharp
public interface IWebAuthProvider
{
    bool IsAvailable { get; }
    Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default);
    Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default);
    Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default);
    Task SignOutAsync(CancellationToken cancellationToken = default);
}
```

### 令牌访问

```csharp
public interface IWebAccessTokenProvider
{
    bool IsSignedIn { get; }
    Task<WebAuthSession> GetSessionAsync(
        bool forceRefresh,
        CancellationToken cancellationToken = default);
}
```

### 文件客户端

```csharp
public interface IOneDriveClient
{
    Task<DriveSummary> GetDriveAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DriveItem>> GetChildrenAsync(string folderPath, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DriveItem>> GetRecentAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DriveItem>> GetSharedWithMeAsync(CancellationToken cancellationToken = default);
    Task<DriveItem> CreateFolderAsync(string parentPath, string name, CancellationToken cancellationToken = default);
    Task<DriveItem> RenameAsync(string itemId, string newName, CancellationToken cancellationToken = default);
    Task DeleteAsync(string itemId, CancellationToken cancellationToken = default);
    Task UploadAsync(string localPath, string remotePath, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default);
    Task DownloadAsync(string itemId, string localPath, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default);
}

public sealed record FilePreviewRequest(string FileName, string LocalPath, string? WebUrl);

public interface IFilePreviewService
{
    bool IsAvailable { get; }
    Task ShowAsync(FilePreviewRequest request, CancellationToken cancellationToken = default);
}
```

## 6. 发布与验证原则

- Windows 当前只发布 `win-x64` 单文件。
- macOS / Android 在真正构建、测试、签名和冒烟验证前，不得标记为可用。
- Beta 版本只保留本地，不上传远端。
- 每个平台发布时都要验证：
  - 登录通过 Microsoft 官方页面完成；
  - 应用不要求客户端 ID / 租户 / 客户端密钥；
  - Cookie 与令牌仅保存在平台安全存储；
  - 登出后可清除本机会话与浏览器 Profile；
  - 原生文件管理可浏览、上传、下载、重命名和删除；
  - 发布目录不含 Cookie、令牌、Profile 或日志。
