using System;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Shows Microsoft's official OneDrive sign-in page and waits until the authenticated page has
/// created the access token used by its own native file API. The window is used only for login.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2LoginWindow : Window
{
    public const string SignInUrl = "https://onedrive.live.com/my";

    private readonly WebView2Host _host;
    private readonly TextBlock _status;
    private readonly Button _finishButton;
    private readonly TaskCompletionSource<WebAuthSession> _result =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _completed;
    private bool _polling;

    public WebView2LoginWindow(string userDataFolder)
    {
        Title = "BetterOneDrive — 使用 Microsoft 账户登录";
        Width = 680;
        Height = 860;
        MinWidth = 520;
        MinHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        RequestedThemeVariant = ThemeVariant.Dark;
        Background = new SolidColorBrush(Color.Parse("#0B1220"));
        CanResize = true;
        ShowInTaskbar = true;

        _host = new WebView2Host(userDataFolder);
        _host.WebViewUnavailable += (_, _) => Fail(new CookieLoginException(
            "无法启动内嵌浏览器（可能缺少 Microsoft Edge WebView2 Runtime）。请安装 WebView2 Runtime 后重试。"));
        _host.NavigationCompleted += (_, uri) => OnNavigationCompleted(uri);

        var title = new TextBlock
        {
            Text = "使用 Microsoft 账户登录",
            FontSize = 17,
            FontWeight = FontWeight.SemiBold,
            Foreground = new SolidColorBrush(Color.Parse("#EDF2F9"))
        };

        var subtitle = new TextBlock
        {
            Text = "登录页由 Microsoft 官方提供。登录成功后 BetterOneDrive 会使用原生界面管理文件，不再显示 OneDrive 网页。",
            FontSize = 12,
            Foreground = new SolidColorBrush(Color.Parse("#AAB7C9")),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        };

        var header = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#111C31")),
            BorderBrush = new SolidColorBrush(Color.Parse("#26385A")),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(18, 12, 18, 12),
            Child = new StackPanel { Children = { title, subtitle } }
        };

        _status = new TextBlock
        {
            Text = "正在打开 Microsoft 登录页面…",
            Foreground = new SolidColorBrush(Color.Parse("#D8E4FF")),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        _finishButton = new Button
        {
            Content = "完成登录",
            Padding = new Thickness(16, 7),
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _finishButton.Click += async (_, _) => await CaptureAsync(manual: true);

        var cancelButton = new Button
        {
            Content = "取消",
            Padding = new Thickness(14, 7),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        cancelButton.Click += (_, _) => Cancel();

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { _finishButton, cancelButton }
        };

        var footerContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { _status, buttons }
        };
        Grid.SetColumn(buttons, 1);

        var footer = new Border
        {
            Background = new SolidColorBrush(Color.Parse("#111C31")),
            BorderBrush = new SolidColorBrush(Color.Parse("#26385A")),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(18, 10, 18, 10),
            Child = footerContent
        };

        var layout = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            Background = new SolidColorBrush(Color.Parse("#0B1220"))
        };
        layout.Children.Add(header);
        Grid.SetRow(_host, 1);
        layout.Children.Add(_host);
        Grid.SetRow(footer, 2);
        layout.Children.Add(footer);
        Content = layout;

        Opened += async (_, _) =>
        {
            try
            {
                if (await _host.InitializeAsync())
                {
                    _host.Navigate(SignInUrl);
                    _host.FocusWebView();
                    SetStatus("请在下方 Microsoft 官方页面完成登录；进入 OneDrive 后会自动继续。");
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not initialize the embedded Microsoft sign-in browser.", ex);
                Fail(new CookieLoginException("无法启动内嵌浏览器，无法继续登录。", ex));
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
                AppLog.Info("WebView2 sign-in host close failed: " + ex.GetType().Name);
            }

            if (!_completed)
            {
                _completed = true;
                _result.TrySetCanceled();
            }
        };
    }

    public Task<WebAuthSession> Result => _result.Task;

    public void Cancel()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _result.TrySetCanceled();
        Dispatcher.UIThread.Post(Close);
    }

    private void OnNavigationCompleted(string uri)
    {
        if (_completed || string.IsNullOrWhiteSpace(uri))
        {
            return;
        }

        if (!Uri.TryCreate(uri, UriKind.Absolute, out var parsed))
        {
            return;
        }

        if (IsLoginHost(parsed.Host))
        {
            SetStatus("请在下方页面完成 Microsoft 登录；进入 OneDrive 后会自动继续。");
            return;
        }

        if (!IsOneDriveHost(parsed.Host))
        {
            return;
        }

        _ = PollUntilReadyAsync();
    }

    private async Task PollUntilReadyAsync()
    {
        if (_completed || _polling)
        {
            return;
        }

        _polling = true;
        try
        {
            SetStatus("正在等待 OneDrive 创建网页会话…");
            for (var attempt = 0; attempt < 30 && !_completed; attempt++)
            {
                await Task.Delay(700);
                if (await CaptureAsync(manual: false))
                {
                    return;
                }
            }
        }
        finally
        {
            _polling = false;
        }
    }

    private async Task<bool> CaptureAsync(bool manual)
    {
        if (_completed)
        {
            return true;
        }

        var core = _host.Core;
        if (core is null)
        {
            if (manual)
            {
                SetStatus("登录页面尚未准备好，请稍候再试。");
            }

            return false;
        }

        _finishButton.IsEnabled = false;
        try
        {
            SetStatus("正在读取 OneDrive 网页会话…");
            var session = await WebView2SessionReader.ReadAsync(core);
            if (session is not { IsUsable: true })
            {
                if (manual)
                {
                    SetStatus("还没有检测到有效的 OneDrive 会话。请先完成 Microsoft 登录。");
                }

                return false;
            }

            _completed = true;
            SetStatus("登录成功，正在打开原生文件管理器…");
            _result.TrySetResult(session);
            Dispatcher.UIThread.Post(Close);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Error("Could not read the OneDrive web session after sign-in.", ex);
            if (manual)
            {
                SetStatus("读取登录会话失败，请重试。");
            }

            return false;
        }
        finally
        {
            if (!_completed)
            {
                _finishButton.IsEnabled = true;
            }
        }
    }

    private void Fail(Exception error)
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        _result.TrySetException(error);
        Dispatcher.UIThread.Post(Close);
    }

    private void SetStatus(string text)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            _status.Text = text;
        }
        else
        {
            Dispatcher.UIThread.Post(() => _status.Text = text);
        }
    }

    private static bool IsLoginHost(string host) =>
        host.Equals("login.live.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("login.microsoft.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("account.live.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".login.live.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".login.microsoftonline.com", StringComparison.OrdinalIgnoreCase);

    private static bool IsOneDriveHost(string host) =>
        host.Equals("onedrive.live.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".onedrive.live.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("onedrive.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".onedrive.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".sharepoint.com", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".sharepoint.cn", StringComparison.OrdinalIgnoreCase)
        || host.Equals("www.office.com", StringComparison.OrdinalIgnoreCase)
        || host.Equals("www.microsoft365.com", StringComparison.OrdinalIgnoreCase);
}