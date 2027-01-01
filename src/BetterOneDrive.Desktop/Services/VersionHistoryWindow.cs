using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class VersionHistoryWindow : Window
{
    private readonly IOneDriveClient _client;
    private readonly string _itemId;
    private readonly ObservableCollection<VersionRow> _versions = [];
    private readonly ListBox _list;
    private readonly TextBlock _status;

    public VersionHistoryWindow(IOneDriveClient client, string itemId, string itemName)
    {
        GlassWindows.Enable(this);
        _client = client;
        _itemId = itemId;
        Title = "BetterOneDrive — 版本历史";
        Width = 700;
        Height = 540;
        MinWidth = 520;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Background;

        _list = new ListBox { ItemsSource = _versions };
        _list.ItemTemplate = new FuncDataTemplate<VersionRow>((row, _) =>
            new StackPanel
            {
                Margin = new Thickness(8, 7),
                Children =
                {
                    new TextBlock { Text = row.ModifiedText, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                    new TextBlock { Text = row.Detail, FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap }
                }
            }, true);
        _status = new TextBlock { Text = "正在读取版本…", FontSize = 12, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap };
        var restore = new Button { Content = "恢复所选版本", Classes = { "primary" }, IsEnabled = false };
        restore.Click += async (_, _) => await RestoreAsync();
        var refresh = new Button { Content = "刷新", Classes = { "secondary" } };
        refresh.Click += async (_, _) => await LoadAsync();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { restore, refresh }
        };
        buttons.Margin = new Thickness(0, 14, 0, 10);
        _list.SelectionChanged += (_, _) => restore.IsEnabled = _list.SelectedItem is VersionRow;

        var root = new Grid
        {
            Margin = new Thickness(26, 24, 26, 22),
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto")
        };
        var header = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                UiTheme.WindowTitle("版本历史"),
                UiTheme.WindowSubtitle(itemName)
            }
        };
        root.Children.Add(header);
        Grid.SetRow(buttons, 1);
        root.Children.Add(buttons);
        Grid.SetRow(_list, 2);
        root.Children.Add(_list);
        Grid.SetRow(_status, 3);
        root.Children.Add(_status);
        Content = root;
        Opened += async (_, _) => await LoadAsync();
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
            {
                Close();
            }
        };
    }

    private async Task LoadAsync()
    {
        try
        {
            _status.Text = "正在读取版本…";
            var versions = await _client.GetVersionsAsync(_itemId);
            _versions.Clear();
            foreach (var version in versions)
            {
                _versions.Add(new VersionRow(
                    version.Id,
                    version.LastModifiedDateTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "未知时间",
                    $"{FileSizeFormatter.Format(version.Size)} · {version.LastModifiedBy?.User?.DisplayName ?? "未知修改者"}"));
            }

            _status.Text = versions.Count == 0 ? "没有可用的历史版本。" : $"共 {versions.Count} 个历史版本。";
        }
        catch (Exception ex)
        {
            _status.Text = "读取版本失败：" + UserFacingError.From(ex);
        }
    }

    private async Task RestoreAsync()
    {
        if (_list.SelectedItem is not VersionRow row)
        {
            _status.Text = "请先选择要恢复的版本。";
            return;
        }

        try
        {
            _status.Text = "正在恢复版本…";
            await _client.RestoreVersionAsync(_itemId, row.Id);
            _status.Text = "版本已恢复。";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _status.Text = "恢复版本失败：" + UserFacingError.From(ex);
        }
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private sealed record VersionRow(string Id, string ModifiedText, string Detail);
}
