using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class PreviewCacheSettingsWindow : Window
{
    private readonly IPreviewCacheService _cache;
    private readonly TextBlock _sizeText;
    private readonly TextBlock _statusText;
    private readonly Button _clearButton;

    public PreviewCacheSettingsWindow(IPreviewCacheService cache)
    {
        _cache = cache;
        Title = "BetterOneDrive — 设置";
        Width = 600;
        Height = 430;
        MinWidth = 520;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        Background = new SolidColorBrush(Color.Parse("#10151D"));

        var title = new TextBlock
        {
            Text = "设置",
            FontSize = 20,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#EDF2F9"))
        };
        var subtitle = new TextBlock
        {
            Text = "预览缓存",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#8FA0B8")),
            Margin = new Thickness(0, 4, 0, 0)
        };
        var header = new StackPanel { Children = { title, subtitle }, Margin = new Thickness(24, 22, 24, 16) };

        var pathLabel = new TextBlock
        {
            Text = "缓存目录",
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.Parse("#8FA0B8"))
        };
        var pathText = new TextBlock
        {
            Text = cache.RootDirectory,
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#D9E2F0")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 0)
        };
        _sizeText = new TextBlock
        {
            Text = "正在统计缓存…",
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#EDF2F9")),
            Margin = new Thickness(0, 18, 0, 0)
        };
        var note = new TextBlock
        {
            Text = "预览缓存会在软件关闭时自动清理。清理缓存不会删除 OneDrive 中的任何文件。",
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#8FA0B8")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 14, 0, 0)
        };
        _statusText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.Parse("#5CD68A")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };

        _clearButton = new Button
        {
            Content = "清理预览缓存",
            Padding = new Thickness(16, 7),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 18, 0, 0)
        };
        _clearButton.Click += async (_, _) => await ClearAsync();

        var close = new Button
        {
            Content = "关闭",
            Padding = new Thickness(16, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        close.Click += (_, _) => Close();

        var content = new StackPanel
        {
            Margin = new Thickness(24, 0, 24, 24),
            Spacing = 0,
            Children =
            {
                pathLabel,
                pathText,
                _sizeText,
                note,
                _clearButton,
                _statusText
            }
        };

        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Margin = new Thickness(24, 0, 24, 20),
            Children = { close }
        };
        Grid.SetColumn(close, 1);
        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Background = new SolidColorBrush(Color.Parse("#10151D"))
        };
        root.Children.Add(header);
        Grid.SetRow(content, 1);
        root.Children.Add(content);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;

        Opened += async (_, _) => await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        var info = await _cache.GetInfoAsync();
        _sizeText.Text = $"{FileSizeFormatter.Format(info.TotalBytes)} · {info.FileCount} 个缓存文件";
    }

    private async Task ClearAsync()
    {
        _clearButton.IsEnabled = false;
        _statusText.Foreground = new SolidColorBrush(Color.Parse("#8FA0B8"));
        _statusText.Text = "正在清理预览缓存…";
        try
        {
            await _cache.ClearAsync();
            await RefreshAsync();
            _statusText.Foreground = new SolidColorBrush(Color.Parse("#5CD68A"));
            _statusText.Text = "预览缓存已清理。";
        }
        catch (Exception ex)
        {
            _statusText.Foreground = new SolidColorBrush(Color.Parse("#F06A70"));
            _statusText.Text = "清理缓存失败：" + ex.Message;
        }
        finally
        {
            _clearButton.IsEnabled = true;
        }
    }
}