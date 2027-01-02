![BetterOneDrive](https://betteronedrive.JudeKwong.com/assets/github-social.png)

# BetterOneDrive

> 第三方 Microsoft OneDrive 客户端（非官方），采用 Liquid Glass 材质与 Emil Kowalski 的设计工程原则，默认跟随系统外观。正式支持 **Windows x64**；Android 与 macOS 为文件管理基础版（见“平台状态”与“已知限制”）。

当前正式版本：**1.0.9**（已发布到 [GitHub Releases](https://github.com/JudeKwong/BetterOneDrive/releases/tag/v1.0.9)；在 1.0.8 基础上交付**照片库 2.0**——视频进入图库并可流式播放、类型筛选、灯箱幻灯片、时间线「回忆」与相似照片发现；Android 登录改用手机版 OneDrive / Microsoft 登录页并增强手机版令牌读取；Android、macOS 基础版随正式版提供）。

> 视觉方向参考 [emilkowalski/skills](https://github.com/emilkowalski/skills)：克制的层级、精确的字号与间距、可中断的按压反馈。
> Liquid Glass 材质实现自 [JudeKwong/LiquidGlass](https://github.com/JudeKwong/LiquidGlass)（MIT）的逐像素规范，
> 材质数学原始出处为 [Atrium Desktop](https://github.com/wynter-yaxley/atrium-desktop)（MIT）；设计语言参考 [0kzh/glisse](https://github.com/0kzh/glisse)。
> 文件管理界面布局参考 [Arke](https://github.com/Koimsurai/Arke)（AGPL-3.0，仅参考结构与尺寸，未复制源码或素材）。
> 早期设计规范参考 [ScreenBench](https://screenbench.dev/) 的 Relaydesk 桌面工作台（MIT）。

- 官网：[betteronedrive.JudeKwong.com](https://betteronedrive.JudeKwong.com/)
- 下载：[GitHub Releases](https://github.com/JudeKwong/BetterOneDrive/releases/latest)
- 源代码：[GitHub 仓库](https://github.com/JudeKwong/BetterOneDrive)

> **1.0.9 正式版状态（2027-01-03 发布）**
>
> **照片库 2.0（Windows）**：视频与图片统一进入按月时间线（视频角标、时长、可搜索 / 收藏 / 加入相簿）；「视图」增加全部 / 仅照片 / 仅视频筛选并持久化；搜索支持相机型号；灯箱增加幻灯片（空格键切换，4 秒自动切换并循环）；新增「回忆」视图（那年今日 / 往年本月 / 最近 30 天，本地生成）；新增「相似」视图（本机 64 位 dHash 感知指纹，严格 / 标准 / 宽松阈值，增量分析可暂停，指纹持久化到 `photos.db`，只读发现不删除）；图库视频在现有流式媒体播放器中播放，并修复视频切换上一段 / 下一段时页面停在旧画面。**Android**：登录直接打开 Microsoft 手机登录端点，并同时兼容 `localStorage` 与 `sessionStorage` 令牌键。照片库仍然只读，不修改 OneDrive。
>
> Release 构建 0 警告 0 错误，Core 单元测试 154/154 通过；新增 8 项照片库测试（视频识别与工厂、视频索引与统计、旧库迁移与深层重扫、指纹存取与清理、dHash、相似分组、回忆）。GitHub Release `v1.0.9` 上传全部平台资产（Windows x64 单文件、Android 通用 APK、macOS arm64 / x64 压缩包）；本地 `releases/1.0.9/` 仅保留 Windows x64 单文件、`THIRD-PARTY-NOTICES.md` 与 `licenses/`。详见 [CHANGELOG.md](CHANGELOG.md) 与“已知限制”。

> **1.0.8 正式版状态（2027-01-01 发布）**
>
> 1.0.8 交付：大文件断点续传（下载 Range / 上传会话持久化与偏移对齐）、传输哈希校验、网络条件感知（计量网络暂停、仅 Wi-Fi 同步、仅空闲同步）、同步逐文件历史与可逆回滚（新上传移入回收站 / 覆盖用版本历史恢复 / 新下载删除 / 覆盖的本地文件从备份恢复）、多账号会话切换（本机数据全局共享）、存储空间分析与重复文件清理、我的分享与通知中心、多标签页与双窗格、快速访问、批量重命名、高级筛选与保存的搜索、压缩包查看与“解压到 OneDrive”、本地 Office 文本 / Markdown / 代码高亮预览、文本编辑保存回云端、截图 / 剪贴板上传、全局快捷键与命令面板、上传投放窗、任务栏与托盘进度独立开关，以及可选的资源管理器云状态图标 Shell 扩展与 Android / macOS 基础版。
>
> Release 构建 0 警告 0 错误，146/146 单元测试通过。GitHub Release 资产包含 Windows x64 单文件 exe、Android 通用 APK 与 macOS `.app`（arm64 / x64）压缩包；本地 `releases/1.0.8/` 按《通用文件管理要求》只保留最小 Windows 产物与第三方声明。Android 为基础版，已通过真机安装与启动冒烟（自动进入登录页、WebView 正常显示、无崩溃），登录后的交互尚未实测；macOS 为基础版（OAuth PKCE + Graph API，需自填 Entra 客户端 ID），已从 Windows 交叉发布但**未在 macOS 实机运行验证、未签名未公证**；“资源管理器云状态图标”已提供可选的 Shell 扩展与注册脚本（默认未启用、未在界面实测）。详见 [CHANGELOG.md](CHANGELOG.md) 与“已知限制”。
>
> **1.0.8beta12 状态（本地迭代版）**
>
> 1.0.8beta12 重写图片预览的渲染层：删除铺满舞台的 `Image` + `RenderTransform` 方案，改用 `Canvas` 显式设置缩放后的图片宽高与左上角坐标；`ApplyTransform` 只把 `PhotoZoomModel` 的原点映射为画布位置。合成图片实窗 harness 在适配态、2x、约 15.38x 与滚动条最左 / 最右下逐点核对渲染像素与模型坐标，高倍下左右两侧均可到达。
>
> Release 构建 0 警告 0 错误，96/96 测试通过；详细说明见 [CHANGELOG.md](CHANGELOG.md)。本轮仅源码迭代，未生成新发布包；已打包的 `releases/1.0.8beta10/` 保持不变。
>
> **1.0.8beta11 状态（本地迭代版）**
>
> 1.0.8beta11 重构设置信息架构：把外观/材质、启动与系统集成、传输、通知与 WinIslands 拆成独立分类，最终形成 **外观、通用、传输、通知、照片、缓存与离线、网络与更新、关于** 8 个页面；所有原有控件与自动保存字段完整保留。
>
> 设置侧栏图标升级为 30 px 圆角渐变玻璃瓷片，新增 Palette / Bell / Image 图标，白色图标对比度 ≥ 3:1；选中行使用玻璃胶囊，窗口标题随当前分类更新。详细变更见 [CHANGELOG.md](CHANGELOG.md)。本轮仅源码迭代，未生成新发布包；已打包的 `releases/1.0.8beta10/` 保持不变。
>
> **1.0.8beta10 状态（本地迭代版）**
>
> 1.0.8beta10 重构液态玻璃开关：新增独立 `GlassActivationState` 区分用户偏好与实际启用状态；设置复选框只显示真正生效的状态，不支持的平台保持未勾选并禁用。`GlassWindowHost` 引入渲染世代，关闭、重新开启、失败重试以及后台旧任务都会被正确作废，重新开启时不再因为旧帧缓存而跳过绘制。
>
> 新增 3 项激活策略测试，完整测试 96/96 通过；详细原因与验证见 [CHANGELOG.md](CHANGELOG.md)。beta10 已按《通用文件管理要求》打包到 `releases/1.0.8beta10/`，只保留 Windows x64 自包含单文件、第三方声明与许可证；未上传远端。
>
> **1.0.8beta9 状态（本地迭代版）**
>
> 1.0.8beta9 按 `apple-design` 与 `liquid-glass` 的自然融合方案（方案 1）完整重构 UI：整窗重新调校为更清晰的自然融合折射，主窗口的侧栏、搜索胶囊、玻璃图标、存储卡、工具条按钮簇与内容玻璃板全部重做；登录卡改为带环境光的 28 px `Pane` 玻璃卡，设置内容恢复为高染色玻璃卡；官网同步升级为冷调环境光与 CSS 分层玻璃。
>
> 详细材质参数、色彩对比度、布局与验证方式见 [docs/DESIGN.md](docs/DESIGN.md)；变更记录见 [CHANGELOG.md](CHANGELOG.md)。
>
> beta9 已按《通用文件管理要求》发布到本地 `releases/1.0.8beta9/`，只保留 Windows x64 自包含单文件、第三方声明与许可证；未上传远端。
>
> **1.0.8beta8 状态（本地迭代版）**
>
> 1.0.8beta8 重构了预览图片的缩放 / 平移模型：`PhotoZoomModel` 改为只保存缩放比例与归一化视口中心，适配居中、指针锚定、拖拽、滚动条与尺寸变化共用同一份状态。修复旧模型把“适配态左上角”当作固定基准、在短轴被强制居中后产生偏移与锚点漂移，导致高倍时只能看到右侧内容的问题。
>
> 新增 8 项缩放回归测试，覆盖连续 2x→64x 指针锚定、四向边界、滚动条往返、右侧放大后回到左边缘和尺寸变化；完整测试 93/93 通过。设计规范见 [docs/DESIGN.md](docs/DESIGN.md)，变更记录见 [CHANGELOG.md](CHANGELOG.md)。
>
> beta8 仅保留本地源码迭代，未生成或上传新的发布包。
>
> **1.0.8beta7 状态（本地迭代版）**
>
> 1.0.8beta7 对整个项目做了一次视觉与可访问性打磨：保留“液态玻璃外框 + 安静纸面内容”的识别特征，按 Apple HIG 把玻璃收回到窗口框、侧栏与模态选择器，主内容板、设置内容与登录卡片改为不透明纸面；修正深色主题弱化文字、主按钮悬停与危险按钮文字的对比度；统一原生窗口标题、主次按钮与对话框层级，并补上 2 px 键盘焦点环。
>
> 官网同步重做：不对称首屏、液态玻璃桌面舞台、Bento 功能网格、暗色下载区与卡片式 FAQ，并通过 390 / 768 / 1024 / 1440 px 无横向溢出检查。设计规范见 [docs/DESIGN.md](docs/DESIGN.md)。
>
> beta7 仅保留本地源码迭代，未生成或上传新的发布包；完整变更与验证见 [CHANGELOG.md](CHANGELOG.md)。
>
> **1.0.8beta6 状态（本地迭代版）**
>
> 1.0.8beta6 修复高倍放大后左侧 / 边缘内容很难到达的问题：参考 GitHub 上 PhotoSwipe 的平移边界与拖动惯性、ImageGlass 的覆盖滚动条、OpenSeadragon 的约束与指针锚定思路，为统一图片灯箱增加随缩放出现的覆盖水平 / 垂直滚动条（可直接拖到任意边缘），并在快速拖动后加入带衰减的惯性滑动；平移边界始终允许图片左 / 上边缘精确贴齐视口。
>
> 同时保留 beta5 的指针锚定缩放、悬停圆角工具条、缩放百分比和所有照片操作；beta6 只保留本地，不上传 GitHub Releases。
>
> **1.0.8beta5 状态（本地迭代版）**
>
> 1.0.8beta5 重写整个图片预览：照片库与文件管理器的图片预览统一为新的原生灯箱查看器。照片全幅显示在独立的中性不透明舞台上，顶部操作条、底部缩放条和可切换的信息面板都是悬浮圆角胶囊；支持鼠标滚轮以指针位置为锚点缩放、拖动平移并约束边界、双击放大或适应、显示当前缩放百分比、← / → 切换、Esc 关闭、失败重试，以及 HEIC / TIFF 回退到 OneDrive 最大缩略图并说明不是原图。
>
> 文件管理器的图片预览也使用同一灯箱，并保留本地预览缓存与前后邻图预取；收藏、加入相簿、在 OneDrive 网页中打开、复制路径 / 链接、时间来源与 EXIF 信息继续可用。旧的 `NativeImagePreviewWindow` 与 `PhotoLibraryViewerWindow` 已被移除。
>
> 1.0.8beta4 的 OneDrive 网页照片流风格与圆角界面打磨保持；beta5 只保留本地，不上传 GitHub Releases。
>
> **1.0.8beta4 状态（本地迭代版）**
>
> 1.0.8beta4 打磨照片库界面：参考 OneDrive 网页照片流，改为更紧凑的无厚边框圆角方形缩略图、月份大标题和胶囊工具栏；搜索与独立的“视图”菜单集中调整小 / 中 / 大缩略图与最新 / 最早排序；相册封面、空状态与底部多选操作条改为更干净的圆角样式。
>
> 照片查看器和现有图片预览的滚轮缩放改为**以鼠标指针为锚点**：补偿图片在查看区域内的居中留白与 Avalonia 默认的变换原点，缩放更顺滑；查看器同步改为圆角卡片、圆角照片舞台和圆角信息面板。照片保持中性显示，不染色、不模糊。
>
> 1.0.8beta3 的照片库、扫描与只读边界保持不变；beta4 只保留本地，不上传 GitHub Releases。
>
> **1.0.8beta3 状态（本地迭代版）**
>
> 1.0.8beta3 在左侧栏新增「照片」，作为与「我的文件 / 回收站 / 同步空间 / 传输任务」平级的原生照片库：**只读**递归扫描当前登录 OneDrive 账号自己的 `/drive/root` 文件树，不扫描本机、回收站或“共享给我”。图库按时间来源（拍摄时间 → 创建时间 → 修改时间）分月展示，支持收藏、本机相簿、搜索、排序、缩略图大小、Ctrl / Shift 多选与批量操作；SQLite 索引、收藏和相簿都保存在 `%LOCALAPPDATA%\BetterOneDrive\photos\`，不会写入 OneDrive。
>
> 扫描分页并可中断续扫，再次扫描按 folder cTag / item eTag 跳过未变化部分，429 按 Retry-After 退避；已删除的照片在索引中标记失效并可清理。缩略图按 item id + eTag 有界缓存，原图只在打开查看器时按需取用并在解码后删除；本机无法解码的 HEIC / TIFF 等格式会明确显示 OneDrive 最大缩略图并说明不是原图。
>
> 1.0.8beta2 的修复保持不变：图片预览继续使用原生 Avalonia 查看器与完整预加载，PDF/音频/视频继续使用本次运行的会话级 WebView2 profile。beta3 只保留本地，不上传 GitHub Releases。
>
> 1.0.7 已交付的内容保持不变：液态玻璃材质（整窗实时抓取背后桌面，边沿按透镜截面位移、三通道色散、边沿高光与内侧柔光；设置里可一键关闭，代价是开启期间窗口不出现在截图/录屏中，关掉即恢复）、WinIslands 灵动岛传输完成通知，以及浏览器 Cookie 登录与原生文件管理。
>
> 登录与文件管理仍沿用 1.0.7 的形态：Apple 风格界面、单列登录界面、浏览器账号检测与选择、连接进度/取消/内联重试。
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

- **传输可靠性与网络感知（1.0.8）**：下载 HTTP Range 断点续传、上传会话跨重启续传、分块失败重试、暂停与限速对大文件生效；下载 / 上传与 OneDrive SHA-1 校验。检测计量网络、漫游、超流量与空闲状态，可设置计量网络时暂停传输、仅 Wi-Fi 同步、仅空闲同步。
- **同步历史与回滚（1.0.8）**：每次同步逐文件记录；历史窗口展示运行与操作，可一键回滚：新上传的远端文件移入回收站、被覆盖的远端文件用版本历史恢复、新下载的本地文件删除、被覆盖的本地文件从本地回滚备份恢复。不可逆操作明确标注。
- **多账号会话切换（1.0.8）**：可保存多个 Microsoft 账号并快速切换，每个账号各自拥有加密会话文件与 WebView2 配置；退出当前账号后自动切换到下一个已保存账号。按用户确认，本机设置与数据全局共享。
- **空间与清理（1.0.8）**：存储空间分析（文件夹 / 类型 / 扩展名 / 月份占用条形图、大文件与超过 180 天未修改文件）、重复文件清理中心（按大小与哈希分组、可调整保留项、移入回收站并统计释放空间）、我的分享总览（复制、过期提醒、撤销）与通知中心。
- **文件管理与效率（1.0.8）**：多标签页、双窗格左右对拷、快速访问（固定文件夹 / 文件）、批量重命名（前缀 / 后缀 / 替换 / 正则 / 模板 / 序号、实时预览与校验）、高级搜索筛选与保存的搜索、压缩包（ZIP / RAR / 7Z / TAR 等）列表预览与“解压到 OneDrive”、本地 Office（docx / xlsx / pptx）文本预览、Markdown 渲染、代码高亮、文本编辑并保存回 OneDrive。
- **快捷入口与系统集成（1.0.8）**：区域截图并上传（可自动复制分享链接）、上传剪贴板图片、全局快捷键、Ctrl+K 命令面板、置顶“上传投放窗”拖放上传、任务栏进度与托盘进度分别独立开关。
- **资源管理器云状态图标（1.0.8，可选）**：`src/BetterOneDrive.ShellOverlay` 提供三个 Explorer 图标叠加层处理器（已同步 / 冲突 / 失败），同步时把每个文件的状态写入本机 `shell-overlay.json`；通过 `scripts/Register-ShellOverlay.ps1` 按需注册（管理员、需重启或重新登录 Explorer 后生效，默认不启用）。
- **Android 基础版（1.0.9）**：原生 Android 应用，通过系统 WebView 登录 Microsoft 账户并复用 Core 的 OneDrive 客户端；支持多账号会话保存 / 切换 / 添加（Keystore AES-GCM 加密）、网络状态与“仅 Wi-Fi 传输”开关、浏览、上传、下载、新建文件夹、移入回收站、回收站还原 / 永久删除、“照片”缩略图列表（最多 300 张，可点击下载）与存储分析摘要。1.0.9 起登录直接打开 Microsoft 手机登录端点 `login.live.com/login.srf`，并同时扫描 `localStorage` 与 `sessionStorage` 中的 `Identity.OAuth.*` 令牌条目。
- **macOS 基础版（1.0.9）**：独立 Avalonia 桌面应用，使用系统浏览器 OAuth PKCE（自填 Entra 公共客户端 ID）与 Microsoft Graph；支持登录 / 退出、文件浏览、文件搜索、上传、下载、新建文件夹与移入回收站。
- **浏览器 Cookie 登录**：WebView2 打开 Microsoft 官方登录页，不接触密码；不需要应用程序 ID、租户或 Entra 注册。
- **浏览器会话复用**：启动后检测 Chrome、Edge、Brave、Chromium、Vivaldi、Opera、Opera GX 和 Firefox 中的 OneDrive / Microsoft Cookie；检测到账号时在独立登录面板中显示邮箱、浏览器和配置，由你选择“使用此账号”或“登录其他 Microsoft 账户”，不会直接跳到 OneDrive 网页。
- **可恢复的登录界面**：账号检测、连接、取消、失败重试都在同一面板完成；保留已检测到的账号，不用因为一次失败重新开始。
- **登录自动完成**：登录窗口持续检测 OneDrive 网页会话，检测到有效令牌与 Cookie 后自动关闭并进入文件管理器，无需手动点击“完成登录”。
- **原生文件管理**：我的文件、照片、回收站、同步空间和传输任务。
- **OneDrive 照片库 2.0（只读，1.0.9）**：只读递归扫描当前账号自己的文件树，照片与视频统一进入按拍摄时间（没有则回退）分月的时间线；视频显示时长角标，可搜索、收藏、加入相簿；「视图」支持全部 / 仅照片 / 仅视频筛选并持久化；搜索名称、文件夹路径与相机型号；「回忆」按那年今日、往年本月与最近 30 天自动生成卡片；「相似」用本机 64 位感知哈希（dHash）分组发现相似照片，严格 / 标准 / 宽松阈值可调，指纹与缩略图只保存在本机；分页增量扫描可取消、可续扫。
- **视频流式播放（1.0.9）**：在图库双击视频，用独立媒体播放器按需流式播放（本地 Range 预览服务，不整段下载后再播）；序列为当前筛选结果中的视频，支持上一段 / 下一段与在 OneDrive 网页中打开。无法在线解码的格式会显示播放错误，可从窗口菜单转到 OneDrive。
- **统一原生灯箱查看器**：照片库与文件管理器共用；按需加载原图、方向键在当前筛选列表切换、鼠标指针锚定的滚轮 / 按钮缩放、拖动、快速拖动惯性、缩放后覆盖滚动条直达任意边缘、双击缩放、适应窗口并显示实际缩放百分比；1.0.9 增加「幻灯片」按钮与空格键切换（4 秒自动切换并循环）；失败可重试；HEIC / TIFF 等本机不识别的格式回退到 OneDrive 最大缩略图并标明非原图。
- **照片设置**：设置 → 照片显示上次扫描时间、重新扫描、失效条目清理、缩略图缓存占用 / 清理，以及需要二次确认的索引重建。
- **多选与批量操作**：Ctrl / Shift 多选，批量下载、移动、复制、剪切、删除。
- **资源管理器式操作**：拖拽移动、上传文件/文件夹、右键菜单、剪切/复制/粘贴、重命名、删除、前进/后退和路径跳转。
- **目录预加载**：默认预热 64 个一级文件夹，使用 8 路并发，并继续预热第二层常用文件夹；可在设置中调整至 128。
- **全局搜索**：按 Enter 在整个 OneDrive 中搜索，并保留最近搜索记录。
- **缩略图与网格视图**：图片、视频和 PDF 缩略图，列表/网格随时切换。
- **完整预览**：文本/代码、图片、PDF、音频、视频、Office 在线预览和 ZIP 内容列表；RAR/7Z 等格式提示使用本地应用。
- **图片 / 视频查看器**：滚轮或按钮缩放、拖动、适应窗口，最大 64 倍缩放；同一窗口左右切换。
- **图片预览预加载**：选中一张图片就在后台把当前图片及前后各一张按 4 MiB 分块完整预取到本地缓存（单张 ≤64 MiB）；打开时由统一原生灯箱查看器直接读取本地缓存，支持指针锚定滚轮缩放、拖动、双击缩放、适应窗口和方向键切换，不再依赖 WebView2。PDF/音频/视频预览使用本次运行独立的 WebView2 profile。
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
- **液态玻璃材质**：整窗是一块真的玻璃 —— 实时抓取窗口背后的桌面，边沿按透镜截面位移、三条彩色通道各偏一点做出色散，再补边沿高光、内侧柔光与 sheen。窗口使用自然融合预设（Refraction 26、Blur 0.62–0.64），侧栏、登录卡与设置卡使用 `Pane` 玻璃（Refraction 24、Blur 0.62–0.66）；同窗共用一帧抓屏。逐像素规范见 [SPEC 上游仓库](https://github.com/JudeKwong/LiquidGlass/blob/main/SPEC.md)，移植实现在 `src/BetterOneDrive.Core/Glass/`。
- **窗口**：无系统标题栏，外层 12px 圆角；窗口底为冷调五段环境渐变，玻璃关闭或抓屏不可用时回退到该渐变。
- **层次**：248px 玻璃侧栏（36px 导航行 / 12px 圆角选中胶囊）+ 95% 染色的内容玻璃板（20px 圆角）；标题栏 52px、搜索玻璃胶囊 34px、路径工具条 54px 与右侧按钮簇；登录卡为 28px `Pane` 玻璃，设置内容卡为 22px `Pane` 玻璃。正文 13px、表头 10.5px、数据管理窗口标题 22px，关键文字对比度 ≥ 4.5:1。
- **图标**：按钮与导航使用 [Iconoir](https://github.com/iconoir-icons/iconoir)（MIT）线性图标，统一 1.5px 描边、圆端点和圆角连接。
- **键盘与对比度**：全局焦点环为 2px，主按钮 / 危险实心按钮使用白色内环；深色弱化文字、次文字与危险按钮使用独立令牌并通过 4.5:1 检查；高频按钮只用底色反馈，不做缩放动画。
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

| 功能 | 1.0.9 |
| --- | --- |
| 浏览文件夹 / 面包屑 / 前进后退 | ✅ |
| 照片库 / 收藏 / 相簿 / 回忆 / 相似照片（只读，本机索引） | ✅ |
| 照片灯箱（缩放 / 拖动 / 方向键 / 幻灯片）与视频流式播放 | ✅ |
| 当前目录筛选 / 全局搜索 | ✅ |
| 拖拽上传 / 文件上传 / 文件夹上传 | ✅ |
| 多选 / 批量下载、移动、复制、剪切、删除 | ✅ |
| 下载 / 文件夹递归下载 | ✅ |
| 新建文件夹 / 新建文本文件 | ✅ |
| 重命名 / 删除 / 回收站还原与清空 | ✅ |
| 文本 / 代码预览 | ✅ |
| 图片 / PDF / 音频 / 视频预览与媒体切换 | ✅ |
| Office 在线预览 | ✅ WebView2 内嵌 OneDrive 页面 |
| ZIP / RAR / 7Z / TAR 查看与解压到 OneDrive | ✅ |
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
- **预览缓存**：图片按 4 MiB 分块缓存在本次会话的 `%LOCALAPPDATA%\BetterOneDrive\PreviewCache\session-*\` 下，软件正常关闭时清理；PDF/音频/视频的 WebView2 profile 也放在对应会话目录中，每次运行独立。旧版本遗留的 `%LOCALAPPDATA%\BetterOneDrive\PreviewWebView2` 不再使用，可手动删除。
- **照片库本地数据**：索引数据库与缩略图位于 `%LOCALAPPDATA%\BetterOneDrive\photos\`（`photos.db`、`thumbs\`）；收藏、相簿、视频时长与索引、以及 2.0 的感知指纹（`photo_fingerprints` 表）只是本机记录，不会写入 OneDrive，也不会进入发布目录。原图只在查看时按需下载到 `photos\viewer-tmp\` 临时会话目录，解码后删除，不做永久保存；缩略图缓存有容量上限。回忆卡片由索引中的时间戳在内存中生成，不保存文件名。
- **照片只读边界**：照片模块只读取当前登录账号的 `/drive/root` 及其子目录，不扫描本机文件夹、回收站或“共享给我”；照片库 2.0 仍不提供删除、移动、重命名、修改或上传操作。相似照片只在本地比对缩略图 dHash 指纹（不发送到任何服务器），只做发现与灯箱查看，不提供删除或清理；视频播放经本机回环 Range 服务按需读取。接口时间 / EXIF 元数据缺失时会明确标注“接口未提供”，不会把上传时间当作拍摄时间。
- **照片日志脱敏**：照片相关日志只记录异常类型、数量和操作类别，不记录照片文件名、完整路径、Cookie 或令牌。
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
dotnet build BetterOneDrive.sln -c Release
dotnet test BetterOneDrive.sln -c Release --no-build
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
  -o "$env:TEMP\BetterOneDrive-publish\1.0.8beta12"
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
├─ docs/                         架构、设计、平台与发布文档
├─ licenses/                     第三方许可证文本
└─ releases/<版本号>/            本地最小编译产物
```

## 平台状态

| 平台 | 状态 | 说明 |
| --- | --- | --- |
| Windows x64 | ✅ 1.0.9（正式版） | 单文件自包含；WebView2 登录；原生文件管理；液态玻璃；照片库 2.0 与 1.0.8 全部功能 |
| macOS | 🚧 基础版（1.0.9，osx-arm64 / osx-x64，未实机验证） | 独立 Avalonia 应用 `src/BetterOneDrive.Mac`：OAuth PKCE + Graph API，需自填 Entra 公共客户端 ID；浏览 / 上传 / 下载 / 新建文件夹 / 移入回收站；`.app`（osx-arm64 / osx-x64）从 Windows 交叉发布，未签名未公证，未在 Mac 上运行验证；不包含照片库 2.0 |
| Android | 🚧 基础版（1.0.9，已真机启动冒烟） | 原生 Android 应用（`src/BetterOneDrive.Android`，API 24+，目标 API 34）：系统 WebView 登录（1.0.9 直接打开 Microsoft 手机登录端点并兼容 `localStorage` / `sessionStorage` 令牌键）、多账号切换 / 添加、仅 Wi-Fi 传输开关、文件浏览 / 上传 / 下载 / 新建文件夹 / 回收站（还原 / 永久删除）/ 照片缩略图列表 / 存储分析摘要；相册收藏、同步、后台传输、照片库 2.0 等尚未移植 |

## 已知限制

- 文件 API 使用 Microsoft 官方 OneDrive 网页的同源接口，不是稳定公开 API。
- 回收站、分享、版本历史等能力取决于当前网页接口；接口变化时会显示错误。
- 文件夹同步采用保守策略，不自动传播删除操作；双向同步冲突可保留副本。
- Office 预览依赖 WebView2 中的 OneDrive 官方页面；若会话过期需要在该窗口重新登录。
- 内置压缩包列表与解压支持 ZIP / RAR / 7Z / TAR 等常见格式；个别加密、分卷或使用不支持算法的压缩包可能打不开。
- 图片内嵌预览使用 Avalonia/Skia 原生解码，HEIC、HEIF、AVIF 等格式是否可看取决于底层解码支持；无法解码时会提示在 OneDrive 中打开或下载后查看。
- 照片库的扫描、元数据与缩略图依赖同一 OneDrive 网页接口；接口变化或未返回 EXIF / 尺寸时会明确显示错误或“接口未提供”。HEIC / TIFF 等本机解不了的格式在照片查看器中回退为 OneDrive 最大缩略图，并标明不是原图。
- 照片库 2.0 扫描当前账号 `/drive/root` 下受支持的图片与视频；回收站与共享项不会出现在照片库。视频缩略图、时长与是否可在线播放取决于 OneDrive 缩略图 / 视频 facet 与 Edge 的解码能力；无法在线播放的格式会在播放器内提示，可从窗口菜单转到 OneDrive 网页。回忆视图只包含图片（不含视频）；相似照片只比对可读取缩略图且画面并非过于单一的照片，采用近似感知哈希分组，属于“发现”而非内容识别，且不提供删除或清理。收藏、相簿、回忆与相似指纹只在本机保存，不会跨设备同步。
- 当前正式版 1.0.9 已发布 Windows x64、Android 通用 APK 与 macOS arm64/x64；Windows 包含照片库 2.0，Android 包含 1.0.9 手机版登录优化，macOS 仍为文件管理基础版且不包含照片库 2.0。
- Android 基础版（1.0.9）：1.0.9beta1 已在已授权 Android 设备（K118）上完成安装、启动与 WebView 登录页显示的冒烟测试（页面为 Microsoft 账号登录页）；正式版 1.0.9 APK 由同一代码线构建（版本号推进到 1.0.9、versionCode 4，加入 Core 照片库模型更新），本轮未重新在真机上安装验证，登录后的上传 / 下载 / 新建 / 删除 / 照片缩略图等交互尚未实测，且仅覆盖上述基础文件管理功能。macOS 为基础版：OAuth PKCE + Graph API，需自行在 Entra 注册公共客户端并填写应用 ID；提供 osx-arm64 与 osx-x64 两个版本、未签名未公证，本机无 Mac / Xcode，未在 macOS 实机验证，照片库 / 同步 / 多账号 / 分享 / 版本历史 / 液态玻璃等未包含。“资源管理器云状态图标”已提供可选 Shell 扩展与注册 / 注销脚本，但默认未启用、本机未在资源管理器界面实测；未单独提供“拖到托盘”上传，替代为托盘菜单上传与置顶上传投放窗。
- 1.0.8 新增的窗口与命令仅完成 Release 构建、单元测试与启动冒烟；真实账号下的端到端交互、截图覆盖层、剪贴板读取与全局快捷键需在本机实际复核。
- 1.0.9 的照片库 2.0 完成了 Release 构建、154 项 Core 单元测试、进程内 ViewModel 冒烟与隔离数据目录启动冒烟；真实 Microsoft 账号下的端到端交互（视频在线播放与上一段 / 下一段、相似分析全流程、回忆卡片点击、幻灯片自动切换）需在本机实际复核。
- 未做代码签名，Windows SmartScreen 可能提示未知发布者。
- 自动更新依赖用户配置 HTTPS 更新清单；正式版发布到 GitHub Releases。
- `session.web` 与 WebView2 Profile 等同于登录凭据，请勿共享。

## 免责声明

BetterOneDrive 是第三方客户端，**不隶属于 Microsoft**，也未获得 Microsoft 背书。OneDrive 和 Microsoft 是 Microsoft Corporation 的商标。

## 版本

当前正式版本：`1.0.9`（已发布到 [GitHub Releases v1.0.9](https://github.com/JudeKwong/BetterOneDrive/releases/tag/v1.0.9)）。本地 `releases/1.0.9/` 只保留 Windows x64 最小产物、第三方声明与许可证；Android / macOS 资产在 GitHub Release。`releases/1.0.9beta1/` 与 `releases/1.0.9beta2/` 保留此前的本地迭代记录，历史源码与资产说明见 [CHANGELOG.md](CHANGELOG.md)。

1.0.9 汇总：

- **新增**：照片库 2.0（视频进入图库并可流式播放、全部 / 仅照片 / 仅视频筛选、灯箱幻灯片、回忆、相似照片发现）；Android 手机版登录端点与 `localStorage` / `sessionStorage` 令牌桥。
- **变更**：`PhotoMediaFilter` 设置；旧照片索引自动迁移，并在首次扫描时重新列出每一层目录以发现深层视频；`NativeMediaPreviewWindow` 修复视频切换停在旧画面；`DefaultAppPaths` 支持 `BETTERONEDRIVE_DATA_DIR` 隔离冒烟。
- **验证**：Release 构建 0 警告 0 错误；Core 单元测试 154/154 通过；进程内 ViewModel 冒烟与隔离数据目录启动冒烟通过；Windows 单文件 ProductVersion `1.0.9`；Android versionCode 4 / versionName 1.0.9、包含 4 ABI、签名证书与 1.0.8 / 1.0.9beta1 一致；macOS 两个架构自包含发布并打包 `.app` 压缩包（未在 Mac 实机运行验证）。

| 资产 | 平台 | 大小 | SHA-256 |
| --- | --- | --- | --- |
| `BetterOneDrive-1.0.9-windows-x64.exe` | Windows x64 单文件 | 52.84 MB（55,408,453 字节） | `3F21F4EE945A4F948ED894E9B9BACBB870E8CC73D926A61911E7E8D7F45F299E` |
| `BetterOneDrive-1.0.9-android-universal.apk` | Android 通用 APK（4 ABI） | 25.06 MB（26,276,107 字节） | `7381A6C5EC97E8FC8B28B225091141883A7DF5B4022139E0B237CC983B021519` |
| `BetterOneDrive-1.0.9-macos-arm64.zip` | macOS Apple Silicon | 43.93 MB（46,068,194 字节） | `B2C970D9542B5DBBB8774BCE377761809B2879A4756662D992EE426EA4FC7122` |
| `BetterOneDrive-1.0.9-macos-x64.zip` | macOS Intel | 45.61 MB（47,827,523 字节） | `B63D6C7B965931986D82A2590D4C9F89A10C29D0D05E5E46196570CEC664F397` |

1.0.8 汇总（历史版本）：

- **新增**：断点续传与 SHA-1 校验、网络条件感知、同步历史与回滚、多账号会话切换；存储空间分析 / 重复文件清理 / 我的分享 / 通知中心；多标签页 / 双窗格 / 快速访问 / 批量重命名 / 高级筛选与保存搜索 / 压缩包列表与解压到 OneDrive / 本地 Office、Markdown、代码高亮预览 / 文本编辑保存；截图与剪贴板上传、全局快捷键、命令面板、上传投放窗、任务栏与托盘进度独立开关。
- **验证**：Release 构建 0 警告 0 错误；146/146 单元测试通过；Windows x64 单文件 52.82 MB（SHA-256 `7F6A6A04185EB377D67667831AFF0B34874919E14E467A5650451D39B3A312A2`）；Android 通用 APK 25.02 MB（SHA-256 `4ED1CB46E578A8D041561D0473B640037A00EE15D49FA19EE6AB7B048639F081`）；macOS arm64 压缩包 42.7 MB（SHA-256 `B2EC510CD85E7D6CF87BF2421A2AF10346B69CB46251887683EDE6B0D3D4CED7`）、x64 压缩包 44.3 MB（SHA-256 `97D1C8BE413E32ED30B15E6D1E2CB3F8A9953A14947061E2175AE35DAEDE1940`）。Windows 单文件已做启动冒烟；Android 已完成真机安装启动冒烟，登录后交互未实测；macOS 未在实机运行验证。
- **基础版与未验证项**：macOS 基础版 `.app`（osx-arm64 / osx-x64、未签名未公证、需自填 Entra 客户端 ID）与 Android 基础版 APK 作为正式版资产上传到 GitHub Release，Android 真机开启多账号、回收站、照片缩略图列表、仅 Wi-Fi 传输与 Keystore AES-GCM 会话加密，但真实登录后的交互尚未实测；Windows 与手机 / Mac 功能范围不同，详见“平台状态”。“拖到托盘”上传由上传投放窗与托盘菜单替代；资源管理器云状态图标为可选 Shell 扩展（默认未启用、未在界面实测）。完整说明见 [CHANGELOG.md](CHANGELOG.md)。

Android 构建（需要 .NET Android workload、Android API 34 平台与 JDK）：

```powershell
dotnet publish src\BetterOneDrive.Android\BetterOneDrive.Android.csproj -c Release -f net8.0-android34.0 -p:AndroidSdkDirectory=D:\Android -p:AndroidPackageFormat=apk
```

默认发布产出包含 4 个 ABI（arm64-v8a / armeabi-v7a / x86 / x86_64）的通用 APK，1.0.9 发布时命名为 `BetterOneDrive-1.0.9-android-universal.apk`。

macOS 构建与交叉发布（产出的 `.app` 需在 Mac 上签名 / 公证后方可正常分发）：

```powershell
dotnet build src\BetterOneDrive.Mac\BetterOneDrive.Mac.csproj -c Release
dotnet publish src\BetterOneDrive.Mac\BetterOneDrive.Mac.csproj -c Release -r osx-arm64 --self-contained true
dotnet publish src\BetterOneDrive.Mac\BetterOneDrive.Mac.csproj -c Release -r osx-x64 --self-contained true
```

1.0.8beta12 汇总：

- **问题**：beta8 修正了缩放数学，但渲染层仍使用铺满舞台的 `Image` + `RenderTransform` 与 letterbox 补偿；用户本机高倍后仍只能看到右侧。
- **重写**：`ImageViewerWindow` 改用 `Canvas`，`ApplyTransform` 直接把 `PhotoZoomModel.GetContentOrigin` 映射为图片的 `Canvas.Left / Top`，图片宽高为适配尺寸 × 缩放比例，`Stretch.Fill`，不再使用任何渲染变换。
- **验证**：合成图片实窗 harness 在适配态、2x、15.38x、滚动条最左 / 最右 5 组快照中逐点核对渲染像素与模型坐标；Release 构建 0 警告 0 错误，96/96 测试通过。临时 harness 与 `InternalsVisibleTo` 已移除；本轮未生成新发布包、未改发布目录、未上传远端。

1.0.8beta11 汇总（已被 beta12 取代）：

- **分类**：设置从 6 页重组为 8 页——外观、通用、传输、通知、照片、缓存与离线、网络与更新、关于；液态玻璃材质归入外观，WinIslands 与完成通知归入通知，目录预加载归入通用。
- **图标**：30 px 渐变玻璃瓷片、9 px 圆角、内高光与柔和投影；新增 Palette / Bell / Image 线性图标，八个分类各有独立配色，白色图标与底色对比度 ≥ 3:1。
- **导航**：`settingsNav` 圆角 12 px 的玻璃胶囊选中态；标题栏 / 窗口标题随分类显示“设置 · 当前分类”。
- **验证**：Release 构建 0 警告 0 错误；96/96 测试通过；本轮未生成新发布包、未改发布目录、未上传远端。

1.0.8beta10 汇总（已被 beta11 取代）：

- **根因**：关闭玻璃时宿主清空图层但保留帧缓存；重新开启时桌面未变化，宿主误判帧相同而跳过重绘。后台旧合成也可能在关闭后回写；设置页曾把持久化偏好当成生效状态。
- **策略重构**：`GlassActivationState` 分离偏好与实际启用能力；`GlassRuntime` 仅在实际状态变化时发出通知；设置页复选框绑定生效状态，不支持平台禁用且不显示为开启。
- **宿主世代**：关闭、启动、重试均递增渲染世代；合成在抓屏、绘制和 UI 提交前检查世代与全局开关，过期任务安全丢弃。显式重新开启会清除旧失败标记。
- **测试与验证**：新增 3 项激活策略测试；Release 构建 0 警告 0 错误，完整测试 96/96 通过。本轮未生成新发布包、未改发布目录、未上传远端。

1.0.8beta9 汇总（已被 beta10 取代）：

- **设计系统**：采用 Liquid Glass 自然融合方案（方案 1）与 Apple 设计语言，冷调五段环境光、半透明纸面 / 玻璃卡、玻璃图标与工具条簇。
- **材质**：`GlassMaterial` 的 Window / Pane 预设重新调校；整窗、侧栏、登录卡与设置卡使用真实抓屏折射；内容层使用 95% 高染色玻璃纸面，不叠加第二层重折射。
- **主窗口 / 登录 / 设置**：52px 标题栏、248px 侧栏、20px 内容板、36px 导航行、32px 玻璃图标、34px 搜索胶囊、54px 工具条；登录卡 28px Pane + 环境光；设置内容卡 22px Pane + 玻璃分组。
- **官网**：冷调四团环境光、玻璃导航、按钮、指标带、Bento 功能卡、FAQ 与暗色下载舞台；含 `backdrop-filter` 不支持与降低透明度的不透明回退。
- **验证**：Release 构建 0 警告 0 错误；93/93 单元测试通过；官网四档视口在浅 / 深主题下无溢出；关键文字对比度 ≥ 4.5:1。本轮未生成发布包、未改发布目录、未上传远端。

1.0.8beta8 汇总（已被 beta9 取代）：

- **根因**：旧 `PhotoZoomModel` 用适配态图片左上角加 `PanX / PanY` 表示平移；某轴尚未溢出时边界会把平移归零，但渲染仍用 `base * (1 - scale)` 补偿，图片因此从旧左上角向右下扩张，连续缩放时指针锚点漂移，高倍后视口偏右。
- **新模型**：只保存 `Scale` 与归一化视口中心 `CenterX / CenterY`；指针缩放、拖拽、滚动条和窗口尺寸变化共用同一状态，短轴始终居中，溢出后四边精确可达。
- **渲染**：`ImageViewerWindow` 用 `GetContentOrigin` 统一映射图片原点与视口中心，惯性滑动按内容原点变化判断真实边界。
- **测试**：缩放测试拆到 `PhotoZoomModelTests` 并扩充到 8 项；完整测试 93/93 通过（原 88 项移除 3 项旧缩放测试）。Release 构建 0 警告 0 错误；本轮未生成发布包、未改发布目录、未上传远端。

1.0.8beta7 汇总（已被 beta8 取代）：

- **设计立场与规范**：新增 `docs/DESIGN.md`，记录“安静的玻璃工作台”识别特征、语义色与对比度、字阶、组件、材质边界与验证清单。
- **材质分层**：玻璃收缩到窗口框、侧栏与模态选择器；主窗口内容板、设置内容面板和登录卡片改为不透明纸面。
- **全局可访问性**：统一 2px 键盘焦点环；修正深色弱化文字、次文字、主按钮悬停与危险按钮的对比度；高频按钮移除缩放动效，保留底色按压反馈。
- **原生窗口与对话框**：分享、同步、版本、云文件夹选择、用户详情、相簿选择统一标题与主次操作；确认 / 输入 / 消息对话框显示 17px 标题；补齐 Esc 取消与空选择保护。
- **官网重设计**：不对称首屏、玻璃桌面舞台、Bento 功能网格、暗色下载区与卡片式 FAQ；隐私页和 404 同步更新，新增跳转主内容、降低动效 / 透明度 / 高对比度与强制颜色适配；文案只保留正式版 1.0.7 能力。
- **验证**：Release 构建 0 警告 0 错误；88/88 单元测试通过；官网四档视口在浅 / 深主题下无横向溢出；关键文字组合对比度全部 ≥ 4.5:1。本轮未生成发布包、未改发布目录、未上传远端。

1.0.8beta6 汇总（已被 beta7 取代）：

- **高倍平移可达性修复**：缩放超过视口后显示覆盖式水平 / 垂直滚动条，拖动滑块可直接到达图片最左 / 最右 / 顶部 / 底部；滚动条不改变照片显示区域与缩放计算。
- **拖动惯性**：松开鼠标后按速度自然滑动并衰减，在边界处停止；高倍下查看远端不再需要反复大量拖动。
- **边界与缩放模型**：`PhotoZoomModel` 新增滚动偏移换算与单元测试，验证滚动条 offset=0 时图片左边缘精确贴齐视口，最大 offset 时右边缘贴齐，并验证铺满宽度与带留白两种舞台。
- **参考项目**：PhotoSwipe（PanBounds / 惯性投影）、ImageGlass（覆盖滚动条与 pan 边界）、OpenSeadragon（约束与锚定坐标）、Panzoom（transform/zoom-to-point）。

1.0.8beta5 汇总（已被 beta6 取代）：

- **统一图片灯箱**：新建 `ImageViewerWindow`，照片库和文件管理器不再各自维护查看器；旧的原生图片窗口已删除。
- **新布局**：中性不透明全幅照片舞台，悬浮圆角顶部栏、缩放条和信息面板；两侧有上一张 / 下一张悬浮圆钮，信息面板按需显示。
- **新交互**：鼠标滚轮以指针位置为锚点缩放，拖动并按图像边界约束，双击在适应与 2 倍之间切换，缩放标签显示实际像素百分比，F / 0 适应窗口，I 切换信息，Esc 关闭。
- **加载体验**：先显示已有缩略图（照片库）或本地缓存，加载时显示进度胶囊；失败可原地重试；HEIC / TIFF 回退到 OneDrive 最大缩略图并说明不是原图；像素数据不染色、不模糊。
- **验证**：Release 构建 0 警告 0 错误；测试覆盖缩放数学（带留白与横向铺满两种舞台）与原有照片库、迁移、并发、持久化规则。

1.0.8beta4 汇总（已被 beta5 取代）：

- **OneDrive Photos 风格照片流**：移除缩略图下方的文件名 / 时间说明和大外边框，改为 6px 间距的方形圆角照片块，按月份大标题与数量分组；减少卡片感，让照片本身占据视觉中心。
- **更精致的圆角与工具栏**：图库 / 收藏 / 相簿标签、搜索框和独立的「视图」按钮放入胶囊形工具栏；查看器改为圆角窗口卡片、圆角照片舞台与圆角信息面板。
- **可调视图**：「视图」弹出层集中调整小 / 中 / 大缩略图以及最新优先 / 最早优先排序，当前选择会同步到 `settings.json`。
- **指针锚定缩放**：照片查看器与文件图片预览的滚轮缩放以鼠标指针所在图像点为锚点，补偿图片居中留白与 Avalonia 默认变换原点，并支持拖动边界约束和更顺滑的缩放步进。
- **验证**：Release 构建 0 警告 0 错误；测试全部通过，新增缩放锚定数学测试。

1.0.8beta3 汇总（已被 beta4 取代）：

- **只读 OneDrive 照片库**：侧栏新增「照片」，递归扫描当前账号自己的文件树（不扫本机、回收站、共享给我）；按拍摄时间 → 创建时间 → 修改时间分月展示，界面标注时间来源。
- **图库体验**：图库 / 收藏 / 本机相簿，搜索文件名或文件夹路径，新→旧 / 旧→新，小 / 中 / 大缩略图；虚拟化月份行网格、进入视口才加载缩略图、Ctrl / Shift 多选、批量收藏与加入相簿。
- **可续的增量扫描**：SQLite 本机索引（`%LOCALAPPDATA%\BetterOneDrive\photos\photos.db`），分页扫描并把 nextLink 与队列按页提交；最多 3 路文件夹页并发、缩略图最多 4 路且仅视口加载；可取消、可中断续扫，folder cTag / item eTag 未变跳过，429 按 Retry-After 退避，已删除条目标记失效并可清理；未登录 / 网络失败 / 接口变化 / 确实无照片分别显示。
- **按需照片查看器**：缓存缩略图先显示，原图只在查看时取用；← / → 切换当前筛选列表，Esc 关闭，滚轮 / 按钮缩放、拖动、适应窗口、失败重试；HEIC / TIFF 等本机无法解码时明确回退到 OneDrive 最大缩略图并说明不是原图。
- **照片设置**：设置 → 照片显示上次扫描时间、重新扫描、失效条目清理、缩略图缓存占用与清理、以及二次确认的重建索引；缩略图缓存有容量上限，原图临时文件用后删除。
- **验证与边界**：Release 构建 0 警告 0 错误；Core 测试覆盖图片识别、时间回退、item id 去重、eTag / cTag 未变跳过、失效清理、收藏 / 相簿持久化、取消续扫、受控并发、旧扫描队列迁移与 Retry-After。本轮未 Commit / Push / 上传 Release。

1.0.8beta2 汇总（已被 beta3 取代）：

- **图片预览脱离 WebView2**：新增原生 Avalonia 图片查看器，支持缩放、拖动、适应窗口和方向键切换；读取本地缓存，不再创建 WebView2 控制器。
- **完整图片预加载**：选中图片及前后邻图的后台预取从“首块 4 MiB”升级为“完整图片分块”；实测打开大图、上一张、下一张、再上一张共 4 次预览均未新增网络 Range 请求。
- **会话级 WebView2 profile**：PDF/音频/视频预览 profile 改为本次运行独立目录，避免与旧实例、旧版本或遗留浏览器进程争用；修复 beta1 预览失败的多实例根因。

1.0.8beta1 汇总（已被 beta2 取代）：

- **修复图片/媒体预览不可用**：预览宿主从 Avalonia `NativeControlHost` 子窗口迁移到独立 STA 线程 + 原生 Win32 顶层窗口 + WebView2 控制器；保留持久化预览 profile、图片预取、相邻图片预热和页内换图，补齐媒体加载诊断日志，并修复页内换图后透明度不恢复的问题。
- **验证**：Release 构建 0 警告、0 错误；Core 单元测试全部通过；原生 WebView2 图片冒烟测试实际加载图片并完成页内下一张、上一张切换。

1.0.7 汇总：

- **液态玻璃材质**：全部窗口（主窗口、侧边栏、内容板、登录卡片、设置、文件详情、分享、版本历史、同步文件夹编辑、用户详情、压缩包预览与各类对话框）用同一份抓屏与合成器；逐像素基准哈希 `09268A4D…53B7FB` 有单元测试守着；修正了上游合成器输出时红蓝通道对调的问题，并去掉了标题栏搜索框在悬停/聚焦时的深色底框。
- **图片预览提速与预加载**：profile 持久化、选中即预取图片首块、预览时预热前后邻图、翻页改为页内换图与交叉淡入。
- **WinIslands 灵动岛传输完成通知**（自 1.0.6beta18 起）：上传/下载/文件夹下载/同步完成时推送卡片，卡片停留时长可自由输入（详见 [docs/ISLAND-NOTIFICATIONS.md](docs/ISLAND-NOTIFICATIONS.md)）。

`1.0.6beta18`–`1.0.6beta22` 是这一版的本地迭代记录，正式版 1.0.7 已发布到 GitHub Releases。
