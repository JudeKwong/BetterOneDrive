using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BetterOneDrive.Core.Island;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Glass;
using BetterOneDrive.UI.Services;
using Microsoft.Win32;

namespace BetterOneDrive.Desktop.Services;

internal sealed class SettingsWindow : Window
{
    private readonly IPreviewCacheService _cache;
    private readonly AppSettings _settings;
    private readonly string _appVersion;
    private readonly TextBlock _updateStatus;
    private readonly TextBlock _sizeText;
    private readonly TextBlock _statusText;
    private readonly TextBox _cachePath;
    private readonly TextBox _downloadPath;
    private readonly TextBox _offlinePath;
    private readonly TextBox _proxyUrl;
    private readonly TextBox _updateUrl;
    private readonly CheckBox _preloadEnabled;
    private readonly CheckBox _closeToTray;
    private readonly CheckBox _startWithWindows;
    private readonly CheckBox _notifications;
    private readonly CheckBox _explorerMenu;
    private readonly ComboBox _preloadCount;
    private readonly ComboBox _theme;
    private readonly CheckBox _liquidGlass;
    private readonly ComboBox _viewMode;
    private readonly ComboBox _conflictBehavior;
    private readonly ComboBox _concurrency;
    private readonly ComboBox _retryCount;
    private readonly ComboBox _bandwidth;
    private readonly CheckBox _islandEnabled;
    private readonly TextBox _islandPort;
    private readonly TextBox _islandToken;
    private readonly TextBox _islandDuration;
    private readonly CheckBox _islandFolderButton;
    private readonly TextBlock _islandStatus;
    private readonly CheckBox _pauseOnMetered;
    private readonly CheckBox _syncOnlyOnWifi;
    private readonly CheckBox _syncOnlyWhenIdle;
    private readonly CheckBox _taskbarProgress;
    private readonly CheckBox _trayProgress;
    private readonly ComboBox _syncHistoryKeep;
    private readonly ComboBox _syncBackupKeep;
    private readonly ComboBox _syncBackupMaxMB;
    private readonly CheckBox _globalHotkeys;
    private readonly TextBox _screenshotHotkey;
    private readonly TextBox _clipboardHotkey;
    private readonly TextBox _screenshotFolder;
    private readonly CheckBox _screenshotCopyLink;
    private readonly ComboBox _screenshotScope;
    private readonly Grid _appearancePanel;
    private readonly Grid _generalPanel;
    private readonly Grid _transferPanel;
    private readonly Grid _notificationsPanel;
    private readonly Grid _cachePanel;
    private readonly Grid _photosPanel;
    private readonly Grid _networkPanel;
    private readonly Grid _aboutPanel;
    private readonly TextBlock _titleBarTitle;
    private static readonly string[] PaneTitles =
        ["外观", "通用", "传输", "通知", "照片", "缓存与离线", "网络与更新", "关于"];
    private readonly IPhotoSettingsService? _photos;
    private readonly TextBlock _photoLastScanText;
    private readonly TextBlock _photoIndexText;
    private readonly TextBlock _photoCacheText;
    private readonly TextBlock _photoStatusText;
    private readonly Button _photoRescanButton;
    private readonly Button _photoClearCacheButton;
    private readonly Button _photoRebuildButton;
    private readonly Button _photoCleanupButton;
    private bool _rebuildIndexArmed;
    private readonly Func<Task> _onChanged;
    private bool _initializing = true;
    private readonly SemaphoreSlim _applyGate = new(1, 1);

    public SettingsWindow(
        IPreviewCacheService cache,
        AppSettings settings,
        string appVersion,
        Func<Task> onChanged,
        IPhotoSettingsService? photos = null)
    {
        GlassWindows.Enable(this, 8);
        _cache = cache;
        _settings = settings;
        _appVersion = appVersion;
        _onChanged = onChanged;
        _photos = photos;
        Title = "BetterOneDrive — 设置";
        Width = 940;
        Height = 690;
        MinWidth = 800;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = false;
        Background = UiTheme.Backdrop;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = 48;

        _theme = new ComboBox
        {
            ItemsSource = new[] { "跟随系统", "浅色", "深色" },
            SelectedIndex = settings.Theme?.ToLowerInvariant() switch
            {
                "light" => 1,
                "dark" => 2,
                _ => 0
            },
            Width = 160
        };
        _viewMode = new ComboBox { ItemsSource = new[] { "列表", "缩略图网格" }, SelectedIndex = string.Equals(settings.ViewMode, "grid", StringComparison.OrdinalIgnoreCase) ? 1 : 0, Width = 160 };
        _preloadEnabled = new CheckBox { IsChecked = settings.DirectoryPreloadEnabled };
        _preloadCount = new ComboBox { ItemsSource = new[] { 12, 24, 48, 64, 96, 128 }, SelectedItem = NormalizePreload(settings.PreloadFolderCount), Width = 140 };
        // 选项显示“实际生效状态”，不把无法启用的平台误显示为已开启。
        _liquidGlass = new CheckBox { IsChecked = GlassRuntime.Enabled, IsEnabled = GlassRuntime.IsSupported };
        _closeToTray = new CheckBox { IsChecked = settings.CloseToTray };
        _startWithWindows = new CheckBox { IsChecked = settings.StartWithWindows };
        _notifications = new CheckBox { IsChecked = settings.ShowTransferNotifications };
        _explorerMenu = new CheckBox { IsChecked = settings.ExplorerContextMenu };
        _pauseOnMetered = new CheckBox { IsChecked = settings.PauseTransfersOnMetered };
        _syncOnlyOnWifi = new CheckBox { IsChecked = settings.SyncOnlyOnWifi };
        _syncOnlyWhenIdle = new CheckBox { IsChecked = settings.SyncOnlyWhenIdle };
        _taskbarProgress = new CheckBox { IsChecked = settings.TaskbarProgressEnabled };
        _trayProgress = new CheckBox { IsChecked = settings.TrayProgressEnabled };
        _syncHistoryKeep = new ComboBox { ItemsSource = new[] { 20, 50, 100, 200 }, SelectedItem = NormalizeChoice(settings.SyncHistoryKeepRuns, [20, 50, 100, 200], 50), Width = 120 };
        _syncBackupKeep = new ComboBox { ItemsSource = new[] { 3, 5, 10, 20 }, SelectedItem = NormalizeChoice(settings.SyncBackupKeepRuns, [3, 5, 10, 20], 5), Width = 120 };
        _syncBackupMaxMB = new ComboBox { ItemsSource = new[] { 100, 250, 500, 1000, 2000 }, SelectedItem = NormalizeChoice(settings.SyncBackupMaxMB, [100, 250, 500, 1000, 2000], 500), Width = 140 };
        _globalHotkeys = new CheckBox { IsChecked = settings.GlobalHotkeysEnabled };
        _screenshotHotkey = new TextBox { Text = settings.ScreenshotHotkey, Watermark = "例如 Ctrl+Alt+S", Width = 180 };
        _clipboardHotkey = new TextBox { Text = settings.ClipboardUploadHotkey, Watermark = "例如 Ctrl+Alt+V", Width = 180 };
        _screenshotFolder = new TextBox { Text = settings.ScreenshotUploadFolder, Watermark = "截图" };
        _screenshotCopyLink = new CheckBox { IsChecked = settings.ScreenshotCopyShareLink };
        _screenshotScope = new ComboBox
        {
            ItemsSource = new[] { "任何拥有链接的人", "仅组织内成员" },
            SelectedIndex = string.Equals(settings.ScreenshotShareScope, "organization", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            Width = 180
        };
        _appearancePanel = BuildPanel("外观", new Control[]
        {
            Section("界面", 0),
            GroupRows(
                Row("外观", _theme, "“跟随系统”会随 Windows 的浅色或深色模式切换"),
                Row("文件列表布局", _viewMode)),
            Section("材质"),
            GroupRows(
                ToggleRow("液态玻璃材质", _liquidGlass,
                    GlassRuntime.IsSupported
                        ? "实时折射窗口背后的桌面。开启期间窗口会被排除出屏幕捕获，截图和录屏里看不到它"
                        : "需要 Windows 10 2004 或更高版本")),
            Note("关闭后窗口立即回到冷调环境渐变，并重新出现在截图和录屏中；设置会自动保存。")
        });

        _generalPanel = BuildPanel("通用", new Control[]
        {
            Section("窗口与启动", 0),
            GroupRows(
                ToggleRow("关闭主窗口时最小化到系统托盘", _closeToTray),
                ToggleRow("登录 Windows 后自动启动 BetterOneDrive", _startWithWindows)),
            Section("系统集成"),
            GroupRows(
                ToggleRow("资源管理器右键菜单显示“上传到 BetterOneDrive”", _explorerMenu)),
            Section("性能"),
            GroupRows(
                ToggleRow("启用目录后台预加载", _preloadEnabled, "使用 8 路并发预热两层子文件夹"),
                Row("预加载子文件夹数量", _preloadCount)),
            Note("数量越大目录切换越快，但会增加网络请求和内存占用。"),
            Section("同步历史与回滚备份"),
            GroupRows(
                Row("每个文件夹保留的历史记录条数", _syncHistoryKeep),
                Row("保留最近多少次同步的本地回滚备份", _syncBackupKeep),
                Row("回滚备份总容量上限 (MiB)", _syncBackupMaxMB)),
            Note("同步日志与回滚备份只保存在本机应用数据目录，不会上传。回滚时：新上传的远端文件移入回收站，被覆盖的远端文件用 OneDrive 版本历史恢复，新下载的本地文件被删除，被覆盖的本地文件从备份恢复。"),
            Section("快捷入口与截图"),
            GroupRows(
                ToggleRow("启用全局快捷键", _globalHotkeys, "在任意应用前台时也能触发截图 / 剪贴板图片上传"),
                Row("截图并上传的快捷键", _screenshotHotkey),
                Row("上传剪贴板图片的快捷键", _clipboardHotkey),
                StackedRow("截图上传到 OneDrive 的文件夹", _screenshotFolder),
                ToggleRow("上传后自动复制分享链接", _screenshotCopyLink),
                Row("分享链接范围", _screenshotScope)),
            Note("快捷键格式如 Ctrl+Alt+S、Ctrl+Shift+V；留空或不合法时不会注册。截图上传的目标文件夹相对网盘根目录，不存在时会自动创建。")
        });

        _downloadPath = new TextBox { Text = settings.DefaultDownloadDirectory, Watermark = "留空时每次询问下载位置", IsReadOnly = true };
        var chooseDownload = new Button { Content = "选择目录", Margin = new Thickness(0, 8, 8, 0) };
        chooseDownload.Click += async (_, _) => await ChooseDirectoryIntoAsync(_downloadPath, "选择默认下载目录");
        var resetDownload = new Button { Content = "每次询问", Margin = new Thickness(0, 8, 0, 0) };
        resetDownload.Click += (_, _) => _downloadPath.Text = string.Empty;
        _conflictBehavior = new ComboBox
        {
            ItemsSource = new[] { "覆盖", "跳过", "自动重命名", "每次询问" },
            SelectedIndex = settings.ConflictBehavior?.ToLowerInvariant() switch
            {
                "overwrite" => 0,
                "skip" => 1,
                "rename" => 2,
                _ => 3
            },
            Width = 160
        };
        _concurrency = new ComboBox { ItemsSource = new[] { 1, 2, 3, 4, 6, 8 }, SelectedItem = NormalizeChoice(settings.ConcurrentTransferCount, [1, 2, 3, 4, 6, 8], 2), Width = 120 };
        _retryCount = new ComboBox { ItemsSource = new[] { 0, 1, 2, 3, 5 }, SelectedItem = NormalizeChoice(settings.AutoRetryCount, [0, 1, 2, 3, 5], 2), Width = 120 };
        _bandwidth = new ComboBox
        {
            ItemsSource = new[] { "不限速", "512 KB/s", "1 MB/s", "2 MB/s", "5 MB/s", "10 MB/s", "20 MB/s" },
            SelectedIndex = settings.BandwidthLimitKBps switch
            {
                <= 0 => 0,
                <= 512 => 1,
                <= 1024 => 2,
                <= 2048 => 3,
                <= 5120 => 4,
                <= 10240 => 5,
                _ => 6
            },
            Width = 160
        };
        _islandEnabled = new CheckBox { IsChecked = settings.IslandNotificationsEnabled };
        _islandPort = new TextBox
        {
            Text = settings.IslandApiPort.ToString(CultureInfo.InvariantCulture),
            Width = 120,
            Watermark = IslandDefaults.Port.ToString(CultureInfo.InvariantCulture)
        };
        _islandToken = new TextBox
        {
            Text = settings.IslandApiToken,
            Watermark = "留空表示 WinIslands 未设置 Token",
            PasswordChar = '●'
        };
        _islandDuration = new TextBox
        {
            Text = settings.IslandDurationSeconds.ToString(CultureInfo.InvariantCulture),
            Width = 120,
            Watermark = "8",
            TextAlignment = TextAlignment.Right
        };
        _islandFolderButton = new CheckBox { IsChecked = settings.IslandOpenFolderButton };
        _islandStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            Foreground = UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap
        };
        var testIsland = new Button
        {
            Content = "发送测试卡片",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        testIsland.Click += async (_, _) => await TestIslandAsync();

        _notificationsPanel = BuildPanel("通知", new Control[]
        {
            Section("应用内通知", 0),
            GroupRows(
                ToggleRow("显示传输和同步完成通知", _notifications,
                    "上传、下载或同步结束时在应用内提醒；WinIslands 可用时优先显示灵动岛卡片")),
            Section("进度显示"),
            GroupRows(
                ToggleRow("在任务栏按钮上显示传输进度", _taskbarProgress, "Windows 任务栏按钮显示总体传输百分比（失败或暂停时显示对应状态）"),
                ToggleRow("在托盘图标提示中显示传输进度", _trayProgress, "鼠标悬停在系统托盘图标上时显示当前传输进度")),
            Section("WinIslands 灵动岛"),
            GroupRows(
                ToggleRow("传输完成后在灵动岛弹出卡片", _islandEnabled),
                Row("上岛 API 端口", _islandPort),
                StackedRow("访问 Token", _islandToken),
                Row("卡片显示时长（秒）", _islandDuration),
                ToggleRow("下载完成卡片提供“打开文件夹”按钮", _islandFolderButton)),
            ActionRow(testIsland, _islandStatus),
            Note("需要 WinIslands 正在运行，并在它的“设置 → 上岛 API”里勾选启用、端口一致；设置了 Token 时请填写同一个 Token。"
                 + "开启后，上传完成、下载完成和同步完成会用灵动岛卡片提醒；WinIslands 未运行时自动回退为应用内通知。"),
            Note("卡片显示时长可直接输入 1–3600 秒（留空或越界会回到默认值 / 边界值）。"
                 + "注意当前 WinIslands 会把通知停留时间限制在 2–30 秒：输入 1 秒按 2 秒显示，超过 30 秒按 30 秒显示。")
        });

        _transferPanel = BuildPanel("传输", new Control[]
        {
            Section("下载位置", 0),
            GroupRows(StackedRow("默认下载目录", _downloadPath,
                new StackPanel { Orientation = Orientation.Horizontal, Children = { chooseDownload, resetDownload } })),
            Section("传输行为"),
            GroupRows(
                Row("同名文件处理", _conflictBehavior),
                Row("同时传输数量", _concurrency),
                Row("失败自动重试次数", _retryCount),
                Row("总带宽限制", _bandwidth)),
            Note("限速同时应用于上传和下载。自动重试只处理网络错误和临时服务错误，不会重新处理用户取消。大文件支持断点续传与哈希校验，中断后下次重试或重启应用会从已传输的位置继续。"),
            Section("网络条件感知"),
            GroupRows(
                ToggleRow("按流量计费时暂停传输", _pauseOnMetered, "检测到计量网络、漫游或超出流量上限时自动暂停，回到不计量网络后继续"),
                ToggleRow("仅 Wi-Fi 网络同步", _syncOnlyOnWifi, "有线和移动网络下跳过同步"),
                ToggleRow("仅在空闲时同步", _syncOnlyWhenIdle, "最近 3 分钟没有键鼠输入时才执行同步"))
        });

        _cachePath = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(settings.PreviewCacheDirectory) ? cache.DefaultRootDirectory : settings.PreviewCacheDirectory,
            IsReadOnly = true
        };
        _sizeText = new TextBlock { Text = "正在统计缓存…", FontSize = 12, Foreground = UiTheme.SecondaryText };
        _statusText = new TextBlock { Text = string.Empty, FontSize = 11, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 8, 0, 0) };
        _offlinePath = new TextBox
        {
            Text = settings.OfflineDirectory,
            Watermark = "预留给“用本地应用打开”和离线文件",
            IsReadOnly = true
        };

        var choose = new Button { Content = "选择缓存目录", Margin = new Thickness(0, 8, 8, 0) };
        choose.Click += async (_, _) => await ChooseDirectoryIntoAsync(_cachePath, "选择预览缓存目录");
        var reset = new Button { Content = "恢复默认", Margin = new Thickness(0, 8, 8, 0) };
        reset.Click += (_, _) => _cachePath.Text = cache.DefaultRootDirectory;
        var open = new Button { Content = "打开目录", Margin = new Thickness(0, 8, 0, 0) };
        open.Click += (_, _) => OpenDirectory();
        var clear = new Button { Content = "清理预览缓存" };
        clear.Click += async (_, _) => await ClearCacheAsync();
        var chooseOffline = new Button { Content = "选择离线目录", Margin = new Thickness(0, 8, 0, 0) };
        chooseOffline.Click += async (_, _) => await ChooseDirectoryIntoAsync(_offlinePath, "选择离线文件目录");
        var cacheButtons = new StackPanel { Orientation = Orientation.Horizontal, Children = { choose, reset, open } };
        _cachePanel = BuildPanel("缓存与离线", new Control[]
        {
            Section("预览缓存", 0),
            GroupRows(
                StackedRow("预览缓存目录", _cachePath, cacheButtons),
                ValueRow("已用缓存", _sizeText, clear)),
            Note("缓存目录修改后将在下次启动生效。清理缓存不会删除 OneDrive 中的任何文件。"),
            _statusText,
            Section("离线文件"),
            GroupRows(StackedRow("离线 / 本地打开目录", _offlinePath, chooseOffline)),
            Note("“用本地应用打开”会把文件下载到此目录。离线文件固定功能会使用同一目录。")
        });

        _photoLastScanText = new TextBlock
        {
            Text = "正在读取…",
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            TextWrapping = TextWrapping.Wrap
        };
        _photoIndexText = new TextBlock
        {
            Text = "—",
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            TextWrapping = TextWrapping.Wrap
        };
        _photoCacheText = new TextBlock
        {
            Text = "正在统计…",
            FontSize = 12,
            Foreground = UiTheme.SecondaryText,
            TextWrapping = TextWrapping.Wrap
        };
        _photoStatusText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11.5,
            Foreground = UiTheme.AccentText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 12, 0, 0)
        };
        _photoRescanButton = new Button
        {
            Content = "重新扫描",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        _photoClearCacheButton = new Button
        {
            Content = "清理缩略图缓存"
        };
        _photoRebuildButton = new Button
        {
            Content = "重建索引",
            HorizontalAlignment = HorizontalAlignment.Left,
            Classes = { "dangerGhost" }
        };
        _photoCleanupButton = new Button
        {
            Content = "清理失效条目",
            IsEnabled = false
        };
        _photoRescanButton.Click += async (_, _) =>
        {
            DisarmRebuildIndex();
            await RunPhotoOperationAsync(
                "正在增量扫描 OneDrive 照片…",
                token => _photos!.RescanAsync(token));
        };
        _photoClearCacheButton.Click += async (_, _) =>
            await RunPhotoOperationAsync(
                "正在清理照片缩略图缓存…",
                token => _photos!.ClearThumbnailCacheAsync(token));
        _photoCleanupButton.Click += async (_, _) =>
        {
            DisarmRebuildIndex();
            await RunPhotoOperationAsync(
                "正在清理失效照片条目…",
                token => _photos!.CleanupInvalidAsync(token));
        };
        _photoRebuildButton.Click += async (_, _) => await OnRebuildPhotoIndexClickAsync();
        _photosPanel = BuildPanel("照片", new Control[]
        {
            Section("OneDrive 照片索引", 0),
            GroupRows(
                ValueRow("上次完成扫描", _photoLastScanText),
                ValueRow("本机索引", _photoIndexText, _photoCleanupButton),
                ActionRow(_photoRescanButton)),
            Note("重新扫描为增量扫描：按当前账号文件树的 folder cTag / item eTag 跳过未变化的部分；只读取当前 OneDrive 文件树，不扫描本机、回收站或共享项。"),
            ActionRow(_photoRebuildButton),
            Note("重建索引会清空照片索引并重新扫描整个 OneDrive 文件树，可能需要较长时间；收藏与相簿会保留。再次点击“确认重建索引”后才会开始。"),
            Section("缩略图缓存"),
            GroupRows(ValueRow("缩略图缓存占用", _photoCacheText, _photoClearCacheButton)),
            Note("缩略图缓存有容量上限，只保存按需加载的缩略图。原始照片仅在查看时临时下载，解码后立即删除，不永久保存。清理缓存不会删除索引、收藏或相簿。"),
            _photoStatusText
        });

        _proxyUrl = new TextBox
        {
            Text = settings.ProxyUrl,
            Watermark = "例如 http://127.0.0.1:7890；留空使用系统代理"
        };
        _updateUrl = new TextBox
        {
            Text = settings.UpdateManifestUrl,
            Watermark = "例如 https://example.com/betteronedrive-update.json"
        };
        _updateStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11,
            Foreground = UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap
        };
        var checkUpdate = new Button
        {
            Content = "立即检查更新",
            HorizontalAlignment = HorizontalAlignment.Left
        };
        checkUpdate.Click += async (_, _) => await CheckUpdatesAsync();
        _networkPanel = BuildPanel("网络与更新", new Control[]
        {
            Section("代理", 0),
            GroupRows(StackedRow("代理服务器", _proxyUrl)),
            Note("代理设置在下次启动生效。只支持 HTTP / HTTPS 代理，不会修改系统代理设置。"),
            Section("更新"),
            GroupRows(
                StackedRow("更新清单地址", _updateUrl),
                ActionRow(checkUpdate, _updateStatus)),
            Note("清单 JSON 格式：{ \"version\": \"1.0.1beta1\", \"downloadUrl\": \"https://...\", \"notes\": \"更新说明\" }。")
        });
        var openLogs = new Button { Content = "打开日志目录", HorizontalAlignment = HorizontalAlignment.Left };
        openLogs.Click += (_, _) =>
        {
            var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterOneDrive", "logs");
            Directory.CreateDirectory(logs);
            Process.Start(new ProcessStartInfo(logs) { UseShellExecute = true });
        };
        _aboutPanel = BuildPanel("关于", new Control[]
        {
            Section("应用", 0),
            GroupRows(
                Row("名称", ValueText("BetterOneDrive")),
                Row("版本", ValueText(_appVersion)),
                Row("登录方式", ValueText("浏览器 Cookie 登录 · 原生 OneDrive 文件管理"))),
            Section("缓存位置"),
            GroupRows(
                StackedRow("默认缓存目录", ValueText(cache.DefaultRootDirectory, wrap: true)),
                ActionRow(openLogs)),
            Note("BetterOneDrive 是第三方客户端，不隶属于 Microsoft。")
        });

        var menu = new ListBox
        {
            ItemsSource = new[]
            {
                new SettingsSection("外观", IconoirIcons.Palette, Gradient("#5A78F0", "#4D4FE0")),
                new SettingsSection("通用", IconoirIcons.Settings, Gradient("#748299", "#48566B")),
                new SettingsSection("传输", IconoirIcons.Swap, Gradient("#C96A00", "#B45309")),
                new SettingsSection("通知", IconoirIcons.Bell, Gradient("#E23D57", "#BE2440")),
                new SettingsSection("照片", IconoirIcons.Image, Gradient("#22A559", "#167A3F")),
                new SettingsSection("缓存与离线", IconoirIcons.Archive, Gradient("#A65EE8", "#7B3FC4")),
                new SettingsSection("网络与更新", IconoirIcons.Wifi, Gradient("#118DA8", "#0A6ECF")),
                new SettingsSection("关于", IconoirIcons.Info, Gradient("#7A8595", "#5C6472"))
            },
            SelectedIndex = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(6, 10, 4, 8),
            Padding = new Thickness(4)
        };
        menu.Classes.Add("settingsNav");
        menu.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SettingsSection>((item, _) =>
        {
            var badge = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(9),
                Background = item.Accent,
                VerticalAlignment = VerticalAlignment.Center,
                BoxShadow = BoxShadows.Parse("inset 0 1 0 0 #59FFFFFF, inset 0 -1 0 0 #1F000000, 0 4 10 0 #260A1224"),
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Data = item.Icon,
                    Stroke = Brushes.White,
                    StrokeThickness = 1.8,
                    Width = 15,
                    Height = 15,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            var label = new TextBlock
            {
                Text = item.Title,
                FontSize = 13,
                FontWeight = FontWeight.Medium,
                Foreground = UiTheme.Text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 0, 0)
            };
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Margin = new Thickness(2, 1),
                Children = { badge }
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);
            return row;
        }, true);

        var sidebar = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto")
        };
        sidebar.Children.Add(menu);
        var footer = new StackPanel
        {
            Margin = new Thickness(14, 0, 14, 14),
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = "BetterOneDrive " + appVersion, FontSize = 10.5, Foreground = UiTheme.Muted },
                new TextBlock { Text = "第三方客户端 · 不隶属于 Microsoft", FontSize = 10, Foreground = UiTheme.Muted }
            }
        };
        Grid.SetRow(footer, 1);
        sidebar.Children.Add(footer);

        var content = new Grid { Margin = new Thickness(6, 12, 12, 12) };
        content.Children.Add(_appearancePanel);
        content.Children.Add(_generalPanel);
        content.Children.Add(_transferPanel);
        content.Children.Add(_notificationsPanel);
        content.Children.Add(_photosPanel);
        content.Children.Add(_cachePanel);
        content.Children.Add(_networkPanel);
        content.Children.Add(_aboutPanel);
        menu.SelectionChanged += (_, _) => ShowPanel(menu.SelectedIndex);

        var main = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("224,*"),
            RowDefinitions = new RowDefinitions("*"),
            Background = Brushes.Transparent,
            Margin = new Thickness(10, 0, 10, 10)
        };

        // 侧边栏也是一块浮在窗口玻璃上的玻璃片，和主窗口的侧栏同一种做法。
        var sidebarPane = new Panel
        {
            Children =
            {
                new LiquidGlassLayer { Preset = GlassPreset.Pane, CornerRadius = 20 },
                new Border
                {
                    Background = UiTheme.GlassPaneSoft,
                    BorderBrush = UiTheme.GlassBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(20),
                    ClipToBounds = true,
                    BoxShadow = BoxShadows.Parse("inset 0 1 0 0 #40FFFFFF, 0 18 44 0 #24081224"),
                    Child = sidebar
                }
            }
        };
        main.Children.Add(sidebarPane);
        content.Margin = new Thickness(10, 12, 10, 12);
        Grid.SetColumn(content, 1);
        main.Children.Add(content);
        var closeButton = new Button
        {
            Width = 46,
            Height = 32,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 1 1 L 9 9 M 9 1 L 1 9"),
                Width = 10,
                Height = 10,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.4
            }
        };
        closeButton.Classes.Add("caption");
        closeButton.Classes.Add("close");
        AutomationProperties.SetName(closeButton, "关闭设置");
        closeButton.Click += (_, _) => Close();

        var titleGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(18, 0, 8, 0)
        };
        _titleBarTitle = new TextBlock
        {
            Text = "设置 · 外观",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleGrid.Children.Add(_titleBarTitle);
        Grid.SetColumn(closeButton, 1);
        titleGrid.Children.Add(closeButton);

        var titleBar = new Border
        {
            Height = 48,
            Background = Brushes.Transparent,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = titleGrid
        };
        titleBar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };

        var shell = new Grid { RowDefinitions = new RowDefinitions("48,*") };
        shell.Children.Add(titleBar);
        Grid.SetRow(main, 1);
        shell.Children.Add(main);

        Content = new Border
        {
            // 底色让给玻璃层：这一层必须透明，否则会把背后的材质整块盖住。
            Background = Brushes.Transparent,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = shell
        };
        ShowPanel(0);
        WireImmediateApply();
        _initializing = false;
        Opened += (_, _) => NativeWindowChrome.Apply(this);
        Opened += async (_, _) =>
        {
            await RefreshCacheInfoAsync();
            await RefreshPhotoInfoAsync();
        };
    }

    private static Grid BuildPanel(string title, IReadOnlyList<Control> children)
    {
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            Margin = new Thickness(2, 0, 0, 14)
        });
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        var card = new Border
        {
            // 高染色玻璃卡：保留真实的边沿折射，正文仍落在足够厚的膜上。
            Background = UiTheme.GlassPane,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(22),
            Padding = new Thickness(28, 26),
            BoxShadow = BoxShadows.Parse("inset 0 1 0 0 #33FFFFFF, 0 16 40 0 #24081224"),
            Child = new ScrollViewer { Content = panel }
        };
        var pane = new LiquidGlassLayer { Preset = GlassPreset.Pane, CornerRadius = 22 };
        return new Grid { Children = { new Panel { Children = { pane, card } } } };
    }

    // A group of rows on the lighter inset fill, the way macOS groups settings.
    private static Control GroupRows(params Control[] rows)
    {
        var stack = new StackPanel();
        for (var index = 0; index < rows.Length; index++)
        {
            if (index > 0)
            {
                stack.Children.Add(new Border
                {
                    Height = 1,
                    Background = UiTheme.Border,
                    Margin = new Thickness(14, 0, 14, 0)
                });
            }

            stack.Children.Add(rows[index]);
        }

        return new Border
        {
            Background = UiTheme.GlassInset,
            CornerRadius = new CornerRadius(14),
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = stack
        };
    }

    private static TextBlock Section(string text, double topMargin = 16) => new()
    {
        Text = text,
        FontSize = 11,
        FontWeight = FontWeight.SemiBold,
        Foreground = UiTheme.Muted,
        Margin = new Thickness(4, topMargin, 0, 6)
    };

    private static Control Row(string label, Control control, string? detail = null)
    {
        var text = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = label, FontSize = 13, Foreground = UiTheme.Text } }
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            text.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Foreground = UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap
            });
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        control.Margin = new Thickness(16, 0, 0, 0);
        AutomationProperties.SetName(control, label);
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return new Border { Padding = new Thickness(14, 10), Child = grid };
    }

    private static Control ToggleRow(string label, CheckBox box, string? detail = null)
    {
        var text = new StackPanel
        {
            Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { new TextBlock { Text = label, FontSize = 13, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap } }
        };
        if (!string.IsNullOrWhiteSpace(detail))
        {
            text.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Foreground = UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap
            });
        }

        box.Content = null;
        box.Width = 38;
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(16, 0, 0, 0);
        AutomationProperties.SetName(box, label);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(text);
        Grid.SetColumn(box, 1);
        grid.Children.Add(box);
        return new Border { Padding = new Thickness(14, 9), Child = grid };
    }

    private static Control StackedRow(string label, Control control, Control? actions = null, string? detail = null)
    {
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = UiTheme.Muted });
        control.Margin = new Thickness(0);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(control, label);
        stack.Children.Add(control);
        if (actions is not null)
        {
            stack.Children.Add(actions);
        }

        if (!string.IsNullOrWhiteSpace(detail))
        {
            stack.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11,
                Foreground = UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap
            });
        }

        return new Border { Padding = new Thickness(14, 12), Child = stack };
    }

    private static Control ValueRow(string label, Control value, Control? action = null)
    {
        var stack = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = label, FontSize = 13, Foreground = UiTheme.Text },
                value
            }
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(stack);
        if (action is not null)
        {
            action.VerticalAlignment = VerticalAlignment.Center;
            action.Margin = new Thickness(16, 0, 0, 0);
            Grid.SetColumn(action, 1);
            grid.Children.Add(action);
        }

        return new Border { Padding = new Thickness(14, 10), Child = grid };
    }

    private static Control ActionRow(Control action, Control? detail = null)
    {
        var stack = new StackPanel
        {
            Spacing = 9,
            Children = { action }
        };
        if (detail is not null)
        {
            detail.Margin = new Thickness(0, 2, 0, 0);
            stack.Children.Add(detail);
        }

        return new Border { Padding = new Thickness(14, 12), Child = stack };
    }

    private static TextBlock ValueText(string text, bool wrap = false) => new()
    {
        Text = text,
        FontSize = 12,
        Foreground = UiTheme.SecondaryText,
        TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
        TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        FontSize = 11,
        Foreground = UiTheme.Muted,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(4, 10, 0, 0),
        LineHeight = 17
    };

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private static IBrush Gradient(string start, string end)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative)
        };
        brush.GradientStops.Add(new GradientStop(Color.Parse(start), 0));
        brush.GradientStops.Add(new GradientStop(Color.Parse(end), 1));
        return brush;
    }

    private void WireImmediateApply()
    {
        _theme.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _viewMode.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _preloadCount.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _conflictBehavior.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _concurrency.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _retryCount.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _bandwidth.SelectionChanged += (_, _) => _ = ApplyChangesAsync();

        _preloadEnabled.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _liquidGlass.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _closeToTray.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _startWithWindows.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _notifications.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _explorerMenu.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();

        _cachePath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _downloadPath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _offlinePath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _proxyUrl.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _updateUrl.LostFocus += (_, _) => _ = ApplyChangesAsync();

        _islandEnabled.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _islandFolderButton.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _islandDuration.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _islandPort.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _islandToken.LostFocus += (_, _) => _ = ApplyChangesAsync();

        _pauseOnMetered.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _syncOnlyOnWifi.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _syncOnlyWhenIdle.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _taskbarProgress.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _trayProgress.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _syncHistoryKeep.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _syncBackupKeep.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _syncBackupMaxMB.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
        _globalHotkeys.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _screenshotHotkey.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _clipboardHotkey.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _screenshotFolder.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _screenshotCopyLink.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _screenshotScope.SelectionChanged += (_, _) => _ = ApplyChangesAsync();
    }

    private async Task ApplyChangesAsync()
    {
        if (_initializing)
        {
            return;
        }

        await _applyGate.WaitAsync();
        try
        {

            var cachePath = string.IsNullOrWhiteSpace(_cachePath.Text)
                            || string.Equals(_cachePath.Text, _cache.DefaultRootDirectory, StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : _cachePath.Text!.Trim();
            _settings.Theme = _theme.SelectedIndex switch
            {
                1 => "Light",
                2 => "Dark",
                _ => "System"
            };
            _settings.ViewMode = _viewMode.SelectedIndex == 1 ? "grid" : "list";
            // 不支持的宿主不能把复选框的禁用状态写回成用户偏好；受支持时保留用户选择并立即生效。
            _settings.LiquidGlass = GlassRuntime.IsSupported && _liquidGlass.IsChecked == true;
            GlassRuntime.Enabled = _settings.LiquidGlass;
            _settings.DirectoryPreloadEnabled = _preloadEnabled.IsChecked == true;
            _settings.PreloadFolderCount = NormalizePreload(_preloadCount.SelectedItem);
            _settings.DefaultDownloadDirectory = _downloadPath.Text?.Trim() ?? string.Empty;
            _settings.ConflictBehavior = _conflictBehavior.SelectedIndex switch
            {
                0 => "overwrite",
                1 => "skip",
                2 => "rename",
                _ => "ask"
            };
            _settings.ConcurrentTransferCount = _concurrency.SelectedItem is int concurrent ? concurrent : 2;
            _settings.AutoRetryCount = _retryCount.SelectedItem is int retries ? retries : 2;
            _settings.BandwidthLimitKBps = _bandwidth.SelectedIndex switch
            {
                1 => 512,
                2 => 1024,
                3 => 2048,
                4 => 5120,
                5 => 10240,
                6 => 20480,
                _ => 0
            };
            _settings.CloseToTray = _closeToTray.IsChecked == true;
            _settings.StartWithWindows = _startWithWindows.IsChecked == true;
            _settings.ExplorerContextMenu = _explorerMenu.IsChecked == true;
            _settings.ShowTransferNotifications = _notifications.IsChecked == true;
            _settings.IslandNotificationsEnabled = _islandEnabled.IsChecked == true;
            var islandPort = ParseIslandPort(_islandPort.Text);
            _settings.IslandApiPort = islandPort;
            var portText = islandPort.ToString(CultureInfo.InvariantCulture);
            if (!string.Equals(_islandPort.Text?.Trim(), portText, StringComparison.Ordinal))
            {
                // Show what is actually used when the typed port was invalid.
                _islandPort.Text = portText;
            }

            _settings.IslandApiToken = _islandToken.Text?.Trim() ?? string.Empty;
            var islandDuration = ParseIslandDuration(_islandDuration.Text);
            _settings.IslandDurationSeconds = islandDuration;
            var durationText = islandDuration.ToString(CultureInfo.InvariantCulture);
            if (!string.Equals(_islandDuration.Text?.Trim(), durationText, StringComparison.Ordinal))
            {
                // Show what is actually used when the typed number was invalid or out of range.
                _islandDuration.Text = durationText;
            }

            _settings.IslandOpenFolderButton = _islandFolderButton.IsChecked == true;
            _settings.PreviewCacheDirectory = cachePath;
            _settings.OfflineDirectory = _offlinePath.Text?.Trim() ?? string.Empty;
            _settings.ProxyUrl = _proxyUrl.Text?.Trim() ?? string.Empty;
            _settings.UpdateManifestUrl = _updateUrl.Text?.Trim() ?? string.Empty;
            _settings.PauseTransfersOnMetered = _pauseOnMetered.IsChecked == true;
            _settings.SyncOnlyOnWifi = _syncOnlyOnWifi.IsChecked == true;
            _settings.SyncOnlyWhenIdle = _syncOnlyWhenIdle.IsChecked == true;
            _settings.TaskbarProgressEnabled = _taskbarProgress.IsChecked == true;
            _settings.TrayProgressEnabled = _trayProgress.IsChecked == true;
            _settings.SyncHistoryKeepRuns = _syncHistoryKeep.SelectedItem is int historyKeep ? historyKeep : 50;
            _settings.SyncBackupKeepRuns = _syncBackupKeep.SelectedItem is int backupKeep ? backupKeep : 5;
            _settings.SyncBackupMaxMB = _syncBackupMaxMB.SelectedItem is int backupMb ? backupMb : 500;
            _settings.GlobalHotkeysEnabled = _globalHotkeys.IsChecked == true;
            var screenshotHotkey = _screenshotHotkey.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(screenshotHotkey))
            {
                _settings.ScreenshotHotkey = string.Empty;
            }
            else if (HotkeyParser.TryParse(screenshotHotkey, out _))
            {
                _settings.ScreenshotHotkey = screenshotHotkey;
            }
            else
            {
                _screenshotHotkey.Text = _settings.ScreenshotHotkey;
            }

            var clipboardHotkey = _clipboardHotkey.Text?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(clipboardHotkey))
            {
                _settings.ClipboardUploadHotkey = string.Empty;
            }
            else if (HotkeyParser.TryParse(clipboardHotkey, out _))
            {
                _settings.ClipboardUploadHotkey = clipboardHotkey;
            }
            else
            {
                _clipboardHotkey.Text = _settings.ClipboardUploadHotkey;
            }

            var screenshotFolder = _screenshotFolder.Text?.Trim() ?? string.Empty;
            _settings.ScreenshotUploadFolder = string.IsNullOrWhiteSpace(screenshotFolder) ? "截图" : screenshotFolder;
            _settings.ScreenshotCopyShareLink = _screenshotCopyLink.IsChecked == true;
            _settings.ScreenshotShareScope = _screenshotScope.SelectedIndex == 1 ? "organization" : "anonymous";

            try
            {
                SetStartupRegistration(_settings.StartWithWindows);
                SetExplorerContextMenu(_settings.ExplorerContextMenu);
            }
            catch (Exception ex)
            {
                _statusText.Text = "系统集成设置失败：" + ex.Message;
            }

            await _onChanged();
            _statusText.Text = "更改已自动保存并生效。";
        }
        catch (Exception ex)
        {
            _statusText.Text = "自动保存失败：" + ex.Message;
        }
        finally
        {

            _applyGate.Release();
        }
    }

    private void DisarmRebuildIndex()
    {
        _rebuildIndexArmed = false;
        _photoRebuildButton.Content = "重建索引";
    }

    private async Task OnRebuildPhotoIndexClickAsync()
    {
        if (_photos is null)
        {
            _photoStatusText.Text = "照片索引服务不可用。";
            return;
        }

        if (!_rebuildIndexArmed)
        {
            _rebuildIndexArmed = true;
            _photoRebuildButton.Content = "确认重建索引";
            _photoStatusText.Text = "再次点击确认：会清空照片索引并重新扫描整个 OneDrive，需要时间；收藏与相簿会保留。";
            return;
        }

        DisarmRebuildIndex();
        await RunPhotoOperationAsync(
            "正在重建照片索引并重新扫描整个 OneDrive…",
            token => _photos.RebuildIndexAsync(token));
    }

    private async Task RunPhotoOperationAsync(
        string busyText,
        Func<CancellationToken, Task<PhotoSettingsOperationResult>> operation)
    {
        if (_photos is null)
        {
            _photoStatusText.Text = "照片索引服务不可用。";
            return;
        }

        _photoStatusText.Text = busyText;
        SetPhotoActionButtons(false);
        try
        {
            var result = await operation(CancellationToken.None);
            if (result.Success)
            {
                try
                {
                    await _onChanged();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _statusText.Text = "照片操作完成，但刷新设置失败：" + ex.Message;
                }
            }

            await RefreshPhotoInfoAsync();
            _photoStatusText.Text = result.Message;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await RefreshPhotoInfoAsync();
            _photoStatusText.Text = "操作失败：" + ex.Message;
        }
    }

    private void SetPhotoActionButtons(bool enabled)
    {
        _photoRescanButton.IsEnabled = enabled;
        _photoClearCacheButton.IsEnabled = enabled;
        _photoRebuildButton.IsEnabled = enabled;
        _photoCleanupButton.IsEnabled = enabled;
    }

    private async Task RefreshPhotoInfoAsync()
    {
        if (_photos is null)
        {
            _photoLastScanText.Text = "照片索引服务不可用";
            _photoIndexText.Text = "—";
            _photoCacheText.Text = "—";
            _photoRescanButton.IsEnabled = false;
            _photoClearCacheButton.IsEnabled = false;
            _photoRebuildButton.IsEnabled = false;
            _photoCleanupButton.IsEnabled = false;
            return;
        }

        try
        {
            var info = await _photos.GetSettingsInfoAsync();
            _photoLastScanText.Text = info.LastCompletedUtc is { } completed
                ? completed.ToLocalTime().ToString("yyyy-MM-dd HH:mm") + " · " + info.StatusText
                : info.StatusText;
            _photoIndexText.Text = $"{info.ActivePhotoCount:N0} 张照片"
                + (info.InvalidPhotoCount > 0 ? $" · {info.InvalidPhotoCount:N0} 条失效记录" : string.Empty);
            _photoCacheText.Text = $"{FileSizeFormatter.Format(info.ThumbnailCacheBytes)} · {info.ThumbnailCacheFiles:N0} 个缩略图文件";
            _photoRescanButton.IsEnabled = !info.IsScanning;
            _photoClearCacheButton.IsEnabled = !info.IsScanning;
            _photoRebuildButton.IsEnabled = !info.IsScanning;
            _photoCleanupButton.IsEnabled = info.InvalidPhotoCount > 0 && !info.IsScanning;
            if (string.IsNullOrWhiteSpace(_photoStatusText.Text))
            {
                _photoStatusText.Text = info.StatusText;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _photoStatusText.Text = "读取照片设置失败：" + ex.Message;
        }
    }

    private void ShowPanel(int index)
    {
        _appearancePanel.IsVisible = index == 0;
        _generalPanel.IsVisible = index == 1;
        _transferPanel.IsVisible = index == 2;
        _notificationsPanel.IsVisible = index == 3;
        _photosPanel.IsVisible = index == 4;
        _cachePanel.IsVisible = index == 5;
        _networkPanel.IsVisible = index == 6;
        _aboutPanel.IsVisible = index == 7;

        if (index >= 0 && index < PaneTitles.Length)
        {
            _titleBarTitle.Text = "设置 · " + PaneTitles[index];
            Title = "BetterOneDrive — 设置 · " + PaneTitles[index];
        }
    }

    private async Task ChooseDirectoryIntoAsync(TextBox target, string title)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            target.Text = path;
        }
    }

    /// <summary>
    /// Sends one test card so the connection can be checked without transferring a file.
    /// Pending edits are applied first, otherwise a just-typed port or token would be ignored.
    /// </summary>
    private async Task TestIslandAsync()
    {
        await ApplyChangesAsync();
        _islandStatus.Text = "正在发送测试卡片…";
        try
        {
            using var client = new IslandPushClient(() => _settings);
            var result = await client.PushAsync(
                IslandCardBuilder.BuildTestCard(_settings.IslandDurationSeconds));
            _islandStatus.Text = result.Status switch
            {
                IslandPushStatus.Delivered => "测试卡片已发送。没有看到灵动岛时，请确认 WinIslands 正在运行。",
                IslandPushStatus.Disabled => "请先打开“传输完成后在灵动岛弹出卡片”。",
                IslandPushStatus.Unreachable =>
                    $"未连接到 WinIslands（{result.Error}）。请确认它正在运行，并在设置 → 上岛 API 中启用、端口一致。",
                _ => $"WinIslands 拒绝了请求（{result.Error}）。请检查 Token 与端口。"
            };
        }
        catch (Exception ex)
        {
            _islandStatus.Text = "发送失败：" + ex.Message;
        }
    }

    private static int ParseIslandPort(string? text)
    {
        return int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
               && port is >= 1 and <= 65535
            ? port
            : IslandDefaults.Port;
    }

    /// <summary>
    /// The card duration is free input; anything outside 1–3600 seconds is clamped, and empty or
    /// non-numeric input falls back to the default.
    /// </summary>
    private static int ParseIslandDuration(string? text)
    {
        if (int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            return Math.Clamp(
                seconds,
                IslandDefaults.MinDurationSeconds,
                IslandDefaults.MaxDurationSeconds);
        }

        return IslandDefaults.DurationSeconds;
    }

    private async Task CheckUpdatesAsync()
    {
        if (string.IsNullOrWhiteSpace(_updateUrl.Text))
        {
            _updateStatus.Text = "请先填写更新清单地址。";
            return;
        }

        _updateStatus.Text = "正在检查更新…";
        try
        {
            var info = await new UpdateService().CheckAsync(_updateUrl.Text.Trim());
            if (info is null)
            {
                _updateStatus.Text = "更新服务返回了空结果。";
                return;
            }

            if (string.Equals(info.Version, _appVersion, StringComparison.OrdinalIgnoreCase))
            {
                _updateStatus.Text = "当前已经是最新版本。";
                return;
            }

            _updateStatus.Text = $"发现新版本 {info.Version}。正在打开下载页面…";
            Process.Start(new ProcessStartInfo(info.DownloadUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _updateStatus.Text = "检查更新失败：" + ex.Message;
        }
    }
    private void OpenDirectory()
    {
        try
        {
            var path = string.IsNullOrWhiteSpace(_cachePath.Text) ? _cache.DefaultRootDirectory : _cachePath.Text!;
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _statusText.Text = "无法打开目录：" + ex.Message;
        }
    }

    private async Task RefreshCacheInfoAsync()
    {
        var info = await _cache.GetInfoAsync();
        _sizeText.Text = $"{FileSizeFormatter.Format(info.TotalBytes)} · {info.FileCount} 个缓存文件";
    }

    private async Task ClearCacheAsync()
    {
        _statusText.Text = "正在清理缓存…";
        try
        {
            await _cache.ClearAsync();
            await RefreshCacheInfoAsync();
            _statusText.Text = "预览缓存已清理。";
        }
        catch (Exception ex)
        {
            _statusText.Text = "清理失败：" + ex.Message;
        }
    }

    private static void SetStartupRegistration(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var key = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Run",
            writable: true);
        if (key is null)
        {
            return;
        }

        if (!enabled)
        {
            key.DeleteValue("BetterOneDrive", throwOnMissingValue: false);
            return;
        }

        var executable = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(executable))
        {
            key.SetValue("BetterOneDrive", "\"" + executable + "\"");
        }
    }

    private static void SetExplorerContextMenu(bool enabled)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string keyPath = @"Software\Classes\*\shell\BetterOneDrive";
        const string directoryKeyPath = @"Software\Classes\Directory\shell\BetterOneDrive";
        if (!enabled)
        {
            Registry.CurrentUser.DeleteSubKeyTree(keyPath, throwOnMissingSubKey: false);
            Registry.CurrentUser.DeleteSubKeyTree(directoryKeyPath, throwOnMissingSubKey: false);
            return;
        }

        var executable = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
        {
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(keyPath);
        if (key is not null)
        {
            key.SetValue("MUIVerb", "上传到 BetterOneDrive");
            key.SetValue("Icon", executable);
            using var command = key.CreateSubKey("command");
            command?.SetValue(string.Empty, "\"" + executable + "\" --upload \"%1\"");
        }

        using var directoryKey = Registry.CurrentUser.CreateSubKey(directoryKeyPath);
        if (directoryKey is not null)
        {
            directoryKey.SetValue("MUIVerb", "上传到 BetterOneDrive");
            directoryKey.SetValue("Icon", executable);
            using var directoryCommand = directoryKey.CreateSubKey("command");
            directoryCommand?.SetValue(string.Empty, "\"" + executable + "\" --upload \"%1\"");
        }
    }
    private static int NormalizePreload(object? value) => value is int number ? Math.Clamp(number, 0, 128) : 64;

    private static int NormalizeChoice(int value, int[] choices, int fallback)
    {
        return choices.Contains(value) ? value : fallback;
    }

    private sealed record SettingsSection(string Title, Geometry Icon, IBrush Accent)
    {
        public override string ToString() => Title;
    }
}
