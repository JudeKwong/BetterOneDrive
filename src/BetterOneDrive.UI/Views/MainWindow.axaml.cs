using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Interactivity;
using Avalonia.Threading;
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
    private readonly GlobalHotkeyService _hotkeys = new();
    private ITaskbarList3? _taskbar;
    private bool _taskbarTried;
    private readonly ConditionalWeakTable<Control, PhotoItemViewModel> _attachedPhotoCells = new();
    private readonly ConditionalWeakTable<Control, PhotoAlbumViewModel> _attachedAlbumCards = new();
    private readonly ConditionalWeakTable<Control, PhotoMemoryViewModel> _attachedMemoryCards = new();

    public MainWindow()
    {
        AppLog.Info("MainWindow constructor entered.");
        InitializeComponent();
        AppLog.Info("MainWindow XAML loaded.");
        Closing += OnWindowClosing;
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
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
            viewModel.PropertyChanged += OnViewModelPropertyChanged;
            UpdateTrayAndTaskbar();
            ApplyHotkeys();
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
            var trayScreenshot = new NativeMenuItem("截图并上传");
            trayScreenshot.Click += (_, _) => ViewModel?.UploadScreenshotCommand.Execute(null);
            var trayClipboard = new NativeMenuItem("上传剪贴板图片");
            trayClipboard.Click += (_, _) => ViewModel?.UploadClipboardImageCommand.Execute(null);
            var trayUpload = new NativeMenuItem("上传文件…");
            trayUpload.Click += (_, _) => ViewModel?.UploadCommand.Execute(null);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(trayScreenshot);
            menu.Items.Add(trayClipboard);
            menu.Items.Add(trayUpload);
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

    private void OnPhotoGridSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        ViewModel?.PhotoLibrary.SetViewportWidth(e.NewSize.Width);
    }

    private async void OnPhotoCellPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not PhotoItemViewModel photo)
        {
            return;
        }

        if (!e.GetCurrentPoint(control).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            await OpenPhotoWithScrollRestoreAsync(photo);
            return;
        }

        ViewModel?.PhotoLibrary.OnPhotoCellPointerPressed(
            photo,
            (e.KeyModifiers & KeyModifiers.Control) != 0,
            (e.KeyModifiers & KeyModifiers.Shift) != 0,
            isDoubleClick: false);
    }

    private async Task OpenPhotoWithScrollRestoreAsync(PhotoItemViewModel photo)
    {
        var scrollViewer = PhotoGridList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        var offset = scrollViewer?.Offset ?? default;
        try
        {
            if (ViewModel is { } viewModel)
            {
                await viewModel.PhotoLibrary.OpenPhotoAsync(photo);
            }
        }
        finally
        {
            if (scrollViewer is not null)
            {
                await Dispatcher.UIThread.InvokeAsync(
                    () => scrollViewer.Offset = offset,
                    DispatcherPriority.Background);
            }
        }
    }

    private void OnPhotoCellAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not PhotoItemViewModel photo)
        {
            return;
        }

        _attachedPhotoCells.Remove(control);
        _attachedPhotoCells.Add(control, photo);
        photo.AttachThumbnail();
    }

    private void OnPhotoCellDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control && _attachedPhotoCells.TryGetValue(control, out var photo))
        {
            _attachedPhotoCells.Remove(control);
            photo.DetachThumbnail();
        }
    }

    private void OnPhotoCellDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        if (_attachedPhotoCells.TryGetValue(control, out var previous))
        {
            _attachedPhotoCells.Remove(control);
            previous.DetachThumbnail();
        }

        if (control.GetVisualRoot() is not null && control.DataContext is PhotoItemViewModel current)
        {
            _attachedPhotoCells.Add(control, current);
            current.AttachThumbnail();
        }
    }

    private void OnAlbumCardClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PhotoAlbumViewModel album } && ViewModel is { } viewModel)
        {
            viewModel.PhotoLibrary.SelectAlbumCommand.Execute(album);
        }
    }

    private void OnAlbumCardAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not PhotoAlbumViewModel album)
        {
            return;
        }

        _attachedAlbumCards.Remove(control);
        _attachedAlbumCards.Add(control, album);
        album.Cover?.AttachThumbnail();
    }

    private void OnAlbumCardDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control && _attachedAlbumCards.TryGetValue(control, out var album))
        {
            _attachedAlbumCards.Remove(control);
            album.Cover?.DetachThumbnail();
        }
    }

    private void OnAlbumCardDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        if (_attachedAlbumCards.TryGetValue(control, out var previous))
        {
            _attachedAlbumCards.Remove(control);
            previous.Cover?.DetachThumbnail();
        }

        if (control.GetVisualRoot() is not null && control.DataContext is PhotoAlbumViewModel current)
        {
            _attachedAlbumCards.Add(control, current);
            current.Cover?.AttachThumbnail();
        }
    }

    private void OnMemoryCardClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PhotoMemoryViewModel memory } && ViewModel is { } viewModel)
        {
            viewModel.PhotoLibrary.OpenMemoryCommand.Execute(memory);
        }
    }

    private void OnMemoryCardAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is not Control control || control.DataContext is not PhotoMemoryViewModel memory)
        {
            return;
        }

        _attachedMemoryCards.Remove(control);
        _attachedMemoryCards.Add(control, memory);
        memory.Cover?.AttachThumbnail();
    }

    private void OnMemoryCardDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control control && _attachedMemoryCards.TryGetValue(control, out var memory))
        {
            _attachedMemoryCards.Remove(control);
            memory.Cover?.DetachThumbnail();
        }
    }

    private void OnMemoryCardDataContextChanged(object? sender, EventArgs e)
    {
        if (sender is not Control control)
        {
            return;
        }

        if (_attachedMemoryCards.TryGetValue(control, out var previous))
        {
            _attachedMemoryCards.Remove(control);
            previous.Cover?.DetachThumbnail();
        }

        if (control.GetVisualRoot() is not null && control.DataContext is PhotoMemoryViewModel current)
        {
            _attachedMemoryCards.Add(control, current);
            current.Cover?.AttachThumbnail();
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
        if (ViewModel is { } closingViewModel)
        {
            closingViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _hotkeys.Dispose();
        try
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (_taskbar is not null && handle != IntPtr.Zero)
            {
                _taskbar.SetProgressState(handle, 0);
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            // The taskbar is gone while the window is closing.
        }

        ViewModel?.PrepareForShutdown();
        _trayIcon?.Dispose();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainWindowViewModel.TrayTooltipText):
            case nameof(MainWindowViewModel.TransferProgressPercent):
            case nameof(MainWindowViewModel.TaskbarProgressState):
                UpdateTrayAndTaskbar();
                break;
            case nameof(MainWindowViewModel.GlobalHotkeysEnabled):
            case nameof(MainWindowViewModel.ScreenshotHotkey):
            case nameof(MainWindowViewModel.ClipboardUploadHotkey):
                ApplyHotkeys();
                break;
        }
    }

    private void ApplyHotkeys()
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        _hotkeys.Apply(
            viewModel.GlobalHotkeysEnabled,
            viewModel.ScreenshotHotkey,
            () => viewModel.UploadScreenshotCommand.Execute(null),
            viewModel.ClipboardUploadHotkey,
            () => viewModel.UploadClipboardImageCommand.Execute(null));
    }

    private void UpdateTrayAndTaskbar()
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.ToolTipText = viewModel.TrayTooltipText;
        }

        UpdateTaskbarProgress(viewModel);
    }

    private void UpdateTaskbarProgress(MainWindowViewModel viewModel)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            if (!_taskbarTried)
            {
                _taskbarTried = true;
                _taskbar = (ITaskbarList3)new TaskbarListCom();
                _taskbar.HrInit();
            }

            if (_taskbar is null)
            {
                return;
            }

            if (!viewModel.TaskbarProgressEnabled || viewModel.TaskbarProgressState == 0)
            {
                _taskbar.SetProgressState(handle, 0);
                return;
            }

            // TBPF_NORMAL = 2, TBPF_PAUSED = 8
            _taskbar.SetProgressState(handle, viewModel.TaskbarProgressState == 2 ? 8 : 2);
            var completed = (ulong)Math.Clamp(viewModel.TransferProgressPercent, 0d, 100d) * 100UL;
            _taskbar.SetProgressValue(handle, completed, 10000UL);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or EntryPointNotFoundException)
        {
            AppLog.Info("Taskbar progress is unavailable: " + ex.GetType().Name);
            _taskbar = null;
        }
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var control = (e.KeyModifiers & KeyModifiers.Control) != 0;
        if (control && e.Key == Key.K)
        {
            viewModel.OpenCommandPaletteCommand.Execute(null);
            e.Handled = true;
        }
        else if (control && e.Key == Key.T)
        {
            viewModel.NewTabCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            viewModel.RefreshCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorkspaceTabViewModel tab } && ViewModel is { } viewModel)
        {
            viewModel.SwitchTabCommand.Execute(tab);
        }
    }

    private void OnTabCloseClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorkspaceTabViewModel tab } && ViewModel is { } viewModel)
        {
            viewModel.CloseTabCommand.Execute(tab);
        }
    }

    private void OnSecondarySelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox listBox && ViewModel is { } viewModel)
        {
            viewModel.SetSecondarySelection(listBox.SelectedItems?.OfType<DriveItemViewModel>() ?? []);
        }
    }

    private async void OnSecondaryDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (ViewModel is { } viewModel && sender is ListBox { SelectedItem: DriveItemViewModel item })
        {
            await viewModel.OpenSecondaryItemAsync(item);
        }
    }

    [ComImport]
    [Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList3
    {
        void HrInit();

        void AddTab(IntPtr hwnd);

        void DeleteTab(IntPtr hwnd);

        void ActivateTab(IntPtr hwnd);

        void SetActiveAlt(IntPtr hwnd);

        void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);

        void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);

        void SetProgressState(IntPtr hwnd, int flags);
    }

    [ComImport]
    [Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    private class TaskbarListCom
    {
    }
}
