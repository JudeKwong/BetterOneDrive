using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class SharingWindow : Window
{
    private readonly IOneDriveClient _client;
    private readonly string _itemId;
    private readonly string _itemName;
    private readonly ObservableCollection<PermissionRow> _permissions = [];
    private readonly ListBox _permissionList;
    private readonly TextBlock _status;
    private readonly ComboBox _expiration;
    private readonly TextBox _password;

    public SharingWindow(IOneDriveClient client, string itemId, string itemName)
    {
        GlassWindows.Enable(this);
        _client = client;
        _itemId = itemId;
        _itemName = itemName;
        Title = "BetterOneDrive — 分享管理";
        Width = 720;
        Height = 560;
        MinWidth = 560;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Background;

        _expiration = new ComboBox
        {
            ItemsSource = new[] { "永久", "1 天", "7 天", "30 天" },
            SelectedIndex = 0,
            Width = 100
        };
        _password = new TextBox { Watermark = "可选访问密码", Width = 150 };
        var createView = Button("创建查看链接", async () => await CreateLinkAsync("view", "anonymous"));
        var createEdit = Button("创建编辑链接", async () => await CreateLinkAsync("edit", "anonymous"));
        var createOrganization = Button("组织内查看", async () => await CreateLinkAsync("view", "organization"));
        var copy = Button("复制所选链接", async () => await CopySelectedAsync());
        var revoke = Button("取消所选权限", async () => await RevokeSelectedAsync());
        var refresh = Button("刷新", async () => await LoadAsync());

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemWidth = 150 };
        actions.Children.Add(new TextBlock { Text = "有效期", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 8, 6, 0), Foreground = UiTheme.Muted });
        actions.Children.Add(_expiration);
        actions.Children.Add(_password);
        actions.Children.Add(createView);
        actions.Children.Add(createEdit);
        actions.Children.Add(createOrganization);
        actions.Children.Add(copy);
        actions.Children.Add(revoke);
        actions.Children.Add(refresh);

        _permissionList = new ListBox { ItemsSource = _permissions, Margin = new Thickness(0, 12, 0, 0) };
        _permissionList.ItemTemplate = new FuncDataTemplate<PermissionRow>((row, _) =>
            new StackPanel
            {
                Margin = new Thickness(8, 7),
                Children =
                {
                    new TextBlock { Text = row.Title, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                    new TextBlock { Text = row.Detail, FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap }
                }
            }, true);

        _status = new TextBlock
        {
            Text = "正在读取分享权限…",
            FontSize = 12,
            Foreground = UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };

        Content = new Grid
        {
            Margin = new Thickness(26),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Children =
            {
                new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "分享管理", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                        new TextBlock { Text = itemName, FontSize = 12, Foreground = UiTheme.Muted, Margin = new Thickness(0, 5, 0, 0) }
                    }
                },
                Place(actions, 1),
                Place(new TextBlock { Text = "当前权限", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(0, 18, 0, 0) }, 2),
                Place(_permissionList, 3),
                Place(_status, 4)
            }
        };

        Opened += async (_, _) => await LoadAsync();
    }

    private static Control Place(Control control, int row)
    {
        Grid.SetRow(control, row);
        return control;
    }

    private static Button Button(string text, Func<Task> action)
    {
        var button = new Button { Content = text, Padding = new Thickness(12, 6), Margin = new Thickness(0, 8, 8, 0) };
        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            try { await action(); }
            finally { button.IsEnabled = true; }
        };
        return button;
    }

    private async Task LoadAsync()
    {
        try
        {
            _status.Text = "正在读取分享权限…";
            var permissions = await _client.GetPermissionsAsync(_itemId);
            _permissions.Clear();
            foreach (var permission in permissions)
            {
                _permissions.Add(PermissionRow.From(permission));
            }

            _status.Text = permissions.Count == 0
                ? "当前没有分享权限。可以创建链接或邀请权限。"
                : $"共 {permissions.Count} 项权限。";
        }
        catch (Exception ex)
        {
            _status.Text = "读取分享权限失败：" + UserFacingError.From(ex);
        }
    }

    private async Task CreateLinkAsync(string type, string scope)
    {
        try
        {
            _status.Text = "正在创建分享链接…";
            DateTimeOffset? expiration = _expiration.SelectedIndex switch
            {
                1 => DateTimeOffset.Now.AddDays(1),
                2 => DateTimeOffset.Now.AddDays(7),
                3 => DateTimeOffset.Now.AddDays(30),
                _ => null
            };
            var password = string.IsNullOrWhiteSpace(_password.Text) ? null : _password.Text.Trim();
            var link = await _client.CreateShareLinkAsync(_itemId, type, scope, expiration, password);
            var url = link.Link?.WebUrl;
            if (!string.IsNullOrWhiteSpace(url) && Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(url);
            }

            _status.Text = string.IsNullOrWhiteSpace(url)
                ? "分享链接已创建，但 OneDrive 未返回链接地址。"
                : "分享链接已创建并复制到剪贴板：" + url;
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _status.Text = "创建分享链接失败：" + UserFacingError.From(ex);
        }
    }

    private async Task CopySelectedAsync()
    {
        if (_permissionList.SelectedItem is PermissionRow { Url: { Length: > 0 } url } && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(url);
            _status.Text = "链接已复制。";
        }
        else
        {
            _status.Text = "请选择一项带链接的权限。";
        }
    }

    private async Task RevokeSelectedAsync()
    {
        if (_permissionList.SelectedItem is not PermissionRow row)
        {
            _status.Text = "请先选择要取消的权限。";
            return;
        }

        try
        {
            await _client.RemovePermissionAsync(_itemId, row.Id);
            _status.Text = "权限已取消。";
            await LoadAsync();
        }
        catch (Exception ex)
        {
            _status.Text = "取消权限失败：" + UserFacingError.From(ex);
        }
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));

    private sealed record PermissionRow(string Id, string Title, string Detail, string? Url)
    {
        public static PermissionRow From(DrivePermission permission)
        {
            var roles = permission.Roles.Count == 0 ? "权限未知" : string.Join(", ", permission.Roles);
            var identity = permission.GrantedToV2?.User ?? permission.GrantedTo?.User;
            var title = identity?.DisplayName ?? identity?.Email
                        ?? (permission.Link is null ? "用户权限" : $"分享链接 · {permission.Link.Type ?? "link"}");
            var detail = permission.Link is null
                ? roles
                : $"{roles} · {permission.Link.Scope ?? "scope"} · {permission.Link.WebUrl ?? "无链接地址"}";
            return new PermissionRow(permission.Id, title, detail, permission.Link?.WebUrl);
        }
    }
}
