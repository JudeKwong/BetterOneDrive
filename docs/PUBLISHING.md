# 发布说明

## 1. 版本

```text
版本：1.0.4
阶段：正式版
平台：Windows x64
类型：单文件、自包含
```

## 2. 发布目录

```text
releases/1.0.4/
├─ BetterOneDrive-1.0.4-windows-x64-singlefile.exe
├─ THIRD-PARTY-NOTICES.md
└─ licenses/
```

本地版本目录只保留以上最小产物，不包含源码、`bin/`、`obj/`、ZIP、PDB、日志、Cookie、令牌、预览缓存或 WebView2 Profile。

## 3. 发布前验证

```powershell
dotnet build BetterOneDrive.sln -c Release
dotnet test tests\BetterOneDrive.Core.Tests\BetterOneDrive.Core.Tests.csproj -c Release --no-build
```

要求：

- Release 构建 0 错误。
- Core 单元测试 40/40 通过。
- XAML 编译通过。
- 原生文件列表在已登录会话下可加载。
- 上传、下载、新建文件夹、重命名、删除接口路径与客户端单元测试通过。
- 缓存式预览：图片查看器、PDF Range 缓存、音频 Range 缓存实际窗口验证通过。
- 关闭应用后预览缓存自动清理；设置中“清理预览缓存”实际验证通过。
- 图片/视频查看器支持缩放、拖动和适应窗口。
- 传输任务显示在左侧导航栏。
- 令牌过期时能刷新一次；失败时提示重新登录。

真实 Microsoft 账户登录验证只能由用户本人完成，自动化测试不得尝试获取用户密码。

## 4. 构建临时目录

```powershell
$env:TEMP\BetterOneDrive-build
$env:TEMP\BetterOneDrive-publish\1.0.4
```

构建临时目录与发布目录分离；发布完成后清理临时目录。

## 5. Windows 单文件发布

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

## 6. 复制发布产物

```powershell
New-Item -ItemType Directory -Path releases\1.0.4 -Force
Copy-Item `
  "$env:TEMP\BetterOneDrive-publish\1.0.4\BetterOneDrive.Desktop.exe" `
  "releases\1.0.4\BetterOneDrive-1.0.4-windows-x64-singlefile.exe" `
  -Force
Copy-Item THIRD-PARTY-NOTICES.md releases\1.0.4 -Force
Copy-Item licenses releases\1.0.4 -Recurse -Force
```

## 7. 发布清单核对

- [ ] 目录名为 `releases/1.0.4/`。
- [ ] EXE 名称包含项目名、版本、平台和类型。
- [ ] 没有 `session.web`、`session.cookies`、`WebView2/`、`*.log`、预览缓存。
- [ ] 没有 `obj/`、`bin/`、源码或测试文件。
- [ ] `THIRD-PARTY-NOTICES.md` 与许可证齐全（含 WebView2 许可证）。
- [ ] 旧版本目录仍保留。
- [ ] Beta 版本未上传远端。

## 8. 计算 SHA256

```powershell
Get-FileHash `
  releases/1.0.4/BetterOneDrive-1.0.4-windows-x64-singlefile.exe `
  -Algorithm SHA256
```

本次本地交付记录：

```text
文件：releases/1.0.4/BetterOneDrive-1.0.4-windows-x64-singlefile.exe
大小：45,835,129 字节（约 43.71 MiB）
SHA256：73340B1322F07AC10889564DF6EECD39D13ED781EF8AAD6F3E3137DA741DD9BF
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.4
验证：Release 构建 0 错误、0 警告；Core 单元测试 40/40 通过；主窗口启动、缓存目录回退和新界面初始化已验证
未验证：所有账户类型与视频编码的人工交互冒烟测试
```

## 9. 清理临时产物

确认发布文件已复制后，只清理本次构建的临时目录：

```powershell
Remove-Item "$env:TEMP\BetterOneDrive-publish\1.0.4" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$env:TEMP\BetterOneDrive-build" -Recurse -Force -ErrorAction SilentlyContinue
```

不得清理：

- `releases/` 历史版本；
- `%LOCALAPPDATA%\BetterOneDrive` 用户数据；
- 用户正在运行的应用文件。

## 10. 远端发布

- Beta / 迭代版本：**不上传远端**。
- 正式版本：才上传完整的多平台、多类型资产。
- 当前 1.0.4 正式版发布到 GitHub Releases。
- 官网部署到 Cloudflare Workers 静态站点：https://betteronedrive.JudeKwong.com/

## 11. 版本记录

| 版本 | 日期 | 平台 | 说明 |
| --- | --- | --- | --- |
| 1.0.0beta1 | 2026-12-05 | Windows x64 | 首个本地 Beta：深色模式、登录与文件管理界面 |
| 1.0.0beta2 | 2026-12-05 | Windows x64 | 单文件自包含发布；调整本机回调地址 |
| 1.0.0beta3 | 2026-12-05 | Windows x64 | 增加应用内 WebView2 登录窗口与深色登录页（后续版本移除） |
| 1.0.0beta4 | 2026-12-05 | Windows x64 | 官方网页登录 + Cookie 抓取实验（文件接口未完成） |
| 1.0.0beta5 | 2026-12-06 | Windows x64 | 改为 Microsoft Graph 原生文件管理；OAuth 2.0 + PKCE |
| 1.0.0beta6 | 2026-12-06 | Windows x64 | 修复面包屑返回与上传后误刷新；拖拽时忽略文件夹 |
| 1.0.0beta7 | 2026-12-06 | Windows x64 | 浏览器 Cookie 登录：内嵌 WebView2 打开 Microsoft 官方登录页，文件操作由官方 OneDrive 网页提供 |
| 1.0.0beta8 | 2026-12-06 | Windows x64 | 浏览器 Cookie 登录 + 原生文件管理：WebView2 仅负责登录/令牌刷新；原生界面调用 OneDrive 官方网页同源 `_api/v2.0` 接口 |
| 1.0.0beta9 | 2026-12-06 | Windows x64 | 增加文件预览：文本/代码与图片原生预览；PDF、音频、视频独立预览窗口；Office/压缩包显示信息与 OneDrive 网页入口 |
| 1.0.0beta10 | 2026-12-06 | Windows x64 | 缓存式预览：Range 分块缓存、不进入传输任务；图片/视频缩放拖动查看器；关闭应用自动清缓存；设置清缓存；传输任务移至左侧栏 |
| 1.0.0 | 2026-12-06 | Windows x64 | 首个正式版：Cookie 登录、原生文件管理、多选批量操作、预览、传输中心、回收站、分享、版本历史、文件夹同步、系统托盘和自动保存设置；发布 GitHub Release 与官网 |
| 1.0.1 | 2026-12-06 | Windows x64 | 统一圆角按钮、右键菜单、菜单项和下拉菜单样式；官网下载入口统一跳转 GitHub Releases |
| 1.0.2 | 2026-12-06 | Windows x64 | 基于 ScreenBench Relaydesk 规范重设计主界面、主题 tokens、导航、卡片和设置/分享/版本/同步/用户详情窗口 |
| 1.0.3 | 2026-12-06 | Windows x64 | 关闭窗口到系统托盘默认改为关闭；已有用户手动设置保持不变 |
| 1.0.4 | 2026-12-06 | Windows x64 | 目录预加载改为 8 路并发和两层预热，默认 64、最高 128；恢复顶部可编辑文件夹路径栏 |