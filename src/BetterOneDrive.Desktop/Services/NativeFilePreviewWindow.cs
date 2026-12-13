using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class NativeFilePreviewWindow : Window, INavigationPreviewWindow
{
    public NativeFilePreviewWindow(
        FilePreviewRequest request,
        Bitmap? image,
        string? text,
        string? unsupportedMessage,
        Action? openWeb,
        bool hasPrevious,
        bool hasNext)
    {
        Title = "BetterOneDrive — 文件预览";
        Width = 940;
        Height = 720;
        MinWidth = 620;
        MinHeight = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        Background = UiTheme.Background;

        var title = new TextBlock
        {
            Text = request.FileName,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var subtitle = new TextBlock
        {
            Text = BuildSubtitle(request),
            FontSize = 11.5,
            Foreground = UiTheme.Muted,
            Margin = new Thickness(0, 3, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var headerText = new StackPanel { Children = { title, subtitle }, VerticalAlignment = VerticalAlignment.Center };
        var navigation = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (hasPrevious)
        {
            var previous = UiTheme.IconButton(IconoirIcons.Back, "上一项");
            previous.Click += (_, _) =>
            {
                NavigationResult = PreviewNavigationDirection.Previous;
                Close();
            };
            navigation.Children.Add(previous);
        }
        if (hasNext)
        {
            var next = UiTheme.IconButton(IconoirIcons.Forward, "下一项");
            next.Click += (_, _) =>
            {
                NavigationResult = PreviewNavigationDirection.Next;
                Close();
            };
            navigation.Children.Add(next);
        }

        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { headerText, navigation }
        };
        Grid.SetColumn(navigation, 1);
        var header = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12),
            Child = headerGrid
        };

        Control content;
        if (image is not null)
        {
            content = new Border
            {
                Background = Brushes.Black,
                Padding = new Thickness(14),
                Child = new Image
                {
                    Source = image,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
        }
        else if (!string.IsNullOrWhiteSpace(text))
        {
            content = new TextBox
            {
                Text = text,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
                FontSize = 12,
                Background = Brushes.Black,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(16),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Top
            };
        }
        else
        {
            content = new Border
            {
                Background = UiTheme.Surface,
                Padding = new Thickness(32),
                Child = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 10,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = unsupportedMessage ?? "此格式暂不支持内嵌预览。",
                            FontSize = 15,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = UiTheme.Text,
                            TextAlignment = TextAlignment.Center,
                            TextWrapping = TextWrapping.Wrap
                        },
                        new TextBlock
                        {
                            Text = "可下载文件后使用对应应用打开，或在 OneDrive 网页中打开。",
                            FontSize = 12,
                            Foreground = UiTheme.Muted,
                            TextAlignment = TextAlignment.Center,
                            TextWrapping = TextWrapping.Wrap
                        }
                    }
                }
            };
        }

        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Background = UiTheme.Surface,
            Margin = new Thickness(0, 1, 0, 0)
        };
        var hint = new TextBlock
        {
            Text = image is not null ? "图片预览" : !string.IsNullOrWhiteSpace(text) ? "文本预览（只读）" : "文件信息",
            FontSize = 11,
            Foreground = UiTheme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(18, 0, 0, 0)
        };
        var footerButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12)
        };
        if (openWeb is not null)
        {
            var openButton = new Button { Content = "在 OneDrive 中打开", Padding = new Thickness(14, 6), Classes = { "secondary" } };
            openButton.Click += (_, _) => openWeb();
            footerButtons.Children.Add(openButton);
        }

        footer.Children.Add(hint);
        footer.Children.Add(footerButtons);
        Grid.SetColumn(footerButtons, 1);
        var footerBorder = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = footer
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(header);
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        Grid.SetRow(footerBorder, 2);
        root.Children.Add(footerBorder);
        Content = root;
}

    public PreviewNavigationDirection? NavigationResult { get; private set; }

    private static string BuildSubtitle(FilePreviewRequest request)
    {
        return $"{FormatSize(request.Size)} · {Path.GetExtension(request.FileName).TrimStart('.').ToUpperInvariant()}";
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:F1} {units[unit]}";
    }

}
