using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>Searchable command list (Ctrl+K). Closes before executing the chosen command so follow-up dialogs can open.</summary>
internal sealed class CommandPaletteWindow : Window
{
    private readonly IReadOnlyList<PaletteCommand> _commands;
    private readonly TextBox _search = new() { Watermark = "输入命令名称，例如“上传”“截图”“同步历史”…", Margin = new Thickness(16, 14, 16, 8) };
    private readonly ListBox _list = new() { Margin = new Thickness(10, 0, 10, 12), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
    private readonly TextBlock _hint = new() { Text = "↑ ↓ 选择 · Enter 执行 · Esc 关闭", FontSize = 11, Foreground = UiTheme.Muted, Margin = new Thickness(18, 0, 0, 12) };

    public CommandPaletteWindow(IReadOnlyList<PaletteCommand> commands)
    {
        _commands = commands;
        Title = "BetterOneDrive — 命令面板";
        Width = 600;
        Height = 480;
        MinWidth = 480;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = false;
        Background = UiTheme.Background;
        GlassWindows.Enable(this, 8);

        _list.ItemTemplate = new FuncDataTemplate<PaletteCommand>((command, _) =>
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(6, 7) };
            var text = new StackPanel { Spacing = 1 };
            text.Children.Add(new TextBlock { Text = command.Title, FontSize = 13, Foreground = UiTheme.Text });
            text.Children.Add(new TextBlock { Text = command.Category, FontSize = 11, Foreground = UiTheme.Muted });
            grid.Children.Add(text);
            if (!string.IsNullOrWhiteSpace(command.Shortcut))
            {
                var shortcut = new TextBlock { Text = command.Shortcut, FontSize = 11, Foreground = UiTheme.Muted, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(shortcut, 1);
                shortcut.Margin = new Thickness(12, 0, 0, 0);
                grid.Children.Add(shortcut);
            }

            var arrow = new TextBlock { Text = "↵", FontSize = 12, Foreground = UiTheme.Muted, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(arrow, 2);
            arrow.Margin = new Thickness(12, 0, 0, 0);
            grid.Children.Add(arrow);
            return grid;
        }, true);

        _search.TextChanged += (_, _) => ApplyFilter();
        _search.KeyDown += OnKeyDown;
        _list.KeyDown += OnKeyDown;
        _list.DoubleTapped += (_, _) => ExecuteSelected();

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        var top = new StackPanel();
        top.Children.Add(new TextBlock { Text = "命令面板", FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, Margin = new Thickness(18, 14, 16, 0) });
        top.Children.Add(_search);
        root.Children.Add(top);
        Grid.SetRow(_list, 1);
        root.Children.Add(_list);
        Grid.SetRow(_hint, 2);
        root.Children.Add(_hint);
        Content = root;

        Opened += (_, _) =>
        {
            ApplyFilter();
            _search.Focus();
        };
    }

    private void ApplyFilter()
    {
        var query = _search.Text?.Trim() ?? string.Empty;
        var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var filtered = _commands
            .Where(command => terms.Length == 0 || terms.All(term =>
                command.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || command.Category.Contains(term, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        _list.ItemsSource = filtered;
        if (filtered.Count > 0)
        {
            _list.SelectedIndex = 0;
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ExecuteSelected();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _list.ItemCount > 0)
        {
            _list.SelectedIndex = Math.Min(_list.ItemCount - 1, _list.SelectedIndex + 1);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && _list.ItemCount > 0)
        {
            _list.SelectedIndex = Math.Max(0, _list.SelectedIndex - 1);
            e.Handled = true;
        }
    }

    private void ExecuteSelected()
    {
        if (_list.SelectedItem is not PaletteCommand command)
        {
            return;
        }

        Close();
        Dispatcher.UIThread.Post(command.Execute, DispatcherPriority.Background);
    }
}
