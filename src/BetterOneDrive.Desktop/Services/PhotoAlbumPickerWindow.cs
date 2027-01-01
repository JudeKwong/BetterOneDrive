using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Small local-only album chooser shared by the main photo page and the native viewer.
/// It never talks to OneDrive; it only returns an existing local album id or a new name.
/// </summary>
internal sealed class PhotoAlbumPickerWindow : Window
{
    private readonly ListBox _albumList;
    private readonly TextBox _newName;
    private readonly TextBlock _errorText;

    private PhotoAlbumPickerWindow(IReadOnlyList<PhotoAlbum> albums)
    {
        Title = "加入相簿";
        Width = 430;
        Height = 520;
        MinWidth = 390;
        MinHeight = 440;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Backdrop;
        GlassWindows.Enable(this, 8);

        var header = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                UiTheme.WindowTitle("加入相簿"),
                new TextBlock
                {
                    Text = "相簿只保存在本机索引中，不会修改或上传 OneDrive 文件。",
                    FontSize = 12.5,
                    Foreground = UiTheme.Muted,
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 19
                }
            }
        };

        var choices = albums
            .Select(album => new AlbumChoice(album.Id, album.Name, $"{album.ActiveCount:N0} 张照片"))
            .ToList();
        _albumList = new ListBox
        {
            ItemsSource = choices,
            SelectedIndex = choices.Count > 0 ? 0 : -1,
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(4)
        };
        _albumList.ItemTemplate = new FuncDataTemplate<AlbumChoice>((item, _) =>
        {
            var panel = new StackPanel { Spacing = 2, Margin = new Thickness(6, 4) };
            panel.Children.Add(new TextBlock
            {
                Text = item.Name,
                FontSize = 13,
                Foreground = UiTheme.Text,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            panel.Children.Add(new TextBlock
            {
                Text = item.CountText,
                FontSize = 10.5,
                Foreground = UiTheme.Muted
            });
            return panel;
        }, true);

        _albumList.DoubleTapped += (_, _) => CloseExisting();
        var emptyLabel = new TextBlock
        {
            Text = "还没有相簿。可以在下方新建一个；它会出现在当前相簿列表中。",
            FontSize = 12,
            Foreground = UiTheme.Muted,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(10, 10),
            IsVisible = choices.Count == 0
        };
        var listArea = new Grid();
        listArea.Children.Add(_albumList);
        listArea.Children.Add(emptyLabel);

        _newName = new TextBox
        {
            Watermark = "新相簿名称",
            Height = 32
        };
        _newName.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                CloseNew();
            }
        };
        var create = new Button
        {
            Content = "新建并加入",
            Classes = { "secondary" }
        };
        create.Click += (_, _) => CloseNew();
        var newRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        newRow.Children.Add(_newName);
        Grid.SetColumn(create, 1);
        create.Margin = new Thickness(8, 0, 0, 0);
        newRow.Children.Add(create);

        _errorText = new TextBlock
        {
            Text = string.Empty,
            FontSize = 11.5,
            Foreground = UiTheme.Danger,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 18
        };

        var add = new Button
        {
            Content = "加入所选相簿",
            Classes = { "primary" }
        };
        add.Click += (_, _) => CloseExisting();
        var cancel = new Button
        {
            Content = "取消",
            Classes = { "secondary" }
        };
        cancel.Click += (_, _) => Close(null);
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancel, add }
        };

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto,Auto,Auto,Auto"),
            Margin = new Thickness(20, 16, 20, 16)
        };
        root.Children.Add(header);
        Grid.SetRow(listArea, 1);
        listArea.Margin = new Thickness(0, 14, 0, 12);
        root.Children.Add(listArea);
        var newLabel = new TextBlock
        {
            Text = "或新建相簿",
            FontSize = 11,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Muted,
            Margin = new Thickness(2, 0, 0, 6)
        };
        Grid.SetRow(newLabel, 2);
        root.Children.Add(newLabel);
        Grid.SetRow(newRow, 3);
        root.Children.Add(newRow);
        Grid.SetRow(_errorText, 4);
        _errorText.Margin = new Thickness(2, 6, 0, 0);
        root.Children.Add(_errorText);
        Grid.SetRow(footer, 5);
        footer.Margin = new Thickness(0, 8, 0, 0);
        root.Children.Add(footer);

        Content = new Border
        {
            Background = UiTheme.GlassPane,
            BorderBrush = UiTheme.GlassBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Child = root
        };
        Opened += (_, _) =>
        {
            _albumList.Focus();
            NativeWindowChrome.Apply(this);
        };
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close(null);
            }
        };
    }

    public static async Task<PhotoAlbumPickResult?> PickAsync(
        Window owner,
        IReadOnlyList<PhotoAlbum> albums)
    {
        var dialog = new PhotoAlbumPickerWindow(albums);
        return await dialog.ShowDialog<PhotoAlbumPickResult?>(owner);
    }

    private void CloseExisting()
    {
        if (_albumList.SelectedItem is AlbumChoice choice)
        {
            Close(PhotoAlbumPickResult.Existing(choice.Id));
            return;
        }

        _errorText.Text = "请先选择一个相簿，或在下方新建相簿。";
    }

    private void CloseNew()
    {
        var name = _newName.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            _errorText.Text = "相簿名称不能为空。";
            _newName.Focus();
            return;
        }

        Close(PhotoAlbumPickResult.New(name));
    }

    private sealed record AlbumChoice(string Id, string Name, string CountText);
}
