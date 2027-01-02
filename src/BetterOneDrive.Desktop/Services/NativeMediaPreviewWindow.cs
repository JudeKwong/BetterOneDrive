using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Hosts image, video, audio and PDF previews in a native top-level Win32 window on its own STA
/// thread. WebView2 rejects the child HWND that Avalonia's NativeControlHost creates on some
/// machines (RPC_E_DISCONNECTED), so previews must not use that host. A normal top-level HWND
/// with its own message loop is the same arrangement the login window uses successfully.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class NativeMediaPreviewWindow
{
    private readonly Runner _runner;

    public NativeMediaPreviewWindow(
        PreviewMediaKind kind,
        FilePreviewRequest request,
        string previewUrl,
        string userDataFolder,
        Action<string>? openWeb,
        bool hasPrevious,
        bool hasNext,
        Action<PreviewNavigationDirection>? onNavigate = null,
        IntPtr ownerWindow = default)
    {
        _runner = new Runner(
            kind,
            request,
            previewUrl,
            userDataFolder,
            openWeb,
            hasPrevious,
            hasNext,
            onNavigate,
            ownerWindow);
    }

    public Task ShowAsync(CancellationToken cancellationToken = default) => _runner.ShowAsync(cancellationToken);

    public void NavigateTo(
        PreviewMediaKind kind,
        FilePreviewRequest request,
        string viewerUrl,
        string mediaUrl,
        IReadOnlyList<string> prefetch,
        bool hasPrevious,
        bool hasNext)
    {
        _runner.NavigateTo(kind, request, viewerUrl, mediaUrl, prefetch, hasPrevious, hasNext);
    }

    public void Close() => _runner.Close();

    private sealed class Runner
    {
        private const int RpcDisconnected = unchecked((int)0x80010108);
        private const int ServerExecFailure = unchecked((int)0x80080005);
        private const int InitializationTimeoutSeconds = 20;

        private readonly TaskCompletionSource<bool> _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly PumpSynchronizationContext _context = new();
        private readonly ConcurrentQueue<Action> _work = new();
        private readonly string _viewerUrl;
        private readonly string _userDataFolder;
        private readonly Action<string>? _openWeb;
        private readonly Action<PreviewNavigationDirection>? _onNavigate;
        private readonly IntPtr _ownerWindow;

        private PreviewMediaKind _kind;
        private FilePreviewRequest _request;
        private bool _hasPrevious;
        private bool _hasNext;
        private bool _pageReady;
        private bool _errorShown;
        private volatile bool _closed;
        private bool _closeRequested;
        private bool _started;
        private bool _ownerDisabled;
        private IntPtr _hwnd;
        private IntPtr _menu;
        private IntPtr _fileMenu;
        private CoreWebView2Environment? _environment;
        private CoreWebView2Controller? _controller;
        private GCHandle _selfHandle;
        private CancellationTokenRegistration _closeRegistration;

        public Runner(
            PreviewMediaKind kind,
            FilePreviewRequest request,
            string previewUrl,
            string userDataFolder,
            Action<string>? openWeb,
            bool hasPrevious,
            bool hasNext,
            Action<PreviewNavigationDirection>? onNavigate,
            IntPtr ownerWindow)
        {
            _kind = kind;
            _request = request;
            _viewerUrl = previewUrl;
            _userDataFolder = userDataFolder;
            _openWeb = openWeb;
            _hasPrevious = hasPrevious;
            _hasNext = hasNext;
            _onNavigate = onNavigate;
            _ownerWindow = ownerWindow;
        }

        public Task ShowAsync(CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            if (_started)
            {
                throw new InvalidOperationException("The preview window has already been started.");
            }

            _started = true;
            if (cancellationToken.CanBeCanceled)
            {
                _closeRegistration = cancellationToken.Register(
                    static state => ((Runner)state!).Close(),
                    this);
            }

            var thread = new Thread(ThreadMain)
            {
                IsBackground = true,
                Name = "BetterOneDrive WebView2 media preview"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            return _completion.Task;
        }

        public void NavigateTo(
            PreviewMediaKind kind,
            FilePreviewRequest request,
            string viewerUrl,
            string mediaUrl,
            IReadOnlyList<string> prefetch,
            bool hasPrevious,
            bool hasNext)
        {
            var prefetchCopy = prefetch is { Count: > 0 }
                ? new List<string>(prefetch)
                : new List<string>();
            QueueWork(() => ApplyNavigation(
                kind,
                request,
                viewerUrl,
                mediaUrl,
                prefetchCopy,
                hasPrevious,
                hasNext));
        }

        public void Close()
        {
            _closeRequested = true;
            _closed = true;
        }

        private void QueueWork(Action action)
        {
            if (_closed || _closeRequested)
            {
                return;
            }

            _work.Enqueue(action);
        }

        private void ThreadMain()
        {
            SynchronizationContext.SetSynchronizationContext(_context);
            try
            {
                if (_closeRequested)
                {
                    return;
                }

                EnsureWindowClass();
                CreateMenus();
                _hwnd = CreateWindowEx(
                    0,
                    WindowClassName,
                    BuildTitle(_request.FileName),
                    WsOverlappedWindow,
                    80,
                    80,
                    DefaultWidth,
                    DefaultHeight,
                    _ownerWindow,
                    _menu,
                    GetModuleHandle(null),
                    IntPtr.Zero);
                if (_hwnd == IntPtr.Zero)
                {
                    throw new InvalidOperationException(
                        "Could not create the native media preview window (Win32 error "
                        + Marshal.GetLastWin32Error()
                        + ").");
                }

                _selfHandle = GCHandle.Alloc(this);
                SetWindowLongPtr(_hwnd, GwlUserData, GCHandle.ToIntPtr(_selfHandle));
                DisableOwner();
                CenterWindow(DefaultWidth, DefaultHeight);
                UpdateMenuState();

                AppLog.Info($"Native media preview window created (kind={_kind}).");
                var browserTask = RunBrowserAsync();
                var started = Environment.TickCount64;
                while (!_closed && !browserTask.IsCompleted)
                {
                    PumpOnce();
                    Thread.Sleep(1);
                    if (Environment.TickCount64 - started > InitializationTimeoutSeconds * 1000)
                    {
                        throw new TimeoutException("WebView2 media preview initialization timed out.");
                    }
                }

                if (browserTask.IsFaulted)
                {
                    browserTask.GetAwaiter().GetResult();
                }

                // Closing during initialization is rare, but let the pending WebView2 call unwind
                // briefly so it can release its controller instead of abandoning a live object.
                for (var i = 0; _closed && !browserTask.IsCompleted && i < 2000; i++)
                {
                    PumpOnce();
                    Thread.Sleep(1);
                }

                if (browserTask.IsFaulted)
                {
                    browserTask.GetAwaiter().GetResult();
                }

                while (!_closed)
                {
                    PumpOnce();
                    Thread.Sleep(1);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Native media preview failed.", ex);
                if (!_closed && _hwnd != IntPtr.Zero && IsWindow(_hwnd))
                {
                    ShowInitializationError("无法启动图片或媒体预览。\n\n请确认已安装 Microsoft Edge WebView2 Runtime，然后重试。");
                }

                _completion.TrySetException(ex);
            }
            finally
            {
                Cleanup();
                _completion.TrySetResult(true);
            }
        }

        private void PumpOnce()
        {
            while (_work.TryDequeue(out var action))
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    AppLog.Info("Native media preview action failed: " + ex.GetType().Name);
                }
            }

            _context.Drain();
            PumpMessages();
        }

        private async Task RunBrowserAsync()
        {
            _environment = await CoreWebView2Environment
                .CreateAsync(null, _userDataFolder)
                .ConfigureAwait(true);
            AppLog.Info(
                "Native media preview WebView2 environment ready: "
                + CoreWebView2Environment.GetAvailableBrowserVersionString());
            if (_closed)
            {
                return;
            }

            _controller = await CreateControllerAsync(_environment).ConfigureAwait(true);
            AppLog.Info("Native media preview WebView2 controller created.");
            if (_closed)
            {
                return;
            }

            var controller = _controller;
            controller.DefaultBackgroundColor = Color.FromArgb(11, 18, 32);
            controller.BoundsMode = CoreWebView2BoundsMode.UseRawPixels;
            controller.IsVisible = true;

            var core = controller.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.AreDefaultContextMenusEnabled = true;
            settings.IsZoomControlEnabled = true;
            settings.IsWebMessageEnabled = true;

            try
            {
                core.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Dark;
            }
            catch (Exception ex)
            {
                AppLog.Info("Native media preview did not accept the dark color scheme: " + ex.GetType().Name);
            }

            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationCompleted += OnNavigationCompleted;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(e.Uri))
                {
                    try
                    {
                        core.Navigate(e.Uri);
                    }
                    catch (Exception ex)
                    {
                        AppLog.Info("Native media preview new-window navigation failed: " + ex.GetType().Name);
                    }
                }
            };

            UpdateBounds();
            core.Navigate(_viewerUrl);
            AppLog.Info("Native media preview navigated.");

            ShowWindow(_hwnd, SwShowNormal);
            UpdateWindow(_hwnd);
            UpdateBounds();
            SetForegroundWindow(_hwnd);
            try
            {
                controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            }
            catch (Exception ex)
            {
                AppLog.Info("Native media preview focus failed: " + ex.GetType().Name);
            }

            AppLog.Info("Native media preview window is now visible.");
        }

        private async Task<CoreWebView2Controller> CreateControllerAsync(CoreWebView2Environment environment)
        {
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
                        $"Native media preview controller attempt {attempt} failed "
                        + $"(0x{ex.HResult:X8}); retrying after the browser process settles.");
                    await Task.Delay(TimeSpan.FromMilliseconds(900 * attempt)).ConfigureAwait(true);
                    if (_closed)
                    {
                        throw new OperationCanceledException();
                    }
                }
            }
        }

        private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string message;
            try
            {
                message = e.TryGetWebMessageAsString() ?? string.Empty;
            }
            catch
            {
                return;
            }

            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            // WebView2 event handlers run on this STA thread. Queue the work so state changes
            // (especially navigation callbacks into FilePreviewService) stay serialized.
            _work.Enqueue(() => HandleWebMessage(message));
        }

        private void HandleWebMessage(string message)
        {
            if (_closed)
            {
                return;
            }

            switch (message)
            {
                case "bod-ready":
                    _pageReady = true;
                    AppLog.Info("Native media preview page ready.");
                    break;
                case "bod-content-loaded":
                    AppLog.Info("Native media preview content loaded.");
                    break;
                case "bod-content-error":
                    AppLog.Info("Native media preview content failed to load.");
                    break;
                case "bod-prev":
                    _onNavigate?.Invoke(PreviewNavigationDirection.Previous);
                    break;
                case "bod-next":
                    _onNavigate?.Invoke(PreviewNavigationDirection.Next);
                    break;
            }
        }

        private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (e.IsSuccess)
            {
                AppLog.Info("Native media preview page loaded.");
                return;
            }

            if (e.WebErrorStatus == CoreWebView2WebErrorStatus.OperationCanceled)
            {
                return;
            }

            AppLog.Info("Native media preview navigation failed: " + e.WebErrorStatus);
            if (!_closed && !_errorShown)
            {
                _errorShown = true;
                ShowInitializationError("无法加载预览页面。\n\n请检查网络连接后重试。");
            }
        }

        private void ApplyNavigation(
            PreviewMediaKind kind,
            FilePreviewRequest request,
            string viewerUrl,
            string mediaUrl,
            IReadOnlyList<string> prefetch,
            bool hasPrevious,
            bool hasNext)
        {
            if (_closed)
            {
                return;
            }

            var controller = _controller;
            if (controller is null)
            {
                return;
            }

            _request = request;
            _hasPrevious = hasPrevious;
            _hasNext = hasNext;
            SetWindowText(_hwnd, BuildTitle(request.FileName));
            UpdateMenuState();

            // In-page navigation swaps an <img> src through the off-screen Image preloader. Video
            // elements do not fire that preloader's load event, so moving between videos reloads
            // the viewer page for the new session instead of hanging on the old frame.
            if (_pageReady
                && kind == _kind
                && kind == PreviewMediaKind.Image
                && !string.IsNullOrEmpty(mediaUrl))
            {
                try
                {
                    controller.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new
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
                    AppLog.Info("Native media preview in-page navigation failed: " + ex.GetType().Name);
                    _pageReady = false;
                }
            }

            _kind = kind;
            _pageReady = false;
            controller.CoreWebView2.Navigate(viewerUrl);
        }

        private void UpdateBounds()
        {
            var controller = _controller;
            if (controller is null || _hwnd == IntPtr.Zero || !GetClientRect(_hwnd, out var rect))
            {
                return;
            }

            controller.Bounds = new Rectangle(
                0,
                0,
                Math.Max(1, rect.Right - rect.Left),
                Math.Max(1, rect.Bottom - rect.Top));
        }

        private void CenterWindow(int width, int height)
        {
            var left = 0;
            var top = 0;
            if (_ownerWindow != IntPtr.Zero
                && IsWindow(_ownerWindow)
                && GetWindowRect(_ownerWindow, out var ownerRect))
            {
                left = ownerRect.Left + Math.Max(0, (ownerRect.Right - ownerRect.Left - width) / 2);
                top = ownerRect.Top + Math.Max(0, (ownerRect.Bottom - ownerRect.Top - height) / 2);
            }
            else
            {
                left = GetSystemMetrics(76) + Math.Max(0, (GetSystemMetrics(78) - width) / 2);
                top = GetSystemMetrics(77) + Math.Max(0, (GetSystemMetrics(79) - height) / 2);
            }

            SetWindowPos(_hwnd, IntPtr.Zero, left, top, width, height, SwpNoZOrder | SwpNoActivate);
        }

        private void DisableOwner()
        {
            if (_ownerWindow == IntPtr.Zero
                || !IsWindow(_ownerWindow)
                || !IsWindowEnabled(_ownerWindow))
            {
                return;
            }

            // EnableWindow is called from the preview STA thread. The return value is not a
            // reliable "did disable" flag for a cross-thread owner HWND, so record our intent
            // and always restore it during cleanup.
            _ownerDisabled = true;
            _ = EnableWindow(_ownerWindow, false);
        }

        private void CreateMenus()
        {
            _menu = CreateMenu();
            _fileMenu = CreatePopupMenu();
            if (_menu == IntPtr.Zero || _fileMenu == IntPtr.Zero)
            {
                AppLog.Info("Native media preview could not create its menu; continuing without one.");
                return;
            }

            AppendMenu(_fileMenu, MfString, new UIntPtr((uint)CmdOpenWeb), "在 OneDrive 中打开(&O)");
            AppendMenu(_fileMenu, MfSeparator, UIntPtr.Zero, null);
            AppendMenu(_fileMenu, MfString, new UIntPtr((uint)CmdPrevious), "上一张(&P)");
            AppendMenu(_fileMenu, MfString, new UIntPtr((uint)CmdNext), "下一张(&N)");
            AppendMenu(_fileMenu, MfSeparator, UIntPtr.Zero, null);
            AppendMenu(_fileMenu, MfString, new UIntPtr((uint)CmdClose), "关闭(&C)");
            AppendMenu(
                _menu,
                MfPopup,
                new UIntPtr(unchecked((ulong)_fileMenu.ToInt64())),
                "文件(&F)");
        }

        private void UpdateMenuState()
        {
            if (_fileMenu == IntPtr.Zero)
            {
                return;
            }

            EnableMenuItem(
                _fileMenu,
                CmdOpenWeb,
                string.IsNullOrWhiteSpace(_request.WebUrl) ? MfGrayed : MfEnabled);
            EnableMenuItem(_fileMenu, CmdPrevious, _hasPrevious ? MfEnabled : MfGrayed);
            EnableMenuItem(_fileMenu, CmdNext, _hasNext ? MfEnabled : MfGrayed);
            if (_hwnd != IntPtr.Zero)
            {
                DrawMenuBar(_hwnd);
            }
        }

        private void HandleCommand(IntPtr wParam)
        {
            var id = (int)(wParam.ToInt64() & 0xFFFF);
            switch (id)
            {
                case CmdOpenWeb:
                    if (!string.IsNullOrWhiteSpace(_request.WebUrl))
                    {
                        _openWeb?.Invoke(_request.WebUrl!);
                    }
                    break;
                case CmdPrevious:
                    _onNavigate?.Invoke(PreviewNavigationDirection.Previous);
                    break;
                case CmdNext:
                    _onNavigate?.Invoke(PreviewNavigationDirection.Next);
                    break;
                case CmdClose:
                    _closed = true;
                    break;
            }
        }

        private void ShowInitializationError(string message)
        {
            try
            {
                MessageBox(_hwnd, message, "BetterOneDrive — 文件预览", MbOk | MbIconError);
            }
            catch (Exception ex)
            {
                AppLog.Info("Native media preview error dialog failed: " + ex.GetType().Name);
            }
        }

        private void Cleanup()
        {
            try
            {
                _closeRegistration.Dispose();
            }
            catch
            {
            }

            try
            {
                _controller?.Close();
            }
            catch (Exception ex)
            {
                AppLog.Info("Native media preview controller close failed: " + ex.GetType().Name);
            }
            finally
            {
                _controller = null;
                _environment = null;
            }

            if (_ownerDisabled && IsWindow(_ownerWindow))
            {
                try
                {
                    EnableWindow(_ownerWindow, true);
                    SetForegroundWindow(_ownerWindow);
                }
                catch (Exception ex)
                {
                    AppLog.Info("Could not re-enable the owner window after preview: " + ex.GetType().Name);
                }

                _ownerDisabled = false;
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
                AppLog.Info("Native media preview window close failed: " + ex.GetType().Name);
            }
            finally
            {
                _hwnd = IntPtr.Zero;
            }

            try
            {
                if (_menu != IntPtr.Zero)
                {
                    _ = DestroyMenu(_menu);
                }
                else if (_fileMenu != IntPtr.Zero)
                {
                    _ = DestroyMenu(_fileMenu);
                }
            }
            catch (Exception ex)
            {
                AppLog.Info("Native media preview menu close failed: " + ex.GetType().Name);
            }
            finally
            {
                _menu = IntPtr.Zero;
                _fileMenu = IntPtr.Zero;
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
                    if (self is not null) self._closed = true;
                    return IntPtr.Zero;
                case WmSize:
                    self?.UpdateBounds();
                    return IntPtr.Zero;
                case WmMove:
                    try
                    {
                        self?._controller?.NotifyParentWindowPositionChanged();
                    }
                    catch (Exception ex)
                    {
                        AppLog.Info("Native media preview move notification failed: " + ex.GetType().Name);
                    }
                    return IntPtr.Zero;
                case WmCommand:
                    self?.HandleCommand(wParam);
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

    private static string BuildTitle(string fileName)
    {
        var display = fileName.Length > 120 ? fileName[..117] + "…" : fileName;
        return $"{display} — BetterOneDrive 文件预览";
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
                throw new InvalidOperationException("The WebView2 media preview message loop callback failed.", error);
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
                Background = CreateSolidBrush(0x000000),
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
                        "Could not register the native media preview window class (Win32 error "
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
    private const string WindowClassName = "BetterOneDrive.NativeWebView2.MediaPreview";
    private const int DefaultWidth = 980;
    private const int DefaultHeight = 760;
    private const uint WmClose = 0x0010;
    private const uint WmSize = 0x0005;
    private const uint WmMove = 0x0003;
    private const uint WmCommand = 0x0111;
    private const uint WmEraseBackground = 0x0014;
    private const int GwlUserData = -21;
    private const uint WsOverlappedWindow = 0x00CF0000;
    private const int SwShowNormal = 1;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint PmRemove = 0x0001;
    private const uint MfString = 0x00000000;
    private const uint MfPopup = 0x00000010;
    private const uint MfGrayed = 0x00000001;
    private const uint MfEnabled = 0x00000000;
    private const uint MfSeparator = 0x00000800;
    private const int CmdOpenWeb = 0x5101;
    private const int CmdPrevious = 0x5102;
    private const int CmdNext = 0x5103;
    private const int CmdClose = 0x5104;
    private const uint MbOk = 0x00000000;
    private const uint MbIconError = 0x00000010;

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
        uint style,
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

    [DllImport("user32.dll", SetLastError = true)]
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowText(IntPtr hwnd, string text);

    [DllImport("user32.dll")]
    private static extern bool EnableWindow(IntPtr hwnd, bool enable);

    [DllImport("user32.dll")]
    private static extern bool IsWindowEnabled(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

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

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateMenu();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool AppendMenu(IntPtr menu, uint flags, UIntPtr newItem, string? itemText);

    [DllImport("user32.dll")]
    private static extern bool EnableMenuItem(IntPtr menu, uint item, uint enable);

    [DllImport("user32.dll")]
    private static extern bool DrawMenuBar(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr hwnd, string text, string caption, uint type);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr instance, IntPtr cursorName);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);
}
