using System;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

internal sealed class ArchivePreviewWindow : Window, INavigationPreviewWindow
{
    private readonly string _archivePath;
    private readonly ObservableCollection<ArchiveEntryRow> _entries = [];
    private readonly TextBlock _status;

    public ArchivePreviewWindow(
        FilePreviewRequest request,
        string archivePath,
        Action? openWeb,
        bool hasPrevious,
        bool hasNext)
    {
        _archivePath = archivePath;
        Title = "BetterOneDrive — 压缩包预览";
        Width = 900;
        Height = 700;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Brush("#10151D");

        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (hasPrevious)
        {
            var previous = new Button { Content = "◀", Padding = new Thickness(9, 5) };
            previous.Click += (_, _) => { NavigationResult = PreviewNavigationDirection.Previous; Close(); };
            navigation.Children.Add(previous);
        }
        if (hasNext)
        {
            var next = new Button { Content = "▶", Padding = new Thickness(9, 5) };
            next.Click += (_, _) => { NavigationResult = PreviewNavigationDirection.Next; Close(); };
            navigation.Children.Add(next);
        }
        if (openWeb is not null)
        {
            var open = new Button { Content = "在 OneDrive 中打开", Padding = new Thickness(12, 5) };
            open.Click += (_, _) => openWeb();
            navigation.Children.Add(open);
        }

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = request.FileName, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = "ZIP 内容预览 · 只读列表", FontSize = 11.5, Foreground = Brush("#8FA0B8"), Margin = new Thickness(0, 3, 0, 0) }
            }
        });
        Grid.SetColumn(navigation, 1);
        header.Children.Add(navigation);
        var headerBorder = new Border
        {
            Background = Brush("#18202B"),
            BorderBrush = Brush("#27313F"),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 11),
            Child = header
        };

        var list = new ListBox { ItemsSource = _entries, Margin = new Thickness(18, 12) };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<ArchiveEntryRow>((row, _) =>
            new Grid { ColumnDefinitions = new ColumnDefinitions("*,150,110"), Margin = new Thickness(6, 5), Children =
            {
                new TextBlock { Text = row.Path, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                Place(new TextBlock { Text = row.Size, Foreground = Brush("#8FA0B8"), HorizontalAlignment = HorizontalAlignment.Right }, 1),
                Place(new TextBlock { Text = row.Modified, Foreground = Brush("#8FA0B8"), HorizontalAlignment = HorizontalAlignment.Right }, 2)
            } }, true);
        _status = new TextBlock { Text = "正在读取压缩包…", FontSize = 11, Foreground = Brush("#8FA0B8"), Margin = new Thickness(18, 0, 0, 10) };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(headerBorder);
        Grid.SetRow(list, 1);
        root.Children.Add(list);
        Grid.SetRow(_status, 2);
        root.Children.Add(_status);
        Content = root;
        Opened += (_, _) => LoadEntries();
        Closed += (_, _) => TryDeleteArchive();
    }

    public PreviewNavigationDirection? NavigationResult { get; private set; }

    private void LoadEntries()
    {
        try
        {
            using var archive = ZipFile.OpenRead(_archivePath);
            foreach (var entry in archive.Entries.OrderBy(entry => entry.FullName, StringComparer.OrdinalIgnoreCase))
            {
                _entries.Add(new ArchiveEntryRow(
                    entry.FullName,
                    entry.Length == 0 ? "—" : FileSizeFormatter.Format(entry.Length),
                    entry.LastWriteTime == default ? "—" : entry.LastWriteTime.ToLocalTime().ToString("yyyy-MM-dd HH:mm")));
            }

            _status.Text = $"共 {_entries.Count} 个项目。可直接在 OneDrive 中打开或下载后解压。";
        }
        catch (Exception ex)
        {
            _status.Text = "无法读取 ZIP：" + ex.Message;
        }
    }

    private void TryDeleteArchive()
    {
        try
        {
            if (File.Exists(_archivePath)) File.Delete(_archivePath);
        }
        catch { }
    }

    private static Control Place(Control control, int column)
    {
        Grid.SetColumn(control, column);
        return control;
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
    private sealed record ArchiveEntryRow(string Path, string Size, string Modified);
}