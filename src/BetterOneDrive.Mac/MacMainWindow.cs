using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Themes.Fluent;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Graph;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Mac;

/// <summary>
/// Minimal macOS desktop client. It uses the OAuth 2.0 authorization code flow with PKCE in the
/// system browser (the user supplies their own Entra public-client app ID) and Microsoft Graph for
/// file operations, so it does not need WebView2 or browser cookie access on macOS.
/// </summary>
public sealed class MacMainWindow : Window
{
    private readonly SettingsStore _settingsStore;
    private AppSettings _settings;
    private readonly AuthService _auth;
    private readonly GraphClient _graph;
    private readonly ObservableCollection<string> _labels = [];
    private readonly List<DriveItem> _items = [];
    private readonly Stack<(ItemRef Ref, string Path)> _navigation = new();
    private readonly ListBox _list = new();
    private readonly TextBox _clientId = new() { Watermark = "Azure 应用（公共客户端）的应用程序(客户端) ID" };
    private readonly TextBox _newFolderName = new() { Watermark = "新文件夹名称" };
    private readonly TextBox _searchBox = new() { Watermark = "搜索 OneDrive 文件名", Width = 240 };
    private readonly TextBlock _status = new() { Text = "准备就绪", FontSize = 12, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _path = new() { Text = "OneDrive", FontSize = 15, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 4, 0, 8) };
    private readonly StackPanel _loginBar = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
    private ItemRef _current = ItemRef.Root;
    private string _currentPath = string.Empty;
    private bool _busy;

    public MacMainWindow()
    {
        Title = "BetterOneDrive — macOS";
        Width = 920;
        Height = 700;
        MinWidth = 680;
        MinHeight = 480;
        Background = Brushes.White;

        var paths = new DefaultAppPaths();
        _settingsStore = new SettingsStore(paths);
        _settings = _settingsStore.Load();
        _auth = new AuthService(new OAuthClient(), new TokenStore(paths, new DpapiTokenProtector()));
        _graph = new GraphClient(_auth);

        _clientId.Text = _settings.ClientId;
        var login = Button("保存并登录", () => _ = LoginAsync());
        var hint = new TextBlock
        {
            Text = "首次使用：在 Microsoft Entra 中注册公共客户端应用，添加 http://localhost 重定向，并在此填写客户端 ID。登录将在系统浏览器中完成。",
            FontSize = 11.5,
            Foreground = Brushes.DimGray,
            TextWrapping = TextWrapping.Wrap
        };
        _loginBar.Children.Add(new StackPanel { Spacing = 6, Children = { _clientId, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { login } }, hint } });
        _loginBar.Margin = new Thickness(0, 0, 0, 10);

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        toolbar.Children.Add(Button("← 上一级", () => _ = GoUpAsync()));
        toolbar.Children.Add(Button("刷新", () => _ = LoadCurrentAsync()));
        toolbar.Children.Add(Button("上传", () => _ = UploadAsync()));
        toolbar.Children.Add(Button("下载", () => _ = DownloadSelectedAsync()));
        toolbar.Children.Add(_newFolderName);
        toolbar.Children.Add(Button("新建文件夹", () => _ = CreateFolderAsync()));
        toolbar.Children.Add(Button("移入回收站", () => _ = DeleteSelectedAsync()));
        toolbar.Children.Add(Button("退出登录", () => _ = LogoutAsync()));

        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
        searchRow.Children.Add(_searchBox);
        searchRow.Children.Add(Button("搜索", () => _ = SearchAsync()));

        _list.ItemsSource = _labels;
        _list.Background = Brushes.Transparent;
        _list.BorderThickness = new Thickness(0);
        _list.DoubleTapped += async (_, _) => await OpenSelectedAsync();

        var root = new StackPanel { Margin = new Thickness(18), Spacing = 4 };
        root.Children.Add(_loginBar);
        root.Children.Add(toolbar);
        root.Children.Add(searchRow);
        root.Children.Add(_path);
        root.Children.Add(new Border
        {
            BorderBrush = Brushes.LightGray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            MinHeight = 420,
            Child = _list
        });
        root.Children.Add(new Border { Margin = new Thickness(0, 8, 0, 0), Child = _status });
        Content = new ScrollViewer { Content = root };

        Opened += async (_, _) => await InitializeAsync();
    }

    private static Button Button(string text, Action onClick)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 6) };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void SetStatus(string text) => _status.Text = text;

    private async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(_settings.ClientId))
        {
            SetStatus("请先填写客户端 ID 并登录。");
            return;
        }

        try
        {
            if (await _auth.TryRestoreAsync(_settings))
            {
                _loginBar.IsVisible = false;
                await LoadCurrentAsync();
            }
            else
            {
                SetStatus("尚未登录，请点击“保存并登录”。");
            }
        }
        catch (Exception ex)
        {
            SetStatus("恢复登录失败：" + ex.Message);
        }
    }

    private async Task LoginAsync()
    {
        if (_busy)
        {
            return;
        }

        var clientId = _clientId.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            SetStatus("请填写 Azure 应用的客户端 ID。");
            return;
        }

        _busy = true;
        try
        {
            _settings.ClientId = clientId;
            await _settingsStore.SaveAsync(_settings);
            SetStatus("正在打开系统浏览器进行 Microsoft 登录…");
            await _auth.SignInAsync(_settings);
            _loginBar.IsVisible = false;
            SetStatus("登录成功。");
            await LoadCurrentAsync();
        }
        catch (Exception ex)
        {
            SetStatus("登录失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task LogoutAsync()
    {
        try
        {
            await _auth.SignOutAsync();
        }
        catch (Exception)
        {
            // Local sign-out still proceeds when the token store is already gone.
        }

        _navigation.Clear();
        _current = ItemRef.Root;
        _currentPath = string.Empty;
        _items.Clear();
        _labels.Clear();
        _loginBar.IsVisible = true;
        UpdatePath();
        SetStatus("已退出登录。");
    }

    private void UpdatePath()
    {
        _path.Text = string.IsNullOrEmpty(_currentPath) ? "OneDrive" : "OneDrive / " + _currentPath.Replace(" / ", " / ");
    }

    private async Task LoadCurrentAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            SetStatus("正在加载…");
            var items = await _graph.GetChildrenAsync(_current);
            _items.Clear();
            _items.AddRange(items.Where(item => item.RemoteItem is null).OrderByDescending(item => item.IsFolder).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase));
            _labels.Clear();
            foreach (var item in _items)
            {
                _labels.Add(item.IsFolder ? "📁  " + item.Name : "📄  " + item.Name + "   ·   " + FileSizeFormatter.Format(item.Size));
            }

            UpdatePath();
            SetStatus(_items.Count == 0 ? "此文件夹为空。" : $"共 {_items.Count} 个项目 · 双击文件夹进入，选中文件后下载或移入回收站");
        }
        catch (Exception ex)
        {
            SetStatus("加载失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private DriveItem? SelectedItem => _list.SelectedIndex >= 0 && _list.SelectedIndex < _items.Count ? _items[_list.SelectedIndex] : null;

    private async Task OpenSelectedAsync()
    {
        if (SelectedItem is not { } item || _busy)
        {
            return;
        }

        if (item.IsFolder)
        {
            _navigation.Push((_current, _currentPath));
            _current = item.ToItemRef();
            _currentPath = string.IsNullOrEmpty(_currentPath) ? item.Name : _currentPath + " / " + item.Name;
            _list.SelectedIndex = -1;
            await LoadCurrentAsync();
        }
        else
        {
            await DownloadAsync(item);
        }
    }

    private async Task GoUpAsync()
    {
        if (_navigation.Count == 0)
        {
            SetStatus("已在根目录。");
            return;
        }

        var previous = _navigation.Pop();
        _current = previous.Ref;
        _currentPath = previous.Path;
        _list.SelectedIndex = -1;
        await LoadCurrentAsync();
    }

    private async Task SearchAsync()
    {
        if (_busy)
        {
            return;
        }

        var query = _searchBox.Text?.Trim() ?? string.Empty;
        if (query.Length == 0)
        {
            SetStatus("请输入搜索关键词。");
            return;
        }

        _busy = true;
        try
        {
            SetStatus("正在搜索…");
            var items = await _graph.SearchAsync(query);
            _navigation.Push((_current, _currentPath));
            _items.Clear();
            _items.AddRange(items
                .Where(item => item.RemoteItem is null)
                .OrderByDescending(item => item.IsFolder)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase));
            _labels.Clear();
            foreach (var item in _items)
            {
                _labels.Add(item.IsFolder ? "📁  " + item.Name : "📄  " + item.Name + "   ·   " + FileSizeFormatter.Format(item.Size));
            }

            _list.SelectedIndex = -1;
            _path.Text = "搜索：" + query;
            SetStatus(_items.Count == 0 ? "没有找到匹配的项目。" : $"找到 {_items.Count} 个匹配项目 · 可下载、移入回收站或双击文件夹进入；“上一级”返回搜索前的位置");
        }
        catch (Exception ex)
        {
            SetStatus("搜索失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task UploadAsync()
    {
        if (_busy)
        {
            return;
        }

        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "选择要上传的文件", AllowMultiple = false });
        var localPath = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        _busy = true;
        try
        {
            var progress = new Progress<TransferProgress>(value => SetStatus("上传中 " + value.Percentage.ToString("F0") + "%"));
            await _graph.UploadAsync(_current, localPath!, progress);
            SetStatus("上传完成：" + Path.GetFileName(localPath));
            await LoadCurrentAsync();
        }
        catch (Exception ex)
        {
            SetStatus("上传失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task DownloadSelectedAsync()
    {
        if (SelectedItem is not { } item || _busy)
        {
            SetStatus("请先在列表中选择一个文件。");
            return;
        }

        if (item.IsFolder)
        {
            SetStatus("请选择一个文件下载；文件夹可双击进入后逐个下载。");
            return;
        }

        await DownloadAsync(item);
    }

    private async Task DownloadAsync(DriveItem item)
    {
        if (_busy)
        {
            return;
        }

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存文件",
            SuggestedFileName = item.Name,
            DefaultExtension = Path.GetExtension(item.Name).TrimStart('.')
        });
        var target = file?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        _busy = true;
        try
        {
            var progress = new Progress<TransferProgress>(value => SetStatus("下载中 " + value.Percentage.ToString("F0") + "%"));
            await _graph.DownloadAsync(item.ToItemRef(), target!, item.Size, progress);
            SetStatus("下载完成：" + target);
        }
        catch (Exception ex)
        {
            SetStatus("下载失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task CreateFolderAsync()
    {
        if (_busy)
        {
            return;
        }

        var name = _newFolderName.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
        {
            SetStatus("请输入合法的文件夹名称。");
            return;
        }

        _busy = true;
        try
        {
            await _graph.CreateFolderAsync(_current, name);
            _newFolderName.Text = string.Empty;
            SetStatus("已创建文件夹：" + name);
            await LoadCurrentAsync();
        }
        catch (Exception ex)
        {
            SetStatus("新建文件夹失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task DeleteSelectedAsync()
    {
        if (SelectedItem is not { } item || _busy)
        {
            SetStatus("请先选择要移入回收站的项目。");
            return;
        }

        if (!await ConfirmAsync("移入回收站", "将“" + item.Name + "”移入 OneDrive 回收站？可以在 OneDrive 网页的回收站中还原。", "移入回收站"))
        {
            return;
        }

        _busy = true;
        try
        {
            await _graph.DeleteAsync(item.ToItemRef());
            SetStatus("已移入回收站：" + item.Name);
            await LoadCurrentAsync();
        }
        catch (Exception ex)
        {
            SetStatus("删除失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            Height = 200,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Brushes.White
        };
        var result = false;
        var cancel = Button("取消", () => dialog.Close());
        var confirm = Button(confirmText, () =>
        {
            result = true;
            dialog.Close();
        });
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, confirm } }
            }
        };
        await dialog.ShowDialog(this);
        return result;
    }
}
