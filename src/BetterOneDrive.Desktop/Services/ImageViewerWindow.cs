using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Rewritten native lightbox used by both the photo library and the file manager.
/// The photo fills an opaque neutral stage; controls float above it as rounded pills,
/// and all zooming goes through <see cref="PhotoZoomModel"/> with pointer anchoring.
/// </summary>
internal sealed class ImageViewerWindow : Window
{
    private static readonly Cursor PanCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor ArrowCursor = new(StandardCursorType.Arrow);
    private static readonly TimeSpan SlideshowInterval = TimeSpan.FromSeconds(4);

    private readonly IReadOnlyList<ImageViewerItem> _items;
    private readonly IPhotoViewerHost? _photoHost;
    private readonly Action<int>? _onIndexChanged;
    private readonly Border _stage;
    private readonly Canvas _imageViewport;
    private readonly Image _image;
    private readonly PhotoZoomModel _zoom = new();
    private readonly TextBlock _title;
    private readonly TextBlock _subtitle;
    private readonly TextBlock _infoText;
    private readonly TextBlock _loadingText;
    private readonly TextBlock _noticeText;
    private readonly TextBlock _errorText;
    private readonly Border _loadingPanel;
    private readonly Border _noticeBanner;
    private readonly Border _errorBanner;
    private readonly Border _infoPanel;
    private readonly Button _favoriteButton;
    private readonly Button _albumButton;
    private readonly Button _slideshowButton;
    private readonly Button _infoButton;
    private readonly Button _openButton;
    private readonly Button _copyPathButton;
    private readonly Button _copyLinkButton;
    private readonly Button _retryButton;
    private readonly Button _previousButton;
    private readonly Button _nextButton;
    private readonly Button _zoomOutButton;
    private readonly Button _zoomResetButton;
    private readonly Button _zoomInButton;
    private readonly ScrollBar _hScrollbar;
    private readonly ScrollBar _vScrollbar;
    private readonly DispatcherTimer _panInertiaTimer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly DispatcherTimer _slideshowTimer = new() { Interval = SlideshowInterval };
    private bool _slideshowPlaying;
    private Bitmap? _displayedImage;
    private CancellationTokenSource? _loadCts;
    private int _generation;
    private int _index;
    private bool _dragging;
    private bool _infoVisible;
    private bool _updatingScrollbars;
    private Point _lastPointer;
    private long _lastPointerTimestamp;
    private long _inertiaTimestamp;
    private double _panVelocityX;
    private double _panVelocityY;
    private string _zoomLabel = "适应";

    public ImageViewerWindow(
        IReadOnlyList<ImageViewerItem> items,
        int index,
        IPhotoViewerHost? photoHost = null,
        string title = "BetterOneDrive — 图片预览",
        Action<int>? onIndexChanged = null)
    {
        if (items.Count == 0)
        {
            throw new ArgumentException("The image viewer needs at least one item.", nameof(items));
        }

        _items = items;
        _index = Math.Clamp(index, 0, items.Count - 1);
        _photoHost = photoHost;
        _onIndexChanged = onIndexChanged;

        Title = title;
        Width = 1240;
        Height = 840;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        Background = UiTheme.PhotoStage;
        Focusable = true;

        _image = new Image
        {
            // 画布直接按缩放后的像素尺寸摆放位图，不再对铺满舞台的 Image 做 RenderTransform。
            Stretch = Stretch.Fill,
            IsVisible = false
        };
        _imageViewport = new Canvas
        {
            ClipToBounds = false,
            IsHitTestVisible = true,
            Children = { _image }
        };

        _title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        _title.Classes.Add("lightboxTitle");
        _subtitle = new TextBlock
        {
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 0)
        };
        _subtitle.Classes.Add("lightboxMuted");
        var titleStack = new StackPanel
        {
            Spacing = 0,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(9, 0, 14, 0),
            Children = { _title, _subtitle }
        };

        var closeButton = CreateLightboxButton(IconPath(IconoirIcons.Close, 15), "关闭 (Esc)", "lightboxIcon");
        closeButton.Click += (_, _) => Close();
        var topLeft = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        topLeft.Children.Add(closeButton);
        Grid.SetColumn(titleStack, 1);
        topLeft.Children.Add(titleStack);

        _favoriteButton = CreateTextLightboxButton("收藏", "收藏或取消收藏（仅保存在本机）");
        _albumButton = CreateTextLightboxButton("加入相簿", "加入一个只保存在本机的相簿");
        _slideshowButton = CreateTextLightboxButton("幻灯片", "自动播放当前序列（空格）");
        _infoButton = CreateTextLightboxButton("信息", "显示或隐藏详细信息");
        _openButton = CreateTextLightboxButton("OneDrive", "在 OneDrive 网页中打开");
        _favoriteButton.Click += OnFavoriteClick;
        _albumButton.Click += OnAlbumClick;
        _slideshowButton.Click += (_, _) => ToggleSlideshow();
        _infoButton.Click += (_, _) => ToggleInfo();
        _openButton.Click += (_, _) => OpenInOneDrive();
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            Children = { _favoriteButton, _albumButton, _slideshowButton, _infoButton, _openButton }
        };

        var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        topGrid.Children.Add(topLeft);
        Grid.SetColumn(actions, 1);
        topGrid.Children.Add(actions);
        var topBar = new Border
        {
            Classes = { "lightboxPill" },
            Padding = new Thickness(6, 5),
            Margin = new Thickness(16, 14, 16, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            Child = topGrid
        };
        BlockStagePointer(topBar);

        _previousButton = CreateLightboxButton(IconPath(IconoirIcons.Back, 20), "上一张 (←)", "lightboxRound");
        _nextButton = CreateLightboxButton(IconPath(IconoirIcons.Forward, 20), "下一张 (→)", "lightboxRound");
        _previousButton.HorizontalAlignment = HorizontalAlignment.Left;
        _previousButton.VerticalAlignment = VerticalAlignment.Center;
        _previousButton.Margin = new Thickness(16, 0, 0, 0);
        _nextButton.HorizontalAlignment = HorizontalAlignment.Right;
        _nextButton.VerticalAlignment = VerticalAlignment.Center;
        _nextButton.Margin = new Thickness(0, 0, 16, 0);
        _previousButton.Click += (_, _) => Navigate(-1);
        _nextButton.Click += (_, _) => Navigate(1);

        _infoText = new TextBlock { TextWrapping = TextWrapping.Wrap, LineHeight = 20 };
        _infoText.Classes.Add("lightboxBody");
        var infoHint = new TextBlock
        {
            Text = "滚轮以指针为中心缩放 · 拖动平移 · 双击放大或适应 · ← → 切换 · 空格 幻灯片 · Esc 关闭",
            TextWrapping = TextWrapping.Wrap
        };
        infoHint.Classes.Add("lightboxMuted");
        var infoStack = new StackPanel { Spacing = 12, Children = { _infoText, infoHint } };
        _copyPathButton = CreateTextLightboxButton("复制路径", "复制 OneDrive 路径");
        _copyLinkButton = CreateTextLightboxButton("复制链接", "复制 OneDrive 网页链接");
        _copyPathButton.Click += OnCopyPathClick;
        _copyLinkButton.Click += OnCopyLinkClick;
        var copyButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Margin = new Thickness(0, 10, 0, 0),
            Children = { _copyPathButton, _copyLinkButton }
        };
        var infoGrid = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        infoGrid.Children.Add(new ScrollViewer
        {
            Content = infoStack,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        });
        Grid.SetRow(copyButtons, 1);
        infoGrid.Children.Add(copyButtons);
        _infoPanel = new Border
        {
            Classes = { "lightboxPill" },
            Width = 330,
            Margin = new Thickness(0, 78, 16, 78),
            Padding = new Thickness(16, 14),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsVisible = false,
            Child = infoGrid
        };
        BlockStagePointer(_infoPanel);

        _loadingText = new TextBlock { Text = "正在加载图片…", VerticalAlignment = VerticalAlignment.Center };
        _loadingText.Classes.Add("lightboxMuted");
        var loadingBar = new ProgressBar
        {
            IsIndeterminate = true,
            Width = 70,
            Height = 3,
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _loadingPanel = new Border
        {
            Classes = { "lightboxPill" },
            Padding = new Thickness(13, 8),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 78, 0, 0),
            IsVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { loadingBar, _loadingText }
            }
        };
        BlockStagePointer(_loadingPanel);

        _noticeText = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _noticeText.Classes.Add("lightboxBody");
        _noticeBanner = new Border
        {
            Classes = { "lightboxPill" },
            MaxWidth = 680,
            Padding = new Thickness(14, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 16, 78),
            IsVisible = false,
            Child = _noticeText
        };
        BlockStagePointer(_noticeBanner);

        _errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 560
        };
        _errorText.Classes.Add("lightboxDanger");
        _retryButton = CreateTextLightboxButton("重试", "重新加载这张图片");
        _retryButton.Click += (_, _) => _ = LoadCurrentAsync();
        var errorGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        errorGrid.Children.Add(_errorText);
        Grid.SetColumn(_retryButton, 1);
        _retryButton.Margin = new Thickness(12, 0, 0, 0);
        errorGrid.Children.Add(_retryButton);
        _errorBanner = new Border
        {
            Classes = { "lightboxPill" },
            MaxWidth = 740,
            Padding = new Thickness(14, 9),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 16, 78),
            IsVisible = false,
            Child = errorGrid
        };
        BlockStagePointer(_errorBanner);

        _zoomOutButton = CreateLightboxButton("−", "缩小 (−)", "lightbox");
        _zoomOutButton.Width = 34;
        _zoomOutButton.Padding = new Thickness(0);
        _zoomResetButton = CreateTextLightboxButton("适应", "当前缩放；点击适应窗口");
        _zoomInButton = CreateLightboxButton("+", "放大 (+)", "lightbox");
        _zoomInButton.Width = 34;
        _zoomInButton.Padding = new Thickness(0);
        _zoomOutButton.Click += (_, _) => ZoomAtCenter(1 / PhotoZoomModel.ZoomStep);
        _zoomResetButton.Click += (_, _) => ResetTransform();
        _zoomInButton.Click += (_, _) => ZoomAtCenter(PhotoZoomModel.ZoomStep);
        var zoomBar = new Border
        {
            Classes = { "lightboxPill" },
            Padding = new Thickness(4),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(16, 0, 16, 16),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
                Children = { _zoomOutButton, _zoomResetButton, _zoomInButton }
            }
        };
        BlockStagePointer(zoomBar);

        // Overlay scrollbars are independent of the stage layout: showing them never changes
        // the fit/zoom geometry. They give a direct way to reach either image edge at any zoom.
        _hScrollbar = new ScrollBar
        {
            Orientation = Orientation.Horizontal,
            AllowAutoHide = false,
            IsVisible = false,
            Opacity = 0.9,
            Margin = new Thickness(24, 0, 210, 8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Bottom
        };
        _vScrollbar = new ScrollBar
        {
            Orientation = Orientation.Vertical,
            AllowAutoHide = false,
            IsVisible = false,
            Opacity = 0.9,
            Margin = new Thickness(0, 78, 10, 78),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        _hScrollbar.ValueChanged += (_, e) => OnScrollbarValueChanged(horizontal: true, e.NewValue);
        _vScrollbar.ValueChanged += (_, e) => OnScrollbarValueChanged(horizontal: false, e.NewValue);
        _hScrollbar.PointerWheelChanged += (_, e) => e.Handled = true;
        _vScrollbar.PointerWheelChanged += (_, e) => e.Handled = true;
        _hScrollbar.PointerPressed += (_, e) => e.Handled = true;
        _vScrollbar.PointerPressed += (_, e) => e.Handled = true;

        var stageGrid = new Grid
        {
            Children =
            {
                _imageViewport,
                _hScrollbar,
                _vScrollbar,
                topBar,
                _previousButton,
                _nextButton,
                _infoPanel,
                _loadingPanel,
                _noticeBanner,
                _errorBanner,
                zoomBar
            }
        };
        _stage = new Border
        {
            Background = UiTheme.PhotoStage,
            ClipToBounds = true,
            Focusable = true,
            Cursor = ArrowCursor,
            Child = stageGrid
        };
        _stage.PointerPressed += OnPointerPressed;
        _stage.PointerMoved += OnPointerMoved;
        _stage.PointerReleased += OnPointerReleased;
        _stage.PointerCaptureLost += (_, _) => _dragging = false;
        _stage.PointerWheelChanged += OnPointerWheelChanged;
        _stage.DoubleTapped += OnStageDoubleTapped;
        _stage.SizeChanged += (_, _) => OnStageSizeChanged();
        _panInertiaTimer.Tick += OnPanInertiaTick;
        _slideshowTimer.Tick += OnSlideshowTick;
        Content = _stage;

        Opened += (_, _) =>
        {
            _stage.Focus();
            AppLog.Info($"Image viewer opened with {_items.Count} item(s).");
            _ = LoadCurrentAsync();
        };
        Closed += (_, _) =>
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            _slideshowPlaying = false;
            _slideshowTimer.Stop();
            StopPanInertia();
            SetDisplayedImage(null);
        };
        KeyDown += OnKeyDown;
    }

    private ImageViewerItem Current => _items[_index];

    private static void BlockStagePointer(Control control)
    {
        control.PointerPressed += (_, e) => e.Handled = true;
        control.PointerWheelChanged += (_, e) => e.Handled = true;
    }

    private static Avalonia.Controls.Shapes.Path IconPath(Geometry data, double size)
    {
        return new Avalonia.Controls.Shapes.Path
        {
            Data = data,
            StrokeThickness = 1.6,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static Button CreateLightboxButton(object content, string toolTip, string styleClass)
    {
        var button = new Button
        {
            Content = content
        };
        button.Classes.Add(styleClass);
        ToolTip.SetTip(button, toolTip);
        return button;
    }

    private static Button CreateTextLightboxButton(string text, string toolTip)
    {
        return CreateLightboxButton(text, toolTip, "lightbox");
    }

    private async Task LoadCurrentAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        var generation = ++_generation;
        var item = Current;

        ResetTransform();
        SetDisplayedImage(null);
        _noticeBanner.IsVisible = false;
        _errorBanner.IsVisible = false;
        _loadingText.Text = "正在加载图片…";
        _loadingPanel.IsVisible = true;
        UpdateChrome(item);
        _onIndexChanged?.Invoke(_index);

        _ = LoadPlaceholderAsync(item, generation, token);
        try
        {
            var progress = new Progress<long>(transferred =>
            {
                if (generation == _generation && !token.IsCancellationRequested)
                {
                    _loadingText.Text = transferred > 0
                        ? $"正在加载图片… {FileSizeFormatter.Format(transferred)}"
                        : "正在加载图片…";
                }
            });
            var result = await item.LoadAsync(progress, token);
            if (generation != _generation || token.IsCancellationRequested)
            {
                result.Image?.Dispose();
                return;
            }

            if (result.Error is not null || result.Image is null)
            {
                _errorText.Text = result.Error ?? "无法加载这张图片。";
                _errorBanner.IsVisible = true;
                _loadingPanel.IsVisible = false;
                return;
            }

            SetDisplayedImage(result.Image);
            if (!result.IsOriginal && !string.IsNullOrWhiteSpace(result.Notice))
            {
                _noticeText.Text = result.Notice;
                _noticeBanner.IsVisible = true;
            }

            _loadingPanel.IsVisible = false;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (generation == _generation)
            {
                _errorText.Text = "加载图片失败：" + ex.Message;
                _errorBanner.IsVisible = true;
                _loadingPanel.IsVisible = false;
                AppLog.Info("Image viewer load failed: " + ex.GetType().Name);
            }
        }
    }

    private async Task LoadPlaceholderAsync(ImageViewerItem item, int generation, CancellationToken token)
    {
        if (item.LoadPlaceholderAsync is null)
        {
            return;
        }

        try
        {
            var placeholder = await item.LoadPlaceholderAsync(token);
            if (placeholder is null)
            {
                return;
            }

            if (generation != _generation || token.IsCancellationRequested || _displayedImage is not null)
            {
                placeholder.Dispose();
                return;
            }

            SetDisplayedImage(placeholder);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Image viewer placeholder failed: " + ex.GetType().Name);
        }
    }

    private void SetDisplayedImage(Bitmap? image)
    {
        var previous = _displayedImage;
        if (ReferenceEquals(previous, image))
        {
            return;
        }

        _displayedImage = image;
        _image.Source = image;
        previous?.Dispose();
        ResetTransform();
    }

    private void UpdateChrome(ImageViewerItem item)
    {
        _title.Text = item.Title;
        _subtitle.Text = $"{_index + 1:N0} / {_items.Count:N0} · {item.Subtitle}";
        _previousButton.IsVisible = _index > 0;
        _nextButton.IsVisible = _index < _items.Count - 1;

        var canUsePhotoActions = _photoHost is not null && item.Photo is not null;
        _favoriteButton.IsVisible = canUsePhotoActions;
        _albumButton.IsVisible = canUsePhotoActions;
        if (canUsePhotoActions)
        {
            _favoriteButton.Content = _photoHost!.IsFavorite(item.Photo!.Key) ? "取消收藏" : "收藏";
        }

        _openButton.IsVisible = item.OpenInOneDrive is not null;
        _copyPathButton.IsVisible = item.CopyPath is not null;
        _copyLinkButton.IsVisible = item.CopyLink is not null;
        _slideshowButton.Content = _slideshowPlaying ? "停止幻灯片" : "幻灯片";
        ToolTip.SetTip(_slideshowButton, _slideshowPlaying ? "停止自动播放（空格）" : "自动播放当前序列（空格）");
        _infoText.Text = item.InfoText;
        _infoButton.Content = _infoVisible ? "隐藏信息" : "信息";
        UpdateNextButtonMargin();
    }

    private void ToggleSlideshow()
    {
        _slideshowPlaying = !_slideshowPlaying;
        if (_slideshowPlaying)
        {
            _slideshowTimer.Interval = SlideshowInterval;
            _slideshowTimer.Start();
        }
        else
        {
            _slideshowTimer.Stop();
        }

        UpdateChrome(Current);
    }

    private void OnSlideshowTick(object? sender, EventArgs e)
    {
        if (!_slideshowPlaying)
        {
            _slideshowTimer.Stop();
            return;
        }

        if (_items.Count <= 1)
        {
            // A single image stays on screen; keep the timer alive so a later navigation
            // (for example after opening a new sequence) continues the slideshow.
            return;
        }

        // Slideshow wraps around; manual navigation above still stops at the ends.
        _index = (_index + 1) % _items.Count;
        _ = LoadCurrentAsync();
        UpdateChrome(Current);
    }

    private void UpdateNextButtonMargin()
    {
        _nextButton.Margin = new Thickness(0, 0, _infoVisible ? 352 : 16, 0);
        _hScrollbar.Margin = new Thickness(24, 0, _infoVisible ? 366 : 210, 8);
        _vScrollbar.Margin = new Thickness(0, 78, _infoVisible ? 356 : 10, 78);
    }

    private void ToggleInfo()
    {
        _infoVisible = !_infoVisible;
        _infoPanel.IsVisible = _infoVisible;
        _infoButton.Content = _infoVisible ? "隐藏信息" : "信息";
        UpdateNextButtonMargin();
    }

    private void Navigate(int delta)
    {
        var next = Math.Clamp(_index + delta, 0, _items.Count - 1);
        if (next == _index)
        {
            return;
        }

        _index = next;
        _ = LoadCurrentAsync();
    }

    private async void OnFavoriteClick(object? sender, RoutedEventArgs e)
    {
        var item = Current;
        if (item.Photo is not { } photo || _photoHost is null)
        {
            return;
        }

        try
        {
            await _photoHost.ToggleFavoriteAsync(photo);
            if (!IsVisible)
            {
                return;
            }

            UpdateChrome(item);
            ShowNotice(_photoHost.IsFavorite(photo.Key) ? "已收藏；仅保存在本机。" : "已取消收藏。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowNotice("收藏操作失败：" + ex.Message);
        }
    }

    private async void OnAlbumClick(object? sender, RoutedEventArgs e)
    {
        var item = Current;
        if (item.Photo is not { } photo || _photoHost is null)
        {
            return;
        }

        try
        {
            var pick = await PhotoAlbumPickerWindow.PickAsync(this, _photoHost.GetAlbums());
            if (pick is null || !IsVisible)
            {
                return;
            }

            PhotoAlbum? album;
            if (pick.IsNew)
            {
                album = await _photoHost.CreateAlbumAsync(pick.NewAlbumName!);
            }
            else
            {
                album = _photoHost.GetAlbums().FirstOrDefault(candidate => candidate.Id == pick.AlbumId);
            }

            if (album is null)
            {
                ShowNotice("相簿不存在，可能已被删除。");
                return;
            }

            if (await _photoHost.AddToAlbumAsync(photo, album.Id) && IsVisible)
            {
                ShowNotice($"已加入相簿“{album.Name}”；仅保存在本机。");
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowNotice("加入相簿失败：" + ex.Message);
        }
    }

    private async void OnCopyPathClick(object? sender, RoutedEventArgs e)
    {
        var copy = Current.CopyPath;
        if (copy is null)
        {
            return;
        }

        try
        {
            await copy();
            ShowNotice("路径已复制。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowNotice("复制路径失败：" + ex.Message);
        }
    }

    private async void OnCopyLinkClick(object? sender, RoutedEventArgs e)
    {
        var copy = Current.CopyLink;
        if (copy is null)
        {
            return;
        }

        try
        {
            await copy();
            ShowNotice("OneDrive 链接已复制。");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ShowNotice("复制链接失败：" + ex.Message);
        }
    }

    private void OpenInOneDrive()
    {
        var open = Current.OpenInOneDrive;
        if (open is null)
        {
            return;
        }

        open();
        ShowNotice("已在浏览器中打开 OneDrive。");
    }

    private void ShowNotice(string text)
    {
        _noticeText.Text = text;
        _noticeBanner.IsVisible = true;
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(_stage).Properties.IsLeftButtonPressed || _zoom.Scale <= 1.001)
        {
            return;
        }

        StopPanInertia();
        _dragging = true;
        _lastPointer = e.GetPosition(_stage);
        _lastPointerTimestamp = Stopwatch.GetTimestamp();
        e.Pointer.Capture(_stage);
        _stage.Focus();
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var point = e.GetPosition(_stage);
        var deltaX = point.X - _lastPointer.X;
        var deltaY = point.Y - _lastPointer.Y;
        var now = Stopwatch.GetTimestamp();
        var elapsedMs = _lastPointerTimestamp == 0
            ? 16
            : Math.Max(1.0, Stopwatch.GetElapsedTime(_lastPointerTimestamp, now).TotalMilliseconds);
        _lastPointerTimestamp = now;
        _lastPointer = point;
        if (Math.Abs(deltaX) + Math.Abs(deltaY) > 0.01)
        {
            var instantaneousX = deltaX / elapsedMs;
            var instantaneousY = deltaY / elapsedMs;
            _panVelocityX = _panVelocityX * 0.55 + instantaneousX * 0.45;
            _panVelocityY = _panVelocityY * 0.55 + instantaneousY * 0.45;
            var speed = Math.Sqrt(_panVelocityX * _panVelocityX + _panVelocityY * _panVelocityY);
            if (speed > 8.0)
            {
                _panVelocityX *= 8.0 / speed;
                _panVelocityY *= 8.0 / speed;
            }
        }

        if (TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            _zoom.PanBy(
                deltaX,
                deltaY,
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
        }

        ApplyTransform();
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        var idleMs = _lastPointerTimestamp == 0
            ? 1000
            : Stopwatch.GetElapsedTime(_lastPointerTimestamp).TotalMilliseconds;
        if (idleMs > 100)
        {
            _panVelocityX = 0;
            _panVelocityY = 0;
        }

        if (Math.Abs(_panVelocityX) > 0.05 || Math.Abs(_panVelocityY) > 0.05)
        {
            _inertiaTimestamp = Stopwatch.GetTimestamp();
            _panInertiaTimer.Start();
        }

        e.Handled = true;
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (Math.Abs(e.Delta.Y) < 0.001)
        {
            return;
        }

        StopPanInertia();
        var notches = Math.Clamp(e.Delta.Y, -4, 4);
        ZoomAt(e.GetPosition(_stage), Math.Pow(PhotoZoomModel.ZoomStep, notches));
        e.Handled = true;
    }

    private void OnStageDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control source
            && (source is Button
                || source.FindAncestorOfType<Button>() is not null
                || source.GetVisualAncestors().OfType<Control>().Any(control => control.Classes.Contains("lightboxPill"))))
        {
            e.Handled = true;
            return;
        }

        if (_zoom.Scale <= 1.001)
        {
            ZoomAt(e.GetPosition(_stage), 2.0);
        }
        else
        {
            ResetTransform();
        }

        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
                Navigate(-1);
                e.Handled = true;
                break;
            case Key.Right:
                Navigate(1);
                e.Handled = true;
                break;
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Add:
            case Key.OemPlus:
                ZoomAtCenter(PhotoZoomModel.ZoomStep);
                e.Handled = true;
                break;
            case Key.Subtract:
            case Key.OemMinus:
                ZoomAtCenter(1 / PhotoZoomModel.ZoomStep);
                e.Handled = true;
                break;
            case Key.D0:
            case Key.NumPad0:
            case Key.F:
                ResetTransform();
                e.Handled = true;
                break;
            case Key.I:
                ToggleInfo();
                e.Handled = true;
                break;
            case Key.Space:
                ToggleSlideshow();
                e.Handled = true;
                break;
        }
    }

    private void ZoomAtCenter(double factor)
    {
        ZoomAt(new Point(_stage.Bounds.Width / 2, _stage.Bounds.Height / 2), factor);
    }

    private void ZoomAt(Point point, double factor)
    {
        if (!TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            return;
        }

        StopPanInertia();
        _zoom.ZoomAt(
            point.X,
            point.Y,
            factor,
            _stage.Bounds.Width,
            _stage.Bounds.Height,
            contentWidth,
            contentHeight);
        ApplyTransform();
    }

    private void ResetTransform()
    {
        StopPanInertia();
        _zoom.Reset();
        ApplyTransform();
    }

    private void ApplyTransform()
    {
        var scale = _zoom.Scale;
        if (TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            // 模型给出的原点就是缩放后位图左上角在舞台上的位置。直接设置 Canvas 尺寸与
            // 位置，不经过 RenderTransform，也不依赖 Image 控件的 letterbox 布局。
            var origin = _zoom.GetContentOrigin(
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
            _image.Width = contentWidth * scale;
            _image.Height = contentHeight * scale;
            Canvas.SetLeft(_image, origin.X);
            Canvas.SetTop(_image, origin.Y);
            _image.IsVisible = true;
        }
        else
        {
            _image.IsVisible = false;
        }

        _stage.Cursor = scale > 1.001 ? PanCursor : ArrowCursor;
        UpdateZoomLabel();
        UpdateScrollbars();
    }

    private void UpdateZoomLabel()
    {
        string label;
        if (_zoom.Scale <= 1.0001)
        {
            label = "适应";
        }
        else if (TryGetFitContentSize(out var contentWidth, out _)
                 && _displayedImage is not null
                 && _displayedImage.PixelSize.Width > 0)
        {
            var fitScale = contentWidth / _displayedImage.PixelSize.Width;
            label = Math.Round(fitScale * _zoom.Scale * 100).ToString("0", CultureInfo.InvariantCulture) + "%";
        }
        else
        {
            label = "—";
        }

        if (_zoomLabel != label)
        {
            _zoomLabel = label;
            _zoomResetButton.Content = label;
        }
    }

    private void OnStageSizeChanged()
    {
        if (TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            _zoom.Clamp(
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
        }

        ApplyTransform();
    }

    private void OnScrollbarValueChanged(bool horizontal, double value)
    {
        if (_updatingScrollbars || !TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            return;
        }

        StopPanInertia();
        if (horizontal)
        {
            _zoom.SetScrollOffset(
                horizontal: true,
                value,
                _stage.Bounds.Width,
                contentWidth);
        }
        else
        {
            _zoom.SetScrollOffset(
                horizontal: false,
                value,
                _stage.Bounds.Height,
                contentHeight);
        }

        ApplyTransform();
    }

    private void UpdateScrollbars()
    {
        if (_updatingScrollbars)
        {
            return;
        }

        _updatingScrollbars = true;
        try
        {
            if (!TryGetFitContentSize(out var contentWidth, out var contentHeight))
            {
                _hScrollbar.IsVisible = false;
                _vScrollbar.IsVisible = false;
                return;
            }

            UpdateScrollbar(
                _hScrollbar,
                horizontal: true,
                _stage.Bounds.Width,
                contentWidth);
            UpdateScrollbar(
                _vScrollbar,
                horizontal: false,
                _stage.Bounds.Height,
                contentHeight);
        }
        finally
        {
            _updatingScrollbars = false;
        }
    }

    private void UpdateScrollbar(ScrollBar bar, bool horizontal, double stageSize, double contentSize)
    {
        if (!_zoom.TryGetScrollInfo(horizontal, stageSize, contentSize, out var viewport, out var extent))
        {
            bar.IsVisible = false;
            return;
        }

        var maximum = Math.Max(0, extent - viewport);
        var offset = _zoom.GetScrollOffset(horizontal, stageSize, contentSize);
        bar.IsVisible = true;
        bar.Minimum = 0;
        bar.Maximum = maximum;
        bar.ViewportSize = viewport;
        bar.LargeChange = viewport;
        bar.SmallChange = Math.Max(8, viewport * 0.1);
        if (Math.Abs(bar.Value - offset) > 0.01)
        {
            bar.Value = offset;
        }
    }

    private void OnPanInertiaTick(object? sender, EventArgs e)
    {
        if (!_dragging
            && (Math.Abs(_panVelocityX) > 0.0001 || Math.Abs(_panVelocityY) > 0.0001)
            && TryGetFitContentSize(out var contentWidth, out var contentHeight))
        {
            var now = Stopwatch.GetTimestamp();
            var deltaMs = _inertiaTimestamp == 0
                ? 16
                : Math.Clamp(Stopwatch.GetElapsedTime(_inertiaTimestamp, now).TotalMilliseconds, 1, 40);
            _inertiaTimestamp = now;
            var before = _zoom.GetContentOrigin(
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
            _zoom.PanBy(
                _panVelocityX * deltaMs,
                _panVelocityY * deltaMs,
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
            var after = _zoom.GetContentOrigin(
                _stage.Bounds.Width,
                _stage.Bounds.Height,
                contentWidth,
                contentHeight);
            if (Math.Abs(after.X - before.X) < 0.001)
            {
                _panVelocityX = 0;
            }

            if (Math.Abs(after.Y - before.Y) < 0.001)
            {
                _panVelocityY = 0;
            }

            var decay = Math.Pow(0.93, deltaMs / 16.0);
            _panVelocityX *= decay;
            _panVelocityY *= decay;
            ApplyTransform();
            if (Math.Abs(_panVelocityX) < 0.02 && Math.Abs(_panVelocityY) < 0.02)
            {
                StopPanInertia();
            }

            return;
        }

        StopPanInertia();
    }

    private void StopPanInertia()
    {
        _panInertiaTimer.Stop();
        _panVelocityX = 0;
        _panVelocityY = 0;
        _inertiaTimestamp = 0;
    }

    private bool TryGetFitContentSize(out double contentWidth, out double contentHeight)
    {
        contentWidth = 0;
        contentHeight = 0;
        if (_displayedImage is null)
        {
            return false;
        }

        var stageWidth = _stage.Bounds.Width;
        var stageHeight = _stage.Bounds.Height;
        var pixelWidth = _displayedImage.PixelSize.Width;
        var pixelHeight = _displayedImage.PixelSize.Height;
        if (stageWidth <= 0 || stageHeight <= 0 || pixelWidth <= 0 || pixelHeight <= 0)
        {
            return false;
        }

        var fit = Math.Min(stageWidth / pixelWidth, stageHeight / pixelHeight);
        contentWidth = pixelWidth * fit;
        contentHeight = pixelHeight * fit;
        return true;
    }
}
