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
    private readonly Grid _generalPanel;
    private readonly Grid _transferPanel;
    private readonly Grid _cachePanel;
    private readonly Grid _networkPanel;
    private readonly Grid _aboutPanel;
    private readonly Func<Task> _onChanged;
    private bool _initializing = true;
    private readonly SemaphoreSlim _applyGate = new(1, 1);

    public SettingsWindow(IPreviewCacheService cache, AppSettings settings, string appVersion, Func<Task> onChanged)
    {
        GlassWindows.Enable(this, 8);
        _cache = cache;
        _settings = settings;
        _appVersion = appVersion;
        _onChanged = onChanged;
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
        ExtendClientAreaTitleBarHeightHint = 44;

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
        _liquidGlass = new CheckBox { IsChecked = settings.LiquidGlass, IsEnabled = GlassRuntime.IsSupported };
        _closeToTray = new CheckBox { IsChecked = settings.CloseToTray };
        _startWithWindows = new CheckBox { IsChecked = settings.StartWithWindows };
        _notifications = new CheckBox { IsChecked = settings.ShowTransferNotifications };
        _explorerMenu = new CheckBox { IsChecked = settings.ExplorerContextMenu };
        _generalPanel = BuildPanel("通用", new Control[]
        {
            Section("外观", 0),
            GroupRows(
                Row("外观", _theme, "“跟随系统”会随 Windows 的浅色或深色模式切换"),
                Row("文件列表布局", _viewMode)),
            GroupRows(
                ToggleRow("液态玻璃材质", _liquidGlass,
                    GlassRuntime.IsSupported
                        ? "实时折射窗口背后的桌面。开启期间窗口会被排除出屏幕捕获，截图和录屏里看不到它"
                        : "需要 Windows 10 2004 或更高版本")),
            Section("启动与后台"),
            GroupRows(
                ToggleRow("关闭主窗口时最小化到系统托盘", _closeToTray),
                ToggleRow("登录 Windows 后自动启动 BetterOneDrive", _startWithWindows),
                ToggleRow("显示传输和同步完成通知", _notifications),
                ToggleRow("资源管理器右键菜单显示“上传到 BetterOneDrive”", _explorerMenu)),
            Section("性能"),
            GroupRows(
                ToggleRow("启用目录后台预加载", _preloadEnabled, "使用 8 路并发预热两层子文件夹"),
                Row("预加载子文件夹数量", _preloadCount)),
            Note("数量越大目录切换越快，但会增加网络请求和内存占用。")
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
            Note("限速同时应用于上传和下载。自动重试只处理网络错误和临时服务错误，不会重新处理用户取消。"),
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
        _networkPanel = BuildPanel("网络", new Control[]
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
                new SettingsSection("通用", IconoirIcons.Options, Brush("#007AFF")),
                new SettingsSection("传输", IconoirIcons.Swap, Brush("#FF9F0A")),
                new SettingsSection("缓存与离线", IconoirIcons.Archive, Brush("#AF52DE")),
                new SettingsSection("网络", IconoirIcons.Wifi, Brush("#34C759")),
                new SettingsSection("关于", IconoirIcons.Info, Brush("#8E8E93"))
            },
            SelectedIndex = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(6, 10, 4, 8),
            Padding = new Thickness(4)
        };
        menu.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<SettingsSection>((item, _) =>
        {
            var badge = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(6),
                Background = item.Accent,
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Data = item.Icon,
                    Stroke = Brushes.White,
                    StrokeThickness = 1.5,
                    Width = 13,
                    Height = 13,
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
                Margin = new Thickness(10, 0, 0, 0)
            };
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Margin = new Thickness(6, 4),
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
        content.Children.Add(_generalPanel);
        content.Children.Add(_transferPanel);
        content.Children.Add(_cachePanel);
        content.Children.Add(_networkPanel);
        content.Children.Add(_aboutPanel);
        menu.SelectionChanged += (_, _) => ShowPanel(menu.SelectedIndex);

        var main = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("216,*"),
            RowDefinitions = new RowDefinitions("*"),
            Background = Brushes.Transparent,
            Margin = new Thickness(8, 0, 8, 8)
        };

        // 侧边栏也是一块浮在窗口玻璃上的玻璃片，和主窗口的侧栏同一种做法。
        var sidebarPane = new Panel
        {
            Children =
            {
                new LiquidGlassLayer { Preset = GlassPreset.Pane, CornerRadius = 14 },
                new Border
                {
                    Background = UiTheme.GlassPaneSoft,
                    BorderBrush = UiTheme.GlassBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    ClipToBounds = true,
                    Child = sidebar
                }
            }
        };
        main.Children.Add(sidebarPane);
        content.Margin = new Thickness(8, 12, 4, 12);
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
        titleGrid.Children.Add(new TextBlock
        {
            Text = "设置",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(closeButton, 1);
        titleGrid.Children.Add(closeButton);

        var titleBar = new Border
        {
            Height = 44,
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

        var shell = new Grid { RowDefinitions = new RowDefinitions("44,*") };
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
        Opened += async (_, _) => await RefreshCacheInfoAsync();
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
            // 液态玻璃之上压一层薄纸膜：边沿折射还在，文字对比度也够。
            Background = UiTheme.GlassPane,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(26, 24),
            Child = new ScrollViewer { Content = panel }
        };
        var pane = new LiquidGlassLayer { Preset = GlassPreset.Pane, CornerRadius = 16 };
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
            CornerRadius = new CornerRadius(12),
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
            _settings.LiquidGlass = _liquidGlass.IsChecked == true;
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
    private void ShowPanel(int index)
    {
        _generalPanel.IsVisible = index == 0;
        _transferPanel.IsVisible = index == 1;
        _cachePanel.IsVisible = index == 2;
        _networkPanel.IsVisible = index == 3;
        _aboutPanel.IsVisible = index == 4;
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
