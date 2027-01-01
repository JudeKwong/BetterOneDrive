using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;

namespace BetterOneDrive.Desktop.Services;

/// <summary>History of completion, conflict and failure notifications.</summary>
internal sealed class NotificationCenterWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Func<Task> _onChanged;
    private readonly StackPanel _list = new() { Spacing = 8, Margin = new Thickness(22, 14, 22, 24) };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.Muted, Margin = new Thickness(22, 0, 22, 8) };

    public NotificationCenterWindow(AppSettings settings, Func<Task> onChanged)
    {
        _settings = settings;
        _onChanged = onChanged;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 通知中心";
        Width = 760;
        Height = 640;
        MinWidth = 600;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        var markRead = new Button { Content = "全部标为已读", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        markRead.Click += async (_, _) =>
        {
            foreach (var record in _settings.Notifications)
            {
                record.IsRead = true;
            }

            await _onChanged();
            _status.Text = "已全部标为已读。";
            Reload();
        };
        var clear = new Button { Content = "清空全部", Padding = new Thickness(14, 6), Classes = { "dangerGhost" } };
        clear.Click += async (_, _) =>
        {
            if (_settings.Notifications.Count == 0)
            {
                return;
            }

            var dialog = new ConfirmDialog("清空通知", $"清空本机保存的 {_settings.Notifications.Count} 条通知记录？", "清空", destructive: true);
            if (!await dialog.ShowDialog<bool>(this))
            {
                return;
            }

            _settings.Notifications.Clear();
            await _onChanged();
            Reload();
        };
        var close = new Button { Content = "关闭", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(markRead);
        actions.Children.Add(clear);
        actions.Children.Add(close);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = "通知中心", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "传输失败、同步冲突与完成历史（仅保存在本机，最多保留 100 条）", FontSize = 11.5, Foreground = UiTheme.Muted }
            }
        });
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 14), Child = header };
        var scroll = new ScrollViewer { Content = _list, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(headerBorder);
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Grid.SetRow(_status, 2);
        root.Children.Add(_status);
        Content = root;
        Opened += (_, _) => Reload();
    }

    private void Reload()
    {
        _list.Children.Clear();
        if (_settings.Notifications.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "还没有通知记录。上传、下载、同步完成或失败时会记录在这里。",
                FontSize = 13,
                Foreground = UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 20)
            });
            return;
        }

        foreach (var record in _settings.Notifications.OrderByDescending(item => item.CreatedAt))
        {
            var label = record.Kind switch { "failure" => "失败", "conflict" => "冲突", _ => "完成" };
            var brush = record.Kind switch
            {
                "failure" => UiTheme.Danger,
                "conflict" => UiTheme.Warning,
                _ => UiTheme.Success
            };
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            grid.Children.Add(new Border
            {
                Background = UiTheme.SurfaceAlt,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 3),
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = label, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = brush }
            });
            var text = new StackPanel { Spacing = 2 };
            text.Children.Add(new TextBlock { Text = record.Title, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = record.Message, FontSize = 12, Foreground = UiTheme.SecondaryText, TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(text, 1);
            text.Margin = new Thickness(12, 0, 0, 0);
            grid.Children.Add(text);
            var time = new TextBlock { Text = record.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm"), FontSize = 11, Foreground = UiTheme.Muted, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(time, 2);
            time.Margin = new Thickness(12, 0, 0, 0);
            grid.Children.Add(time);
            _list.Children.Add(new Border
            {
                Background = UiTheme.Surface,
                BorderBrush = UiTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9),
                Child = grid
            });
        }
    }
}
