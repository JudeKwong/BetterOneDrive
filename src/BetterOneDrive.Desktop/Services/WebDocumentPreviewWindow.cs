using System;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

[SupportedOSPlatform("windows")]
internal sealed class WebDocumentPreviewWindow : Window, INavigationPreviewWindow
{
    private readonly WebView2Host _host;
    private readonly TextBlock _status;
    private readonly string _url;

    public WebDocumentPreviewWindow(
        FilePreviewRequest request,
        string url,
        string userDataFolder,
        Action? openWeb,
        bool hasPrevious,
        bool hasNext)
    {
        _url = url;
        Title = "BetterOneDrive — Office 在线预览";
        Width = 1100;
        Height = 800;
        MinWidth = 720;
        MinHeight = 520;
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
        var reload = new Button { Content = "刷新", Padding = new Thickness(10, 5) };
        reload.Click += (_, _) => _host?.Reload();
        navigation.Children.Add(reload);

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Children =
            {
                new TextBlock { Text = request.FileName, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = "Office 在线预览 · 如果要求登录，请在此窗口完成 Microsoft 登录", FontSize = 11.5, Foreground = Brush("#8FA0B8"), Margin = new Thickness(0, 3, 0, 0) }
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

        _host = new WebView2Host(userDataFolder);
        _host.WebViewUnavailable += (_, _) => SetStatus("无法启动 WebView2。请安装 Microsoft Edge WebView2 Runtime。");
        _host.NavigationCompleted += (_, _) => SetStatus("Office 在线预览");
        _host.NavigationFailed += (_, error) => SetStatus("页面加载失败：" + error);
        _status = new TextBlock
        {
            Text = "正在打开 Office 在线预览…",
            FontSize = 11,
            Foreground = Brush("#8FA0B8"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(18, 0, 0, 0)
        };
        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(12) };
        if (openWeb is not null)
        {
            var open = new Button { Content = "在浏览器中打开", Padding = new Thickness(14, 6) };
            open.Click += (_, _) => openWeb();
            footerButtons.Children.Add(open);
        }
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { _status, footerButtons } };
        Grid.SetColumn(footerButtons, 1);
        var footerBorder = new Border
        {
            Background = Brush("#18202B"),
            BorderBrush = Brush("#27313F"),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = footer
        };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(headerBorder);
        Grid.SetRow(_host, 1);
        root.Children.Add(_host);
        Grid.SetRow(footerBorder, 2);
        root.Children.Add(footerBorder);
        Content = root;

        Opened += async (_, _) =>
        {
            try
            {
                if (await _host.InitializeAsync())
                {
                    _host.Navigate(_url);
                }
                else
                {
                    SetStatus("WebView2 不可用。");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not open the Office web preview.", ex);
                SetStatus("无法打开 Office 在线预览。");
            }
        };
        Closed += (_, _) =>
        {
            try { _host.Close(); } catch { }
        };
    }

    public PreviewNavigationDirection? NavigationResult { get; private set; }

    private void SetStatus(string value)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            _status.Text = value;
        }
        else
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _status.Text = value);
        }
    }

    private static IBrush Brush(string color) => new SolidColorBrush(Color.Parse(color));
}