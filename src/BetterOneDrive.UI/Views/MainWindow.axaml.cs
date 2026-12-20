using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.ViewModels;

namespace BetterOneDrive.UI.Views;

public partial class MainWindow : Window
{
    private bool _shutdownPrepared;
    private bool _forceClose;
    private Avalonia.Point _dragStart;
    private TrayIcon? _trayIcon;

    public MainWindow()
    {
        AppLog.Info("MainWindow constructor entered.");
        InitializeComponent();
        AppLog.Info("MainWindow XAML loaded.");
        Closing += OnWindowClosing;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        CreateTrayIcon();
        AppLog.Info("MainWindow constructor completed.");
    }

    private MainWindowViewModel? ViewModel => DataContext as MainWindowViewModel;

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        NativeWindowChrome.Apply(this);
        if (ViewModel is { } viewModel)
        {
            await viewModel.InitializeAsync();
        }
    }

    private void CreateTrayIcon()
    {
        try
        {
            _trayIcon = new TrayIcon
            {
                ToolTipText = "BetterOneDrive",
                IsVisible = true
            };

            try
            {
                _trayIcon.Icon = new WindowIcon(
                    AssetLoader.Open(new Uri("avares://BetterOneDrive.UI/Assets/Logo.png")));
            }
            catch (Exception ex)
            {
                AppLog.Info("Tray icon image could not be loaded: " + ex.GetType().Name);
            }

            var menu = new NativeMenu();
            var show = new NativeMenuItem("显示 BetterOneDrive");
            show.Click += (_, _) => ShowFromTray();
            var newWindow = new NativeMenuItem("新建窗口");
            newWindow.Click += (_, _) =>
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
                    {
                        Process.Start(new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = true });
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Info("Could not open a new window: " + ex.GetType().Name);
                }
            };
            var exit = new NativeMenuItem("退出");
            exit.Click += (_, _) => ExitFromTray();
            menu.Items.Add(show);
            menu.Items.Add(newWindow);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(exit);
            _trayIcon.Menu = menu;
            _trayIcon.Clicked += (_, _) => ShowFromTray();
            TrayIcon.SetIcons(Application.Current!, new TrayIcons { _trayIcon });
        }
        catch (Exception ex)
        {
            AppLog.Info("Tray icon setup failed: " + ex.GetType().Name);
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Control source &&
            (source is Button || source is TextBox ||
             source.FindAncestorOfType<Button>() is not null ||
             source.FindAncestorOfType<TextBox>() is not null))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximizedState();
            e.Handled = true;
            return;
        }

        BeginMoveDrag(e);
    }

    private void OnMinimizeWindowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
        e.Handled = true;
    }

    private void OnMaximizeWindowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ToggleMaximizedState();
        e.Handled = true;
    }

    private void OnCloseWindowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Close();
        e.Handled = true;
    }

    private void ToggleMaximizedState()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WindowStateProperty)
        {
            UpdateWindowFrame();
        }
        if (change.Property == WindowStateProperty && MaximizeRestoreIcon is not null)
        {
            MaximizeRestoreIcon.Data = Geometry.Parse(WindowState == WindowState.Maximized
                ? "M112 176 H336 V400 H112 Z M176 112 H400 V336"
                : "M120 120 H392 V392 H120 Z");
        }
    }

    /// <summary>
    /// The window is one glass sheet; its radius follows the native Windows 11 frame (8 px)
    /// so the rounded content and the DWM corner cannot leave a transparent square edge.
    /// A maximized window fills the work area, so it drops the radius and hairline.
    /// </summary>
    private void UpdateWindowFrame()
    {
        var maximized = WindowState == WindowState.Maximized;
        WindowFrame.CornerRadius = maximized ? new CornerRadius(0) : new CornerRadius(8);
        WindowFrame.BorderThickness = maximized ? new Thickness(0) : new Thickness(1);
        // The glass sheet is clipped by the frame, so its shape has to follow the same radius.
        WindowGlass.CornerRadius = maximized ? 0 : 8;
        NativeWindowChrome.Apply(this);
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void ExitFromTray()
    {
        _forceClose = true;
        _trayIcon?.Dispose();
        _trayIcon = null;
        Close();
    }

    private async void OnNavClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key } && ViewModel is { } viewModel)
        {
            await viewModel.SelectSectionAsync(key);
        }
    }

    private async void OnBreadcrumbClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { Tag: string path } && ViewModel is { } viewModel)
        {
            await viewModel.NavigateToAsync(path);
        }
    }

    private void OnFileSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox listBox && ViewModel is { } viewModel)
        {
            viewModel.SetSelection(listBox.SelectedItems?.OfType<DriveItemViewModel>() ?? []);
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (viewModel.SearchGlobalCommand.CanExecute(null))
            {
                viewModel.SearchGlobalCommand.Execute(null);
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            viewModel.ClearSearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnPathBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ViewModel is { } viewModel && viewModel.NavigatePathCommand.CanExecute(null))
        {
            viewModel.NavigatePathCommand.Execute(null);
            e.Handled = true;
        }
    }
    private async void OnFileListDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { SelectedItem: { } item } viewModel)
        {
            await viewModel.OpenItemAsync(item);
        }
    }

    private void OnFileListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsLeftButtonPressed)
        {
            _dragStart = point.Position;
        }
    }

    private async void OnFileListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (ViewModel is not { } viewModel || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var position = e.GetPosition(this);
        var dx = position.X - _dragStart.X;
        var dy = position.Y - _dragStart.Y;
        if (dx * dx + dy * dy < 36)
        {
            return;
        }

        var selected = viewModel.GetSelectedTargets();
        if (selected.Count == 0)
        {
            return;
        }

        var data = new DataObject();
        data.Set(DataFormats.Text, "bod-items:" + string.Join("|", selected.Select(item => item.Id)));
        await DragDrop.DoDragDrop(e, data, DragDropEffects.Move);
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var text = e.Data.GetText();
        var internalMove = text?.StartsWith("bod-item", StringComparison.Ordinal) == true;
        var hasFiles = e.Data.GetFiles()?.Any() == true;
        e.DragEffects = ViewModel?.IsSignedIn == true && (internalMove || hasFiles)
            ? internalMove ? DragDropEffects.Move : DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var text = e.Data.GetText();
        if (text?.StartsWith("bod-item", StringComparison.Ordinal) == true && ViewModel is { } vm)
        {
            var control = e.Source as Control;
            var target = control?.FindAncestorOfType<ListBoxItem>()?.DataContext as DriveItemViewModel;
            if (target is { IsFolder: true })
            {
                var ids = text.StartsWith("bod-items:", StringComparison.Ordinal)
                    ? text["bod-items:".Length..].Split('|', StringSplitOptions.RemoveEmptyEntries)
                    : [text["bod-item:".Length..]];
                var selected = vm.GetSelectedTargets()
                    .Where(item => ids.Contains(item.Id, StringComparer.Ordinal))
                    .ToList();
                if (selected.Count == 0)
                {
                    selected = vm.Items.Where(item => ids.Contains(item.Id, StringComparer.Ordinal)).ToList();
                }

                await vm.MoveItemsToFolderAsync(selected, OneDriveWebPaths.Combine(vm.CurrentFolderPath, target.Name));
            }

            e.Handled = true;
            return;
        }

        var paths = e.Data.GetFiles()
            ?.Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();
        if (paths is { Count: > 0 } && ViewModel is { } viewModel)
        {
            await viewModel.UploadPathsAsync(paths);
        }

        e.Handled = true;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_forceClose && ViewModel?.CloseToTray == true && _trayIcon is not null)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (_shutdownPrepared)
        {
            return;
        }

        _shutdownPrepared = true;
        ViewModel?.PrepareForShutdown();
        _trayIcon?.Dispose();
    }
}