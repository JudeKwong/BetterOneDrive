using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Local overview of sharing links created from BetterOneDrive with expiry warnings and revocation.</summary>
internal sealed class ShareOverviewWindow : Window
{
    private readonly IOneDriveClient _client;
    private readonly AppSettings _settings;
    private readonly Func<Task> _onChanged;
    private readonly StackPanel _list = new() { Spacing = 10, Margin = new Thickness(22, 14, 22, 24) };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.AccentText, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(22, 0, 22, 8) };

    public ShareOverviewWindow(IOneDriveClient client, AppSettings settings, Func<Task> onChanged)
    {
        _client = client;
        _settings = settings;
        _onChanged = onChanged;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 我的分享";
        Width = 860;
        Height = 680;
        MinWidth = 680;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        var close = new Button { Content = "关闭", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = "我的分享", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "本机记录的分享链接：集中复制、查看到期提醒并一键撤销权限", FontSize = 11.5, Foreground = UiTheme.Muted }
            }
        });
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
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
        if (_settings.ShareLinks.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "还没有记录到分享链接。\n在文件详情或右键菜单中选择“分享管理”创建链接后，会出现在这里。",
                FontSize = 13,
                Foreground = UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 20)
            });
            return;
        }

        foreach (var record in _settings.ShareLinks.OrderByDescending(record => record.CreatedAt))
        {
            _list.Children.Add(BuildCard(record));
        }
    }

    private Control BuildCard(ShareLinkRecord record)
    {
        var now = DateTimeOffset.Now;
        var expiryText = record.Expiration is { } expiration
            ? expiration < now
                ? "已过期"
                : expiration - now < TimeSpan.FromDays(7)
                    ? $"即将过期（{expiration.ToLocalTime():yyyy-MM-dd HH:mm}）"
                    : $"有效期至 {expiration.ToLocalTime():yyyy-MM-dd HH:mm}"
            : "有效期未知或永久";
        var warning = record.Expiration is { } exp && exp < now + TimeSpan.FromDays(7);

        var info = new StackPanel { Spacing = 3 };
        info.Children.Add(new TextBlock { Text = record.ItemName, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis });
        info.Children.Add(new TextBlock { Text = record.Url, FontSize = 11.5, Foreground = UiTheme.AccentText, TextWrapping = TextWrapping.Wrap });
        info.Children.Add(new TextBlock
        {
            Text = $"{(record.Type == "edit" ? "可编辑" : "只读")} · {(record.Scope == "organization" ? "组织内" : "任何拥有链接的人")} · 创建于 {record.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm} · {expiryText}",
            FontSize = 11,
            Foreground = warning ? UiTheme.Warning : UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap
        });

        var copy = new Button { Content = "复制链接", Padding = new Thickness(12, 5), Classes = { "secondary" } };
        copy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard && !string.IsNullOrWhiteSpace(record.Url))
            {
                await clipboard.SetTextAsync(record.Url);
                _status.Text = "已复制链接：" + record.Url;
            }
        };
        var revoke = new Button { Content = "撤销", Padding = new Thickness(12, 5), Classes = { "dangerGhost" } };
        revoke.Click += async (_, _) => await RevokeAsync(record);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(copy);
        buttons.Children.Add(revoke);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(info);
        Grid.SetColumn(buttons, 1);
        buttons.Margin = new Thickness(12, 0, 0, 0);
        grid.Children.Add(buttons);
        return new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 10),
            Child = grid
        };
    }

    private async Task RevokeAsync(ShareLinkRecord record)
    {
        var dialog = new ConfirmDialog(
            "撤销分享链接",
            $"撤销“{record.ItemName}”的这个分享链接？\n\n已经拿到链接的人将无法继续访问。",
            "撤销",
            destructive: true);
        if (!await dialog.ShowDialog<bool>(this))
        {
            return;
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(record.Id))
            {
                await _client.RemovePermissionAsync(record.ItemId, record.Id);
            }

            _settings.ShareLinks.RemoveAll(value => ReferenceEquals(value, record));
            await _onChanged();
            _status.Text = "已撤销分享链接。";
            Reload();
        }
        catch (Exception ex)
        {
            _status.Text = "撤销失败：" + ex.Message;
        }
    }
}
