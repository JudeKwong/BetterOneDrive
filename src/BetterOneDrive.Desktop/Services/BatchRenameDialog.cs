using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Rule-based batch rename with a live preview; returns the number of successfully renamed files.</summary>
internal sealed class BatchRenameDialog : Window
{
    private readonly IOneDriveClient _client;
    private readonly IReadOnlyList<BatchRenameItem> _items;
    private readonly TextBox _prefix = new() { Watermark = "前缀" };
    private readonly TextBox _suffix = new() { Watermark = "后缀" };
    private readonly TextBox _find = new() { Watermark = "要查找的文本（留空不替换）" };
    private readonly TextBox _replace = new() { Watermark = "替换为" };
    private readonly CheckBox _regex = new() { Content = "使用正则表达式" };
    private readonly TextBox _pattern = new() { Watermark = "整名格式，如 {name}-{n}；占位符 {name} {n} {ext}" };
    private readonly CheckBox _useNumber = new() { Content = "追加序号" };
    private readonly TextBox _numberStart = new() { Text = "1", Width = 70 };
    private readonly TextBox _padding = new() { Text = "3", Width = 70 };
    private readonly TextBox _newExtension = new() { Watermark = "留空保留原扩展名；填 . 移除扩展名" };
    private readonly StackPanel _previewPanel = new() { Spacing = 3 };
    private readonly TextBlock _status = new() { FontSize = 12, Foreground = UiTheme.AccentText, TextWrapping = TextWrapping.Wrap };
    private readonly Button _apply;
    private BatchRenamePlan _plan = new();
    private bool _executing;

    public BatchRenameDialog(IOneDriveClient client, IReadOnlyList<BatchRenameItem> items)
    {
        _client = client;
        _items = items;
        GlassWindows.Enable(this, 8);
        Title = "BetterOneDrive — 批量重命名";
        Width = 820;
        Height = 720;
        MinWidth = 640;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;

        _apply = new Button { Content = "执行重命名", Padding = new Thickness(14, 6), Classes = { "primary" }, IsEnabled = false };
        _apply.Click += async (_, _) => await ExecuteAsync();
        var close = new Button { Content = "取消", Padding = new Thickness(14, 6), Classes = { "secondary" } };
        close.Click += (_, _) => Close(0);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(close);
        actions.Children.Add(_apply);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = $"批量重命名 · 已选 {items.Count} 个文件", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text },
                new TextBlock { Text = "先应用查找 / 替换，再套用格式模板或前缀、后缀与序号；预览确认后再执行。", FontSize = 11.5, Foreground = UiTheme.Muted }
            }
        });
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        var headerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(22, 14), Child = header };

        static Control Field(string label, Control control)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("130,*") };
            grid.Children.Add(new TextBlock { Text = label, FontSize = 12.5, Foreground = UiTheme.SecondaryText, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(control, 1);
            control.Margin = new Thickness(10, 0, 0, 0);
            grid.Children.Add(control);
            return grid;
        }

        var options = new StackPanel { Spacing = 8, Margin = new Thickness(22, 14, 22, 6) };
        options.Children.Add(Field("前缀", _prefix));
        options.Children.Add(Field("后缀", _suffix));
        options.Children.Add(Field("查找", _find));
        options.Children.Add(Field("替换为", _replace));
        options.Children.Add(_regex);
        options.Children.Add(Field("格式模板", _pattern));
        var numberRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center };
        numberRow.Children.Add(_useNumber);
        numberRow.Children.Add(new TextBlock { Text = "起始", FontSize = 12, Foreground = UiTheme.SecondaryText, VerticalAlignment = VerticalAlignment.Center });
        numberRow.Children.Add(_numberStart);
        numberRow.Children.Add(new TextBlock { Text = "位数", FontSize = 12, Foreground = UiTheme.SecondaryText, VerticalAlignment = VerticalAlignment.Center });
        numberRow.Children.Add(_padding);
        options.Children.Add(numberRow);
        options.Children.Add(Field("新扩展名", _newExtension));
        options.Children.Add(_status);

        var previewTitle = new TextBlock { Text = "预览", FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(22, 6, 22, 4) };
        var scroll = new ScrollViewer { Content = _previewPanel, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Margin = new Thickness(22, 0, 14, 14) };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*") };
        root.Children.Add(headerBorder);
        Grid.SetRow(options, 1);
        root.Children.Add(options);
        Grid.SetRow(previewTitle, 2);
        root.Children.Add(previewTitle);
        Grid.SetRow(scroll, 3);
        root.Children.Add(scroll);
        Content = root;

        _prefix.TextChanged += (_, _) => RefreshPreview();
        _suffix.TextChanged += (_, _) => RefreshPreview();
        _find.TextChanged += (_, _) => RefreshPreview();
        _replace.TextChanged += (_, _) => RefreshPreview();
        _pattern.TextChanged += (_, _) => RefreshPreview();
        _newExtension.TextChanged += (_, _) => RefreshPreview();
        _numberStart.TextChanged += (_, _) => RefreshPreview();
        _padding.TextChanged += (_, _) => RefreshPreview();
        _regex.IsCheckedChanged += (_, _) => RefreshPreview();
        _useNumber.IsCheckedChanged += (_, _) => RefreshPreview();
        Opened += (_, _) => RefreshPreview();
    }

    private BatchRenameRule BuildRule()
    {
        int? start = null;
        if (_useNumber.IsChecked == true && int.TryParse(_numberStart.Text?.Trim(), out var parsedStart))
        {
            start = parsedStart;
        }

        return new BatchRenameRule
        {
            Prefix = _prefix.Text ?? string.Empty,
            Suffix = _suffix.Text ?? string.Empty,
            Find = string.IsNullOrEmpty(_find.Text) ? null : _find.Text,
            Replacement = _replace.Text ?? string.Empty,
            UseRegex = _regex.IsChecked == true,
            Pattern = string.IsNullOrWhiteSpace(_pattern.Text) ? null : _pattern.Text,
            NumberStart = start,
            NumberPadding = int.TryParse(_padding.Text?.Trim(), out var padding) ? Math.Clamp(padding, 1, 12) : 3,
            NewExtension = _newExtension.Text
        };
    }

    private void RefreshPreview()
    {
        if (_executing)
        {
            return;
        }

        _plan = BatchRenamePlanner.Plan(_items.Select(item => item.Name).ToList(), BuildRule());
        _previewPanel.Children.Clear();
        for (var index = 0; index < _plan.Items.Count; index++)
        {
            var item = _plan.Items[index];
            var isError = item.HasError;
            var text = isError
                ? $"{item.OldName}  →  无法重命名：{item.Error}"
                : item.Changed ? $"{item.OldName}  →  {item.NewName}" : $"{item.OldName}  （不变）";
            _previewPanel.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = isError ? UiTheme.Danger : item.Changed ? UiTheme.Text : UiTheme.Muted,
                TextWrapping = TextWrapping.Wrap
            });
        }

        _status.Text = _plan.HasErrors
            ? $"有 {_plan.Items.Count(item => item.HasError)} 个名称无效或重复，请调整规则。"
            : _plan.ChangedCount == 0 ? "规则没有改变任何文件名。" : $"将重命名 {_plan.ChangedCount} / {_items.Count} 个文件。";
        _apply.IsEnabled = !_plan.HasErrors && _plan.ChangedCount > 0 && !_executing;
    }

    private async Task ExecuteAsync()
    {
        if (_executing || _plan.HasErrors || _plan.ChangedCount == 0)
        {
            return;
        }

        _executing = true;
        _apply.IsEnabled = false;
        var renamed = 0;
        var failed = 0;
        string? lastError = null;
        try
        {
            foreach (var item in _plan.Items.Where(item => item.Changed && !item.HasError))
            {
                _status.Text = $"正在重命名 {item.OldName} → {item.NewName}…";
                try
                {
                    await _client.RenameAsync(_items[item.Index].Id, item.NewName);
                    renamed++;
                }
                catch (Exception ex)
                {
                    failed++;
                    lastError = ex.Message;
                }
            }

            _status.Text = failed == 0 ? $"已重命名 {renamed} 个文件。" : $"已重命名 {renamed} 个，{failed} 个失败：{lastError}";
            if (failed == 0)
            {
                Close(renamed);
            }
        }
        finally
        {
            _executing = false;
            if (IsVisible)
            {
                _apply.IsEnabled = true;
            }
        }
    }
}
