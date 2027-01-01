using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Small always-on-top window that turns a drop into an upload to the current OneDrive folder.</summary>
internal sealed class UploadDropWindow : Window
{
    private readonly TextBlock _status = new() { Text = "把文件或文件夹拖到这里，即可上传到 OneDrive 当前文件夹。", FontSize = 12, Foreground = UiTheme.SecondaryText, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly Border _dropArea;
    private bool _busy;

    public UploadDropWindow()
    {
        Title = "BetterOneDrive — 上传投放窗";
        Width = 340;
        Height = 210;
        CanResize = false;
        ShowInTaskbar = false;
        Topmost = true;
        Background = UiTheme.Background;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(60, 80);
        WindowStartupLocation = WindowStartupLocation.Manual;

        _dropArea = new Border
        {
            Background = UiTheme.SurfaceAlt,
            BorderBrush = UiTheme.Accent,
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(16),
            Margin = new Thickness(12),
            Padding = new Thickness(14),
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = "拖放到这里上传", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, HorizontalAlignment = HorizontalAlignment.Center },
                    _status
                }
            }
        };
        Content = _dropArea;

        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        Closing += (_, e) =>
        {
            // The dialog service owns this window; closing only hides it.
            e.Cancel = true;
            Hide();
        };
    }

    public Func<IReadOnlyList<string>, Task>? Upload { get; set; }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.Data.GetFiles()?.Any() == true ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var paths = e.Data.GetFiles()
            ?.Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();
        e.Handled = true;
        if (paths is not { Count: > 0 } || Upload is null || _busy)
        {
            return;
        }

        _busy = true;
        _status.Text = $"正在提交 {paths.Count} 个项目上传…";
        try
        {
            await Upload(paths);
            _status.Text = $"已提交 {paths.Count} 个项目，进度见主窗口的传输任务。";
        }
        catch (Exception ex)
        {
            _status.Text = "上传失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }
}
