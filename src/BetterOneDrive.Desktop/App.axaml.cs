using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using BetterOneDrive.Core.Archives;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Network;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Web;
using BetterOneDrive.Desktop.Services;
using BetterOneDrive.UI.Glass;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.ViewModels;
using BetterOneDrive.UI.Views;

namespace BetterOneDrive.Desktop;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var paths = new DefaultAppPaths();
            AppLog.Initialize(paths.LogFile);

            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                AppLog.Error("Unhandled application exception.", e.ExceptionObject as Exception);

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                AppLog.Error("Unobserved task exception.", e.Exception);
                e.SetObserved();
            };

            var settingsStore = new SettingsStore(paths);
            var initialSettings = settingsStore.Load();
            var webViewProfile = Path.Combine(paths.DataDirectory, "WebView2");

            // 液态玻璃是全局材质开关：设置里关掉时窗口回到自己的不透明外观。
            GlassRuntime.Enabled = initialSettings.LiquidGlass;

            var protector = new DpapiTokenProtector();
            IWebAuthProvider authProvider = OperatingSystem.IsWindows()
                ? new NativeWebView2AuthProvider(webViewProfile)
                : new UnavailableWebAuthProvider();

            var tokenStore = new WebTokenStore(paths, protector);
            var auth = new WebAuthService(
                authProvider,
                tokenStore,
                accountId => OperatingSystem.IsWindows()
                    ? new NativeWebView2AuthProvider(Path.Combine(paths.DataDirectory, "WebView2-accounts", accountId))
                    : new UnavailableWebAuthProvider(),
                accountId => new WebTokenStore(
                    Path.Combine(paths.DataDirectory, "accounts", "session." + accountId + ".web"),
                    protector),
                new AccountCatalogStore(Path.Combine(paths.DataDirectory, "accounts.json")),
                "Microsoft 账号");
            HttpClient? httpClient = null;
            if (!string.IsNullOrWhiteSpace(initialSettings.ProxyUrl)
                && Uri.TryCreate(initialSettings.ProxyUrl, UriKind.Absolute, out var proxyUri)
                && proxyUri.Scheme is "http" or "https")
            {
                httpClient = new HttpClient(new HttpClientHandler
                {
                    Proxy = new WebProxy(proxyUri),
                    UseProxy = true
                })
                {
                    Timeout = TimeSpan.FromMinutes(30)
                };
            }

            var transferState = new TransferStateStore(Path.Combine(paths.DataDirectory, "transfers"));
            var oneDrive = new OneDriveWebClient(auth, httpClient, transferState);
            INetworkMonitor networkMonitor = OperatingSystem.IsWindows()
                ? new WindowsNetworkMonitor()
                : new SystemNetworkMonitor();
            IIdleStateProvider idleProvider = OperatingSystem.IsWindows()
                ? new WindowsIdleProvider()
                : new AlwaysIdleProvider();
            var syncHistory = new SyncHistoryStore(Path.Combine(paths.DataDirectory, "sync", "sync.db"));
            var syncBackups = new SyncBackupStore(Path.Combine(paths.DataDirectory, "sync", "backups"));
            var dialogs = new DesktopUserDialogService();
            var previewCache = new PreviewCacheService(initialSettings.PreviewCacheDirectory);
            IFilePreviewService preview = OperatingSystem.IsWindows()
                ? new FilePreviewService(oneDrive, previewCache, webViewProfile)
                : new UnavailableFilePreviewService();
            var photoStore = new PhotoLibraryStore(paths.PhotoIndexFile);
            var photoDiskCache = new PhotoThumbnailDiskCache(paths.PhotoThumbnailDirectory, oneDrive);
            var photoThumbnails = new PhotoThumbnailService(photoDiskCache);
            var photoViewer = new PhotoViewerService(oneDrive, photoThumbnails, paths.PhotoViewerTempDirectory, preview);

            var viewModel = new MainWindowViewModel(
                settingsStore,
                auth,
                oneDrive,
                dialogs,
                preview,
                previewCache,
                photoStore,
                oneDrive,
                photoThumbnails,
                photoViewer,
                networkMonitor,
                idleProvider,
                syncHistory,
                syncBackups,
                new ArchiveService(),
                OperatingSystem.IsWindows() ? new ShellSyncStateSink() : null);
            if (StartupOptions.UploadPaths.Count > 0)
            {
                viewModel.QueueStartupUploads(StartupOptions.UploadPaths);
            }

            var window = new MainWindow { DataContext = viewModel };

            try
            {
                window.Icon = new WindowIcon(
                    AssetLoader.Open(new Uri("avares://BetterOneDrive.Desktop/Assets/BetterOneDrive.png")));
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not load the window icon.", ex);
            }

            dialogs.Owner = window;
            desktop.MainWindow = window;
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;

            AppLog.Info("BetterOneDrive started. Data directory: " + paths.DataDirectory);
            AppLog.Info("Authentication mode: browser cookies (WebView2) with native OneDrive file management.");

#if DEBUG
            GlassDiagnostics.Attach(this, window);
            GlassDiagnostics.OpenSettingsForDiagnostics(
                window,
                () => new SettingsWindow(
                    previewCache,
                    initialSettings,
                    viewModel.AppVersion,
                    () => Task.CompletedTask,
                    viewModel.PhotoLibrary));
#endif
        }

        base.OnFrameworkInitializationCompleted();
    }
}
