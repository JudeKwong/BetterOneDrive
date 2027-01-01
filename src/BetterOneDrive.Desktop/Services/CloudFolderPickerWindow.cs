using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Controls.Templates;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class CloudFolderPickerWindow : Window
{
    private readonly IOneDriveClient _client;
    private readonly ListBox _folders;
    private readonly TextBlock _path;
    private readonly TextBlock _status;
    private string _currentPath;

    public CloudFolderPickerWindow(IOneDriveClient client, string initialPath)
    {
        GlassWindows.Enable(this);
        _client = client;
        _currentPath = OneDriveWebPaths.Normalize(initialPath);
        Title = "选择上传到 OneDrive 的文件夹";
        Width = 560;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        var title = UiTheme.WindowTitle("选择上传目标文件夹");
        _path = new TextBlock
        {
            Text = string.IsNullOrEmpty(_currentPath) ? "我的文件" : "我的文件 / " + _currentPath.Replace("/", " / "),
            FontSize = 12.5,
            Foreground = UiTheme.Muted,
            Margin = new Thickness(0, 5, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        _folders = new ListBox
        {
            Margin = new Thickness(0, 14, 0, 8),
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4)
        };
        _folders.ItemTemplate = new FuncDataTemplate<DriveItem>((item, _) => new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(10, 8),
            Children =
            {
                new Avalonia.Controls.Shapes.Path
                {
                    Data = IconoirIcons.FolderOpen,
                    Stroke = UiTheme.Accent,
                    StrokeThickness = 1.6,
                    Width = 18,
                    Height = 18,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Center
                },
                new StackPanel
                {
                    Spacing = 2,
                    Children =
                    {
                        new TextBlock { Text = item.Name, Foreground = UiTheme.Text, FontSize = 13, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = $"{item.Folder?.ChildCount ?? 0} 个子项目", Foreground = UiTheme.Muted, FontSize = 10.5 }
                    }
                }
            }
        }, true);
        _folders.DoubleTapped += async (_, _) => await OpenSelectedAsync();
        _status = new TextBlock { Text = "正在加载文件夹…", FontSize = 11, Foreground = UiTheme.Muted };

        var up = new Button { Content = "上一级", Classes = { "secondary" } };
        up.Click += async (_, _) => await NavigateAsync(OneDriveWebPaths.Parent(_currentPath));
        var select = new Button { Content = "选择此文件夹", MinWidth = 96, Classes = { "primary" } };
        select.Click += (_, _) => Close(new CloudFolderSelection(_currentPath, string.IsNullOrEmpty(_currentPath) ? "我的文件" : OneDriveWebPaths.LeafName(_currentPath)));
        var cancel = new Button { Content = "取消", MinWidth = 76, Classes = { "secondary" }, IsCancel = true };
        cancel.Click += (_, _) => Close(null);
        var confirm = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Children = { cancel, select }
        };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        footer.Children.Add(up);
        Grid.SetColumn(confirm, 1);
        footer.Children.Add(confirm);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto"), Margin = new Thickness(24, 22, 24, 20) };
        root.Children.Add(new StackPanel { Children = { title, _path } });
        Grid.SetRow(_folders, 1); root.Children.Add(_folders);
        _status.Margin = new Thickness(2, 0, 0, 10);
        Grid.SetRow(_status, 2); root.Children.Add(_status);
        Grid.SetRow(footer, 3); root.Children.Add(footer);
        Content = root;
        Opened += async (_, _) => await NavigateAsync(_currentPath);
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
            {
                Close(null);
            }
        };
    }

    private async Task NavigateAsync(string path)
    {
        _currentPath = OneDriveWebPaths.Normalize(path);
        _path.Text = string.IsNullOrEmpty(_currentPath) ? "我的文件" : "我的文件 / " + _currentPath.Replace("/", " / ");
        _status.Text = "正在加载文件夹…";
        _folders.ItemsSource = null;
        try
        {
            var children = await _client.GetChildrenAsync(_currentPath);
            var folders = children.Where(item => item.IsFolder).OrderBy(item => item.Name).ToList();
            _folders.ItemsSource = folders;
            _status.Text = folders.Count == 0 ? "此文件夹没有子文件夹" : $"共 {folders.Count} 个子文件夹，双击进入";
        }
        catch (Exception ex)
        {
            _status.Text = "加载失败：" + ex.Message;
        }
    }

    private async Task OpenSelectedAsync()
    {
        if (_folders.SelectedItem is DriveItem folder)
        {
            await NavigateAsync(OneDriveWebPaths.Combine(_currentPath, folder.Name));
        }
    }
}
