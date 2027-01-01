using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Read-only storage analysis: folder/type/month breakdown, large and stale files.</summary>
internal sealed class StorageAnalysisWindow : Window
{
    private readonly StorageAnalysisService _service;
    private readonly string _rootPath;
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.SecondaryText, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Height = 4, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _body = new() { Spacing = 18, Margin = new Thickness(22, 16, 22, 24) };
    private CancellationTokenSource? _cts;

    public StorageAnalysisWindow(StorageAnalysisService service, string rootPath)
    {
        _service = service;
        _rootPath = rootPath;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 存储空间分析";
        Width = 980;
        Height = 760;
        MinWidth = 760;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        var rescan = new Button { Content = "重新分析", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        rescan.Click += async (_, _) => await RunAsync();
        var close = new Button { Content = "关闭", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(rescan);
        actions.Children.Add(close);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = "存储空间分析", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "只读递归统计网盘根目录：文件夹与类型占用、大文件和长期未修改的文件", FontSize = 11.5, Foreground = UiTheme.Muted }
            }
        });
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerBorder = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(22, 14),
            Child = header
        };
        var statusBorder = new Border
        {
            Padding = new Thickness(22, 8, 22, 0),
            Child = new StackPanel { Children = { _status, _progress } }
        };
        var scroll = new ScrollViewer { Content = _body, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        root.Children.Add(headerBorder);
        Grid.SetRow(statusBorder, 1);
        root.Children.Add(statusBorder);
        Grid.SetRow(scroll, 2);
        root.Children.Add(scroll);
        Content = root;

        Opened += async (_, _) => await RunAsync();
        Closed += (_, _) => _cts?.Cancel();
    }

    private async Task RunAsync()
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _progress.IsVisible = true;
        _status.Text = "正在扫描 OneDrive 目录… 0 个文件夹";
        _body.Children.Clear();
        try
        {
            var progress = new Progress<StorageScanProgress>(value =>
                _status.Text = $"正在扫描 OneDrive 目录… 已扫描 {value.FoldersScanned} 个文件夹，发现 {value.FilesFound} 个文件");
            var snapshot = await _service.ScanAsync(_rootPath, progress, token);
            _status.Text = "正在汇总统计…";
            var report = StorageAnalysisService.Analyze(snapshot, DateTimeOffset.Now);
            Render(report);
            _status.Text = $"分析完成：{report.FileCount} 个文件，{report.FolderCount} 个文件夹，共 {FileSizeFormatter.Format(report.TotalBytes)}。"
                           + " 建议优先处理重复文件与长期未修改的大文件。";
        }
        catch (OperationCanceledException)
        {
            _status.Text = "分析已取消。";
        }
        catch (Exception ex)
        {
            _status.Text = "分析失败：" + ex.Message;
        }
        finally
        {
            _progress.IsVisible = false;
        }
    }

    private void Render(StorageReport report)
    {
        _body.Children.Clear();
        if (report.Snapshot.Truncated)
        {
            _body.Children.Add(Note("目录数量或文件数量超过扫描上限，以下统计只包含已扫描部分。"));
        }

        _body.Children.Add(SectionTitle("概览"));
        _body.Children.Add(new TextBlock
        {
            Text = $"总占用 {FileSizeFormatter.Format(report.TotalBytes)}  ·  {report.FileCount} 个文件  ·  {report.FolderCount} 个文件夹  ·  平均文件大小 {(report.FileCount > 0 ? FileSizeFormatter.Format(report.TotalBytes / report.FileCount) : "0 B")}",
            Foreground = UiTheme.Text,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });

        _body.Children.Add(SectionTitle("按类型占用"));
        AddBars(report.Categories.Select(item => (FileCategories.DisplayName(item.Category), item.TotalBytes, $"{item.FileCount} 个")));

        _body.Children.Add(SectionTitle("按修改月份（最近 12 个月）"));
        if (report.Months.Count == 0)
        {
            _body.Children.Add(Note("接口没有返回可用的修改时间。"));
        }
        else
        {
            AddBars(report.Months.Take(12).Select(item => (item.Month, item.TotalBytes, $"{item.FileCount} 个")));
        }

        _body.Children.Add(SectionTitle("文件夹占用（前 15 个）"));
        if (report.Folders.Count == 0)
        {
            _body.Children.Add(Note("根目录下没有子文件夹。"));
        }
        else
        {
            AddBars(report.Folders.Take(15).Select(item => (item.Path, item.TotalBytes, $"{item.FileCount} 个")));
        }

        _body.Children.Add(SectionTitle("大文件（前 20 个）"));
        if (report.LargeFiles.Count == 0)
        {
            _body.Children.Add(Note("没有文件。"));
        }
        else
        {
            foreach (var file in report.LargeFiles.Take(20))
            {
                _body.Children.Add(FileRow(file.Path, FileSizeFormatter.Format(file.Size), file.Modified?.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"));
            }
        }

        _body.Children.Add(SectionTitle("长期未修改（超过 180 天，前 20 个）"));
        _body.Children.Add(Note("可在 OneDrive 网页或文件管理器中确认后清理不再需要的内容；本窗口只读，不会删除任何文件。"));
        if (report.StaleFiles.Count == 0)
        {
            _body.Children.Add(Note("没有超过 180 天未修改的文件。"));
        }
        else
        {
            foreach (var file in report.StaleFiles.Take(20))
            {
                _body.Children.Add(FileRow(file.Path, FileSizeFormatter.Format(file.Size), file.Modified?.ToLocalTime().ToString("yyyy-MM-dd") ?? "—"));
            }
        }
    }

    private void AddBars(System.Collections.Generic.IEnumerable<(string Label, long Bytes, string Detail)> items)
    {
        var list = items.Where(item => item.Bytes > 0).ToList();
        if (list.Count == 0)
        {
            _body.Children.Add(Note("暂无数据。"));
            return;
        }

        var max = Math.Max(1, list.Max(item => item.Bytes));
        var panel = new StackPanel { Spacing = 7 };
        foreach (var (label, bytes, detail) in list)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("230,*,Auto") };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = UiTheme.Text,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            var bar = new ProgressBar { Value = bytes, Maximum = max, Height = 7, CornerRadius = new CornerRadius(3.5), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(bar, 1);
            bar.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(bar);
            var value = new TextBlock
            {
                Text = $"{FileSizeFormatter.Format(bytes)} · {detail}",
                FontSize = 11.5,
                Foreground = UiTheme.SecondaryText,
                MinWidth = 140,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(value, 2);
            value.Margin = new Thickness(12, 0, 0, 0);
            row.Children.Add(value);
            panel.Children.Add(row);
        }

        _body.Children.Add(panel);
    }

    private static Control FileRow(string path, string size, string date)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(0, 2) };
        var pathText = new TextBlock { Text = path, FontSize = 12, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis };
        ToolTip.SetTip(pathText, path);
        row.Children.Add(pathText);
        var sizeText = new TextBlock { Text = size, FontSize = 12, Foreground = UiTheme.SecondaryText, MinWidth = 90, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(sizeText, 1);
        sizeText.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(sizeText);
        var dateText = new TextBlock { Text = date, FontSize = 11.5, Foreground = UiTheme.Muted, MinWidth = 86, TextAlignment = TextAlignment.Right };
        Grid.SetColumn(dateText, 2);
        dateText.Margin = new Thickness(12, 0, 0, 0);
        row.Children.Add(dateText);
        return row;
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 13.5,
        FontWeight = FontWeight.SemiBold,
        Foreground = UiTheme.Text,
        Margin = new Thickness(0, 4, 0, -8)
    };

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = UiTheme.Muted,
        TextWrapping = TextWrapping.Wrap
    };
}
