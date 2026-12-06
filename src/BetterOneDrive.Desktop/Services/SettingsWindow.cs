using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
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
    private readonly ComboBox _viewMode;
    private readonly ComboBox _conflictBehavior;
    private readonly ComboBox _concurrency;
    private readonly ComboBox _retryCount;
    private readonly ComboBox _bandwidth;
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
        _cache = cache;
        _settings = settings;
        _appVersion = appVersion;
        _onChanged = onChanged;
        Title = "BetterOneDrive — 设置";
        Width = 940;
        Height = 690;
        MinWidth = 760;
        MinHeight = 540;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        Background = UiTheme.Background;

        _theme = new ComboBox { ItemsSource = new[] { "深色", "浅色" }, SelectedIndex = string.Equals(settings.Theme, "Light", StringComparison.OrdinalIgnoreCase) ? 1 : 0, Width = 180 };
        _viewMode = new ComboBox { ItemsSource = new[] { "列表", "缩略图网格" }, SelectedIndex = string.Equals(settings.ViewMode, "grid", StringComparison.OrdinalIgnoreCase) ? 1 : 0, Width = 180 };
        _preloadEnabled = new CheckBox { Content = "启用目录后台预加载", IsChecked = settings.DirectoryPreloadEnabled };
        _preloadCount = new ComboBox { ItemsSource = new[] { 12, 24, 48, 64, 96, 128 }, SelectedItem = NormalizePreload(settings.PreloadFolderCount), Width = 140 };
        _closeToTray = new CheckBox { Content = "关闭主窗口时最小化到系统托盘", IsChecked = settings.CloseToTray };
        _startWithWindows = new CheckBox { Content = "登录 Windows 后自动启动 BetterOneDrive", IsChecked = settings.StartWithWindows };
        _notifications = new CheckBox { Content = "显示传输和同步完成通知", IsChecked = settings.ShowTransferNotifications };
        _explorerMenu = new CheckBox { Content = "在资源管理器右键菜单中显示“上传到 BetterOneDrive”", IsChecked = settings.ExplorerContextMenu };
        _generalPanel = BuildPanel("通用", new Control[]
        {
            Label("外观"),
            _theme,
            Gap(18),
            Label("文件列表布局"),
            _viewMode,
            Gap(18),
            _preloadEnabled,
            Gap(8),
            Label("预加载子文件夹数量（最多 128）"),
            _preloadCount,
            Note("预加载使用 8 路并发，并预热两层子文件夹。数量越大目录切换越快，但会增加网络请求和内存占用。"),
            Gap(18),
            _closeToTray,
            _startWithWindows,
            _notifications
        });

        _downloadPath = new TextBox { Text = settings.DefaultDownloadDirectory, Watermark = "留空时每次询问下载位置", IsReadOnly = true, Margin = new Thickness(0, 6, 0, 0) };
        var chooseDownload = new Button { Content = "选择目录", Padding = new Thickness(14, 6), Margin = new Thickness(0, 8, 8, 0) };
        chooseDownload.Click += async (_, _) => await ChooseDirectoryIntoAsync(_downloadPath, "选择默认下载目录");
        var resetDownload = new Button { Content = "每次询问", Padding = new Thickness(14, 6), Margin = new Thickness(0, 8, 0, 0) };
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
            Width = 180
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
            Width = 180
        };
        _transferPanel = BuildPanel("传输", new Control[]
        {
            Label("默认下载目录"),
            _downloadPath,
            new StackPanel { Orientation = Orientation.Horizontal, Children = { chooseDownload, resetDownload } },
            Gap(18),
            Label("同名文件处理"),
            _conflictBehavior,
            Gap(18),
            Label("同时传输数量"),
            _concurrency,
            Gap(18),
            Label("失败自动重试次数"),
            _retryCount,
            Gap(18),
            Label("总带宽限制"),
            _bandwidth,
            Note("限速同时应用于上传和下载。自动重试只处理网络错误和临时服务错误，不会重新处理用户取消。")
        });

        _cachePath = new TextBox
        {
            Text = string.IsNullOrWhiteSpace(settings.PreviewCacheDirectory) ? cache.DefaultRootDirectory : settings.PreviewCacheDirectory,
            IsReadOnly = true,
            Margin = new Thickness(0, 6, 0, 0)
        };
        _sizeText = new TextBlock { Text = "正在统计缓存…", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(0, 16, 0, 0) };
        _statusText = new TextBlock { Text = string.Empty, FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
        _offlinePath = new TextBox
        {
            Text = settings.OfflineDirectory,
            Watermark = "预留给“用本地应用打开”和离线文件",
            IsReadOnly = true,
            Margin = new Thickness(0, 6, 0, 0)
        };

        var choose = new Button { Content = "选择缓存目录", Padding = new Thickness(14, 6), Margin = new Thickness(0, 10, 8, 0) };
        choose.Click += async (_, _) => await ChooseDirectoryIntoAsync(_cachePath, "选择预览缓存目录");
        var reset = new Button { Content = "恢复默认", Padding = new Thickness(14, 6), Margin = new Thickness(0, 10, 8, 0) };
        reset.Click += (_, _) => _cachePath.Text = cache.DefaultRootDirectory;
        var open = new Button { Content = "打开目录", Padding = new Thickness(14, 6), Margin = new Thickness(0, 10, 0, 0) };
        open.Click += (_, _) => OpenDirectory();
        var clear = new Button { Content = "清理预览缓存", Padding = new Thickness(14, 6), Margin = new Thickness(0, 16, 0, 0) };
        clear.Click += async (_, _) => await ClearCacheAsync();
        var chooseOffline = new Button { Content = "选择离线目录", Padding = new Thickness(14, 6), Margin = new Thickness(0, 10, 0, 0) };
        chooseOffline.Click += async (_, _) => await ChooseDirectoryIntoAsync(_offlinePath, "选择离线文件目录");
        var cacheButtons = new StackPanel { Orientation = Orientation.Horizontal, Children = { choose, reset, open } };
        _cachePanel = BuildPanel("缓存与离线", new Control[]
        {
            Label("预览缓存目录"),
            _cachePath,
            cacheButtons,
            _sizeText,
            clear,
            Note("缓存目录修改后将在下次启动生效。清理缓存不会删除 OneDrive 中的任何文件。"),
            _statusText,
            Gap(20),
            Label("离线 / 本地打开目录"),
            _offlinePath,
            chooseOffline,
            Note("“用本地应用打开”会把文件下载到此目录。离线文件固定功能会使用同一目录。")
        });

        _proxyUrl = new TextBox
        {
            Text = settings.ProxyUrl,
            Watermark = "例如 http://127.0.0.1:7890；留空使用系统代理",
            Margin = new Thickness(0, 6, 0, 0)
        };
        _updateUrl = new TextBox
        {
            Text = settings.UpdateManifestUrl,
            Watermark = "例如 https://example.com/betteronedrive-update.json",
            Margin = new Thickness(0, 6, 0, 0)
        };
        _updateStatus = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11.5,
            Foreground = UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        var checkUpdate = new Button
        {
            Content = "立即检查更新",
            Padding = new Thickness(14, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 10, 0, 0)
        };
        checkUpdate.Click += async (_, _) => await CheckUpdatesAsync();
        _networkPanel = BuildPanel("网络", new Control[]
        {
            Label("代理服务器"),
            _proxyUrl,
            Note("代理设置在下次启动生效。只支持 HTTP / HTTPS 代理，不会修改系统代理设置。"),
            Gap(20),
            Label("更新清单地址"),
            _updateUrl,
            checkUpdate,
            _updateStatus,
            Note("清单 JSON 格式：{ \"version\": \"1.0.1beta1\", \"downloadUrl\": \"https://...\", \"notes\": \"更新说明\" }。")
        });
        var openLogs = new Button { Content = "打开日志目录", Padding = new Thickness(14, 6), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
        openLogs.Click += (_, _) =>
        {
            var logs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterOneDrive", "logs");
            Directory.CreateDirectory(logs);
            Process.Start(new ProcessStartInfo(logs) { UseShellExecute = true });
        };
        _aboutPanel = BuildPanel("关于", new Control[]
        {
            Label("BetterOneDrive"),
            new TextBlock { Text = "版本 " + appVersion, Classes = { "secondary" }, Margin = new Thickness(0, 5, 0, 0) },
            Gap(18),
            Label("登录与文件管理"),
            new TextBlock { Text = "浏览器 Cookie 登录 · 原生 OneDrive 文件管理", Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap },
            Gap(18),
            Label("默认缓存目录"),
            new TextBlock { Text = cache.DefaultRootDirectory, Classes = { "caption" }, TextWrapping = TextWrapping.Wrap },
            openLogs,
            Note("BetterOneDrive 是第三方客户端，不隶属于 Microsoft。")
        });

        var menu = new ListBox
        {
            ItemsSource = new[] { "通用", "传输", "缓存与离线", "网络", "关于" },
            SelectedIndex = 0,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(10, 18),
            Width = 180
        };
        var sidebar = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = menu
        };

        var content = new Grid { Margin = new Thickness(32, 24, 32, 0) };
        content.Children.Add(_generalPanel);
        content.Children.Add(_transferPanel);
        content.Children.Add(_cachePanel);
        content.Children.Add(_networkPanel);
        content.Children.Add(_aboutPanel);
        menu.SelectionChanged += (_, _) => ShowPanel(menu.SelectedIndex);

        var main = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*"), RowDefinitions = new RowDefinitions("*") };
        main.Children.Add(sidebar);
        Grid.SetColumn(content, 1);
        main.Children.Add(content);
        Content = main;
        ShowPanel(0);
        WireImmediateApply();
        _initializing = false;
        Opened += async (_, _) => await RefreshCacheInfoAsync();    }

    private static Grid BuildPanel(string title, IReadOnlyList<Control> children)
    {
        var panel = new StackPanel { Spacing = 0 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 22, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(0, 0, 0, 18) });
        foreach (var child in children)
        {
            panel.Children.Add(child);
        }

        return new Grid { Children = { new ScrollViewer { Content = panel } } };
    }

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 12, Foreground = UiTheme.Muted, Margin = new Thickness(0, 4, 0, 4) };
    private static TextBlock Note(string text) => new() { Text = text, FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0), LineHeight = 18 };
    private static Control Gap(double height) => new Border { Height = height };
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
        _closeToTray.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _startWithWindows.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _notifications.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();
        _explorerMenu.IsCheckedChanged += (_, _) => _ = ApplyChangesAsync();

        _cachePath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _downloadPath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _offlinePath.TextChanged += (_, _) => _ = ApplyChangesAsync();
        _proxyUrl.LostFocus += (_, _) => _ = ApplyChangesAsync();
        _updateUrl.LostFocus += (_, _) => _ = ApplyChangesAsync();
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
            _settings.Theme = _theme.SelectedIndex == 0 ? "Dark" : "Light";
            _settings.ViewMode = _viewMode.SelectedIndex == 1 ? "grid" : "list";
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
}
