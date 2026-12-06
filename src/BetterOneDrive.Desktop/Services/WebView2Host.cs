using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using BetterOneDrive.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Hosts a WebView2 control inside an Avalonia window using the Win32 core API directly
/// (no WPF/WinForms dependency).
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2Host : NativeControlHost
{
    private readonly string _userDataFolder;
    private readonly TaskCompletionSource<bool> _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private IntPtr _hwnd;

    public WebView2Host(string userDataFolder)
    {
        _userDataFolder = userDataFolder;
    }

    /// <summary>Raised when WebView2 could not be created at all (runtime missing, etc.).</summary>
    public event EventHandler? WebViewUnavailable;

    /// <summary>Raised after every successful navigation with the resulting page URI.</summary>
    public event EventHandler<string>? NavigationCompleted;

    /// <summary>Raised when a navigation failed for a reason other than being superseded.</summary>
    public event EventHandler<string>? NavigationFailed;

    /// <summary>Raised when the back/forward stack changes.</summary>
    public event EventHandler? HistoryChanged;

    public CoreWebView2? Core => _controller?.CoreWebView2;

    public string? CurrentUrl => _controller?.CoreWebView2.Source;

    public bool CanGoBack => _controller?.CoreWebView2.CanGoBack == true;

    public bool CanGoForward => _controller?.CoreWebView2.CanGoForward == true;

    public async Task<bool> InitializeAsync()
    {
        return await _ready.Task.ConfigureAwait(true);
    }

    public void Navigate(string url)
    {
        var core = _controller?.CoreWebView2
            ?? throw new InvalidOperationException("The embedded browser is not initialized.");
        core.Navigate(url);
    }

    public void GoBack()
    {
        if (_controller?.CoreWebView2.CanGoBack == true)
        {
            _controller.CoreWebView2.GoBack();
        }
    }

    public void GoForward()
    {
        if (_controller?.CoreWebView2.CanGoForward == true)
        {
            _controller.CoreWebView2.GoForward();
        }
    }

    public void Reload()
    {
        _controller?.CoreWebView2.Reload();
    }

    public void FocusWebView()
    {
        _controller?.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
    }

    /// <summary>
    /// Closes the WebView2 controller eagerly. Avalonia still destroys the native host window when
    /// the control leaves the visual tree; this simply releases the profile sooner so sign-out can
    /// safely delete the shared browser data folder.
    /// </summary>
    public void Close()
    {
        try
        {
            _controller?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info("WebView2 controller close failed: " + ex.GetType().Name);
        }
        finally
        {
            _controller = null;
            _environment = null;
        }
    }

    public async Task<IReadOnlyList<CoreWebView2Cookie>> GetCookiesAsync(params string[] uris)
    {
        var core = _controller?.CoreWebView2;
        if (core is null)
        {
            return Array.Empty<CoreWebView2Cookie>();
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<CoreWebView2Cookie>();
        foreach (var uri in uris)
        {
            if (string.IsNullOrWhiteSpace(uri))
            {
                continue;
            }

            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(uri);
                foreach (var cookie in cookies)
                {
                    if (seen.Add($"{cookie.Name}|{cookie.Domain}|{cookie.Path}"))
                    {
                        result.Add(cookie);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Info($"Could not read cookies for {uri}: {ex.GetType().Name}");
            }
        }

        return result;
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hwnd = CreateWindowEx(
            0,
            "STATIC",
            string.Empty,
            WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN,
            0,
            0,
            10,
            10,
            parent.Handle,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            _ready.TrySetResult(false);
            throw new InvalidOperationException($"Could not create the WebView2 host window (Win32 error {error}).");
        }

        _ = CreateWebViewAsync();
        return new PlatformHandle(_hwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        try
        {
            _controller?.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info("WebView2 controller close failed: " + ex.GetType().Name);
        }
        finally
        {
            _controller = null;
            _environment = null;
            _ready.TrySetResult(false);
        }

        try
        {
            base.DestroyNativeControlCore(control);
        }
        catch (Exception ex)
        {
            // Avalonia's Win32 host occasionally rejects the handle type while tearing down;
            // it must never take the whole application down with it.
            AppLog.Info("Avalonia native host teardown failed: " + ex.GetType().Name);
        }

        try
        {
            if (_hwnd != IntPtr.Zero && IsWindow(_hwnd))
            {
                _ = DestroyWindow(_hwnd);
            }
        }
        catch (Exception ex)
        {
            AppLog.Info("WebView2 host window destroy failed: " + ex.GetType().Name);
        }

        _hwnd = IntPtr.Zero;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        UpdateBounds(size);
        return size;
    }

    private async Task CreateWebViewAsync()
    {
        try
        {
            _environment = await CoreWebView2Environment.CreateAsync(null, _userDataFolder)
                .ConfigureAwait(true);
            _controller = await _environment.CreateCoreWebView2ControllerAsync(_hwnd)
                .ConfigureAwait(true);

            _controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(11, 18, 32);
            _controller.BoundsMode = CoreWebView2BoundsMode.UseRasterizationScale;
            _controller.IsVisible = true;

            var core = _controller.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = true;
            settings.AreDefaultContextMenusEnabled = true;
            settings.IsZoomControlEnabled = true;

            try
            {
                core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            }
            catch (Exception ex)
            {
                AppLog.Info("WebView2 did not accept the preferred dark color scheme: " + ex.GetType().Name);
            }

            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    core.Navigate(e.Uri);
                }
            };

            core.NavigationCompleted += (_, e) =>
            {
                var uri = core.Source ?? string.Empty;
                if (e.IsSuccess)
                {
                    try
                    {
                        NavigationCompleted?.Invoke(this, uri);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Error("Embedded browser navigation handler failed.", ex);
                    }

                    return;
                }

                if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
                {
                    return;
                }

                try
                {
                    NavigationFailed?.Invoke(this, e.WebErrorStatus.ToString());
                }
                catch (Exception ex)
                {
                    AppLog.Error("Embedded browser failure handler failed.", ex);
                }
            };

            core.HistoryChanged += (_, _) =>
            {
                try
                {
                    HistoryChanged?.Invoke(this, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    AppLog.Error("Embedded browser history handler failed.", ex);
                }
            };

            UpdateBounds(new Size(Bounds.Width, Bounds.Height));
            _ready.TrySetResult(true);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not initialize WebView2.", ex);
            _ready.TrySetResult(false);
            WebViewUnavailable?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateBounds(Size size)
    {
        if (_controller is null)
        {
            return;
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        var width = Math.Max(1, (int)Math.Ceiling(size.Width));
        var height = Math.Max(1, (int)Math.Ceiling(size.Height));

        _controller.RasterizationScale = scale;
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, width, height);
    }

    private const int WS_CHILD = 0x40000000;
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_CLIPCHILDREN = 0x02000000;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}