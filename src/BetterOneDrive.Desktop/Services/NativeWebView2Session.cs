using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Runs a WebView2 login/session window on its own STA thread with a native Win32 message loop.
/// It deliberately does not use Avalonia's NativeControlHost: WebView2 158 rejects the child HWND
/// that Avalonia creates on some machines (RPC_E_DISCONNECTED), while a normal top-level HWND
/// works reliably.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class NativeWebView2Session
{
    private const string HomeUrl = "https://onedrive.live.com/";

    internal const string LoginUrl =
        "https://login.live.com/login.srf?wa=wsignin1.0&rpsnv=13&rver=7.0.6737.0"
        + "&wp=MBI_SSL&wreply=https%3A%2F%2Fonedrive.live.com%2F&lc=1033&id=250206";

    public static Task<WebAuthSession?> RunAsync(
        string userDataFolder,
        IReadOnlyList<BrowserCookie>? cookies,
        bool visible,
        bool clearProfile,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? startUrl = null)
    {
        var runner = new Runner(
            userDataFolder,
            cookies ?? Array.Empty<BrowserCookie>(),
            visible,
            clearProfile,
            timeout,
            string.IsNullOrWhiteSpace(startUrl) ? HomeUrl : startUrl!);
        return runner.RunAsync(cancellationToken);
    }

    private sealed class Runner
    {
        private const string OneDriveUrl = "https://onedrive.live.com/";
        private readonly string _userDataFolder;
        private readonly IReadOnlyList<BrowserCookie> _cookies;
        private readonly bool _visible;
        private readonly bool _clearProfile;
        private readonly TimeSpan _timeout;
        private readonly string _startUrl;

        private IntPtr _hwnd;
        private GCHandle _selfHandle;
        private CoreWebView2Environment? _environment;
        private CoreWebView2Controller? _controller;
        private readonly TaskCompletionSource<WebAuthSession?> _bridgeSession =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool _closed;
        private bool _nudgedToDrive;

        public Runner(
            string userDataFolder,
            IReadOnlyList<BrowserCookie> cookies,
            bool visible,
            bool clearProfile,
            TimeSpan timeout,
            string startUrl)
        {
            _userDataFolder = userDataFolder;
            _cookies = cookies;
            _visible = visible;
            _clearProfile = clearProfile;
            _timeout = timeout;
            _startUrl = startUrl;
        }

        public Task<WebAuthSession?> RunAsync(CancellationToken cancellationToken)
        {
            var completion = new TaskCompletionSource<WebAuthSession?>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() => ThreadMain(completion, cancellationToken))
            {
                IsBackground = true,
                Name = "BetterOneDrive WebView2 auth"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return completion.Task;
        }

        private void ThreadMain(
            TaskCompletionSource<WebAuthSession?> completion,
            CancellationToken cancellationToken)
        {
            var context = new PumpSynchronizationContext();
            try
            {
                EnsureWindowClass();
                SynchronizationContext.SetSynchronizationContext(context);
                _hwnd = CreateWindowEx(
                    0,
                    WindowClassName,
                    "登录 Microsoft OneDrive",
                    _visible
                        ? WsOverlappedWindow | WsClipChildren
                        : WsPopup,
                    _visible ? 80 : -32000,
                    _visible ? 80 : -32000,
                    _visible ? 1000 : 2,
                    _visible ? 780 : 2,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    GetModuleHandle(null),
                    IntPtr.Zero);

                if (_hwnd == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        "Could not create the native WebView2 window (Win32 error "
                        + Marshal.GetLastWin32Error()
                        + ").");
                }

                _selfHandle = GCHandle.Alloc(this);
                SetWindowLongPtr(_hwnd, GwlUserData, GCHandle.ToIntPtr(_selfHandle));

                if (_visible)
                {
                    CenterWindow();
                }

                AppLog.Info(
                    $"Native WebView2 window created (hwnd=0x{_hwnd.ToInt64():X}, visible={_visible}).");

                using var registration = cancellationToken.Register(() =>
                {
                    _closed = true;
                    if (_hwnd != IntPtr.Zero)
                    {
                        PostMessage(_hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
                    }
                });

                var browserTask = RunBrowserAsync(cancellationToken);
                while (!browserTask.IsCompleted)
                {
                    context.Drain();
                    PumpMessages();
                    Thread.Sleep(1);
                }

                context.Drain();
                var session = browserTask.GetAwaiter().GetResult();
                completion.TrySetResult(session);
            }
            catch (OperationCanceledException)
            {
                completion.TrySetCanceled(cancellationToken);
            }
            catch (Exception ex)
            {
                AppLog.Error("Native WebView2 session failed.", ex);
                completion.TrySetException(ex);
            }
            finally
            {
                Cleanup();
            }
        }

        private async Task<WebAuthSession?> RunBrowserAsync(CancellationToken cancellationToken)
        {
            _environment = await CoreWebView2Environment
                .CreateAsync(null, _userDataFolder)
                .ConfigureAwait(true);
            AppLog.Info(
                "Native WebView2 environment ready: "
                + CoreWebView2Environment.GetAvailableBrowserVersionString());

            if (_closed || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            _controller = await CreateControllerAsync(_environment, cancellationToken)
                .ConfigureAwait(true);
            AppLog.Info("Native WebView2 controller created.");

            if (_closed || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            _controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(11, 18, 32);
            _controller.BoundsMode = CoreWebView2BoundsMode.UseRasterizationScale;
            UpdateBounds();
            _controller.IsVisible = true;

            var core = _controller.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = true;
            settings.AreDefaultContextMenusEnabled = true;
            settings.IsZoomControlEnabled = true;
            settings.IsWebMessageEnabled = true;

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

            core.NavigationStarting += (_, e) =>
                AppLog.Info("Native WebView2 navigation starting: " + SafeUri(e.Uri));
            core.NavigationCompleted += (_, e) =>
                AppLog.Info(
                    $"Native WebView2 navigation completed (success={e.IsSuccess}, status={e.WebErrorStatus}): {SafeUri(core.Source)}");

            if (_clearProfile)
            {
                try
                {
                    await core.Profile
                        .ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile)
                        .ConfigureAwait(true);
                }
                catch (Exception ex)
                {
                    AppLog.Info("WebView2 profile clear failed: " + ex.GetType().Name);
                }
            }

            if (_cookies.Count > 0)
            {
                await ImportCookiesAsync(core).ConfigureAwait(true);
            }

            if (_closed || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            core.WebMessageReceived += (_, e) => OnWebMessageReceived(core, e);
            try
            {
                var installBridge = core.AddScriptToExecuteOnDocumentCreatedAsync(
                    WebView2TokenReader.BridgeScript);
                var installed = await Task.WhenAny(
                        installBridge,
                        Task.Delay(TimeSpan.FromSeconds(5), cancellationToken))
                    .ConfigureAwait(true);
                cancellationToken.ThrowIfCancellationRequested();
                if (installed == installBridge)
                {
                    await installBridge.ConfigureAwait(true);
                    AppLog.Info("WebView2 token page bridge installed.");
                }
                else
                {
                    AppLog.Info("WebView2 token page bridge installation timed out; continuing with navigation.");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Info("WebView2 token page bridge could not be installed: " + ex.GetType().Name);
            }

            core.Navigate(_startUrl);
            AppLog.Info("Native WebView2 navigated to " + _startUrl);

            if (_visible)
            {
                CenterWindow();
                ShowWindow(_hwnd, SwShowNormal);
                UpdateWindow(_hwnd);
                SetForegroundWindow(_hwnd);
                AppLog.Info("Native WebView2 login window is now visible.");
            }

            var deadline = DateTime.UtcNow + _timeout;
            while (!_closed
                   && !cancellationToken.IsCancellationRequested
                   && DateTime.UtcNow < deadline)
            {
                var wait = await Task.WhenAny(
                        _bridgeSession.Task,
                        Task.Delay(900, CancellationToken.None))
                    .ConfigureAwait(true);
                if (_closed || cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                if (wait == _bridgeSession.Task)
                {
                    var session = await _bridgeSession.Task.ConfigureAwait(true);
                    if (session is { IsUsable: true })
                    {
                        AppLog.Info(
                            "Native WebView2 session detected a usable OneDrive web session.");
                        return session;
                    }
                }

                await NudgeToDriveAsync(core).ConfigureAwait(true);
            }

            return null;
        }

        private async Task NudgeToDriveAsync(CoreWebView2 core)
        {
            if (_nudgedToDrive)
            {
                return;
            }

            var source = core.Source ?? string.Empty;
            if (!source.Contains("login.live.com", StringComparison.OrdinalIgnoreCase)
                && !source.Contains("account.live.com", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            try
            {
                var cookiesTask = core.CookieManager.GetCookiesAsync("https://login.live.com/");
                var completed = await Task.WhenAny(
                        cookiesTask,
                        Task.Delay(TimeSpan.FromSeconds(2)))
                    .ConfigureAwait(true);
                if (completed != cookiesTask)
                {
                    return;
                }

                var cookies = await cookiesTask.ConfigureAwait(true);
                var authenticated = cookies.Any(cookie =>
                    string.Equals(cookie.Name, "FedAuth", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cookie.Name, "RPSSecAuth", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(cookie.Name, "__Host-MSAAUTH", StringComparison.OrdinalIgnoreCase));
                if (!authenticated)
                {
                    return;
                }

                _nudgedToDrive = true;
                AppLog.Info(
                    "Microsoft authentication cookies are present but the page is still on the sign-in host; navigating to OneDrive.");
                core.Navigate(OneDriveUrl);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Info("Could not inspect Microsoft authentication cookies: " + ex.GetType().Name);
            }
        }

        private void OnWebMessageReceived(
            CoreWebView2 core,
            CoreWebView2WebMessageReceivedEventArgs args)
        {
            if (_bridgeSession.Task.IsCompleted)
            {
                return;
            }

            WebAuthSession? token;
            try
            {
                token = WebView2TokenReader.TryParse(args.WebMessageAsJson);
            }
            catch (Exception ex)
            {
                AppLog.Info("WebView2 page bridge message was not a token: " + ex.GetType().Name);
                return;
            }

            if (token is null)
            {
                return;
            }

            _ = CompleteBridgeSessionAsync(core, token);
        }

        private async Task CompleteBridgeSessionAsync(CoreWebView2 core, WebAuthSession token)
        {
            try
            {
                var session = await WebView2SessionReader
                    .CompleteAsync(core, token)
                    .ConfigureAwait(true);
                if (session is { IsUsable: true })
                {
                    _bridgeSession.TrySetResult(session);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Info("WebView2 page bridge could not read cookies: " + ex.GetType().Name);
            }
        }

        private async Task<CoreWebView2Controller> CreateControllerAsync(
            CoreWebView2Environment environment,
            CancellationToken cancellationToken)
        {
            const int RpcDisconnected = unchecked((int)0x80010108);
            const int ServerExecFailure = unchecked((int)0x80080005);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await environment
                        .CreateCoreWebView2ControllerAsync(_hwnd)
                        .ConfigureAwait(true);
                }
                catch (COMException ex) when (
                    (ex.HResult == RpcDisconnected || ex.HResult == ServerExecFailure)
                    && attempt < 4)
                {
                    AppLog.Info(
                        $"WebView2 controller attempt {attempt} failed (0x{ex.HResult:X8}); retrying after the browser process settles.");
                    await Task.Delay(TimeSpan.FromMilliseconds(900 * attempt), cancellationToken)
                        .ConfigureAwait(true);
                    if (_closed || cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }
                }
            }
        }

        private Task ImportCookiesAsync(CoreWebView2 core)
        {
            var imported = 0;
            foreach (var cookie in _cookies)
            {
                if (string.IsNullOrWhiteSpace(cookie.Name) || string.IsNullOrWhiteSpace(cookie.Value))
                {
                    continue;
                }

                try
                {
                    var webViewCookie = core.CookieManager.CreateCookie(
                        cookie.Name,
                        cookie.Value,
                        cookie.Domain,
                        string.IsNullOrWhiteSpace(cookie.Path) ? "/" : cookie.Path);
                    webViewCookie.IsSecure = cookie.Secure;
                    webViewCookie.IsHttpOnly = cookie.HttpOnly;
                    if (cookie.ExpiresUtc is { } expires && expires > DateTimeOffset.UtcNow)
                    {
                        webViewCookie.Expires = expires.UtcDateTime;
                    }

                    core.CookieManager.AddOrUpdateCookie(webViewCookie);
                    imported++;
                }
                catch (Exception ex)
                {
                    AppLog.Info(
                        "Could not import a browser cookie for "
                        + cookie.Domain
                        + ": "
                        + ex.GetType().Name);
                }
            }

            AppLog.Info($"Imported {imported} browser cookies into the WebView2 profile.");
            return Task.CompletedTask;
        }

        private void UpdateBounds()
        {
            if (_controller is null || _hwnd == IntPtr.Zero || !GetClientRect(_hwnd, out var rect))
            {
                return;
            }

            _controller.Bounds = new System.Drawing.Rectangle(
                0,
                0,
                Math.Max(1, rect.Right - rect.Left),
                Math.Max(1, rect.Bottom - rect.Top));
        }

        private void CenterWindow()
        {
            var width = 1000;
            var height = 780;
            var screenWidth = GetSystemMetrics(0);
            var screenHeight = GetSystemMetrics(1);
            SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                Math.Max(0, (screenWidth - width) / 2),
                Math.Max(0, (screenHeight - height) / 2),
                width,
                height,
                SwpNoZOrder | SwpNoActivate);
        }

        private void CloseFromUser()
        {
            _closed = true;
            if (_hwnd != IntPtr.Zero && IsWindow(_hwnd))
            {
                _ = DestroyWindow(_hwnd);
            }
        }

        private void Cleanup()
        {
            try
            {
                _controller?.Close();
            }
            catch (Exception ex)
            {
                AppLog.Info("Native WebView2 controller close failed: " + ex.GetType().Name);
            }
            finally
            {
                _controller = null;
                _environment = null;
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
                AppLog.Info("Native WebView2 window close failed: " + ex.GetType().Name);
            }
            finally
            {
                _hwnd = IntPtr.Zero;
            }

            if (_selfHandle.IsAllocated)
            {
                _selfHandle.Free();
            }

            SynchronizationContext.SetSynchronizationContext(null);
        }

        internal static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
        {
            var self = FromHandle(hwnd);
            switch (message)
            {
                case WmClose:
                    self?.CloseFromUser();
                    return IntPtr.Zero;
                case WmSize:
                    self?.UpdateBounds();
                    return IntPtr.Zero;
                case WmEraseBackground:
                    return (IntPtr)1;
                default:
                    return DefWindowProc(hwnd, message, wParam, lParam);
            }
        }

        private static Runner? FromHandle(IntPtr hwnd)
        {
            var pointer = GetWindowLongPtr(hwnd, GwlUserData);
            return pointer == IntPtr.Zero
                ? null
                : GCHandle.FromIntPtr(pointer).Target as Runner;
        }
    }

    private sealed class PumpSynchronizationContext : SynchronizationContext
    {
        private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _queue = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            _queue.Enqueue((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (SynchronizationContext.Current == this)
            {
                d(state);
                return;
            }

            using var completed = new ManualResetEventSlim();
            Exception? error = null;
            Post(_ =>
            {
                try
                {
                    d(state);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    completed.Set();
                }
            }, null);
            completed.Wait();
            if (error is not null)
            {
                throw new InvalidOperationException("The WebView2 message loop callback failed.", error);
            }
        }

        public void Drain()
        {
            while (_queue.TryDequeue(out var work))
            {
                work.Callback(work.State);
            }
        }
    }

    private static string SafeUri(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Path)
            : value;
    }

    private static void PumpMessages()
    {
        while (PeekMessage(out var message, IntPtr.Zero, 0, 0, PmRemove))
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    private static void EnsureWindowClass()
    {
        if (_classRegistered)
        {
            return;
        }

        lock (ClassLock)
        {
            if (_classRegistered)
            {
                return;
            }

            _windowProc = Runner.WindowProc;
            var windowClass = new WindowClassEx
            {
                Size = (uint)Marshal.SizeOf<WindowClassEx>(),
                Style = 0,
                WindowProc = Marshal.GetFunctionPointerForDelegate(_windowProc),
                Instance = GetModuleHandle(null),
                Icon = IntPtr.Zero,
                Cursor = LoadCursor(IntPtr.Zero, (IntPtr)32512),
                Background = CreateSolidBrush(0x0020120B),
                MenuName = null,
                ClassName = WindowClassName,
                SmallIcon = IntPtr.Zero
            };

            if (RegisterClassEx(ref windowClass) == 0)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != 1410) // ERROR_CLASS_ALREADY_EXISTS
                {
                    throw new InvalidOperationException(
                        "Could not register the native WebView2 window class (Win32 error "
                        + error
                        + ").");
                }
            }

            _classRegistered = true;
        }
    }

    private static readonly object ClassLock = new();
    private static bool _classRegistered;
    private static WndProcDelegate? _windowProc;
    private const string WindowClassName = "BetterOneDrive.NativeWebView2.Auth";

    private const int WmClose = 0x0010;
    private const int WmSize = 0x0005;
    private const int WmEraseBackground = 0x0014;
    private const int GwlUserData = -21;
    private const int WsOverlappedWindow = 0x00CF0000;
    private const int WsPopup = unchecked((int)0x80000000);
    private const int WsClipChildren = 0x02000000;
    private const int SwShowNormal = 1;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint PmRemove = 0x0001;

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WindowClassEx
    {
        public uint Size;
        public uint Style;
        public IntPtr WindowProc;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMessage
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WindowClassEx windowClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint extendedStyle,
        string className,
        string windowName,
        int style,
        int x,
        int y,
        int width,
        int height,
        IntPtr parent,
        IntPtr menu,
        IntPtr instance,
        IntPtr parameter);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr insertAfter,
        int x,
        int y,
        int width,
        int height,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool PeekMessage(
        out NativeMessage message,
        IntPtr hwnd,
        uint minMessage,
        uint maxMessage,
        uint removeMessage);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref NativeMessage message);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref NativeMessage message);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);
}