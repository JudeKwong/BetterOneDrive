using System;
using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Large, read-only file details window. It is opened only from the toolbar button or the
/// context menu; selecting a row never opens it on its own.
/// </summary>
internal sealed class FileDetailsWindow : Window
{
    public FileDetailsWindow(FileDetailsInfo details)
    {
        GlassWindows.Enable(this, 8);
        Title = "文件详情 — " + details.Name;
        Width = 760;
        Height = 620;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = UiTheme.Backdrop;
        ExtendClientAreaToDecorationsHint = true;
        ExtendClientAreaChromeHints = Avalonia.Platform.ExtendClientAreaChromeHints.NoChrome;
        ExtendClientAreaTitleBarHeightHint = 44;

        var preview = new Border
        {
            Width = 200,
            Height = 200,
            CornerRadius = new CornerRadius(12),
            Background = UiTheme.GlassInset,
            ClipToBounds = true
        };

        var previewContent = new Grid();
        if (details.Thumbnail is not null)
        {
            previewContent.Children.Add(new Image
            {
                Source = details.Thumbnail,
                Stretch = Stretch.Uniform,
                Margin = new Thickness(8)
            });
        }
        else
        {
            previewContent.Children.Add(new Avalonia.Controls.Shapes.Path
            {
                Data = details.Icon,
                Fill = details.IconBrush,
                Width = 64,
                Height = 64,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
        }

        preview.Child = previewContent;

        var meta = new StackPanel
        {
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center
        };
        meta.Children.Add(new TextBlock
        {
            Text = details.Name,
            FontSize = 22,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            TextWrapping = TextWrapping.Wrap
        });
        meta.Children.Add(new TextBlock
        {
            Text = details.TypeLabel,
            FontSize = 13,
            Foreground = UiTheme.AccentText
        });
        meta.Children.Add(new TextBlock
        {
            Text = details.DetailLine,
            FontSize = 12.5,
            Foreground = UiTheme.SecondaryText,
            TextWrapping = TextWrapping.Wrap
        });

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("200,*")
        };
        meta.Margin = new Thickness(24, 0, 0, 0);
        header.Children.Add(preview);
        Grid.SetColumn(meta, 1);
        header.Children.Add(meta);

        var info = new StackPanel { Spacing = 11 };
        info.Children.Add(InfoRow("类型", details.TypeLabel));
        info.Children.Add(InfoRow("大小", details.SizeText));
        info.Children.Add(InfoRow("修改日期", details.ModifiedText));
        info.Children.Add(InfoRow("创建日期", details.CreatedText));
        info.Children.Add(InfoRow("位置", details.Location));

        var infoCard = new Border
        {
            Background = UiTheme.GlassInset,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(20, 16),
            Child = info
        };

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        if (!string.IsNullOrWhiteSpace(details.WebUrl))
        {
            var openInBrowser = new Button
            {
                Content = "在浏览器中打开",
                Height = 30,
                Padding = new Thickness(14, 0)
            };
            openInBrowser.Click += (_, _) => OpenUrl(details.WebUrl);
            actions.Children.Add(openInBrowser);
        }

        var close = new Button
        {
            Content = "关闭",
            Width = 88,
            Height = 30,
            Padding = new Thickness(14, 0)
        };
        close.Classes.Add("primary");
        close.Click += (_, _) => Close();
        actions.Children.Add(close);

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"),
            Margin = new Thickness(24, 20, 24, 18)
        };
        body.Children.Add(header);
        infoCard.Margin = new Thickness(0, 18, 0, 0);
        Grid.SetRow(infoCard, 1);
        body.Children.Add(infoCard);
        actions.Margin = new Thickness(0, 18, 0, 0);
        Grid.SetRow(actions, 3);
        body.Children.Add(actions);

        var shell = new Grid { RowDefinitions = new RowDefinitions("44,*") };
        shell.Children.Add(BuildTitleBar());
        Grid.SetRow(body, 1);
        shell.Children.Add(body);

        Content = new Border
        {
            Background = UiTheme.Backdrop,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = shell
        };

        Opened += (_, _) => NativeWindowChrome.Apply(this);

        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        };
    }

    private Control BuildTitleBar()
    {
        var closeButton = new Button
        {
            Width = 46,
            Height = 32,
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M 1 1 L 9 9 M 9 1 L 1 9"),
                Width = 10,
                Height = 10,
                Stretch = Stretch.Uniform,
                StrokeThickness = 1.4
            }
        };
        closeButton.Classes.Add("caption");
        closeButton.Classes.Add("close");
        AutomationProperties.SetName(closeButton, "关闭文件详情");
        closeButton.Click += (_, _) => Close();

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(18, 0, 8, 0)
        };
        grid.Children.Add(new TextBlock
        {
            Text = "文件详情",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            VerticalAlignment = VerticalAlignment.Center
        });
        Grid.SetColumn(closeButton, 1);
        grid.Children.Add(closeButton);

        var bar = new Border
        {
            Height = 44,
            Background = Brushes.Transparent,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = grid
        };
        bar.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
        return bar;
    }

    private static Control InfoRow(string label, string value)
    {
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("96,*")
        };
        row.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 12.5,
            Foreground = UiTheme.SecondaryText,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 12, 0)
        });
        var text = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(value) ? "—" : value,
            FontSize = 12.5,
            Foreground = UiTheme.Text,
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        return row;
    }

    private static void OpenUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url))
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
    }
}