using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Dedicated preview window for image, PDF, audio and video content served by the loopback
/// preview cache. The main file manager remains a native Avalonia UI.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2FilePreviewWindow : Window, INavigationPreviewWindow
{
    private readonly WebView2Host _host;
    private readonly TextBlock _status;
    private readonly string _previewUrl;
    private readonly Action<PreviewNavigationDirection>? _onNavigate;
    private TextBlock? _titleText;
    private TextBlock? _subtitleText;
    private PreviewMediaKind _kind;
    private bool _pageReady;

    public WebView2FilePreviewWindow(
        PreviewMediaKind kind,
        FilePreviewRequest request,
        string previewUrl,
        string userDataFolder,
        Action? openWeb,
        bool hasPrevious,
        bool hasNext,
        Action<PreviewNavigationDirection>? onNavigate = null)
    {
        _previewUrl = previewUrl;
        _onNavigate = onNavigate;
        _kind = kind;
        Title = "BetterOneDrive — 文件预览";
        Width = 980;
        Height = 760;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        CanResize = true;
        Background = UiTheme.Background;

        var title = new TextBlock
        {
            Text = request.FileName,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = UiTheme.Text,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var subtitle = new TextBlock
        {
            Text = kind switch
            {
                PreviewMediaKind.Image => "图片预览 · 滚轮缩放，拖动画布移动",
                PreviewMediaKind.Video => "视频预览 · 滚轮缩放，拖动画面移动",
                PreviewMediaKind.Audio => "音频预览",
                _ => "PDF 预览"
            },
            FontSize = 11.5,
            Foreground = UiTheme.Muted,
            Margin = new Thickness(0, 3, 0, 0)
        };
        _titleText = title;
        _subtitleText = subtitle;
        var headerText = new StackPanel { Children = { title, subtitle }, VerticalAlignment = VerticalAlignment.Center };
        var navigation = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        var headerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { headerText, navigation }
        };
        Grid.SetColumn(navigation, 1);
        var header = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12),
            Child = headerGrid
        };

        // 预览窗口共用一个 WebView2 环境与持久化 profile：浏览器进程只起一次，HTTP 缓存也能留下来。
        _host = new WebView2Host(userDataFolder, shareEnvironment: true);
        _host.WebViewUnavailable += (_, _) =>
            SetStatus("无法启动 WebView2 预览。请安装 Microsoft Edge WebView2 Runtime。");
        _host.NavigationCompleted += (_, _) =>
            SetStatus(kind == PreviewMediaKind.Pdf ? "PDF 缓存预览" : "缓存预览");
        _status = new TextBlock
        {
            Text = "正在准备缓存预览…",
            FontSize = 11,
            Foreground = UiTheme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(18, 0, 0, 0)
        };
        var footerButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(12)
        };
        if (openWeb is not null)
        {
            var openButton = new Button { Content = "在 OneDrive 中打开", Padding = new Thickness(14, 6), Classes = { "secondary" } };
            openButton.Click += (_, _) => openWeb();
            footerButtons.Children.Add(openButton);
        }

        var footerGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { _status, footerButtons }
        };
        Grid.SetColumn(footerButtons, 1);
        var footer = new Border
        {
            Background = UiTheme.Surface,
            BorderBrush = UiTheme.Border,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8),
            Child = footerGrid
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(header);
        Grid.SetRow(_host, 1);
        root.Children.Add(_host);
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);
        Content = root;

        Opened += async (_, _) =>
        {
            try
            {
                if (await _host.InitializeAsync())
                {
                    if (_host.Core is { } core)
                    {
                        core.WebMessageReceived += OnWebMessageReceived;
                    }

                    _host.Navigate(_previewUrl);
                }
                else
                {
                    SetStatus("WebView2 预览不可用。");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not initialize the preview WebView2 host.", ex);
                SetStatus("无法打开此预览。");
            }
        };
        Closed += (_, _) =>
        {
            try
            {
                _host.Close();
            }
            catch (Exception ex)
            {
                AppLog.Info("WebView2 preview close failed: " + ex.GetType().Name);
            }
        };
    }

    public PreviewNavigationDirection? NavigationResult { get; private set; }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        var message = e.TryGetWebMessageAsString();
        if (message == "bod-ready") _pageReady = true;
        else if (message == "bod-prev") NavigateOrClose(PreviewNavigationDirection.Previous);
        else if (message == "bod-next") NavigateOrClose(PreviewNavigationDirection.Next);
    }

    private void NavigateOrClose(PreviewNavigationDirection direction)
    {
        if (_onNavigate is not null) _onNavigate(direction);
        else { NavigationResult = direction; Close(); }
    }

    /// <summary>
    /// 切到序列里的另一项。图片/视频且页面已就绪时只在页内换图（不重建页面、不丢缩放以外的状态），
    /// 其余情况整页导航。
    /// </summary>
    public void NavigateTo(
        PreviewMediaKind kind,
        FilePreviewRequest request,
        string viewerUrl,
        string mediaUrl,
        IReadOnlyList<string> prefetch,
        bool hasPrevious,
        bool hasNext)
    {
        if (_titleText is not null) _titleText.Text = request.FileName;
        if (_subtitleText is not null) _subtitleText.Text = kind switch { PreviewMediaKind.Image => "图片预览 · 滚轮缩放，拖动画布移动", PreviewMediaKind.Video => "视频预览 · 滚轮缩放，拖动画面移动", PreviewMediaKind.Audio => "音频预览", _ => "PDF 预览" };

        if (_pageReady
            && _host.Core is { } core
            && kind == _kind
            && kind is PreviewMediaKind.Image or PreviewMediaKind.Video
            && !string.IsNullOrEmpty(mediaUrl))
        {
            try
            {
                core.PostWebMessageAsJson(JsonSerializer.Serialize(new
                {
                    type = "navigate",
                    src = mediaUrl,
                    title = request.FileName,
                    prev = hasPrevious,
                    next = hasNext,
                    prefetch
                }));
                return;
            }
            catch (Exception ex)
            {
                AppLog.Info("In-page preview navigation failed, falling back to a reload: " + ex.GetType().Name);
            }
        }

        _kind = kind;
        _host.Navigate(viewerUrl);
    }

    private void SetStatus(string text)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            _status.Text = text;
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _status.Text = text);
        }
    }
}
