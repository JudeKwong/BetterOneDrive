using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class UserDetailsWindow : Window
{
    public UserDetailsWindow(string accountName, string quotaText, string appVersion)
    {
        GlassWindows.Enable(this);
        Title = "BetterOneDrive — 用户详情";
        Width = 540;
        Height = 580;
        MinWidth = 480;
        MinHeight = 500;
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        var initial = string.IsNullOrWhiteSpace(accountName) ? "O" : accountName.Trim()[..1].ToUpperInvariant();
        var avatar = new Border
        {
            Width = 82,
            Height = 82,
            CornerRadius = new CornerRadius(41),
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = UiTheme.Accent,
            BorderBrush = UiTheme.AccentHover,
            BorderThickness = new Thickness(2),
            Child = new TextBlock
            {
                Text = initial,
                FontSize = 31,
                FontWeight = FontWeight.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };

        var info = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18),
            Margin = new Thickness(0, 22, 0, 18),
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    Row("账户", accountName),
                    Divider(),
                    Row("存储空间", quotaText),
                    Divider(),
                    Row("版本", appVersion)
                }
            }
        };

        var contentPanel = new StackPanel
        {
            Spacing = 0,
            Children =
            {
                new TextBlock { Text = "用户详情", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "账户与存储空间信息", FontSize = 12, Foreground = UiTheme.Muted, Margin = new Thickness(0, 4, 0, 0) },
                WithMargin(avatar, new Thickness(0, 24, 0, 0)),
                new TextBlock
                {
                    Text = accountName,
                    FontSize = 18,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = UiTheme.Text,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 12, 0, 0)
                },
                new TextBlock
                {
                    Text = "已通过 Microsoft 官方页面登录",
                    FontSize = 11.5,
                    Foreground = UiTheme.Muted,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 4, 0, 0)
                },
                info
            }
        };

        var close = new Button
        {
            Content = "关闭",
            Padding = new Thickness(18, 8),
            Background = UiTheme.SurfaceAlt,
            Foreground = UiTheme.Text,
            BorderThickness = new Thickness(1),
            BorderBrush = UiTheme.Border,
            CornerRadius = new CornerRadius(12)
        };
        close.Click += (_, _) => Close(false);
        var logout = new Button
        {
            Content = "退出登录",
            Padding = new Thickness(18, 8),
            Background = UiTheme.DangerSoft,
            Foreground = UiTheme.Danger,
            BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(12)
        };
        logout.Click += (_, _) => Close(true);
        var footer = new Border
        {
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 16, 0, 0),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Spacing = 8,
                Children = { close, logout }
            }
        };

        Content = new Grid
        {
            Margin = new Thickness(28),
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children =
            {
                new ScrollViewer
                {
                    Content = contentPanel,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
                },
                PlaceFooter(footer)
            }
        };
    }

    private static Control Row(string label, string value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("112,*") };
        grid.Children.Add(new TextBlock { Text = label, Foreground = UiTheme.Muted, FontSize = 12 });
        var text = new TextBlock
        {
            Text = value,
            Foreground = UiTheme.Text,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        return grid;
    }

    private static Control Divider() => new Border { Height = 1, Background = UiTheme.Border };

    private static Control WithMargin(Control control, Thickness margin)
    {
        control.Margin = margin;
        return control;
    }

    private static Control PlaceFooter(Control control)
    {
        Grid.SetRow(control, 1);
        return control;
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}
