using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class SyncFolderEditorWindow : Window
{
    private readonly IOneDriveClient _client;
    private readonly SyncFolderSetting _model;
    private readonly TextBox _localPath;
    private readonly TextBox _remotePath;
    private readonly ComboBox _direction;
    private readonly ComboBox _interval;
    private readonly TextBox _excludes;
    private readonly ComboBox _conflict;
    private readonly TextBlock _status;

    public SyncFolderEditorWindow(IOneDriveClient client, SyncFolderSetting? existing)
    {
        GlassWindows.Enable(this);
        _client = client;
        _model = existing is null ? new SyncFolderSetting() : Clone(existing);
        Title = existing is null ? "BetterOneDrive — 新建同步文件夹" : "BetterOneDrive — 编辑同步文件夹";
        Width = 700;
        Height = 610;
        MinWidth = 560;
        MinHeight = 500;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Background;

        _localPath = new TextBox { Text = _model.LocalPath, Watermark = "选择本地文件夹" };
        _remotePath = new TextBox { Text = _model.RemotePath, Watermark = "OneDrive 中的相对路径，留空表示根目录" };
        _direction = new ComboBox
        {
            ItemsSource = new[] { "双向同步", "本地 → OneDrive", "OneDrive → 本地" },
            SelectedIndex = _model.Direction switch { "upload" => 1, "download" => 2, _ => 0 },
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _interval = new ComboBox
        {
            ItemsSource = new[] { 1, 5, 15, 30, 60 },
            SelectedItem = new[] { 1, 5, 15, 30, 60 }.Any(value => value == _model.IntervalMinutes) ? _model.IntervalMinutes : 5,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _excludes = new TextBox { Text = _model.ExcludePatterns, Watermark = "用分号分隔，例如 .git;node_modules;bin;obj" };
        _conflict = new ComboBox
        {
            ItemsSource = new[] { "保留两份", "最新修改优先" },
            SelectedIndex = string.Equals(_model.ConflictPolicy, "newestWins", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        _status = new TextBlock { FontSize = 12, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap };

        var chooseLocal = new Button { Content = "选择…", MinWidth = 72, Classes = { "secondary" }, Margin = new Thickness(8, 0, 0, 0) };
        chooseLocal.Click += async (_, _) => await ChooseLocalAsync();
        var chooseRemote = new Button { Content = "选择 OneDrive 文件夹…", Classes = { "secondary" }, Margin = new Thickness(8, 0, 0, 0) };
        chooseRemote.Click += async (_, _) => await ChooseRemoteAsync();

        var localRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        localRow.Children.Add(_localPath);
        Grid.SetColumn(chooseLocal, 1);
        localRow.Children.Add(chooseLocal);

        var remoteRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        remoteRow.Children.Add(_remotePath);
        Grid.SetColumn(chooseRemote, 1);
        remoteRow.Children.Add(chooseRemote);

        var save = new Button { Content = "保存", MinWidth = 84, Classes = { "primary" } };
        save.Click += (_, _) => SaveAndClose();
        var cancel = new Button { Content = "取消", MinWidth = 84, Classes = { "secondary" }, IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, save }
        };

        var form = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                UiTheme.WindowTitle(existing is null ? "新建同步文件夹" : "编辑同步文件夹"),
                new Border
                {
                    Margin = new Thickness(0, 0, 0, 14),
                    Child = UiTheme.WindowSubtitle("定期比较本地与 OneDrive。自动同步不会传播删除操作；双向冲突时可保留两份。")
                },
                Label("本地目录"), localRow,
                Label("OneDrive 目录"), remoteRow,
                Label("同步方向"), _direction,
                Label("自动同步间隔"), _interval,
                Label("排除规则"), _excludes,
                Label("冲突处理"), _conflict,
                _status
            }
        };

        Content = new Grid
        {
            Margin = new Thickness(28, 24, 28, 22),
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { new ScrollViewer { Content = form }, footer }
        };
        Grid.SetRow(footer, 1);
        footer.Margin = new Thickness(0, 16, 0, 0);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
            {
                e.Handled = true;
                Close(null);
            }
        };
    }

    private static Control Label(string text) => new TextBlock
    {
        Text = text,
        FontSize = 12,
        Foreground = UiTheme.Muted,
        Margin = new Thickness(0, 10, 0, 0)
    };

    private async Task ChooseLocalAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "选择本地同步文件夹",
            AllowMultiple = false
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
        {
            _localPath.Text = path;
        }
    }

    private async Task ChooseRemoteAsync()
    {
        var picker = new CloudFolderPickerWindow(_client, _remotePath.Text ?? string.Empty);
        var result = await picker.ShowDialog<CloudFolderSelection?>(this);
        if (result is not null)
        {
            _remotePath.Text = result.Path;
        }
    }

    private void SaveAndClose()
    {
        if (string.IsNullOrWhiteSpace(_localPath.Text))
        {
            _status.Text = "请选择本地目录。";
            _status.Foreground = UiTheme.Danger;
            _localPath.Focus();
            return;
        }

        _model.LocalPath = _localPath.Text.Trim();
        _model.RemotePath = OneDriveWebPaths.Normalize(_remotePath.Text);
        _model.Direction = _direction.SelectedIndex switch { 1 => "upload", 2 => "download", _ => "twoWay" };
        _model.IntervalMinutes = _interval.SelectedItem is int minutes ? minutes : 5;
        _model.ExcludePatterns = _excludes.Text ?? string.Empty;
        _model.ConflictPolicy = _conflict.SelectedIndex == 1 ? "newestWins" : "keepBoth";
        _model.Enabled = true;
        _model.LastStatus = "等待同步";
        Close(_model);
    }

    private static SyncFolderSetting Clone(SyncFolderSetting value) => new()
    {
        Id = value.Id,
        LocalPath = value.LocalPath,
        RemotePath = value.RemotePath,
        Direction = value.Direction,
        Enabled = value.Enabled,
        ExcludePatterns = value.ExcludePatterns,
        IntervalMinutes = value.IntervalMinutes,
        ConflictPolicy = value.ConflictPolicy,
        LastSync = value.LastSync,
        LastStatus = value.LastStatus
    };

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
