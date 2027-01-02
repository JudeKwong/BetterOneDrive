# 更新日志

本项目按 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/) 的格式记录用户可见变化。日期使用本地时间（Asia/Shanghai）。Beta 版本只保留本地，不上传 GitHub Releases。

## [1.0.9] - 2027-01-03

正式版。在 1.0.8 基础上合并 1.0.9beta1（Android 登录优化）与 1.0.9beta2（照片库 2.0），并补齐 Android、macOS 同版本资产；Windows 为主要功能平台，Android 与 macOS 仍为文件管理基础版。

### 新增

- **照片库 2.0（Windows）**：
  - 视频与图片统一进入按月时间线，视频显示占位与时长角标，可搜索、收藏、加入相簿；月份标题与图库摘要分别统计照片和视频。
  - 「视图」新增全部 / 仅照片 / 仅视频筛选并持久化到 `PhotoMediaFilter`；搜索支持相机 make / model 与媒体类型。
  - 新增「回忆」视图：按本地时区与索引时间生成“那年今日”“往年本月”（与那年今日完全重复时跳过）与“最近 30 天”卡片，点击在灯箱查看该组图片；只含有效图片，不访问网络。
  - 新增「相似」视图：SkiaSharp 解码已缓存缩略图为 9×8 灰度并计算 64 位 dHash（近纯色跳过），指纹按 `photo_key` 持久化到本机 `photos.db` 的 `photo_fingerprints` 表；严格 / 标准 / 宽松阈值 = 6 / 10 / 14，4 路并发增量补算、进度显示、可暂停，已算指纹保留并复用；只做发现，不提供删除或清理。
  - 灯箱新增幻灯片：顶部「幻灯片 / 停止幻灯片」按钮与空格键切换，每 4 秒前进一张并循环；手动左右键仍首尾停止。
  - 图库视频通过本机回环 Range 服务 + 独立媒体播放器按需流式播放，播放列表为当前筛选结果中的同账号视频，支持上一段 / 下一段与在 OneDrive 网页中打开；不整段下载后再播放。
  - 修复视频切换停在旧画面：`NativeMediaPreviewWindow` 的页内切换只用于图片，视频切换重新加载新会话查看页；`OneDrivePreviewServer` 对 `application/octet-stream` 回退按扩展名解析 Content-Type；视频扩展名列表与 `PhotoImageRules.VideoExtensions` 对齐，且不把 `.ts` / `.mts` 当作视频扩展名（避免误收 TypeScript 源文件，明确的视频 MIME 仍按视频处理）。
  - 旧照片索引自动迁移：`photos` 表补充 `media_kind` / `duration_ms` 列，并一次性清空 `folders` 的 cTag / eTag，让下一次扫描重新列出每一层目录以发现旧版从未索引的深层视频；图片 eTag 未变时仍只更新路径。
- **Android 手机版登录优化**：登录直接打开 Microsoft 手机登录端点 `login.live.com/login.srf`（登录后回跳 `onedrive.live.com`），保留 Android WebView 默认手机版 User-Agent；同时扫描 `localStorage` 与 `sessionStorage` 中的 `Identity.OAuth.*` 令牌条目，Cookie 从 `onedrive.live.com`（含末尾斜杠）与 `login.live.com` 读取；登录页增加状态提示、取消按钮与分阶段提示；添加账号 / 退出登录时清理 WebStorage，避免沿用上一账号。
- **隔离数据目录入口**：`DefaultAppPaths` 支持 `BETTERONEDRIVE_DATA_DIR` 环境变量覆盖，用于隔离冒烟测试与便携运行。

### 变更

- 版本号推进到正式版 `1.0.9`：`Directory.Build.props` 的 `InformationalVersion` 为 `1.0.9`；Android `ApplicationDisplayVersion=1.0.9`、`ApplicationVersion=4`；macOS `VersionPrefix=1.0.9`、`InformationalVersion=1.0.9`；Shell 扩展 `VersionPrefix=1.0.9`。macOS `.app` 的 `Info.plist` 为 `1.0.9`。
- 照片页文案由“照片 / 张”统一为覆盖视频的“照片与视频 / 项”；`BetterOneDrive.Desktop` 直接引用 `SkiaSharp` 2.88.7（Avalonia.Skia 已解析的同一版本，仅用于 dHash 解码），第三方声明已包含对应条目。
- 官网更新到正式版 1.0.9：版本号与结构化数据更新，功能网格加入“照片库 2.0”与“视频流式播放”卡片，首页 `sitemap` 更新日期。
- README、ARCHITECTURE、PUBLISHING、PLATFORMS 同步正式版状态、资产清单与照片库 2.0 架构说明。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告 0 错误。
- Core 单元测试 154/154 通过（含新增 `PhotoLibraryV2Tests` 8 项：视频识别与工厂映射、视频索引与统计、旧库迁移与深层重扫、指纹存取 / 视频排除 / 失效清理、dHash、相似分组与阈值、回忆生成与时区边界）。
- 进程内 ViewModel 冒烟（临时 harness，验证后已删除）：扫描 9 项（6 图 + 3 视频）、类型筛选与设置持久化、相机与视频名搜索、回忆 3 张卡片与打开序列、相似 2 组 5 张、阈值切换、重新分析复用指纹、组内灯箱序列、视频播放列表 3 段、图片灯箱仅图片序列、选择 / 收藏、外部设置刷新。
- 隔离数据目录启动冒烟：主窗口 XAML 加载、登录界面就绪、进程响应正常；未接触真实数据目录。
- Windows：`dotnet publish` win-x64 自包含单文件成功（仅既有 `WebViewAuthBroker` IL3000 提示）；产物 `ProductVersion=1.0.9`。
- Android：`dotnet publish` net8.0-android34.0 / Release 成功；APK `versionCode=4`、`versionName=1.0.9`，包含 arm64-v8a / armeabi-v7a / x86 / x86_64 四个 ABI；V3 签名证书为 `CN=Android Debug`（SHA-256 `0F6EF5124E081FCEB75959E188650F1EAB7B9B309642E18B45FBAEDD4818C074`），与 1.0.8 / 1.0.9beta1 相同，可覆盖升级；本轮未重新真机安装。
- macOS：`dotnet build` 与 `dotnet publish -r osx-arm64 / osx-x64 --self-contained true` 均成功；组装 `BetterOneDrive-1.0.9-macos-*.app`（`Contents/MacOS` + `Info.plist`）并压缩，zip 中 `BetterOneDrive.Mac` 保留 `0755` 可执行权限；未签名、未公证，未在 macOS 实机运行验证。
- 官网：`site/index.html` 更新到 1.0.9（版本引用 3 处全部为 1.0.9，包含“照片库 2.0”与“视频流式播放”卡片），`site/sitemap.xml` 更新；已通过 `npx wrangler@4 deploy` 部署到 Cloudflare Workers（`betteronedrive.judekwong.com`，首次部署 Version ID `23be9ab6-d17f-47d8-8cb7-30de28b350b4`，随后更新 `sitemap.xml` 日期为 2027-01-03，最终 Version ID `e78044e9-8793-43c4-807a-d3cb782008a9`），线上首页与本地 `site/index.html` SHA-256 一致。

### 发布资产（GitHub Release v1.0.9，全部平台）

| 资产 | 平台 | 大小 | SHA-256 |
| --- | --- | --- | --- |
| `BetterOneDrive-1.0.9-windows-x64.exe` | Windows x64 单文件 | 55,408,453 字节（52.84 MiB） | `3F21F4EE945A4F948ED894E9B9BACBB870E8CC73D926A61911E7E8D7F45F299E` |
| `BetterOneDrive-1.0.9-android-universal.apk` | Android 通用 APK（4 ABI） | 26,276,107 字节（25.06 MiB） | `7381A6C5EC97E8FC8B28B225091141883A7DF5B4022139E0B237CC983B021519` |
| `BetterOneDrive-1.0.9-macos-arm64.zip` | macOS Apple Silicon | 46,068,194 字节（43.93 MiB） | `B2C970D9542B5DBBB8774BCE377761809B2879A4756662D992EE426EA4FC7122` |
| `BetterOneDrive-1.0.9-macos-x64.zip` | macOS Intel | 47,827,523 字节（45.61 MiB） | `B63D6C7B965931986D82A2590D4C9F89A10C29D0D05E5E46196570CEC664F397` |

本地 `releases/1.0.9/` 仅保留 `BetterOneDrive-1.0.9-windows-x64.exe`、`THIRD-PARTY-NOTICES.md` 与 `licenses/`（21 个文件）；源码与发布产物分离，临时构建目录与测试数据在发布后清理。

### 尚未完成 / 已知限制

- 照片库 2.0 的真实 Microsoft 账号端到端交互（视频在线播放与上一段 / 下一段、相似分析全流程、回忆卡片点击、幻灯片自动切换）未实测，需用户在本机复核；本次发布未对真实账号发起任何写操作。
- 视频缩略图、时长与可在线播放性取决于 OneDrive 返回的视频 facet / 缩略图与 Edge 解码能力；无法在线解码的格式会在播放器内显示错误，可从窗口菜单转到 OneDrive 网页。回忆视图只包含图片；相似照片只比对可读取缩略图的图片，属于近似发现而非内容识别，且不提供删除。
- Android 基础版未包含照片库 2.0；1.0.9beta1 在真机 K118 完成了安装、启动与登录页显示冒烟，正式版 APK 未重新真机安装验证。macOS 基础版未在 macOS 实机验证，未签名未公证，不包含照片库 2.0 / 同步 / 多账号 / 分享 / 版本历史 / 液态玻璃等功能。
- 官网已部署 1.0.9；下载入口指向 GitHub Releases，正式版 `v1.0.9` 发布后 `latest` 即指向 1.0.9（下载链接本身未硬编码版本）。

## [1.0.9beta2] - 2027-01-02

### 新增（照片库 2.0）

- **视频进入图库**：`PhotoImageRules.Classify`（MIME 优先、扩展名兜底）同时识别图片与视频，视频写入 `photos` 表的 `media_kind / duration_ms`；图库时间线显示视频占位与时长角标（未知时长显示“视频”），视频可搜索、收藏、加入相簿；月份标题与图库摘要分别统计照片和视频。扫描仍是只读的 `/drive/root` 递归增量扫描。
- **类型筛选**：照片页「视图」新增全部 / 照片 / 视频筛选，写入新设置 `PhotoMediaFilter`（默认 `all`，旧 `settings.json` 自动补齐）；搜索范围扩展到相机 make / model 与媒体类型标签。
- **回忆视图**：照片页新增「回忆」子视图，由本地索引自动生成“那年今日”（往年同月同日，每年一张）、“往年本月”（同月往年；与那年今日完全重复时跳过）与“最近 30 天”卡片；卡片显示封面、标题与数量，点击在灯箱中查看该组图片。只使用有效图片与 `EffectiveDateTime`，按本地时区计算日期，不访问网络。
- **相似照片发现**：照片页新增「相似」子视图。Desktop 用 SkiaSharp 2.88.7 将已缓存缩略图解码缩放为 9×8 灰度并计算 64 位 dHash（亮度极差 < 8 的近纯色照片跳过）；指纹按 `photo_key` 持久化到本机 `photos.db` 的 `photo_fingerprints` 表，eTag 未变时直接复用。进入视图时 4 路并发增量补算，显示进度，可暂停 / 取消，已计算的指纹会保留；严格 / 标准 / 宽松阈值分别为 6 / 10 / 14（64 位 Hamming 距离），仅显示 ≥ 2 张的组，组内保留输入顺序，组头显示最低相似度。只做发现与灯箱查看，不提供删除或清理，照片库仍只读。
- **灯箱幻灯片**：统一灯箱顶部新增「幻灯片」按钮，空格键切换；每 4 秒自动切换到下一张，最后一张回到第一张；手动左右方向键仍首尾停止；关闭窗口时停止计时器。缩放、拖动、信息面板与收藏 / 相簿行为不变。
- **图库视频流式播放**：双击图库中的视频，通过既有 `FilePreviewService` / `OneDrivePreviewServer`（4 MiB 对齐 Range 缓存）与独立 `NativeMediaPreviewWindow` 播放器按需流式播放，不整段下载；播放列表只含当前筛选结果中同一 drive 的视频，支持上一段 / 下一段与在 OneDrive 网页中打开。视频缺失或为 `application/octet-stream` 时按扩展名解析 Content-Type；视频扩展名列表与 `PhotoImageRules.VideoExtensions` 对齐。
- **修复视频切换停在旧画面**：`NativeMediaPreviewWindow` 的页内切换只用于图片；视频上一段 / 下一段改为重新加载对应会话的查看页，避免视频元素不触发图片预加载 `load` 事件导致画面不更新。
- **旧库自动迁移**：`PhotoLibraryStore.InitializeAsync` 检测旧 `photos` 表并补充 `media_kind / duration_ms` 列；首次迁移时一次性清空 `folders` 的 `ctag / etag`，让下一次扫描重新列出每一层目录，从而发现旧版从未索引、且可能位于未变化子目录中的视频；图片 eTag 未变仍只更新路径，不重写元数据。
- **隔离数据目录入口**：`DefaultAppPaths` 支持 `BETTERONEDRIVE_DATA_DIR` 环境变量覆盖，用于本机隔离冒烟测试与便携运行；正常使用仍为 `%LOCALAPPDATA%\BetterOneDrive`。

### 变更

- 照片页文案由“照片 / 张”统一为覆盖视频的“照片与视频 / 项”（图库摘要、计数、选择摘要、收藏与相簿操作提示、空状态与首扫引导）；相簿与回忆卡片使用同一缩略图生命周期管理。
- `BetterOneDrive.Desktop` 直接引用 `SkiaSharp` 2.88.7（Avalonia.Skia 已解析的同一版本，仅用于 dHash 位图解码），`THIRD-PARTY-NOTICES.md` 已包含对应条目。
- 版本号推进到 `1.0.9beta2`（`VersionPrefix` 1.0.9）；本轮仅本地迭代，不上传远端，Android / macOS 未包含照片库 2.0。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告 0 错误。
- Core 单元测试 154/154 通过（新增 `PhotoLibraryV2Tests` 8 项：视频识别与工厂映射、视频索引与统计、旧库迁移与深层重扫、指纹存取 / 视频排除 / 失效清理、dHash 位与相似度、相似分组与阈值、回忆生成与时区边界）；原有 146 项保持通过。
- 进程内 ViewModel 冒烟（临时 harness，验证后已删除）：自动扫描 9 项（6 图 + 3 视频）、全部 / 照片 / 视频筛选与设置持久化、按相机与视频名搜索、回忆 3 张卡片与打开序列、相似分组（2 组 5 张）、阈值切换、重新分析复用指纹、组内灯箱序列、视频播放列表 3 段、图片灯箱仅 6 张图片、选择 / 收藏 / 取消选择、外部设置刷新。
- 隔离数据目录启动冒烟：`BETTERONEDRIVE_DATA_DIR` 指向 `obj` 下的临时数据目录，主窗口 XAML 加载、登录界面就绪、进程响应正常；未接触用户真实数据目录。
- `dotnet publish` Windows x64 自包含单文件成功（仅既有 `WebViewAuthBroker` 的 IL3000 提示）。
- 本地产物：`releases/1.0.9beta2/BetterOneDrive-1.0.9beta2-windows-x64.exe`，55,408,518 字节（52.84 MiB），SHA-256 `28110B53435D803FA364D98E5CCE9411B7090350F7F928AD46991F64DCC26C6F`，ProductVersion `1.0.9beta2`；目录仅含 exe、`THIRD-PARTY-NOTICES.md` 与 `licenses/`（21 个文件）。未上传远端。

### 尚未完成 / 已知限制

- 照片库 2.0 的真实 Microsoft 账号端到端交互（视频在线播放与上一段 / 下一段、相似分析全流程、回忆卡片点击、幻灯片自动切换）未实测，需用户在本机复核；本次未对真实账号发起任何写操作。
- 视频缩略图、时长与可在线播放性取决于 OneDrive 返回的视频 facet / 缩略图与 Edge 解码能力；无法在线解码的格式会在播放器中显示错误，可从窗口菜单转到 OneDrive 网页。回忆视图只包含图片；相似照片只比对可读取缩略图的图片，属于近似发现而非内容识别，且不提供删除。
- Android / macOS 基础版未包含照片库 2.0；本地迭代版按规范不上传 GitHub Releases。

## [1.0.9beta1] - 2027-01-01

### 变更（Android 登录优化）

- **手机版 OneDrive 登录**：移除桌面 Edge User-Agent 伪装，保留 Android WebView 默认的手机版 User-Agent；不再打开会落到 OneDrive 营销页的首页，而是直接打开 Microsoft 登录端点 `login.live.com/login.srf`（登录后回跳 `onedrive.live.com`）。真机实测页面已显示 Microsoft 账号登录页（“Sign in to your Microsoft account / Next / Sign-in options”）。
- **令牌桥兼容手机版**：同时扫描 `localStorage` 与 `sessionStorage` 中的 `Identity.OAuth.*` 条目，优先 `api.onedrive.com` / `onedrive.live.com` 作用域，兼容手机版页面存储键差异；Cookie 从 `onedrive.live.com`（含末尾斜杠）与 `login.live.com` 读取。
- **登录页体验**：顶部增加状态提示与“取消”按钮；页面加载 / 检测会话 / 加密保存分阶段提示；WebView 禁止缩放控件并使用移动端视口设置。
- **账号隔离**：添加账号时先清除 CookieManager 与 WebStorage，避免网页自动沿用上一个账号；退出登录时同样清除 WebStorage；正常重新登录仍保留网页会话以便直接恢复。
- 按新版本规则，正式版 1.0.8 之后的本地迭代版本号为 `1.0.9beta1`；本轮只产出 Android 本地包，不上传远端。

### 验证

- Android Release 构建 0 错误 0 警告。
- 真机 K118 安装 `BetterOneDrive-1.0.9beta1-android-universal.apk` 成功；启动后自动进入登录页，UI 层级文本确认显示 Microsoft 账号登录页而非 OneDrive 营销首页；无 FATAL EXCEPTION。
- 产物：`releases/1.0.9beta1/BetterOneDrive-1.0.9beta1-android-universal.apk`，25.02 MB，SHA-256 `BBCD6E2E85F0C608FA21D5794F146E5A194B2892F2EB0489C74B012195D13AA3`。
- 尚未完成真实账号登录，因此手机版页面完成登录后的令牌桥写入与回跳仍待实测。

## [1.0.8] - 2027-01-01

### 新增

- **大文件校验与断点续传**：下载使用稳定的 `.bod-part` 与本地 checkpoint，实现 HTTP Range 续传、截断响应保留进度、跨重启继续；上传持久化 `uploadSession`，续传前查询 `nextExpectedRanges` 对齐偏移，分块失败重试，并让暂停、带宽限制在大文件上传中真正生效。下载 / 上传完成后与 OneDrive 返回的 SHA-1 比对（远端未返回哈希时明确标注“未校验”），不一致抛出 `TransferVerificationException`；传输项展示“正在校验哈希 / 哈希校验通过 / 未校验”。
- **网络条件感知**：Windows 使用 WinRT `NetworkInformation` 读取计量网络、漫游、超流量状态（失败时回退到网卡类型判断），支持“计量网络时暂停传输（不计量后自动继续）”“仅 Wi-Fi 同步”“仅空闲时同步”；传输开始前通过 `NetworkTransferGate` 等待，网络变化时自动暂停 / 恢复传输，侧栏显示当前网络状态。
- **同步历史与回滚**：每次文件夹同步逐文件记录到本机 SQLite（`sync/sync.db`）；被覆盖的本地文件在任何覆盖前先备份到 `sync/backups/<runId>/`。新增“同步历史与回滚”窗口：新上传的远端文件移入回收站，被覆盖的远端文件用 OneDrive 版本历史恢复（无版本记录时标注不可回滚），新下载的本地文件删除，被覆盖的本地文件从回滚备份恢复。历史与备份按设置保留条数 / 容量自动清理。
- **多账号会话切换**：`WebAuthService` 支持多个已保存账号（各自独立的加密会话文件与 WebView2 配置目录），旧版 `session.web` 首次启动自动迁移为默认账号；侧栏“切换 / 添加账号”面板可切换、添加账号；退出当前账号后若还有其他账号会自动切换过去。按用户确认：本机设置、同步与离线数据全局共享，仅会话按账号切换。
- **空间与清理**：新增“存储空间分析”（文件夹 / 类型 / 扩展名 / 月份占用条形图、大文件与超过 180 天未修改文件清单）、“重复文件清理”（大小 + 哈希分组，缺哈希时逐项回读；默认每组保留第一份，可取消勾选，删除仅移入 OneDrive 回收站并统计释放空间）、“我的分享”（集中复制、过期提醒与撤销）和“通知中心”（完成 / 冲突 / 失败历史，最多 100 条）。
- **文件管理与效率**：多标签页（Ctrl+T，+ 按钮，标签页保留各自路径与搜索并恢复）与双窗格（右侧浏览、上一级、复制 / 移动两个方向对拷）；侧栏“快速访问”可固定文件夹或文件；批量重命名对话框支持前缀 / 后缀 / 查找替换 / 正则 / 模板 `{name}` `{n}` `{ext}` / 序号与位数 / 新扩展名，并在执行前实时预览与校验非法字符、系统保留名和重名；全局搜索增加高级筛选（类型、修改时间、最小 / 最大 MB）与保存的搜索；压缩包支持 ZIP / RAR / 7Z / TAR 等本地列出，文件管理器右键“解压到 OneDrive”会下载到临时目录、安全解压（拒绝 `..` 与绝对路径、限制文件数与解压大小）后上传到云端并清理；`docx` / `xlsx` / `pptx` 可离线提取文本预览（失败回退 OneDrive 在线预览），Markdown 原生渲染、代码高亮；文本 / 代码 / Markdown 编辑后可直接“保存到 OneDrive”（覆盖上传，旧版本保留在版本历史）。
- **快捷入口与系统集成**：托盘 / 工具栏“截图并上传”（主屏全屏覆盖层拖选区域，上传到设置的 OneDrive 文件夹，可自动创建并复制分享链接）、“上传剪贴板图片”、托盘“上传文件…”、“上传投放窗”（置顶悬浮窗，拖入文件或文件夹即上传）；可配置全局快捷键（如 `Ctrl+Alt+S` 截图上传、`Ctrl+Alt+V` 剪贴板图片）与 `Ctrl+K` 命令面板；设置中可分别开关任务栏进度与托盘进度（任务栏按钮显示总体百分比并在全部暂停时显示暂停态）。
- **资源管理器云状态图标（可选 Shell 扩展）**：新增 `src/BetterOneDrive.ShellOverlay`（`EnableComHosting`）实现三个 `IShellIconOverlayIdentifier` 处理器（已同步 / 冲突 / 失败），运行时在本机生成 32×32 图标；`FolderSyncService` 增加可选 `ISyncStateSink` 扩展点，桌面端 `ShellSyncStateSink` 把每个文件的同步状态写入 `%LOCALAPPDATA%\BetterOneDrive\shell-overlay.json`。`scripts/Register-ShellOverlay.ps1` / `Unregister-ShellOverlay.ps1` 负责按机注册与注销（需管理员），脚本不会自动执行，也不会自动重启 Explorer。
- **新增设置**：同步历史保留条数、回滚备份保留次数与容量上限、三个网络策略开关、任务栏 / 托盘进度独立开关、全局快捷键开关与按键、截图目标文件夹、是否自动复制分享链接及分享范围。
- **Android 基础版（新增工程 `src/BetterOneDrive.Android`）**：原生 Android 应用（模板化 Activity + 原生控件，复用 Core 的 `OneDriveWebClient`），通过 Android WebView 打开 Microsoft 官方 OneDrive 网页，注入令牌桥读取 `Identity.OAuth` 与 `CookieManager` 会话 Cookie 并保存到应用私有目录；主界面支持文件夹浏览 / 返回上一级、通过系统文件选择器上传、点击下载到应用专属 Downloads、新建文件夹、长按移入回收站、**回收站视图**（列出回收站项目，点击还原、长按确认后永久删除，可切回文件列表）、“照片”图库视图（扫描目录树中的图片，按修改时间显示最多 300 张的缩略图列表，点击下载，可切回文件列表）、存储空间分析摘要、**多账号会话**（每个账号独立存放在应用私有目录的 `accounts/session-<id>.web`，使用 Android Keystore AES-GCM 加密并可切换；“账号”面板可添加账号，显示名在可获取时更新为 Graph 驱动器所有者名称；退出当前账号后自动切换到下一个已保存账号）、**网络条件感知**（ConnectivityManager 读取在线、Wi-Fi、蜂窝 / 计量网络；“网络”按钮显示当前网络并切换“仅 Wi-Fi 传输”开关，离线或仅 Wi-Fi 且当前非 Wi-Fi 时阻止上传 / 下载），登录 / 退出登录。支持 API 24+，目标 API 34。
- **macOS 基础版（新增工程 `src/BetterOneDrive.Mac`）**：独立 Avalonia 桌面应用（`net8.0`，支持 osx-x64 / osx-arm64 发布），复用 Core 的 OAuth 2.0 授权码 + PKCE（系统浏览器 + localhost 回调，用户在界面填写自己的 Entra 公共客户端应用 ID）与 `GraphClient`；提供客户端 ID 保存 / 登录、恢复会话、退出登录，以及文件列表、双击进入文件夹 / 返回上一级、文件搜索（Graph 搜索，可下载 / 删除 / 进入结果中的文件夹）、上传（系统文件选择器）、下载（保存对话框）、新建文件夹、确认后移入回收站和进度 / 状态显示。不使用 WebView2 或浏览器 Cookie。

### 变更

- 桌面项目目标框架改为 `net8.0-windows10.0.19041.0`（使用 WinRT 连接费用 API）；新增依赖 SharpCompress 0.51.0、System.Drawing.Common 8.0.10，并在 `THIRD-PARTY-NOTICES.md` 与 `licenses/` 补齐许可证。
- `App` 为传输状态、同步历史 / 备份、网络监控、空闲检测提供真实实现并把 `TransferStateStore` 注入 `OneDriveWebClient`。
- 正式版版本号为 `1.0.8`；并依据《通用文件管理要求》新增版本号进位规则：每一位只允许一位数字（0–9），例如 `1.0.9` 的下一个是 `1.1.0`，`1.9.9` 的下一个是 `2.0.0`。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- Core 单元测试 146/146 通过（本机 `dotnet test` 因测试运行器临时目录权限问题改用直接执行 xUnit v3 测试可执行文件；新增传输续传 / 校验、网络策略、同步历史与回滚、多账号、空间分析 / 去重、搜索筛选、批量重命名、压缩包解压与路径穿越、Office 文本提取、Markdown、代码高亮、快捷键解析等 50 项测试）。
- `dotnet publish` Windows x64 自包含单文件成功（仅既有 `WebViewAuthBroker` 的发布期 IL3000 提示）；正式版产物 `BetterOneDrive-1.0.8-windows-x64.exe` 52.82 MB，SHA-256 `7F6A6A04185EB377D67667831AFF0B34874919E14E467A5650451D39B3A312A2`，ProductVersion 1.0.8。
- Android：Release 构建 0 警告 0 错误；正式版通用签名 APK `BetterOneDrive-1.0.8-android-universal.apk` 25.02 MB，SHA-256 `4ED1CB46E578A8D041561D0473B640037A00EE15D49FA19EE6AB7B048639F081`（含 arm64-v8a / armeabi-v7a / x86 / x86_64，本地密钥签名）。
- Android 真机冒烟：安装到已授权的 Android 设备（型号 K118）成功；加入照片图库后的最新 APK 重新安装并启动，`MainActivity` 自动进入 `LoginActivity`，系统日志显示约 1.3 秒内显示 WebView 登录页，未见 FATAL EXCEPTION 或 ANR；测试后已 `force-stop` 应用。未在设备上完成 Microsoft 账号实际登录与上传 / 下载 / 照片图库交互验证。
- macOS：Release 构建 0 警告 0 错误；交叉发布 osx-arm64 与 osx-x64 自包含程序并打包为 `BetterOneDrive-1.0.8-macos-arm64.zip`（42.7 MB，SHA-256 `B2EC510CD85E7D6CF87BF2421A2AF10346B69CB46251887683EDE6B0D3D4CED7`）与 `BetterOneDrive-1.0.8-macos-x64.zip`（44.3 MB，SHA-256 `97D1C8BE413E32ED30B15E6D1E2CB3F8A9953A14947061E2175AE35DAEDE1940`）。两个 `.app` 均含 Info.plist、未签名 / 未公证；本机无 Mac / Xcode，未在 macOS 上实际运行或登录验证。
- 开发构建实际启动冒烟通过：主窗口 XAML 加载、玻璃帧合成、登录界面就绪；未在真实账号下逐项点验新窗口交互。
- 正式版已按规范发布：GitHub Release `v1.0.8` 上传全部平台资产（Windows exe、Android APK、macOS arm64/x64 zip）；本地 `releases/1.0.8/` 只保留最小 Windows x64 单文件、`THIRD-PARTY-NOTICES.md` 与 `licenses/`。历史发布目录未改动。

### 发布资产（GitHub Release v1.0.8）

| 资产 | 平台 | 大小 | SHA-256 |
| --- | --- | --- | --- |
| `BetterOneDrive-1.0.8-windows-x64.exe` | Windows x64 单文件 | 52.82 MB | `7F6A6A04185EB377D67667831AFF0B34874919E14E467A5650451D39B3A312A2` |
| `BetterOneDrive-1.0.8-android-universal.apk` | Android 通用 APK（4 ABI） | 25.02 MB | `4ED1CB46E578A8D041561D0473B640037A00EE15D49FA19EE6AB7B048639F081` |
| `BetterOneDrive-1.0.8-macos-arm64.zip` | macOS Apple Silicon | 42.7 MB | `B2EC510CD85E7D6CF87BF2421A2AF10346B69CB46251887683EDE6B0D3D4CED7` |
| `BetterOneDrive-1.0.8-macos-x64.zip` | macOS Intel | 44.3 MB | `97D1C8BE413E32ED30B15E6D1E2CB3F8A9953A14947061E2175AE35DAEDE1940` |

### 尚未完成 / 已知限制

- **macOS 仅为文件管理基础版且未实机验证**：需用户自行在 Microsoft Entra 注册公共客户端应用并添加 `http://localhost` 重定向 URI，在应用内填写客户端 ID；使用 Graph API（与 Windows 的浏览器 Cookie 网页接口不同），因此照片库、同步、多账号、分享 / 版本历史、拖放上传、托盘、液态玻璃、本地预览等 Windows 能力未包含；`.app` 从 Windows 交叉发布、提供 osx-arm64 与 osx-x64 两个版本、未签名未公证，首次打开可能被 Gatekeeper 拦截；本机没有 Mac / Xcode，登录流程、Avalonia 渲染与文件选择器等均未在 macOS 实机验证。
- **Android 仅为文件管理与照片列表基础版**：WebView 登录与令牌桥、多账号会话切换与添加、网络条件感知、文件浏览 / 上传 / 下载 / 新建文件夹 / 移入回收站 / **回收站视图**（查看回收站项目，点击还原、长按确认后永久删除）、缩略图照片列表、存储分析摘要已实现并编译通过；真机只验证了安装、启动与 WebView 登录页显示（无崩溃），登录后的上传 / 下载 / 新建 / 删除 / 回收站还原与永久删除 / 多账号切换 / 网络开关 / 照片缩略图加载等交互尚未实测；相册 / 收藏 / 原图查看器、文件夹同步、离线文件、后台传输、通知等尚未移植到 Android；Android 会话令牌使用 Android Keystore 内生成的 AES-GCM 密钥加密（`AndroidKeystoreProtector`），密钥不出 Keystore；旧版明文会话文件仍可读取并在下次保存时转为加密格式，但该加密路径需真实登录保存会话后才能实测，当前仅编译与启动验证。
- **资源管理器云状态图标**：可选扩展已实现并构建通过（COM 宿主可用，三个处理器与注册 / 注销脚本经编译与语法检查），状态钩子有单元测试覆盖；另用临时控制台 harness 直接调用三个处理器验证通过（状态匹配、非本状态不误判、缺失文件不命中、状态文件变更后缓存重载、`GetOverlayInfo` 返回 ICONFILE 标志、三种 ICO 图标均生成且格式有效）。但本机未运行注册脚本（需管理员、写入 HKLM，并需重启 Explorer 才会加载），因此**未在资源管理器界面实测，默认不启用**，需用户按需注册并在重启 / 重新登录后生效。
- “拖到托盘”未单独实现，当前提供托盘菜单上传与置顶“上传投放窗”拖放上传。
- 同步历史仅记录未删除传播语义下的上传 / 下载 / 冲突副本操作；删除传播本身仍是既有保守策略（不传播删除）。
- 新增界面与命令（存储分析、重复清理、批量重命名、解压上传、截图、剪贴板、分享总览、通知中心、多账号切换等）只完成了编译与启动冒烟，真实 OneDrive 账号下的端到端交互需由用户本机复核。

## [1.0.8beta12] - 2027-01-01

### 修复

- **图片放大后仍只能查看右侧内容**：beta8 已修正缩放模型的坐标数学，但预览窗口仍然把图片铺满整个舞台，再对整张 `Image` 做 `RenderTransform` 并叠加 letterbox 基准补偿。该表现层依赖 Avalonia 对拉伸图片、变换原点与矩阵平移的组合行为；用户在本机仍能复现高倍后视口偏在右侧。本轮不再继续修补变换补偿，而是彻底删除这条渲染路径。

### 重写

- **画布布局取代 RenderTransform**：`ImageViewerWindow` 改用 `Canvas` 承载图片，每次缩放 / 平移 / 窗口尺寸变化时，直接把图片 `Width / Height` 设为 `适配尺寸 × 缩放比例`，把 `Canvas.Left / Top` 设为模型 `GetContentOrigin` 给出的原点。位图用 `Stretch.Fill` 填满已按比例计算好的尺寸，不再经过整窗拉伸、变换原点或补偿矩阵。
- **舞台裁剪**：图片层 `Canvas` 不裁剪、不参与命中拦截，仍由舞台 `Border` 统一裁剪；所有悬浮工具条、信息面板和滚动条保持在图片层之上，鼠标事件继续冒泡到舞台。
- **单一几何来源**：缩放、指针锚定、拖拽、滚动条、窗口尺寸变化都只作用于 `PhotoZoomModel`，`ApplyTransform` 只负责把模型映射为图片尺寸和画布坐标。适配态图片居中、高倍四边可达、横竖滚动条往返与图片实际显示区域使用同一套数值。
- **真实窗口像素级验证**：临时离屏 / 实窗合成图片 harness 在 1100×760 舞台中加载 1000×700 四象限测试图，检查适配态、2x、约 15.38x、滚动条最左与最右共 5 组快照；除控件遮挡和象限边界抗锯齿点外，实际渲染像素与模型计算坐标逐点一致。验证后已移除 harness 与临时 `InternalsVisibleTo`。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：96/96 通过。
- 本轮仅源码迭代，未生成新发布包；已打包的 `releases/1.0.8beta10/` 保持不变，未上传远端。

## [1.0.8beta11] - 2027-01-01

### 变更

- **设置分类重构**：把原先混在“通用”里的外观与材质、混在“传输”里的通知与 WinIslands 拆出，按使用场景重组为 8 个分类：**外观、通用、传输、通知、照片、缓存与离线、网络与更新、关于**。
  - **外观**：主题、文件列表布局、液态玻璃材质与关闭后的回退说明。
  - **通用**：关闭到托盘、开机启动、资源管理器右键菜单、目录预加载与并发数量。
  - **传输**：默认下载目录、同名文件处理、并发传输、自动重试、总带宽限制。
  - **通知**：应用内传输/同步完成通知、WinIslands 端口 / Token / 停留时长 / 打开文件夹按钮与测试卡片。
  - **照片**：索引状态、增量扫描、重建索引、失效条目清理与缩略图缓存。
  - **缓存与离线** / **网络与更新** / **关于** 保持职责单一，不再和外观看板混在一起。
- **图标重绘**：侧栏图标从 24 px 纯色方块升级为 30 px 圆角 9 px 的渐变玻璃瓷片，带内高光、底缘暗部与柔和投影；图标本体 15 px、1.8 px 白色描边。新增 Palette（外观）、Bell（通知）、Image（照片）三种线性图标；八个分类使用独立但协调的蓝紫、石墨、琥珀、玫红、翠绿、紫罗兰、青蓝、中性灰渐变，所有白色图标对底色对比度 ≥ 3:1。
- **侧栏交互与层级**：设置导航使用 `settingsNav` 样式，行圆角 12 px，选中态与主窗口侧栏一致的玻璃胶囊；标题栏和窗口标题随当前分类更新为“设置 · 外观”等，便于确认当前位置。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：96/96 通过。
- 八个分类覆盖原设置页的全部控件，自动保存事件与设置字段映射保持不变。
- 本轮仅源码迭代，未生成新发布包；已打包的 `releases/1.0.8beta10/` 保持不变，未上传远端。

## [1.0.8beta10] - 2027-01-01

### 修复

- **关闭后重新开启液态玻璃不恢复**：`GlassWindowHost` 在开关关闭时清空了图层位图，却保留了 `_samples` / `_lastFrames` 缓存结论。再次开启时桌面没有变化，宿主误判“这一帧完全相同”而跳过合成与 `Present`，复选框显示已开启但窗口没有玻璃。失败后重试与抓屏恢复也可能命中同一问题。
- **并发关闭仍会回写旧玻璃帧**：关闭玻璃时后台可能仍在合成，完成的帧随后被提交给已清空的图层，造成关闭后偶发残留或闪烁。
- **不支持的平台把选项显示成已开启**：设置窗口此前用持久化偏好绑定复选框，并用 `GlassRuntime.IsSupported` 只禁用控件；在 Windows 10 2004 以下等不支持环境里仍显示勾选，且保存逻辑把偏好和实际能力混在一起。

### 重构

- **独立激活策略**：新增 `GlassActivationState`，把“用户偏好”和“实际是否可启用”分开；`GlassRuntime.Enabled` 只返回真正生效的状态，只有有效状态变化才触发 `Changed`，避免重复事件让所有窗口反复重绘。不支持的宿主永远返回 `false`。
- **设置选项逻辑**：设置窗口复选框改为绑定 `GlassRuntime.Enabled`，不支持时保持未勾选并禁用；`ApplyChangesAsync` 只在平台支持时把选择写入偏好，其他平台不会被禁用外观覆盖成“用户主动关闭”。
- **帧缓存世代**：`GlassWindowHost` 增加递增的渲染世代。每次首次启动、重新开启、失败重试或新增图层都会作废旧帧；合成流程在抓屏后、绘制前和提交到 UI 线程前检查世代与全局开关，过期任务直接丢弃并释放忙状态。重新开启时不再跳过首帧。
- **重试语义**：用户显式重新开启会清除宿主上的旧失败标记并重新尝试；抓屏/合成失败的延迟重试仍保留。抓屏关闭期间不提交旧任务，也不会把过期失败误记为当前失败。
- **测试**：新增 `GlassActivationStateTests` 3 项，覆盖支持平台的开关去重、非支持平台永不启用、默认关闭后重新开启。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：96/96 通过。
- 已按《通用文件管理要求》生成 Windows x64 自包含单文件本地发布包 `releases/1.0.8beta10/BetterOneDrive-1.0.8beta10-windows-x64-singlefile.exe`（47,162,980 字节，SHA256 `C180B86824BF9774C0A01C9AC42E5862A9ACD09B1C0C6FE38B93CB863982AE65`），同目录仅保留 `THIRD-PARTY-NOTICES.md` 与 `licenses/`（18 份）；Beta 未上传远端，`releases/1.0.8beta9/` 保持不变。

## [1.0.8beta9] - 2027-01-01

### 变更

- **Liquid Glass 全界面重构**：采用 `liquid-glass` 的 **自然融合（方案 1）** 与 Apple 设计语言，把界面从“玻璃外框 + 纸面内容”升级为统一的玻璃工作台。整窗仍由 `GlassWindowHost` 抓取桌面并逐像素折射；`WindowLight / WindowDark / PaneLight / PaneDark` 预设调到更清晰的自然融合参数（Refraction 26 / 24、Blur 0.62–0.66、Highlight 0.62–0.72）。
- **冷调环境光与新语义色**：`AppBackdropBrush` 改为五段蓝紫粉青环境渐变；浅色文字 `#111827`、次文字 `#465266`、弱化 `#5E6A7E`，深色文字 `#F5F7FB`、次文字 `#C4CCDB`、弱化 `#ADB7C9`；表面、边框、控件、菜单、侧栏与焦点环全部重新配对，关键对比度保持 ≥ 4.5:1。
- **主窗口重构**：标题栏 52 px，Logo 玻璃块、后退 / 前进 / 关于改为 32 px 玻璃图标 (`glassIcon`)；搜索框为 34 px 玻璃胶囊；侧栏加宽至 248 px、圆角 20 px，导航行 36 px、12 px 圆角并采用玻璃渐变选中胶囊；存储卡玻璃化；内容板为 20 px 圆角、95% 染色的玻璃纸面；路径工具条 54 px，右侧操作收进 14 px 圆角玻璃簇。
- **卡片与控件玻璃语言**：普通按钮 10 px 圆角并使用纵向玻璃渐变，输入框 10 px、弹层 16 px、卡片 18 px；卡片使用半透明渐变 + `GlassBorderBrush` 亮边 + 内高光 + 柔和投影；分段控件与图标按钮的选中、悬停、按下状态重新配色。
- **登录页重构**：蓝 / 紫 / 青三团环境光衬底，品牌 Logo 升级为 40 px 玻璃块；登录卡改回 28 px `Pane` 玻璃并叠加 84% 高染色渐变；标题 32 px，主按钮 46 px、次按钮 44 px、账号行 16 px。
- **设置页玻璃化**：侧栏 20 px Pane、内容卡 22 px Pane，使用 85% 高染色玻璃膜、亮边与柔和投影；分组行 14 px 圆角并增加玻璃边线；标题栏统一到 48 px。
- **官网同步重构**：背景升级为蓝 / 紫 / 粉 / 青四团环境光；导航、按钮、指标带、Bento 功能卡、右键示意、FAQ、错误图标与下载舞台使用半透明玻璃、内高光与 `backdrop-filter`；新增不支持 `backdrop-filter` 与 `prefers-reduced-transparency` 的不透明回退。官网玻璃为 CSS 分层外观，不含桌面端那种逐像素桌面折射。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误；XAML 编译通过。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：93/93 通过。
- 对比度：新主色、弱化文字与深色玻璃表面的关键组合均 ≥ 4.5:1，数值见 `docs/DESIGN.md`。
- 官网：Playwright 在 1440×1000、1024×900、768×1024、390×844 的浅 / 深主题下无横向溢出，无坏图、无重复 id、无空链接、无控制台错误；`prefers-reduced-motion` 下过渡与平滑滚动关闭。
- 已按《通用文件管理要求》生成 Windows x64 自包含单文件本地发布包 `releases/1.0.8beta9/BetterOneDrive-1.0.8beta9-windows-x64-singlefile.exe`（47,162,393 字节，SHA256 `D3336788937010AAE06138B26D60D07F3DB0FEE78790D096DC8D8917733C3E14`），同目录仅保留 `THIRD-PARTY-NOTICES.md` 与 `licenses/`（18 份）；Beta 未上传远端，真实桌面四背景下的玻璃观感需用户本机复核。

## [1.0.8beta8] - 2027-01-01

### 修复

- **高倍放大后只能查看右侧内容**：根因是旧的 `PhotoZoomModel` 把“适配态图片左上角”作为固定平移基准。图片在某一轴尚未超过舞台时，边界计算会把平移量强制归零，但 `ApplyTransform` 仍按适配态的 `base * (1 - scale)` 补偿；结果图片放大后从旧的左上角向右下扩张，连续滚轮缩放时指针锚点不断漂移，达到高倍后视口会停留在偏右 / 偏下的区域。beta6 的滚动条只是绕过平移距离，未修正坐标模型。

### 变更

- **重构图片缩放 / 平移模型**：`PhotoZoomModel` 现在只保存 `Scale` 与归一化视口中心 `CenterX / CenterY`（0..1 的图片坐标）。适配、指针锚定缩放、拖拽、滚动条偏移和窗口尺寸变化全部操作同一份状态，不再维护互相补偿的 `PanX / PanY` 与适配基准。
- **统一渲染映射**：`ImageViewerWindow` 通过 `GetContentOrigin` 把图片原点从适配坐标映射到舞台坐标，再让 `Image` 围绕视口中心缩放；拖拽继续遵循直接操纵方向，滚轮缩放和双击以指针位置为锚点。
- **边界与滚动条一致**：任一轴未溢出时该轴始终居中；溢出后视口中心限制在半个视口宽度到 `1 - 半个视口宽度` 之间。左右上下四条边均可精确贴齐舞台，滚动条、惯性滑动和指针拖动不能再给出不同结果。
- **惯性停止判定**：惯性滑动改为比较变换前后的内容原点，而不是比较已删除的平移量，因此高倍率下能在真实图片边界停止。
- **测试重组**：缩放测试从 `PhotoLibraryTests` 拆到 `PhotoZoomModelTests` 并扩充到 8 项，覆盖适配居中、连续 2x→64x 指针锚定、四向边界、滚动条往返、滚动条与拖拽一致性、右侧放大后回到左边缘、尺寸变化重夹紧、缩回适应与无效输入。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：93/93 通过（原 88 项移除 3 项旧缩放测试，新增 8 项）。
- 自动化覆盖坐标模型与渲染所使用的 `GetContentOrigin`；真实 Microsoft 账户窗口内的滚轮手感与最终像素观感仍需用户本机复核。
- 本轮仅源码迭代，未生成发布包，未修改 `releases/`，未上传远端。

## [1.0.8beta7] - 2026-12-31

### 变更

- **全项目视觉打磨**：以 `apple-design` 的改进流程重新审视项目。保留“液态玻璃外框 + 安静纸面内容”的识别特征，统一色彩、字阶、圆角、主次按钮与窗口标题；新增 `docs/DESIGN.md` 记录设计立场、令牌、材质边界与验证方式。
- **材质层级更清楚**：按照 HIG“玻璃只服务功能层”的原则，主窗口内容板、设置内容面板与登录卡片改为不透明纸面；液态玻璃保留在窗口框、侧栏、设置侧栏和模态选择器，减少玻璃叠玻璃对文字对比度的干扰。
- **原生窗口统一**：分享、同步文件夹、版本历史、云文件夹选择、用户详情与相簿选择窗口统一 22 px 标题、说明文字与主次操作；“保存 / 选择此文件夹 / 恢复所选版本”等主操作使用强调样式，取消与危险操作有明确层级；补充 Esc 取消与空选择保护。
- **对话框层级**：确认、文本输入和消息对话框现在先显示 17 px 标题，再显示可读的说明文字；危险操作仍使用独立的实心红色按钮，普通确认保持蓝色主按钮。
- **键盘与按压反馈**：全局 `:focus-visible` 统一为 2 px 焦点环，主按钮与危险实心按钮改用白色内环；移除高频按钮的缩放动效，仅保留底色反馈，减少频繁操作时的干扰。
- **对比度修正**：深色主题弱化文字由 `#8E8E93` 提亮为 `#A1A1A8`，次文字为 `#B4B4BC`；深色主按钮悬停由 `#1A7DE8` 调为 `#0E75DD`；危险文字与危险填充拆分为独立令牌，深色填充改用 `#C9342C`，白字达到 5.24:1。
- **官网上新**：首页改为左侧文案 + 右侧“液态玻璃桌面”舞台的不对称首屏，产品窗口示意采用玻璃侧栏与纸面内容；功能卡片改为 7 + 5 / 4 + 4 + 4 / 12 的 Bento 网格，新增同步示意图与预览格式标签；下载区改为暗色舞台，FAQ 改为卡片式折叠；隐私页与 404 页同步更新，404 增加图形入口与页脚。
- **官网可访问性与降级**：补充跳转主内容链接、更清晰的焦点环、44 px 移动端操作目标；支持 `prefers-reduced-motion`、`prefers-reduced-transparency`、`prefers-contrast: more` 与 `forced-colors`；清理过时的测试数与发布包体积指标，官网文案仍只陈述正式版 1.0.7 的能力。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：88/88 通过；测试临时目录放在工作区 `obj/test-temp`，避开本机 `%TEMP%` 的子进程 ACL 拒绝。
- 对比度：关键文字与按钮组合均按 WCAG 相对亮度公式计算，见 `docs/DESIGN.md`，全部 ≥ 4.5:1。
- 官网：Playwright 在 390×844、768×1024、1024×900、1440×1000 的浅 / 深主题下检查，`scrollWidth === innerWidth`，无横向溢出；隐私页与 404 页同样无溢出。
- 本轮为源码与官网静态资源迭代，未生成新的发布包，未修改 `releases/` 历史目录，也未上传远端；真实 Microsoft 账户下完整窗口观感仍需用户本机复核。

## [1.0.8beta6] - 2026-12-27

### 修复

- **高倍放大后无法到达图片左侧 / 边缘**：放大后平移只能按 1:1 屏幕像素拖动，高倍下一次拖动无法跨越整个图像。新增随缩放出现的覆盖式水平 / 垂直滚动条，拖动滑块可直达图片 0% 到 100% 的任意位置；滚动条不占用照片舞台，也不改变缩放几何。
- **快速拖动惯性**：松开鼠标后按最后速度继续平移并按指数衰减，碰到真实图像边界时停止。高倍查看远端不再需要几十次反复拖动。
- **边界验证**：`PhotoZoomModel` 新增滚动偏移与滚动条范围换算；单元测试验证滚动 offset=0 时图片左边缘精确贴齐视口、最大 offset 时右边缘贴齐，覆盖带留白与铺满宽度两种舞台。

### 参考

- 参考 [PhotoSwipe](https://github.com/dimsemenov/PhotoSwipe) 的 `PanBounds` 边界计算、`zoom-handler` 的指针锚定以及 `drag-handler` 的拖动惯性投影；
- 参考 [ImageGlass](https://github.com/d2phap/ImageGlass) 的 `ViewerControl_ZoomAndPan` 与 `ViewerControl_Scrollbars`：覆盖滚动条同步视口而不改变缩放，并限制平移边界；
- 参考 [OpenSeadragon](https://github.com/openseadragon/openseadragon) 的视口约束与像素↔视口坐标转换；
- 参考 [timmywil/panzoom](https://github.com/timmywil/panzoom) 的缩放/平移变换和 `zoomToPoint` 思路。
- 以上仅参考公开算法与交互设计，未复制 GPL 项目代码。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：88/88 通过（Core 原 71 项 + 照片 / 兼容 / 缩放新增 17 项）。
- 真实窗口的鼠标拖动手感、滚动条和深浅主题需用户使用 beta6 本机复核。

## [1.0.8beta5] - 2026-12-27

### 重写

- **统一图片灯箱查看器**：新增 `ImageViewerWindow`，把照片库查看器和文件管理器的图片预览合并为一个原生查看器；删除旧的 `NativeImagePreviewWindow` 与 `PhotoLibraryViewerWindow`，不再维护两套缩放、导航与加载实现。
- **新布局**：照片全幅显示在独立的中性不透明舞台上；顶部操作条、底部缩放条、加载 / 提示胶囊与信息面板都改为深色半透明悬浮圆角卡片，边缘有上一张 / 下一张圆钮，照片永远不会被染色或模糊。
- **新手感**：滚轮以鼠标指针所在图像点为锚点缩放（补偿居中留白与左上角变换原点）；放大后可拖动并按真实图像边界约束；双击在适应与 2 倍之间切换；缩放标签显示实际像素百分比；`F` / `0` 适应窗口、`I` 切换信息、`←` / `→` 切换、`Esc` 关闭。
- **加载与回退**：照片库先显示已有缩略图，文件预览使用既有本地缓存；加载失败在当前图片上显示错误和“重试”，不关闭窗口；HEIC / TIFF 等仍回退 OneDrive 最大缩略图并标注不是原图。
- **保留原有操作**：收藏、加入相簿、在 OneDrive 网页中打开、复制路径 / 链接、时间来源与 EXIF 信息继续可用；文件图片预览的相邻预取和预览缓存不变。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：87/87 通过（Core 原 71 项 + 照片 / 兼容 / 缩放新增 16 项）。
- 缩放数学测试同时覆盖带留白舞台与横向铺满舞台：以指定屏幕点为锚点放大 2 倍后，该图像点仍映射到同一屏幕点；另验证拖动约束、缩回适应窗口。
- 真实 Microsoft 账户的 beta5 可见窗口鼠标手感与主题观感需用户在本机复核。

## [1.0.8beta4] - 2026-12-26

### 变更

- **照片流按 OneDrive 网页 Photos 风格重做**：去掉每个照片单元下方的大段文件名 / 时间说明与外侧厚边框，改为 6px 间距的方形圆角照片块，按月份大标题与数量分组，让缩略图本身占据视觉中心；时间来源仍随照片悬停提示和查看器信息显示。
- **圆角与胶囊工具栏**：图库 / 收藏 / 相簿标签、搜索框和「视图」按钮收进胶囊形工具栏；相册封面、空状态与多选操作条改为更干净的圆角；多选操作条仅在有选择时浮动出现。
- **可调视图**：新增清晰的「视图」弹出菜单，集中调整小 / 中 / 大缩略图与最新优先 / 最早优先排序，当前选择同步保存在 `settings.json`。
- **照片查看器界面**：窗口改为圆角卡片布局，照片舞台、信息面板、顶部操作区和底部缩放条使用统一的圆角与中性不透明照片背景。
- **指针锚定缩放**：照片查看器与现有文件图片预览的滚轮缩放改为以鼠标指针所在图像点为锚点；新增 `PhotoZoomModel` 补偿图片居中留白与 Avalonia 默认的变换原点（原先默认是中心），并加入拖动边界约束与更顺滑的缩放步进。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：86/86 通过（Core 原 71 项 + 照片 / 兼容 / 缩放新增 15 项）。
- 新增缩放数学测试：在带留白的图片区域中以 (650, 500) 为锚点放大 2 倍后，该图像点仍映射到 (650, 500)；覆盖拖动边界约束、允许范围以及缩回适应窗口。
- 真实 Microsoft 账户的完整可见窗口手测仍需用户在本机使用 beta4 复核。

## [1.0.8beta3] - 2026-12-26

### 新增

- **OneDrive 照片库（只读）**：主窗口侧栏在「我的文件」之后、「回收站」之前新增「照片」；递归扫描当前登录 OneDrive 账号自己的 `/drive/root` 文件树，不扫描本机文件夹、回收站或“共享给我”。
- **图库**：图库 / 收藏 / 相簿子导航；按月份分组（按拍摄时间 → 创建时间 → 修改时间，标注时间来源）；小 / 中 / 大缩略图、新→旧 / 旧→新、按文件名或文件夹路径搜索；Ctrl / Shift 多选与批量收藏、加入相簿。
- **本机收藏与相簿**：收藏是内置智能相簿；相簿支持新建、改名、删除、添加 / 移出照片、首张有效照片作封面；全部只写入本机 SQLite 索引，不影响 OneDrive 文件。
- **可取消、可续扫的增量扫描**：分页扫描并把下一页链接、队列和本页照片按页提交；最多 3 路文件夹页并发；未变化的 folder cTag / item eTag 跳过；429 按 Retry-After 退避；OneDrive 删除的条目在索引中标记失效并可清理；界面区分未登录、离线 / 网络失败、接口变化与确实没有照片。
- **原生照片查看器**：先显示已有缩略图，再按需加载原图；← / → 在当前筛选列表切换、Esc 关闭、滚轮 / 按钮缩放、拖动、适应窗口、失败重试；显示完整路径、大小、时间来源、尺寸与可用 EXIF；支持收藏、加入相簿、在 OneDrive 网页中打开、复制路径 / 链接。HEIC / TIFF 等本机无法解码的格式明确显示 OneDrive 最大缩略图并说明不是原图。
- **照片设置页**：设置 → 照片显示上次扫描时间、重新扫描、失效条目清理、缩略图缓存占用与清理、需要二次确认的重建索引（会重扫，收藏与相簿保留）。
- **本地数据位置**：索引数据库位于 `%LOCALAPPDATA%\BetterOneDrive\photos\photos.db`，有容量上限的缩略图缓存在 `...\photos\thumbs\`；原图只在查看时临时下载到 `...\photos\viewer-tmp\`，解码后删除。

### 变更

- `AppSettings` 新增 `photoThumbnailSize`（默认 `medium`）与 `photoSortOrder`（默认 `newest`）；旧 `settings.json` 缺少字段时自动使用默认值。
- `Saved LastSection` 的恢复值新增 `photos`；旧的 `files` / `recycle` / `sync` / `transfers` / `storage` 行为保持兼容。
- `OneDriveWebClient` 新增只读的 `/drive/root` 与分页子项方法，复用现有会话、Cookie 发送范围、401 刷新、错误与 Retry-After 元数据。
- 新增必要 NuGet：`Microsoft.Data.Sqlite` 8.0.10（随带 SQLitePCLRaw / SQLite 运行时；许可证见 `THIRD-PARTY-NOTICES.md` 与 `licenses/`）。

### 安全与边界

- 照片模块不提供删除、移动、重命名、修改或上传 OneDrive 的操作，也不上传本地照片。
- 不预下载全部原图、不把原图永久缓存、不把索引/缩略图写进 OneDrive；缩略图缓存有容量上限并按 LRU 修剪。
- 照片相关日志不记录文件名、完整路径、Cookie、令牌或照片内容。

### 验证

- `dotnet build BetterOneDrive.sln -c Release`：0 警告、0 错误。
- `dotnet test BetterOneDrive.sln -c Release --no-build`：85/85 通过（Core 原 71 项 + 照片/兼容/分页新增 14 项）。
- 照片测试覆盖：MIME 优先与扩展名兜底的图片识别、视频拒绝、时间来源回退、item id 去重、folder cTag / item eTag 未变跳过、删除后失效与清理、收藏 / 相簿重开持久化与封面、取消后续扫、受控并发（最多 3 路）、旧队列 schema 在扫描中迁移并就绪、Retry-After、共享/异盘项忽略、缩略图按 eTag 分键与安全清理。
- 另执行了进程内 ViewModel 冒烟（非窗口手测）：自动扫描、月份行网格、搜索、排序、缩略图大小保存、Ctrl/Shift 选择、批量收藏、查看器返回保留当前筛选、错误状态不冒充空库。
- 未完成：真实 Microsoft 账户的可见窗口手测（桌面授权超时，未启动应用窗口）；真实账号下的网络扫描、查看器等交互需由用户本机复核。

## [1.0.8beta2] - 2026-12-26

### 修复

- 图片预览脱离 WebView2：原生 Avalonia 图片查看器直接读取完整预加载缓存，支持缩放、拖动、适应窗口和方向键切换。
- PDF / 音频 / 视频预览的 WebView2 profile 改为本次运行独立目录，避免多实例或遗留浏览器进程争用。

## [1.0.8beta1] - 2026-12-26

### 修复

- 图片 / 媒体预览不可用：预览宿主迁移到独立 STA 线程 + 原生 Win32 顶层窗口 + WebView2，并补齐媒体加载诊断与透明度修复。

## [1.0.7] - 2026-12-13

### 新增 / 变更

- 液态玻璃材质覆盖主窗口与各类设置、详情、分享、同步和预览窗口；逐像素基准哈希有测试保护。
- 图片预览预加载与页内换图、WinIslands 灵动岛传输完成通知。
- 这是最近一个已发布到 GitHub Releases 的稳定版。

更早的 1.0.0–1.0.6beta18 记录见 `docs/PUBLISHING.md` 的“版本记录”表与 `README.md` 的历史摘要；本文件在 1.0.8beta3 时补建。
