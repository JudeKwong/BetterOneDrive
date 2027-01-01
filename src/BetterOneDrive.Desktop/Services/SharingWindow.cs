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
    private readonly Action<ShareLink>? _onLinkCreated;

    public SharingWindow(IOneDriveClient client, string itemId, string itemName, Action<ShareLink>? onLinkCreated = null)
    {
        GlassWindows.Enable(this);
        _client = client;
        _itemId = itemId;
        _itemName = itemName;
        _onLinkCreated = onLinkCreated;
        Title = "BetterOneDrive — 分享管理";
        Width = 760;
        Height = 620;
        MinWidth = 620;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Backdrop;

        _expiration = new ComboBox
        {
            ItemsSource = new[] { "永久", "1 天", "7 天", "30 天" },
            SelectedIndex = 0,
            Width = 100
        };
        _password = new TextBox { Watermark = "可选的访问密码", Width = 190 };
        var createView = ActionButton("创建查看链接", async () => await CreateLinkAsync("view", "anonymous"), "primary");
        var createEdit = ActionButton("创建编辑链接", async () => await CreateLinkAsync("edit", "anonymous"), "secondary");
        var createOrganization = ActionButton("组织内查看", async () => await CreateLinkAsync("view", "organization"), "secondary");
        var copy = ActionButton("复制所选链接", async () => await CopySelectedAsync(), "secondary");
        var revoke = ActionButton("取消所选权限", async () => await RevokeSelectedAsync(), "dangerGhost");
        var refresh = ActionButton("刷新", async () => await LoadAsync(), "secondary");

        static Control Field(string label, Control control)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            var group = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = label, FontSize = 11.5, Foreground = UiTheme.Muted },
                    control
                }
            };
            return group;
        }

        var options = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            Children = { Field("链接有效期", _expiration), Field("访问密码", _password) }
        };
        var createRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { createView, createEdit, createOrganization }
        };
        var createCard = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(16, 14),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new StackPanel
                    {
                        Spacing = 3,
                        Children =
                        {
                            new TextBlock { Text = "创建分享链接", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                            new TextBlock { Text = "链接创建后会自动复制到剪贴板。", FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap }
                        }
                    },
                    options,
                    createRow
                }
            }
        };

        _permissionList = new ListBox
        {
            ItemsSource = _permissions,
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(4),
            MinHeight = 120
        };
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

        var permissionActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children = { copy, revoke, refresh }
        };
        var permissionHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(0, 18, 0, 8)
        };
        permissionHeader.Children.Add(new TextBlock
        {
            Text = "当前权限",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(permissionActions, 1);
        permissionHeader.Children.Add(permissionActions);

        Content = new Grid
        {
            Margin = new Thickness(26, 24, 26, 20),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            Children =
            {
                new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        UiTheme.WindowTitle("分享管理"),
                        UiTheme.WindowSubtitle(itemName)
                    }
                },
                Place(createCard, 1),
                Place(permissionHeader, 2),
                Place(_permissionList, 3),
                Place(_status, 4)
            }
        };
        createCard.Margin = new Thickness(0, 16, 0, 0);
        _status.Margin = new Thickness(0, 10, 0, 0);

        Opened += async (_, _) => await LoadAsync();
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
            {
                Close();
            }
        };
    }

    private static Control Place(Control control, int row)
    {
        Grid.SetRow(control, row);
        return control;
    }

    private static Button ActionButton(string text, Func<Task> action, string styleClass)
    {
        var button = new Button { Content = text, MinHeight = 30 };
        button.Classes.Add(styleClass);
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
            if (link.Link is not null)
            {
                _onLinkCreated?.Invoke(link);
            }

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
