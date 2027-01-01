using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Finds equal files by size + hash and lets the user move chosen copies to the OneDrive recycle bin.</summary>
internal sealed class DuplicateCleanupWindow : Window
{
    private readonly StorageAnalysisService _service;
    private readonly IOneDriveClient _client;
    private readonly string _rootPath;
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.SecondaryText, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _summary = new() { FontSize = 13, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap };
    private readonly ProgressBar _progress = new() { IsIndeterminate = true, Height = 4, IsVisible = false, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _groupsPanel = new() { Spacing = 12, Margin = new Thickness(22, 12, 22, 24) };
    private readonly Button _deleteButton;
    private readonly Button _rescanButton;
    private List<DuplicateGroup> _groups = [];
    private readonly List<(DuplicateGroup Group, DuplicateFileRow Row)> _rows = [];
    private CancellationTokenSource? _cts;

    public DuplicateCleanupWindow(StorageAnalysisService service, IOneDriveClient client, string rootPath)
    {
        _service = service;
        _client = client;
        _rootPath = rootPath;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 重复文件清理";
        Width = 980;
        Height = 760;
        MinWidth = 760;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        _rescanButton = new Button { Content = "重新扫描", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        _rescanButton.Click += async (_, _) => await RunAsync();
        _deleteButton = new Button { Content = "删除勾选的副本", Padding = new Thickness(14, 6), Classes = { "primary" }, IsEnabled = false };
        _deleteButton.Click += async (_, _) => await DeleteCheckedAsync();
        var close = new Button { Content = "关闭", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(_rescanButton);
        actions.Children.Add(_deleteButton);
        actions.Children.Add(close);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = "重复文件清理", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "按文件大小与 OneDrive 哈希分组；默认每组保留第一份。删除只移入 OneDrive 回收站，可从回收站恢复。", FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap }
            }
        });
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 14), Child = header };
        var statusPanel = new StackPanel { Margin = new Thickness(22, 10, 22, 0), Spacing = 4, Children = { _summary, _status, _progress } };
        var scroll = new ScrollViewer { Content = _groupsPanel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        root.Children.Add(headerBorder);
        Grid.SetRow(statusPanel, 1);
        root.Children.Add(statusPanel);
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
        _rescanButton.IsEnabled = false;
        _deleteButton.IsEnabled = false;
        _groupsPanel.Children.Clear();
        _rows.Clear();
        _groups = [];
        _summary.Text = string.Empty;
        _status.Text = "正在扫描整个 OneDrive 目录树…";
        try
        {
            var scanProgress = new Progress<StorageScanProgress>(value =>
                _status.Text = $"正在扫描… {value.FoldersScanned} 个文件夹，{value.FilesFound} 个文件");
            var snapshot = await _service.ScanAsync(_rootPath, scanProgress, token);
            _status.Text = "正在比对大小与哈希…";
            var hashProgress = new Progress<StorageScanProgress>(value =>
                _status.Text = $"正在补全哈希 {value.FoldersScanned} 个文件…");
            _groups = (await _service.FindDuplicatesAsync(snapshot, hashProgress, token)).ToList();
            RenderGroups();
        }
        catch (OperationCanceledException)
        {
            _status.Text = "扫描已取消。";
        }
        catch (Exception ex)
        {
            _status.Text = "扫描失败：" + ex.Message;
        }
        finally
        {
            _progress.IsVisible = false;
            _rescanButton.IsEnabled = true;
            UpdateDeleteState();
        }
    }

    private void RenderGroups()
    {
        _groupsPanel.Children.Clear();
        _rows.Clear();
        var totalReclaim = _groups.Sum(group => group.ReclaimableBytes);
        var totalFiles = _groups.Sum(group => group.Files.Count);
        _summary.Text = _groups.Count == 0
            ? "没有发现内容完全相同的文件。"
            : $"发现 {_groups.Count} 组重复，共 {totalFiles} 个文件；按每组保留一份计算可释放约 {FileSizeFormatter.Format(totalReclaim)}。";
        _status.Text = _groups.Count == 0
            ? "只有大小与哈希都相同的文件才会被归为一组。"
            : "已默认勾选每组第一份以外的副本；可随时取消勾选以保留更多份。";

        var rendered = 0;
        foreach (var group in _groups)
        {
            if (rendered++ >= 200)
            {
                _groupsPanel.Children.Add(Note("重复组较多，仅显示前 200 组；可以重新扫描或分批清理后再次扫描。"));
                break;
            }

            var card = new Border
            {
                Background = UiTheme.Surface,
                BorderBrush = UiTheme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10)
            };
            var cardPanel = new StackPanel { Spacing = 6 };
            cardPanel.Children.Add(new TextBlock
            {
                Text = $"{group.Files.Count} 个相同文件 · 每个 {FileSizeFormatter.Format(group.Size)} · 可释放 {FileSizeFormatter.Format(group.ReclaimableBytes)} · {(group.Algorithm == "sha1" ? "SHA-1" : "QuickXor")}",
                FontSize = 12.5,
                FontWeight = FontWeight.SemiBold,
                Foreground = UiTheme.Text
            });
            var first = true;
            foreach (var file in group.Files)
            {
                var row = new DuplicateFileRow(file, Delete: !first);
                first = false;
                var check = new CheckBox
                {
                    Content = file.Path,
                    IsChecked = row.Delete,
                    FontSize = 12,
                    Foreground = UiTheme.Text
                };
                ToolTip.SetTip(check, file.Path);
                var capturedRow = row;
                check.IsCheckedChanged += (_, _) =>
                {
                    capturedRow.Delete = check.IsChecked == true;
                    UpdateDeleteState();
                };
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                line.Children.Add(check);
                var meta = new TextBlock
                {
                    Text = (file.Modified?.ToLocalTime().ToString("yyyy-MM-dd") ?? "—") + (row.Delete ? "  · 默认移除" : "  · 默认保留"),
                    FontSize = 11,
                    Foreground = UiTheme.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetColumn(meta, 1);
                meta.Margin = new Thickness(10, 0, 0, 0);
                line.Children.Add(meta);
                cardPanel.Children.Add(line);
                _rows.Add((group, row));
            }

            card.Child = cardPanel;
            _groupsPanel.Children.Add(card);
        }
    }

    private void UpdateDeleteState()
    {
        var count = _rows.Count(row => row.Row.Delete);
        _deleteButton.IsEnabled = count > 0;
        _deleteButton.Content = count > 0 ? $"删除勾选的 {count} 个副本" : "删除勾选的副本";
    }

    private async Task DeleteCheckedAsync()
    {
        var checkedRows = _rows.Where(row => row.Row.Delete).ToList();
        if (checkedRows.Count == 0)
        {
            return;
        }

        var bytes = checkedRows.Sum(row => row.Row.File.Size);
        var dialog = new ConfirmDialog(
            "移除重复文件",
            $"将把勾选的 {checkedRows.Count} 个文件移入 OneDrive 回收站，预计释放 {FileSizeFormatter.Format(bytes)}。\n\n不会永久删除，可在 OneDrive 回收站中还原。",
            "移入回收站",
            destructive: true);
        var confirmed = await dialog.ShowDialog<bool>(this);
        if (!confirmed)
        {
            return;
        }

        _deleteButton.IsEnabled = false;
        _rescanButton.IsEnabled = false;
        _progress.IsVisible = true;
        var removed = 0;
        var failed = 0;
        var removedBytes = 0L;
        try
        {
            foreach (var (group, row) in checkedRows)
            {
                _status.Text = $"正在移入回收站：{row.File.Path}";
                try
                {
                    await _client.DeleteAsync(row.File.Id);
                    removed++;
                    removedBytes += row.File.Size;
                    group.Files.Remove(row.File);
                }
                catch (Exception ex)
                {
                    failed++;
                    _status.Text = "删除失败：" + row.File.Path + " · " + ex.Message;
                }
            }

            _groups = _groups.Where(group => group.Files.Count > 1).ToList();
            RenderGroups();
            _status.Text = $"已移入回收站 {removed} 个文件（{FileSizeFormatter.Format(removedBytes)}）"
                           + (failed > 0 ? $"，{failed} 个失败。" : "。");
        }
        finally
        {
            _progress.IsVisible = false;
            _rescanButton.IsEnabled = true;
            UpdateDeleteState();
        }
    }

    private static TextBlock Note(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Foreground = UiTheme.Muted,
        TextWrapping = TextWrapping.Wrap
    };

    private sealed class DuplicateFileRow
    {
        public DuplicateFileRow(RemoteFileEntry file, bool Delete)
        {
            File = file;
            this.Delete = Delete;
        }

        public RemoteFileEntry File { get; }

        public bool Delete { get; set; }
    }
}
