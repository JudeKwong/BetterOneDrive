# 第三方组件与许可证声明

BetterOneDrive 使用了以下第三方组件。本文件随发布包分发；完整许可证文本位于 `licenses/` 目录。

## 1. 运行时组件（随应用分发）

| 组件 | 版本 | 许可证 | 用途 | 许可证文件 |
| --- | --- | --- | --- | --- |
| Avalonia | 11.0.13 | MIT | 跨平台 UI 框架 | `Avalonia-LICENSE.txt` |
| Avalonia.Desktop | 11.0.13 | MIT | 桌面平台后端 | `Avalonia-LICENSE.txt` |
| Avalonia.Themes.Fluent | 11.0.13 | MIT | Fluent 主题 | `Avalonia-LICENSE.txt` |
| Avalonia.Fonts.Inter | 11.0.13 | MIT（集成代码） | 内置 Inter 字体 | `Avalonia-LICENSE.txt` |
| Inter 字体 | 随 Avalonia.Fonts.Inter | SIL Open Font License 1.1 | 界面字体 | `Inter-OFL-1.1.txt` |
| Iconoir | 7.x | MIT | 按钮与导航的 Apple 风格线性图标（几何数据子集） | `Iconoir-MIT.txt` |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | MVVM 源生成器与命令 | `CommunityToolkit.Mvvm-LICENSE.md` |
| Microsoft.Web.WebView2 | 1.0.4370.26 | Microsoft 许可（BSD 风格） | 内嵌 Microsoft Edge WebView2，承载 Microsoft 官方 OneDrive 登录、后台令牌刷新，以及 PDF/音频/视频预览 | `Microsoft.Web.WebView2-LICENSE.txt` / `Microsoft.Web.WebView2-NOTICE.txt` |
| System.Security.Cryptography.ProtectedData | 8.0.0 | MIT | Windows DPAPI 网页令牌与 Cookie 快照加密 | `ProtectedData-LICENSE.txt` |
| SkiaSharp | 2.88.7 | MIT | 2D 图形渲染（Avalonia 依赖） | `SkiaSharp-LICENSE.txt` |
| Skia | 随 SkiaSharp | BSD 3-Clause | SkiaSharp 原生渲染引擎 | `Skia-BSD-3-Clause.txt` |
| HarfBuzzSharp | 7.3.0 | MIT | 文本整形（Avalonia 依赖） | `HarfBuzzSharp-LICENSE.txt` |
| HarfBuzz | 随 HarfBuzzSharp | MIT（Old MIT） | HarfBuzzSharp 原生库 | `HarfBuzz-MIT.txt` |
| Microsoft.Data.Sqlite / Microsoft.Data.Sqlite.Core | 8.0.10 | MIT | 照片库本机 SQLite 索引 | `Microsoft.Data.Sqlite-LICENSE.txt` |
| SQLitePCLRaw（bundle_e_sqlite3 / core / provider / lib） | 2.1.6 | Apache-2.0 | Microsoft.Data.Sqlite 的原生 SQLite 绑定与库分发 | `SQLitePCLRaw-LICENSE.txt` |
| SQLite | 随 SQLitePCLRaw 2.1.6 | Public Domain | 本机照片索引数据库引擎；未修改 | `SQLite-PublicDomain.txt` |
| SharpCompress | 0.51.0 | MIT | ZIP / RAR / 7Z / TAR 压缩包在线列出与安全解压（“解压到 OneDrive”） | `SharpCompress-LICENSE.txt` |
| System.Drawing.Common | 8.0.10 | MIT | Windows 桌面壳：区域截图与剪贴板图片读取 | `System.Drawing.Common-LICENSE.txt` |
| Microsoft.Win32.SystemEvents | 8.0.0 | MIT | System.Drawing.Common 的传递依赖 | `Microsoft.Win32.SystemEvents-LICENSE.txt` |
| .NET Runtime | 8.0.x | MIT | 自包含运行时 | `dotnet-runtime-LICENSE.txt` |

## 1.1 液态玻璃材质（源码级移植，随应用分发）

主界面与所有窗口的液态玻璃材质来自下列 MIT 项目，逐像素算法按其规范移植为 C#（`src/BetterOneDrive.Core/Glass/`），
呈现层从 WPF 改写为 Avalonia（`src/BetterOneDrive.UI/Glass/`）。

| 组件 | 许可证 | 用途 | 许可证文件 |
| --- | --- | --- | --- |
| LiquidGlass（JudeKwong，WinIslands 材质） | MIT | SPEC.md 的逐像素规范、CornerProfile、mip 链、合成器、GDI 抓屏与 `WDA_EXCLUDEFROMCAPTURE` 集成 | `LiquidGlass-MIT.txt` |
| Atrium Desktop（wynter-yaxley） | MIT | 材质数学原始出处（`glass.hlsl`、`GlassPreview.cs`、`corner_profile.h`） | `Atrium-Desktop-MIT.txt` |

> 材质参数（Liquid / Frosted 预设）沿用上游规范；BetterOneDrive 另加了整窗与浮层两套预设值。
> 应用把窗口排除出屏幕捕获，才能让玻璃看到窗口背后的桌面；关闭该材质后窗口重新出现在截图与录屏中。

> BetterOneDrive 使用 Microsoft.Web.WebView2 承载 **Microsoft 官方 OneDrive 登录页**，并用于后台刷新网页会话及 PDF/音频/视频预览；主文件界面和文本/图片预览是原生 Avalonia 控件。
> 目标机器需要 Microsoft Edge WebView2 Runtime；该 Runtime 由 Microsoft 单独分发，不包含在本项目的 WebView2 托管程序集许可证文本中。
> Microsoft Edge / WebView2 Runtime 的使用仍受 Microsoft 相关条款约束。

## 2. 构建 / 测试组件（不随应用分发）

| 组件 | 版本 | 许可证 | 用途 |
| --- | --- | --- | --- |
| Microsoft.NET.Test.Sdk | 18.8.1 | MIT | 测试宿主 |
| xunit.v3 | 3.2.2 | Apache-2.0 | 单元测试框架 |
| xunit.runner.visualstudio | 3.1.5 | Apache-2.0 | 测试运行器 |

> 测试组件仅用于开发与 CI，不会进入 `releases/` 发布目录。

## 3. 服务与商标

- **Microsoft 官方 OneDrive 网页接口**：BetterOneDrive 通过 WebView2 完成官方登录，并使用官方页面自身的 `_api/v2.0` 同源接口进行原生文件管理。
- **浏览器 Cookie 登录**：登录在 Microsoft 官方页面完成；应用读取网页令牌与 Cookie 快照并以 DPAPI 加密保存在本机，仅用于 OneDrive 文件接口，不发送到第三方服务器。
- **Microsoft / OneDrive / Edge / WebView2** 是 Microsoft Corporation 的商标。
- BetterOneDrive 是第三方项目，不隶属于 Microsoft，也未获得 Microsoft 背书。

## 4. 许可证文本位置

```text
THIRD-PARTY-NOTICES.md
licenses/
├─ Avalonia-LICENSE.txt
├─ Atrium-Desktop-MIT.txt
├─ CommunityToolkit.Mvvm-LICENSE.md
├─ dotnet-runtime-LICENSE.txt
├─ HarfBuzz-MIT.txt
├─ HarfBuzzSharp-LICENSE.txt
├─ Iconoir-MIT.txt
├─ Inter-OFL-1.1.txt
├─ LiquidGlass-MIT.txt
├─ Microsoft.Web.WebView2-LICENSE.txt
├─ Microsoft.Web.WebView2-NOTICE.txt
├─ Microsoft.Data.Sqlite-LICENSE.txt
├─ ProtectedData-LICENSE.txt
├─ ScreenBench-LICENSE.txt
├─ Skia-BSD-3-Clause.txt
├─ SkiaSharp-LICENSE.txt
├─ SQLite-PublicDomain.txt
└─ SQLitePCLRaw-LICENSE.txt
```

如对许可证有疑问，请以各上游项目发布的许可证原文为准。

- Avalonia: <https://github.com/AvaloniaUI/Avalonia/blob/master/licence.md>
- Atrium Desktop: <https://github.com/wynter-yaxley/atrium-desktop>
- CommunityToolkit.Mvvm: <https://github.com/CommunityToolkit/dotnet/blob/main/License.md>
- LiquidGlass: <https://github.com/JudeKwong/LiquidGlass>
- Microsoft.Web.WebView2: <https://www.nuget.org/packages/Microsoft.Web.WebView2>
- Microsoft.Data.Sqlite: <https://learn.microsoft.com/dotnet/standard/data/sqlite/>
- SQLitePCLRaw: <https://github.com/ericsink/SQLitePCL.raw>
- SQLite: <https://www.sqlite.org/copyright.html>
- SkiaSharp: <https://github.com/mono/SkiaSharp/blob/main/LICENSE.md>
- HarfBuzzSharp: <https://github.com/mono/SkiaSharp/blob/main/LICENSE.md>
- Inter: <https://github.com/rsms/inter/blob/master/LICENSE.txt>
- .NET: <https://github.com/dotnet/runtime/blob/main/LICENSE.TXT>

## 5. UI 设计参考

- **Arke**：AGPL-3.0，用于 BetterOneDrive 的深色工作台视觉与布局参考。项目地址：https://github.com/Koimsurai/Arke 。
  - 本次改造**未复制** Arke 的 Rust/GPUI 源码、图标或图片素材，因此 Arke 代码不随本项目分发，也不改变本项目的许可证。
  - 若未来复制任何 Arke 代码或资产，必须同时附带 AGPL-3.0 许可证全文、保留版权声明，并更新本声明与发布包中的许可证文件。
- **ScreenBench / Relaydesk**：MIT License，早期桌面工作台布局与设计规则参考。项目地址：https://github.com/xintu1314/screenbench ，许可证文件：ScreenBench-LICENSE.txt。
