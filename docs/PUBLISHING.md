# 发布说明

> **当前正式版本：1.0.9（2027-01-03 已发布到 GitHub Releases 标签 `v1.0.9`，全平台资产）。** 1.0.9 合并 1.0.9beta1（Android 手机版登录优化）与 1.0.9beta2（照片库 2.0）。GitHub Release 资产：`BetterOneDrive-1.0.9-windows-x64.exe`（55,408,453 字节 / 52.84 MiB，SHA-256 `3F21F4EE945A4F948ED894E9B9BACBB870E8CC73D926A61911E7E8D7F45F299E`）、`BetterOneDrive-1.0.9-android-universal.apk`（26,276,107 字节 / 25.06 MiB，SHA-256 `7381A6C5EC97E8FC8B28B225091141883A7DF5B4022139E0B237CC983B021519`）、`BetterOneDrive-1.0.9-macos-arm64.zip`（46,068,194 字节 / 43.93 MiB，SHA-256 `B2C970D9542B5DBBB8774BCE377761809B2879A4756662D992EE426EA4FC7122`）、`BetterOneDrive-1.0.9-macos-x64.zip`（47,827,523 字节 / 45.61 MiB，SHA-256 `B63D6C7B965931986D82A2590D4C9F89A10C29D0D05E5E46196570CEC664F397`）。本地 `releases/1.0.9/` 按最小产物规则只保留 Windows x64 单文件、`THIRD-PARTY-NOTICES.md` 与 `licenses/`（21 个文件）。发布时 Core 单元测试 154/154 通过，Release 构建 0 警告 0 错误，publish 仅有既有 `WebViewAuthBroker` IL3000 提示；官网已部署 1.0.9 到 Cloudflare Workers（最终 Version ID `e78044e9-8793-43c4-807a-d3cb782008a9`）。Android versionCode 4 / versionName 1.0.9，含 4 个 ABI，沿用 `CN=Android Debug` 签名证书（与 1.0.8 / 1.0.9beta1 一致）；macOS 交叉发布 osx-arm64 / osx-x64 并打包 `.app`（`Info.plist` 1.0.9），未签名未公证、未在 Mac 实机验证。

> **上一正式版本：1.0.8（2027-01-01 已发布到 GitHub Releases 标签 `v1.0.8`，全平台资产）。** 资产：Windows `BetterOneDrive-1.0.8-windows-x64.exe`（55,381,607 字节，SHA-256 `7F6A6A04185EB377D67667831AFF0B34874919E14E467A5650451D39B3A312A2`）、Android `BetterOneDrive-1.0.8-android-universal.apk`（26,231,051 字节，SHA-256 `4ED1CB46E578A8D041561D0473B640037A00EE15D49FA19EE6AB7B048639F081`）、macOS `BetterOneDrive-1.0.8-macos-arm64.zip`（44,806,547 字节，SHA-256 `B2EC510CD85E7D6CF87BF2421A2AF10346B69CB46251887683EDE6B0D3D4CED7`）与 `BetterOneDrive-1.0.8-macos-x64.zip`（46,464,620 字节，SHA-256 `97D1C8BE413E32ED30B15E6D1E2CB3F8A9953A14947061E2175AE35DAEDE1940`）。本地迭代 `1.0.9beta1`（Android，仅本地）与 `1.0.9beta2`（Windows，照片库 2.0，仅本地）的目录与 CHANGELOG 记录保持不变；下文命令与产物记录保留 1.0.8beta10 等历史示例。
## 1. 版本

```text
版本：1.0.8beta10
阶段：本地 Beta（不上传远端）
平台：Windows x64
类型：单文件、自包含
```

## 2. 发布目录

```text
releases/1.0.8beta10/
├─ BetterOneDrive-1.0.8beta10-windows-x64-singlefile.exe
├─ THIRD-PARTY-NOTICES.md
└─ licenses/
```

本地版本目录只保留以上最小产物，不包含源码、`bin/`、`obj/`、ZIP、PDB、日志、Cookie、令牌、预览缓存或 WebView2 Profile。

## 3. 发布前验证

```powershell
dotnet build BetterOneDrive.sln -c Release
dotnet test BetterOneDrive.sln -c Release --no-build
```

要求：

- Release 构建 0 错误。
- Core 单元测试 96/96 通过（含液态玻璃基准哈希 `09268A4D…53B7FB`、照片库测试、归一化视口中心缩放 / 平移的 8 项回归测试、玻璃激活策略 3 项测试）。
- XAML 编译通过。
- 原生文件列表在已登录会话下可加载。
- 上传、下载、新建文件夹、重命名、删除接口路径与客户端单元测试通过。
- 图片预览：统一 `ImageViewerWindow` 灯箱查看器，照片库与文件管理器共用，不创建 WebView2；全幅中性舞台、悬浮圆角操作栏 / 缩放条 / 可切换信息面板；指针锚定滚轮缩放、拖动边界约束、双击缩放、百分比标签、方向键切换与失败重试；缩放后出现覆盖式水平 / 垂直滚动条并支持快速拖动惯性，滚动条可直接到达图片任意边缘；旧 `NativeImagePreviewWindow`、`PhotoLibraryViewerWindow` 已移除。
- 非图片媒体：原生 STA + 顶层 Win32 窗口承载 WebView2；profile 位于本次会话目录，实际窗口加载与关闭路径保留。
- 关闭应用后预览缓存自动清理；设置中“清理预览缓存”实际验证通过。
- 图片/视频查看器支持缩放、拖动和适应窗口；照片查看器与文件图片预览的滚轮缩放以鼠标指针为锚点，并在带留白或横向铺满的图像区域中保持锚点图像位置不变。
- 传输任务显示在左侧导航栏。
- 令牌过期时能刷新一次；失败时提示重新登录。
- 照片库：图片识别（MIME 优先、扩展名兜底、视频拒绝）、时间来源回退、按 item id 去重、folder cTag / item eTag 未变跳过、取消后续扫、受控并发（最多 3 路）、旧队列 schema 迁移续扫、429 Retry-After、删除条目失效标记与清理、收藏 / 相簿重开持久化测试通过；本地索引 / 缩略图路径不包含账号或发布内容。
- 照片界面：设置窗口「照片」页可用；照片页采用无厚边框的圆角方形照片流、月份标题与独立「视图」菜单（小 / 中 / 大、最新 / 最早）；本地 ViewModel 冒烟验证自动扫描、搜索、排序、缩略图大小保存、Ctrl / Shift 选择、批量收藏、查看器返回保留筛选、错误状态不冒充空库。

真实 Microsoft 账户登录验证只能由用户本人完成，自动化测试不得尝试获取用户密码。

## 4. 构建临时目录

```powershell
$env:TEMP\BetterOneDrive-build
$env:TEMP\BetterOneDrive-publish\1.0.8beta10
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
  -o "$env:TEMP\BetterOneDrive-publish\1.0.8beta10"
```

## 6. 复制发布产物

```powershell
New-Item -ItemType Directory -Path releases\1.0.8beta10 -Force
Copy-Item `
  "$env:TEMP\BetterOneDrive-publish\1.0.8beta10\BetterOneDrive.Desktop.exe" `
  "releases\1.0.8beta10\BetterOneDrive-1.0.8beta10-windows-x64-singlefile.exe" `
  -Force
Copy-Item THIRD-PARTY-NOTICES.md releases\1.0.8beta10 -Force
Copy-Item licenses releases\1.0.8beta10 -Recurse -Force
```

## 7. 发布清单核对

- [ ] 目录名为 `releases/1.0.8beta10/`。
- [ ] EXE 名称包含项目名、版本、平台和类型。
- [ ] 没有 `session.web`、`session.cookies`、`WebView2/`、`*.log`、预览缓存。
- [ ] 没有 `obj/`、`bin/`、源码或测试文件。
- [ ] `THIRD-PARTY-NOTICES.md` 与许可证齐全（含 WebView2 许可证）。
- [ ] 旧版本目录仍保留。
- [ ] Beta 版本未上传远端。

## 8. 计算 SHA256

```powershell
Get-FileHash `
  releases/1.0.8beta10/BetterOneDrive-1.0.8beta10-windows-x64-singlefile.exe `
  -Algorithm SHA256
```

### 1.0.8beta10（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta10/BetterOneDrive-1.0.8beta10-windows-x64-singlefile.exe
大小：47,162,980 字节（约 44.98 MiB）
SHA256：C180B86824BF9774C0A01C9AC42E5862A9ACD09B1C0C6FE38B93CB863982AE65
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta10
验证：Release 构建 0 错误、0 警告；完整测试 96/96 通过；
      液态玻璃开关重构通过；publish 成功（存在既有 IL3000 警告：WebViewAuthBroker 使用 Assembly.Location，与历史版本一致）；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/（18 份），
      无日志 / 数据库 / 配置 / 账号 / 缓存 / ZIP / PDB / 构建中间产物
未验证：真实窗口内反复勾选液态玻璃与后台合成时序、真实 Microsoft 账户窗口手测需用户本机复核；
      本轮未 Commit / Push / 上传 Release
```

### 1.0.8beta9（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta9/BetterOneDrive-1.0.8beta9-windows-x64-singlefile.exe
大小：47,162,393 字节（约 44.98 MiB）
SHA256：D3336788937010AAE06138B26D60D07F3DB0FEE78790D096DC8D8917733C3E14
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta9
验证：Release 构建 0 错误、0 警告；完整测试 93/93 通过；
      Liquid Glass 自然融合重构 Release 编译通过；官网四档视口无溢出；
      publish 成功（存在既有 IL3000 警告：WebViewAuthBroker 使用 Assembly.Location，与历史版本一致）；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/（18 份），
      无日志 / 数据库 / 配置 / 账号 / 缓存 / ZIP / PDB / 构建中间产物
未验证：真实桌面四背景下的玻璃观感、真实 Microsoft 账户窗口手测需用户本机复核；
      本轮未 Commit / Push / 上传 Release
```

### 1.0.8beta6（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta6/BetterOneDrive-1.0.8beta6-windows-x64-singlefile.exe
大小：47,160,905 字节（约 44.98 MiB）
SHA256：0F0765EFF288D32DE128122582A1BDB8D5E08E08CA723CE3A938B6DD347EE1E3
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta6
验证：Release 构建 0 错误、0 警告；完整测试 88/88 通过（Core 71 项 + 照片 / 兼容 / 缩放新增 17 项）；
      滚动偏移测试覆盖带留白与铺满宽度舞台：offset=0 时左边缘贴齐视口、最大 offset 时右边缘贴齐；
      ImageViewerWindow 接入缩放后覆盖的水平 / 垂直滚动条与拖动惯性；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/
未验证：真实窗口下滚动条拖动手感、惯性衰减与浅深主题观感需用户在本机用 beta6 复核；
      本轮未 Commit / Push / 上传 Release
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.8beta5（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta5/BetterOneDrive-1.0.8beta5-windows-x64-singlefile.exe
大小：47,156,381 字节（约 44.97 MiB）
SHA256：76F17F866F242D6C8A23FE15CFBC6DA459F4C9D03B102544D6F365054E87C51E
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta5
验证：Release 构建 0 错误、0 警告；完整测试 87/87 通过（Core 71 项 + 照片 / 兼容 / 缩放新增 16 项）；
      两种舞台形态的 PhotoZoomModel 锚点测试通过（带留白与横向铺满），并覆盖平移边界与缩回适应；
      统一 ImageViewerWindow 接管照片库与文件管理器图片预览，旧 NativeImagePreviewWindow /
      PhotoLibraryViewerWindow 已移除；XAML 编译通过；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/
未验证：真实 Microsoft 账户下的 beta5 可见窗口鼠标手感、全幅舞台 / 悬浮圆角控件 / 信息面板
      与浅深主题观感需用户在本机复核；本轮未 Commit / Push / 上传 Release
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.8beta4（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta4/BetterOneDrive-1.0.8beta4-windows-x64-singlefile.exe
大小：47,155,690 字节（约 44.97 MiB）
SHA256：2DDEC6BF68D873E8A32B5069CB32C76D73DD46E4E101835CF2D7FFD62895A87A
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta4
验证：Release 构建 0 错误、0 警告；完整测试 86/86 通过（Core 71 项 + 照片 / 兼容 / 缩放新增 15 项）；
      新增 PhotoZoomModel 测试：带留白图像在 (650,500) 以 2 倍放大后锚点像素仍映射到 (650,500)，
      并验证拖动边界约束与缩回适应窗口；XAML 编译通过；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/
未验证：真实 Microsoft 账户下的 beta4 可见窗口手测（新照片流、视图菜单、鼠标滚轮手感、浅/深主题）
      需用户在本机复核；本轮未 Commit / Push / 上传 Release
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.8beta3（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta3/BetterOneDrive-1.0.8beta3-windows-x64-singlefile.exe
大小：47,153,753 字节（约 44.97 MiB）
SHA256：314DA08B664536BE7E50884955A28F09AAB885AB66B498C8DD66F4A7D471CA75
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta3
验证：Release 构建 0 错误、0 警告；完整测试 85/85 通过（Core 71 项 + 照片/兼容/分页新增 14 项）；
      进程内 ViewModel 冒烟通过：自动扫描、搜索、排序、缩略图大小保存、Ctrl/Shift 选择、
      批量收藏、查看器返回保留筛选、错误状态不冒充空库；
      发布目录核对：仅 EXE、THIRD-PARTY-NOTICES.md 与 licenses/（含 SQLite / SQLitePCLRaw 许可证）
未验证：真实 Microsoft 账户的可见窗口手测（桌面控制授权超时，未启动单文件产物）；
      真实账号下的扫描、查看器、浅/深主题视觉与现有上传下载回归需由用户本机复核
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行；
      本轮未 Commit / Push / 上传 Release
```

### 1.0.8beta2（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta2/BetterOneDrive-1.0.8beta2-windows-x64-singlefile.exe
大小：45,994,447 字节（约 43.86 MiB）
SHA256：3F1605F39D71D7EF4AD69B4A5BAEE01284C96CC14CC5CD098CD5FA043F6CB8F4
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta2
验证：Release 构建 0 错误、0 警告；Core 单元测试 71/71 通过；图片预览端到端冒烟通过：
      预取 6,411,898 字节（1600×1000 多分块大图 + 两张小图，共 4 次 Range 请求）；
      打开大图、下一张小图（320×180）、下一张（480×240）、再上一张（320×180），网络请求数保持 4 次不变；
      缩放与适应窗口状态、主窗口模态禁用/恢复、日志无 WebView2 初始化、无错误；原生 WebView2 Profile 已改为会话目录
未验证：真实 Microsoft 账户下的手工界面点击（用户正在运行 1.0.8beta1，未结束其进程；冒烟用模拟 OneDrive Range 源和实际 Avalonia/图片解码栈）
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.8beta1（本地 Beta，不上传远端）

```text
文件：releases/1.0.8beta1/BetterOneDrive-1.0.8beta1-windows-x64-singlefile.exe
大小：45,990,281 字节（约 43.86 MiB）
SHA256：54D4CC72CB5FEEA7A808E073D65C3F2EBCD94FADBA02F5801A34ACEC3FDFB69F
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.8beta1
验证：Release 构建 0 错误、0 警告；Core 单元测试 71/71 通过；图片预览由 FilePreviewService 打开原生 Win32 + 独立 STA WebView2 窗口并实际加载本地模拟的 OneDrive Range 图片；
      页内下一张 / 上一张切换成功（媒体加载事件计数 1→2→3）；打开期间主窗口按模态禁用，关闭后恢复可用；实际截图确认图片完整绘制（640×400，主色 #146EE6）；
      定位到旧实现子 HWND 控制器三次返回 RPC_E_DISCONNECTED 后卡死，日志与文档已同步
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行；单文件版本未重复启动，避免与用户正在运行的 1.0.7 共享用户数据目录
```

### 1.0.7（正式版，已发布 GitHub Releases）

```text
文件：releases/1.0.7/BetterOneDrive-1.0.7-windows-x64.exe
大小：45,986,134 字节（约 43.86 MiB）
SHA256：5DDD7330EA7DDFE2A3379FF557D5FB36E149565B4130E0913B2D1D12F73662D5
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.7
验证：Release 构建 0 错误、0 警告；Core 单元测试 71/71 通过（含液态玻璃基准哈希 09268A4D…53B7FB、四角/中心/镜像/子矩形采样不变量）；
      单文件产物启动冒烟通过（12 秒无退出，主窗口正常）；液态玻璃在真实桌面下逐像素核对（渲染结果与合成缓冲一致、边沿透镜带与色散可见、
      绿色背景经玻璃得到 (18,40,35) 与理论值一致）；图片预览预取实测 405 ms → 3.9 ms（模拟 260 ms RTT 源，同一图片只下载一次）；
      设置窗口实测 3 块玻璃（整窗 / 侧栏 / 内容卡片）均参与合成；官网与文档版本同步到 1.0.7
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.6（正式版，已发布 GitHub Releases）

```text
文件：releases/1.0.6/BetterOneDrive-1.0.6-windows-x64.exe
大小：45,939,301 字节（约 43.81 MiB）
SHA256：B5F1C746D93D65C1D23AE7B439C50BC2DB7CE6E8F8B6E8AF88673F8D28864172
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6
验证：Release 构建 0 错误、0 警告；Core 单元测试 40/40 通过；Apple 风格界面重做；浏览器 Cookie 账号检测与账号选择；登录令牌页面消息桥；登录成功自动跳转；文件悬停 30ms 即时反馈；官网与社交预览更新到 1.0.6
```

### 1.0.6beta18（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta18/BetterOneDrive-1.0.6beta18-windows-x64-singlefile.exe
大小：45,955,753 字节（约 43.83 MiB）
SHA256：D3938DF8D0974E441DD491885FF39828AF641B7C2793605D4316766FF6E32D37
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta18
验证：Core 单元测试 65/65 通过（新增 1 条时长边界测试：1 / 0 / -30 → 1 秒，90 秒原样，3600 与 99999 → 3600 秒）；Release 构建 0 错误、0 警告；真实 WinIslands 3.2.3 实测接收 duration_seconds 为 1 / 5 / 3600 的三张卡片，GET /v1/island/active 回读为 2 / 5 / 30，与 WinIslands NotificationPolicy 的 2–30 秒夹取一致（说明我们按输入原样发送、由 WinIslands 归一显示）；单文件产物启动冒烟通过（6 秒无退出）
未验证：设置窗口“卡片显示时长”输入框的可视化核对与手动输入（需要登录后打开设置窗口，未打断当前桌面会话）
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.6beta17（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta17/BetterOneDrive-1.0.6beta17-windows-x64-singlefile.exe
大小：45,955,731 字节（约 43.83 MiB）
SHA256：FAC39D289E1E3A2DDF1545E7EA87D7202AFF11A829A16BD13E7EEA65FBD17378
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta17
验证：Core 单元测试 64/64 通过（新增 24 条上岛测试，含真实回环 socket 的端到端投递）；Release 构建 0 错误、0 警告；真实 WinIslands 3.2.3 的 /v1/health 与 /v1/island/push 两轮实测接收五类卡片（单文件下载、文件夹下载、2 项上传合并、上传+下载+同步混合合并、同步完成），GET /v1/island/active 回读的字段、时长、合并文案和按钮动作与推送内容一致，文件夹卡片按钮为 explorer.exe "D:\备份\照片"（打开下载后的文件夹本身）；单文件产物启动冒烟通过（主窗口构造完成、浏览器账号检测正常、7 秒无退出）
未验证：设置窗口“WinIslands 灵动岛”分组的可视化核对与手动点击“发送测试卡片”（需要登录后打开设置窗口，未打断当前桌面会话）；20+ 个文件的批量下载时合并卡片的长时间行为
说明：publish 仍会报出既有的 IL3000 警告（WebViewAuthBroker 使用 Assembly.Location），不影响运行
```

### 1.0.6beta16（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta16/BetterOneDrive-1.0.6beta16-windows-x64-singlefile.exe
大小：45,939,467 字节（约 43.81 MiB）
SHA256：B0DBE8BE83148CFE6FB914345D25D0A88D93703116880721759B748ABB58CDC4
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta16
验证：文件行悬停 70ms→30ms，悬停底色对比提高；缩略图卡片独立内缩与圆角，快速扫过列表时减少拖尾；Release 构建 0 错误、0 警告
未验证：真实鼠标快速扫过列表的人工体感测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta15（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta15/BetterOneDrive-1.0.6beta15-windows-x64-singlefile.exe
大小：45,939,340 字节（约 43.81 MiB）
SHA256：7E623747DEB393A470EA882067EF4FA36864E4522CF4AC771249E581AC662D63
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta15
验证：登录令牌读取从 ExecuteScriptAsync 轮询改为 WebView2 页面消息桥；本地页面桥测试成功返回假令牌；隐藏运行 Microsoft 登录页确认桥可安装；新增导航日志与登录 Cookie 兜底跳转
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta14（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta14/BetterOneDrive-1.0.6beta14-windows-x64-singlefile.exe
大小：45,939,219 字节（约 43.81 MiB）
SHA256：061D59EF03862A3798D1E11BF0F3A0AA117114C23477FDE8352FF311C18FE8E9
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta14
验证：Release 构建 0 错误、0 警告；登录系统整体重做为独立 LoginViewModel + LoginView；浏览器账号选择、连接进度、取消、内联重试与错误恢复均走同一状态机；离屏渲染验证“检测到账号 / 无账号 / 连接中 / 错误”四种状态；用假 Provider 验证检测→选择→登录成功事件；删除旧 WebView2 登录窗口与旧 WebView2WebAuthProvider；保留子进程登录、管理员降权与令牌脚本超时修复
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta13（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta13/BetterOneDrive-1.0.6beta13-windows-x64-singlefile.exe
大小：45,939,416 字节（约 43.81 MiB）
SHA256：25B791F5725F2681364A088733C6A43243A2D146C53DA213D911F0AD9AE87F45
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta13
验证：Release 构建 0 错误、0 警告；管理员主程序通过 runas /trustlevel:0x20000 将登录子进程降为普通权限，已实测子进程控制器创建成功；账号 Cookie 路径已实测 103 个 Cookie 导入且父进程能收到结果；页面令牌脚本增加 3 秒超时，避免登录子进程卡死；单文件最终产物普通权限辅助进程返回 Ok
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta12（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta12/BetterOneDrive-1.0.6beta12-windows-x64-singlefile.exe
大小：45,939,403 字节（约 43.81 MiB）
SHA256：54C1EDA9DE5EB420FB84ED57107ECB225E1FF7A4E72A82E814D6323177E8E082
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta12
验证：Release 构建 0 错误、0 警告；高权限 WebView2 控制器问题定位；该版本子进程仍会在管理员主程序下失败，已被 beta13 取代
未验证：真实可见登录窗口的人工交互冒烟测试
```

### 1.0.6beta11（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta11/BetterOneDrive-1.0.6beta11-windows-x64-singlefile.exe
大小：45,939,361 字节（约 43.81 MiB）
SHA256：1F95E02BC173FE6D48F3B9C1F395A16CC2D1D917AD9D4F16492CB3C177FA937F
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta11
验证：Release 构建 0 错误、0 警告；账号登录与“登录其他账户”改为在独立子进程运行 WebView2；单文件版父进程→子进程→控制器创建→导航冒烟测试通过；账号 Cookie 隐藏路径控制器创建及 103 个 Cookie 导入通过
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta10（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta10/BetterOneDrive-1.0.6beta10-windows-x64-singlefile.exe
大小：45,931,207 字节（约 43.80 MiB）
SHA256：39E7AE839F8ECDD6CFC82BD74294C6EF5A5D6077570B37CA84F6E522AE88FB2E
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta10
验证：Release 构建 0 错误、0 警告；启动时不再用 WebView2 静默探测旧配置，避免一次失败污染整个进程；隐藏测试确认真实顺序（检测账号→点击账号）下控制器首次创建成功、103 个 Firefox Cookie 导入成功；该批 Cookie 无有效令牌时自动打开带账号邮箱提示的 Microsoft 登录页补登录，而不是只报 0x80010108
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta9（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta9/BetterOneDrive-1.0.6beta9-windows-x64-singlefile.exe
大小：45,931,314 字节（约 43.80 MiB）
SHA256：6E13FA2F2C91FD90E9C0636DA26C5F6179E9721324BEF16876EEB0A8BD0F6234
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta9
验证：Release 构建 0 错误、0 警告；WebView2 控制器对 RPC_E_DISCONNECTED 与 CO_E_SERVER_EXEC_FAILURE 都重试（最多 4 次）；主配置失败自动使用本进程独立备用配置；启动恢复失败回到账号选择/登录卡片而不是直接报错；单文件版隐藏回归通过（可见窗口样式、暂不显示时控制器创建成功）
未验证：真实可见登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta8（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta8/BetterOneDrive-1.0.6beta8-windows-x64-singlefile.exe
大小：45,931,266 字节（约 43.80 MiB）
SHA256：41C5A910DF2AEEEE48B7E3591CC8BC291CE7237E50B62EE6FC7D1331971C0732
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta8
验证：Release 构建 0 错误、0 警告；登录窗口改为先隐藏创建，WebView2 控制器成功并导航后才显示，避免“弹出后缩回去”；控制器遇到 RPC_E_DISCONNECTED 自动重试 2 次并递增等待；隐藏模式回归测试控制器创建成功；日志确认之前现象是控制器创建失败后清理窗口，不是窗口自身收缩
未验证：真实可见登录窗口的人工交互冒烟测试（本轮不打开可见窗口，避免打断当前桌面会话）
```

### 1.0.6beta7（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta7/BetterOneDrive-1.0.6beta7-windows-x64-singlefile.exe
大小：45,931,288 字节（约 43.80 MiB）
SHA256：9486E6EAC0DBC7BA883EA4B156F2FB39BADAB1910A913734206DB1CBB7789AC3
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta7
验证：Release 构建 0 错误、0 警告；登录前检测浏览器账号并显示账号邮箱/浏览器配置，由用户选择“使用此账号”或“登录其他 Microsoft 账户”；本机实测读取 Firefox 账号 zhuzai2985259740@outlook.com（103 个 Microsoft/OneDrive Cookie），未输出 Cookie 值；选择其他账号时清空应用 WebView2 Cookie，并打开 login.live.com 的 Microsoft 登录页，不再落到 OneDrive 首页；原生 STA WebView2 宿主沿用 beta6
未验证：真实可见登录窗口和账号选择卡片的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）；Chrome/Edge 127+ v20 app-bound Cookie 无法由普通用户进程解密
```

### 1.0.6beta6（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta6/BetterOneDrive-1.0.6beta6-windows-x64-singlefile.exe
大小：45,922,958 字节（约 43.79 MiB）
SHA256：9F575FD0F15F1C1A6BBE0119F4C2BDF607A16B35F6884C6EE4B6A19ACE1A569D
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta6
验证：Release 构建 0 错误、0 警告；WebView2 改为独立 STA 线程 + 原生 Win32 窗口，实测环境与控制器创建成功（不再使用 Avalonia NativeControlHost）；新增 Chrome/Edge/Brave/Chromium/Vivaldi/Opera/Opera GX/Firefox Cookie 扫描，本机实测读取 Firefox 103 个 Microsoft/OneDrive Cookie 并成功导入 WebView2；登录前先尝试浏览器 Cookie，多浏览器/多配置逐个尝试，失败后打开原生登录窗口；登录会话约每 900ms 检测并自动关闭
未验证：真实 Microsoft 登录窗口的人工交互冒烟测试（不打开可见窗口，避免打断当前桌面会话）；Chrome/Edge 127+ v20 app-bound Cookie 无法由普通用户进程解密，会自动回退到登录窗口
```

### 1.0.6beta5（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta5/BetterOneDrive-1.0.6beta5-windows-x64-singlefile.exe
大小：45,922,937 字节（约 43.79 MiB）
SHA256：9E8CDD9CAFA5C3978AB3AA0AB112CF9B0D796941B790D83AA1052378726F1D0A
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta5
说明：首次引入原生 Win32 WebView2 登录宿主与浏览器 Cookie 扫描；仅尝试 Cookie 数量最多的一个配置。已被 beta6 取代，但按保留规则继续保留。
```

### 1.0.6beta4（本地 Beta，不上传远端）

```text
文件：releases/1.0.6beta4/BetterOneDrive-1.0.6beta4-windows-x64-singlefile.exe
大小：45,907,233 字节（约 43.78 MiB）
SHA256：26256D38704922E86B0D7CA890F5AD91A9F82E5696D905A55B64FF6AF84F3A49
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.6beta4
验证：Release 构建 0 错误、0 警告；Core 单元测试 40/40 通过；WebView2 SDK 1.0.4370.26 与 Runtime 158.0.4370.61 匹配；登录窗口持续轮询网页会话（约 900ms），检测到有效令牌与 Cookie 后自动关闭并进入文件管理器；WebView2 宿主等待顶级窗口可见后再创建控制器，并在 Avalonia 子窗口宿主失败时回退到顶级窗口作为控制器父窗口，按宿主屏幕矩形对齐；保留 RPC_E_DISCONNECTED 重试
未验证：浅色/深色主题下的截图级视觉核对；真实 Microsoft 登录流程的人工交互冒烟测试（避免打断当前桌面会话）
```

> **Beta 保留规则**：`releases/` 下的 Beta/迭代版本只增不删；只有发布正式版，或用户明确要求删除时，才允许清理对应 Beta 目录。Beta 不上传远端。

上一次稳定版本地交付记录（1.0.5）：

```text
文件：releases/1.0.5/BetterOneDrive-1.0.5-windows-x64-singlefile.exe
大小：45,863,206 字节（约 43.73 MiB）
SHA256：999CA9CA18320D8C14C2BAEB33A1754DE0387C0FEE8C80CC4D8B06A2889BBDB8
构建：Release / win-x64 / self-contained / single-file
ProductVersion：1.0.5
验证：Release 构建 0 错误、0 警告；Core 单元测试 40/40 通过；界面已按 Liquid Glass 方向重做——环境渐变底色、半透明侧栏与内容玻璃、顶部受光边、内阴影、玻璃搜索框、中性选中态、48px 标题行与 13px 侧栏字号；窗口改为不透明渐变底、8px 圆角与 Windows 11 DWM 圆角对齐，并通过 DWM 移除原生矩形边框，避免圆角外露透明方角；设置窗口与文件详情窗口同步改用渐变底与玻璃卡片；按钮与导航图标换为 Iconoir（MIT）线性图标，统一 1.5px 描边与圆端点；按钮加入 120ms 按压位移、悬停背景过渡和键盘焦点边框；文件详情独立大窗口、刷新入口、目录预加载与缓存容错保留
未验证：浅色/深色主题下的截图级视觉核对（本轮未打断当前桌面会话执行）；登录页在真实退出登录后的视觉核对（会破坏用户会话，未执行）；所有账户类型与视频编码的人工交互冒烟测试
```

## 9. 清理临时产物

确认发布文件已复制后，只清理本次构建的临时目录：

```powershell
Remove-Item "$env:TEMP\BetterOneDrive-publish\1.0.8beta10" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "obj\test-temp" -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$env:TEMP\BetterOneDrive-build" -Recurse -Force -ErrorAction SilentlyContinue
```

不得清理：

- `releases/` 历史版本；
- `%LOCALAPPDATA%\BetterOneDrive` 用户数据；
- 用户正在运行的应用文件。

## 10. 远端发布

- Beta / 迭代版本：**不上传远端**。
- 正式版本：才上传完整的多平台、多类型资产。
- 最近正式版 **1.0.9** 已发布到 GitHub Releases（`v1.0.9`，Windows x64 / Android / macOS 全平台资产）；此前正式版 1.0.8 也已发布。所有 Beta（1.0.9beta1、1.0.9beta2 及更早）仅保留本地，不上传远端。
- 官网部署到 Cloudflare Workers 静态站点：https://betteronedrive.JudeKwong.com/（在 `worker/` 下执行 `npx wrangler@4 deploy`；1.0.9 已部署，最终 Version ID `e78044e9-8793-43c4-807a-d3cb782008a9`）。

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
| 1.0.5 | 2026-12-12 | Windows x64 | 按 Apple 设计语言重做界面（布局参考 Arke）：浅色/深色/跟随系统外观、Apple 开关与分组设置窗口、重做文件列表与缩略图视图、右侧信息检查器、重做登录页/传输/同步/存储页面和警告框；固定顶部路径与操作栏，操作按钮右置并在无选择时禁用 |
| 1.0.6 | 2026-12-13 | Windows x64 | 正式版：Apple 风格界面重做；全新登录系统与浏览器账号选择；WebView2 页面消息桥自动检测登录；文件悬停 30ms 即时反馈；发布 GitHub Release 与官网 |
| 1.0.6beta18 | 2026-12-13 | Windows x64 | 灵岛卡片显示时长改为用户自由输入（1–3600 秒，越界自动收回边界值），并在设置与文档中标注 WinIslands 侧 2–30 秒的实际停留限制；仅本地，不上传远端 |
| 1.0.6beta17 | 2026-12-13 | Windows x64 | 新增 WinIslands 灵动岛传输完成通知：单文件上传/下载、文件夹下载、离线副本与文件夹同步完成时推送卡片；800ms 内完成的多项任务合并为一张；WinIslands 未运行时回退为应用内通知；设置页新增开关、端口、Token、显示时长、打开文件夹按钮与测试卡片；仅本地，不上传远端 |
| 1.0.6beta16 | 2026-12-13 | Windows x64 | 文件悬停动画收紧：70ms→30ms、提高悬停底色对比；缩略图卡片独立内缩与圆角，减少快速扫过列表时的拖尾；仅本地，不上传远端 |
| 1.0.6beta15 | 2026-12-12 | Windows x64 | 修复登录成功后不自动跳转：令牌检测改为页面消息桥，移除会在登录页卡住的 ExecuteScriptAsync 轮询；登录页仍停留 login.live.com 时用 FedAuth/RPSSecAuth 兜底导航到 OneDrive；增加导航诊断日志；仅本地，不上传远端 |
| 1.0.6beta14 | 2026-12-12 | Windows x64 | 登录系统整体重做：独立 LoginViewModel 状态机 + 单列 Apple 风格 LoginView；账号选择、连接进度、取消、内联重试统一；移除旧 WebView2 登录窗口与旧 Provider；保留子进程/降权/脚本超时修复；仅本地，不上传远端 |
| 1.0.6beta13 | 2026-12-12 | Windows x64 | 管理员主程序通过 runas /trustlevel 将登录子进程降权，解决高权限 WebView2 E_ACCESSDENIED/RPC；令牌脚本 3 秒超时；账号 Cookie 路径与“登录其他账户”统一；仅本地，不上传远端 |
| 1.0.6beta12 | 2026-12-12 | Windows x64 | 定位高权限 WebView2 控制器失败并引入子进程降权方案；该版本仍不完整，已被 beta13 取代；仅本地，不上传远端 |
| 1.0.6beta11 | 2026-12-12 | Windows x64 | 登录 WebView2 移入独立子进程，修复主窗口消息循环下控制器 RPC_E_DISCONNECTED；账号与“登录其他账户”统一走该路径；仅本地，不上传远端 |
| 1.0.6beta10 | 2026-12-12 | Windows x64 | 跳过启动时 WebView2 静默探测，避免失败污染进程；账号 Cookie 无令牌时转 Microsoft 登录页补登录；仅本地，不上传远端 |
| 1.0.6beta9 | 2026-12-12 | Windows x64 | WebView2 控制器双重错误重试、备用配置回退；启动恢复失败回到账号选择；仅本地，不上传远端 |
| 1.0.6beta8 | 2026-12-12 | Windows x64 | 修复登录窗口“弹出后缩回去”：控制器成功并导航后才显示窗口，RPC_E_DISCONNECTED 自动重试；仅本地，不上传远端 |
| 1.0.6beta7 | 2026-12-12 | Windows x64 | 登录前浏览器账号选择：显示账号/浏览器配置，使用此账号或登录其他；登录其他强制 Microsoft 登录页并清空应用 WebView2 Cookie；仅本地，不上传远端 |
| 1.0.6beta6 | 2026-12-12 | Windows x64 | 原生 Win32/STA WebView2 登录宿主；浏览器 Cookie 扫描（Chrome/Edge/Brave/Chromium/Vivaldi/Opera/Firefox）；多配置 Cookie 自动复用；仅本地，不上传远端 |
| 1.0.6beta5 | 2026-12-12 | Windows x64 | 首次引入原生 WebView2 宿主与浏览器 Cookie 扫描（单配置）；仅本地，不上传远端 |
| 1.0.6beta4 | 2026-12-12 | Windows x64 | 修复 Avalonia 内嵌浏览器启动：等待顶级窗口可见后再创建 WebView2 控制器；子窗口宿主失败时回退到顶级窗口并按宿主矩形对齐；登录会话持续自动检测保留；仅本地，不上传远端 |
| 1.0.8beta1 | 2026-12-26 | Windows x64 | 修复图片/媒体预览不可用：预览宿主改为独立 STA 线程 + 原生 Win32 顶层窗口 + WebView2；保留持久化预览 profile、预取与页内换图；修复页内换图后透明度不恢复；仅本地，不上传远端 |
| 1.0.8beta2 | 2026-12-26 | Windows x64 | 图片预览脱离 WebView2：原生 Avalonia 查看器直接读取完整预加载缓存；选中即按 4 MiB 分块预取完整图片及前后邻图；PDF/音频/视频 WebView2 profile 改为会话级，避免多实例与旧进程占用；仅本地，不上传远端 |
| 1.0.8beta3 | 2026-12-26 | Windows x64 | 新增只读 OneDrive 照片库：SQLite 本地索引 / 收藏 / 相簿、分页可续增量扫描、虚拟化月份网格、原生按需查看器与 HEIC/TIFF 最大缩略图回退；设置新增照片页；仅本地，不上传远端 |
| 1.0.8beta4 | 2026-12-26 | Windows x64 | 照片页按 OneDrive 网页照片流风格重做：无厚边框圆角方形缩略图、月份大标题、胶囊工具栏与独立“视图”菜单；查看器圆角卡片与指针锚定滚轮缩放（同时修正文件图片预览）；仅本地，不上传远端 |
| 1.0.8beta5 | 2026-12-27 | Windows x64 | 重写整个图片预览：照片库与文件管理器统一使用新的原生灯箱查看器；全幅中性舞台、悬浮圆角工具栏/缩放条/信息面板；指针锚定缩放、拖动边界、双击缩放、实际百分比标签与失败重试；仅本地，不上传远端 |
| 1.0.8beta6 | 2026-12-27 | Windows x64 | 修复高倍放大后左侧/边缘不可达：参考 PhotoSwipe/ImageGlass/OpenSeadragon 等，为灯箱增加缩放后覆盖滚动条与拖动惯性；PhotoZoomModel 新增滚动偏移换算与边缘可达测试；仅本地，不上传远端 |
| 1.0.8beta7 | 2026-12-31 | Windows x64 | 仅源码迭代，尚未打包：Apple Design 全项目视觉打磨、玻璃收回功能层、纸张内容层、深色对比度与焦点环修复、原生窗口与对话框统一、官网重设计；仅本地，不上传远端 |
| 1.0.8beta8 | 2027-01-01 | Windows x64 | 仅源码迭代，尚未打包：重构图片缩放 / 平移为归一化视口中心模型，修复高倍放大后只能查看右侧内容；8 项缩放回归测试；仅本地，不上传远端 |
| 1.0.8beta9 | 2027-01-01 | Windows x64 | 已本地打包（47,162,393 字节，SHA256 `D3336788937010AAE06138B26D60D07F3DB0FEE78790D096DC8D8917733C3E14`）：Liquid Glass 自然融合方案完整重构 UI；整窗 / 侧栏 / 登录 / 设置玻璃材质升级，冷调环境光与玻璃纸面，官网 CSS 分层玻璃同步重设计；仅本地，不上传远端 |
| 1.0.8beta10 | 2027-01-01 | Windows x64 | 已本地打包（47,162,980 字节，SHA256 `C180B86824BF9774C0A01C9AC42E5862A9ACD09B1C0C6FE38B93CB863982AE65`）：重构液态玻璃开关，新增 `GlassActivationState` 分离偏好与实际启用；渲染世代修复关闭再开启不重绘、后台旧帧回写；设置页显示真实生效状态；新增 3 项激活策略测试；仅本地，不上传远端 |
| 1.0.8beta11 | 2027-01-01 | Windows x64 | 仅源码迭代，尚未打包：设置分类重组为外观 / 通用 / 传输 / 通知 / 照片 / 缓存与离线 / 网络与更新 / 关于；30 px 渐变玻璃图标瓷片与 Palette / Bell / Image 新图标；窗口标题随分类更新；仅本地，不上传远端 |
| 1.0.8beta12 | 2027-01-01 | Windows x64 | 仅源码迭代，尚未打包：删除图片预览的 RenderTransform 渲染路径，改用 Canvas 显式设置缩放后的图片宽高与左上角坐标；合成图片实窗 harness 逐点验证适配、2 倍、15.38 倍与滚动条两端像素；仅本地，不上传远端 |
| 1.0.8 | 2027-01-01 | Windows x64 / Android / macOS | 1.0.8 正式版：传输续传与校验、网络感知、同步历史与回滚、多账号、空间清理、文件管理与快捷入口；新增 Android / macOS 基础版；发布 GitHub Release v1.0.8（4 项资产） |
| 1.0.9beta1 | 2027-01-01 | Android | 仅本地 Beta：Android 登录改用手机版 OneDrive / Microsoft 登录页，令牌桥兼容 localStorage / sessionStorage；产物 26,239,243 字节，SHA-256 BBCD6E2E85F0C608FA21D5794F146E5A194B2892F2EB0489C74B012195D13AA3；未上传远端 |
| 1.0.9beta2 | 2027-01-02 | Windows x64 | 仅本地 Beta：照片库 2.0（视频入图库与流式播放、类型筛选、灯箱幻灯片、回忆、相似照片发现）；Core 测试 154/154；产物 55,408,518 字节，SHA-256 28110B53435D803FA364D98E5CCE9411B7090350F7F928AD46991F64DCC26C6F；未上传远端 |
| 1.0.9 | 2027-01-03 | Windows x64 / Android / macOS | 1.0.9 正式版：照片库 2.0 + Android 登录优化；Windows 55,408,453 字节、Android 26,276,107 字节（4 ABI、versionCode 4）、macOS arm64 46,068,194 字节 / x64 47,827,523 字节；发布 GitHub Release v1.0.9（4 项资产）并部署官网 1.0.9 |
