using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Shows recorded sync runs and lets the user undo one run.</summary>
internal sealed class SyncHistoryWindow : Window
{
    private readonly SyncHistoryStore _history;
    private readonly SyncBackupStore _backups;
    private readonly IOneDriveClient _client;
    private readonly Action _onRolledBack;
    private readonly ListBox _runsList = new();
    private readonly StackPanel _opsPanel = new() { Spacing = 4 };
    private readonly TextBlock _detailTitle = new() { FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _detailSummary = new() { FontSize = 12, Foreground = UiTheme.SecondaryText, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.AccentText, TextWrapping = TextWrapping.Wrap };
    private readonly Button _rollbackButton;
    private IReadOnlyList<SyncRunRecord> _runs = [];
    private SyncRunRecord? _selectedRun;
    private IReadOnlyList<SyncOperationRecord> _selectedOperations = [];
    private bool _busy;

    public SyncHistoryWindow(SyncHistoryStore history, SyncBackupStore backups, IOneDriveClient client, Action onRolledBack)
    {
        _history = history;
        _backups = backups;
        _client = client;
        _onRolledBack = onRolledBack;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 同步历史与回滚";
        Width = 1020;
        Height = 740;
        MinWidth = 800;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        _rollbackButton = new Button { Content = "回滚此次同步…", Padding = new Thickness(14, 6), Classes = { "dangerGhost" }, IsEnabled = false };
        _rollbackButton.Click += async (_, _) => await RollbackSelectedAsync();
        var refresh = new Button { Content = "刷新", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        refresh.Click += (_, _) => Reload();
        var close = new Button { Content = "关闭", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close();
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(_rollbackButton);
        actions.Children.Add(refresh);
        actions.Children.Add(close);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = "同步历史与回滚", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "逐文件记录每次同步。回滚只撤销所选这一次运行：新上传的远端文件移入回收站，被覆盖的远端文件用版本历史恢复，新下载的本地文件删除，被覆盖的本地文件从备份恢复。", FontSize = 11.5, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap, MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left }
            }
        });
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 14), Child = header };

        _runsList.Width = 330;
        _runsList.Background = Brushes.Transparent;
        _runsList.BorderThickness = new Thickness(0);
        _runsList.ItemTemplate = new FuncDataTemplate<SyncRunRecord>((run, _) =>
        {
            var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 5) };
            panel.Children.Add(new TextBlock { Text = run.StartedAt.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  ·  " + run.DisplayStatus, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text });
            panel.Children.Add(new TextBlock { Text = $"↑{run.Uploaded} ↓{run.Downloaded} 跳过{run.Skipped} 冲突{run.Conflicts}", FontSize = 11, Foreground = UiTheme.SecondaryText });
            panel.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(run.RemotePath) ? "（网盘根目录）" : run.RemotePath, FontSize = 11, Foreground = UiTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis });
            return panel;
        }, true);
        _runsList.SelectionChanged += (_, _) =>
        {
            _selectedRun = _runsList.SelectedItem as SyncRunRecord;
            ShowSelectedRun();
        };

        var leftBorder = new Border { BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 8, 8, 8), Child = _runsList };
        var opsScroll = new ScrollViewer { Content = _opsPanel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
        var rightHost = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*") };
        rightHost.Children.Add(_detailTitle);
        Grid.SetRow(_detailSummary, 1);
        rightHost.Children.Add(_detailSummary);
        Grid.SetRow(_status, 2);
        rightHost.Children.Add(_status);
        var divider = new Border { Height = 1, Background = UiTheme.Border, Margin = new Thickness(0, 8, 0, 8) };
        Grid.SetRow(divider, 3);
        rightHost.Children.Add(divider);
        Grid.SetRow(opsScroll, 4);
        rightHost.Children.Add(opsScroll);
        rightHost.Margin = new Thickness(20, 14, 14, 16);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("350,*") };
        body.Children.Add(leftBorder);
        Grid.SetColumn(rightHost, 1);
        body.Children.Add(rightHost);

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        root.Children.Add(headerBorder);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Content = root;

        Opened += (_, _) => Reload();
        Closed += (_, _) => _onRolledBack();
    }

    private void Reload(string? selectRunId = null)
    {
        _runs = _history.ListRuns(null, 200);
        _runsList.ItemsSource = _runs;
        _runsList.SelectedItem = selectRunId is null
            ? _runs.FirstOrDefault()
            : _runs.FirstOrDefault(run => run.Id == selectRunId) ?? _runs.FirstOrDefault();
        if (_runs.Count == 0)
        {
            _detailTitle.Text = "还没有同步历史";
            _detailSummary.Text = "运行一次文件夹同步后，这里会显示逐文件的记录。";
            _opsPanel.Children.Clear();
            _status.Text = string.Empty;
            _rollbackButton.IsEnabled = false;
        }
    }

    private void ShowSelectedRun()
    {
        _opsPanel.Children.Clear();
        if (_selectedRun is null)
        {
            _rollbackButton.IsEnabled = false;
            return;
        }

        _selectedOperations = _history.GetOperations(_selectedRun.Id);
        _detailTitle.Text = $"{_selectedRun.LocalPath} ⇄ OneDrive / {_selectedRun.RemotePath}".TrimEnd(' ', '/');
        var lines = new List<string>
        {
            $"开始 {_selectedRun.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss} · 结束 {(_selectedRun.CompletedAt?.ToLocalTime().ToString("HH:mm:ss") ?? "—")} · {_selectedRun.DisplayStatus}",
            $"上传 {_selectedRun.Uploaded} · 下载 {_selectedRun.Downloaded} · 跳过 {_selectedRun.Skipped} · 冲突 {_selectedRun.Conflicts}"
        };
        if (!string.IsNullOrWhiteSpace(_selectedRun.Error))
        {
            lines.Add("错误：" + _selectedRun.Error);
        }

        if (_selectedRun.RolledBackAt is { } rolledBack)
        {
            lines.Add("上次回滚：" + rolledBack.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
        }

        _detailSummary.Text = string.Join("\n", lines);
        if (_selectedOperations.Count == 0)
        {
            _opsPanel.Children.Add(new TextBlock { Text = "这次运行没有逐文件操作记录（例如扫描阶段就失败或被取消）。", FontSize = 12, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap });
        }

        foreach (var operation in _selectedOperations)
        {
            var color = operation.RollbackState switch
            {
                SyncRollbackStates.RolledBack => UiTheme.Success,
                SyncRollbackStates.Failed => UiTheme.Danger,
                SyncRollbackStates.NotReversible => UiTheme.Warning,
                _ => UiTheme.SecondaryText
            };
            var stateText = operation.RollbackState switch
            {
                SyncRollbackStates.RolledBack => "已回滚",
                SyncRollbackStates.Failed => "回滚失败",
                SyncRollbackStates.NotReversible => "不可回滚",
                _ => operation.Kind == SyncOperationKinds.Failed ? "失败" : "可回滚"
            };
            var panel = new StackPanel { Spacing = 1, Margin = new Thickness(0, 3) };
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            head.Children.Add(new TextBlock { Text = operation.KindDisplay + " · " + operation.RelativePath, FontSize = 12.5, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis });
            var state = new TextBlock { Text = stateText, FontSize = 11, Foreground = color };
            Grid.SetColumn(state, 1);
            head.Children.Add(state);
            panel.Children.Add(head);
            if (!string.IsNullOrWhiteSpace(operation.RollbackMessage))
            {
                panel.Children.Add(new TextBlock { Text = operation.RollbackMessage, FontSize = 11, Foreground = UiTheme.Muted, TextWrapping = TextWrapping.Wrap });
            }

            _opsPanel.Children.Add(panel);
        }

        UpdateRollbackButton();
    }

    private void UpdateRollbackButton()
    {
        _rollbackButton.IsEnabled = !_busy && _selectedRun is not null && _selectedOperations.Any(operation =>
            operation.Kind != SyncOperationKinds.Failed
            && operation.RollbackState is SyncRollbackStates.Pending or SyncRollbackStates.Failed);
    }

    private async Task RollbackSelectedAsync()
    {
        if (_busy || _selectedRun is null)
        {
            return;
        }

        var run = _selectedRun;
        var pending = _selectedOperations.Count(operation =>
            operation.Kind != SyncOperationKinds.Failed
            && operation.RollbackState is SyncRollbackStates.Pending or SyncRollbackStates.Failed);
        if (pending == 0)
        {
            return;
        }

        var dialog = new ConfirmDialog(
            "回滚这次同步",
            $"将按相反顺序撤销这次同步记录的 {pending} 个操作：\n\n"
            + "· 新上传到 OneDrive 的文件 → 移入回收站\n"
            + "· 上传时被覆盖的远端文件 → 用 OneDrive 版本历史恢复（没有版本记录时无法恢复）\n"
            + "· 同步时新下载到本机的文件 → 从本机删除\n"
            + "· 下载时被覆盖的本地文件 → 从回滚备份恢复\n\n"
            + "之后对文件所做的其他修改不会被保留。是否继续？",
            "回滚",
            destructive: true);
        if (!await dialog.ShowDialog<bool>(this))
        {
            return;
        }

        _busy = true;
        UpdateRollbackButton();
        _status.Text = "正在回滚…";
        try
        {
            var service = new SyncRollbackService(_client, _history, _backups);
            var progress = new Progress<RollbackItemResult>(item =>
                _status.Text = $"{item.RelativePath}：{item.Message}");
            var result = await service.RollbackAsync(run.Id, progress);
            _status.Text = result.Status == SyncRunStatuses.RolledBack
                ? $"回滚完成：已恢复 {result.Restored} 个操作。"
                : $"部分回滚：已恢复 {result.Restored} 个，不可回滚 {result.NotReversible} 个，失败 {result.Failed} 个。详情见下方各操作的说明。";
            if (result.Items.Count == 0 && result.Status == "nothing-to-rollback")
            {
                _status.Text = "这次同步没有可回滚的操作。";
            }

            _onRolledBack();
            Reload(run.Id);
        }
        catch (Exception ex)
        {
            _status.Text = "回滚失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
            UpdateRollbackButton();
        }
    }
}
