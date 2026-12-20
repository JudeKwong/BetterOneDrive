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
    /// <summary>
    /// 同一份 user data folder 只创建一个 WebView2 环境：环境创建会拉起浏览器进程，
    /// 每开一个预览窗口重建一次要花几百毫秒到数秒，而且会丢掉 HTTP 缓存。
    /// </summary>
    private static readonly Dictionary<string, Task<CoreWebView2Environment>> SharedEnvironments =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly object SharedGate = new();

    private readonly string _userDataFolder;
    private readonly bool _shareEnvironment;
    private readonly TaskCompletionSource<bool> _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private IntPtr _hwnd;
    private bool _initializationStarted;
    private bool _usingRootParent;

    /// <param name="userDataFolder">浏览器 profile 目录。</param>
    /// <param name="shareEnvironment">
    /// 复用进程内同一 profile 的环境（预览窗口用）。登录流程会在同一个 profile 上清理浏览数据，
    /// 因此那里保持各建各的环境。
    /// </param>
    public WebView2Host(string userDataFolder, bool shareEnvironment = false)
    {
        _userDataFolder = userDataFolder;
        _shareEnvironment = shareEnvironment;
    }

    /// <summary>取（必要时创建）某个 profile 的共享环境；失败时把缓存项丢掉，下次重试。</summary>
    public static Task<CoreWebView2Environment> GetSharedEnvironmentAsync(string userDataFolder)
    {
        lock (SharedGate)
        {
            if (SharedEnvironments.TryGetValue(userDataFolder, out var existing))
            {
                return existing;
            }

            var created = CoreWebView2Environment.CreateAsync(null, userDataFolder);
            SharedEnvironments[userDataFolder] = created;
            return created;
        }
    }

    /// <summary>
    /// 应用启动时先把浏览器进程拉起来，第一次打开预览就不用等环境创建。
    /// 立刻返回，失败只记日志（例如没装 WebView2 Runtime）。
    /// </summary>
    public static void Prewarm(string userDataFolder)
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = Task.Run(async () =>
        {
            try
            {
                Directory.CreateDirectory(userDataFolder);
                await GetSharedEnvironmentAsync(userDataFolder).ConfigureAwait(false);
                AppLog.Info("WebView2 preview environment prewarmed: " + userDataFolder);
            }
            catch (Exception ex)
            {
                ForgetEnvironment(userDataFolder);
                AppLog.Info("WebView2 preview prewarm failed: " + ex.GetType().Name);
            }
        });
    }

    /// <summary>丢弃某个 profile 的共享环境（profile 目录要删除前调用）。</summary>
    public static void ForgetEnvironment(string userDataFolder)
    {
        lock (SharedGate)
        {
            SharedEnvironments.Remove(userDataFolder);
        }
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

        // The controller itself waits until this child's top-level window is visible;
        // starting here keeps initialization alive even if Loaded never fires for a
        // detached/offscreen host.
        StartInitialization();

        return new PlatformHandle(_hwnd, "HWND");
    }

    private void StartInitialization()
    {
        if (_initializationStarted)
        {
            return;
        }

        _initializationStarted = true;
        _ = CreateWebViewAsync();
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
            await WaitForVisibleHostAsync().ConfigureAwait(true);

            if (_shareEnvironment)
            {
                try
                {
                    _environment = await GetSharedEnvironmentAsync(_userDataFolder).ConfigureAwait(true);
                }
                catch
                {
                    ForgetEnvironment(_userDataFolder);
                    throw;
                }
            }
            else
            {
                _environment = await CoreWebView2Environment.CreateAsync(null, _userDataFolder)
                    .ConfigureAwait(true);
            }

            try
            {
                AppLog.Info("WebView2 runtime: " + CoreWebView2Environment.GetAvailableBrowserVersionString());
            }
            catch (Exception ex)
            {
                AppLog.Info("WebView2 runtime version could not be read: " + ex.GetType().Name);
            }

            try
            {
                _controller = await CreateControllerWithRetryAsync().ConfigureAwait(true);
            }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x80010108))
            {
                _controller = await CreateRootParentControllerAsync(_environment)
                    .ConfigureAwait(true);
            }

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

    private async Task WaitForVisibleHostAsync()
    {
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (_hwnd != IntPtr.Zero
                && IsWindow(_hwnd)
                && IsWindowVisible(_hwnd)
                && TopLevel.GetTopLevel(this) is Window { IsVisible: true })
            {
                // Let Avalonia finish the show/layout pass that owns the parent HWND.
                await Task.Delay(300).ConfigureAwait(true);
                var parent = GetParent(_hwnd);
                var root = GetAncestor(_hwnd, 2);
                AppLog.Info(
                    $"WebView2 host window is visible; hwnd=0x{_hwnd.ToInt64():X}, parent=0x{parent.ToInt64():X}, root=0x{root.ToInt64():X}, parentVisible={IsWindowVisible(parent)}, rootVisible={IsWindowVisible(root)}.");
                return;
            }

            await Task.Delay(50).ConfigureAwait(true);
        }

        AppLog.Info("WebView2 host visibility wait timed out; trying to create the controller anyway.");
    }

    private async Task<CoreWebView2Controller> CreateControllerWithRetryAsync()
    {
        var environment = _environment
            ?? throw new InvalidOperationException("The WebView2 environment is not initialized.");

        Exception? lastError = null;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            try
            {
                AppLog.Info(
                    $"WebView2 controller attempt {attempt}: hwnd=0x{_hwnd.ToInt64():X}, valid={IsWindow(_hwnd)}, parent=0x{GetParent(_hwnd).ToInt64():X}, root=0x{GetAncestor(_hwnd, 2).ToInt64():X}.");
                return await environment.CreateCoreWebView2ControllerAsync(_hwnd)
                    .ConfigureAwait(true);
            }
            catch (COMException ex) when (ex.HResult == unchecked((int)0x80010108))
            {
                // The runtime occasionally starts its browser process while a previous
                // controller/profile is still shutting down. A short retry avoids a
                // permanent sign-in failure in that window.
                lastError = ex;
                AppLog.Info($"WebView2 controller attempt {attempt} disconnected; retrying.");
                if (attempt < 3)
                {
                    await Task.Delay(500).ConfigureAwait(true);
                }
            }
        }

        throw lastError ?? new InvalidOperationException("Could not create the WebView2 controller.");
    }

    private async Task<CoreWebView2Controller> CreateRootParentControllerAsync(
        CoreWebView2Environment environment)
    {
        var root = GetAncestor(_hwnd, 2);
        if (root == IntPtr.Zero || root == _hwnd || !IsWindow(root))
        {
            throw new InvalidOperationException("The host window has no valid top-level ancestor.");
        }

        AppLog.Info(
            $"WebView2 child-parent controller failed; retrying with the top-level window 0x{root.ToInt64():X}.");
        var controller = await environment.CreateCoreWebView2ControllerAsync(root)
            .ConfigureAwait(true);
        _usingRootParent = true;
        return controller;
    }

    private void UpdateBounds(Size size)
    {
        if (_controller is null)
        {
            return;
        }

        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1.0;
        _controller.RasterizationScale = scale;

        if (_usingRootParent)
        {
            var root = GetAncestor(_hwnd, 2);
            if (root != IntPtr.Zero && GetWindowRect(_hwnd, out var rect))
            {
                var origin = new POINT { X = rect.Left, Y = rect.Top };
                if (ScreenToClient(root, ref origin))
                {
                    _controller.Bounds = new System.Drawing.Rectangle(
                        origin.X,
                        origin.Y,
                        Math.Max(1, rect.Right - rect.Left),
                        Math.Max(1, rect.Bottom - rect.Top));
                    return;
                }
            }
        }

        var width = Math.Max(1, (int)Math.Ceiling(size.Width));
        var height = Math.Max(1, (int)Math.Ceiling(size.Height));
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

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref POINT point);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
