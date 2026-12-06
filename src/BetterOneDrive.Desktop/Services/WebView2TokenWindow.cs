using System;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using Microsoft.Web.WebView2.Core;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// A tiny off-screen WebView2 window used only to read or refresh the OneDrive web session.
/// It is never shown as part of the BetterOneDrive file manager UI.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WebView2TokenWindow : Window
{
    public const string OneDriveUrl = "https://onedrive.live.com/my";

    private readonly WebView2Host _host;
    private bool _disposed;

    public WebView2TokenWindow(string userDataFolder)
    {
        Title = "BetterOneDrive session";
        Width = 2;
        Height = 2;
        MinWidth = 2;
        MinHeight = 2;
        CanResize = false;
        ShowInTaskbar = false;
        ShowActivated = false;
        SystemDecorations = SystemDecorations.None;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(-32000, -32000);
        Opacity = 0.01;
        Background = Brushes.Transparent;

        _host = new WebView2Host(userDataFolder);
        _host.WebViewUnavailable += (_, _) =>
            AppLog.Error("The off-screen WebView2 session host is unavailable.");

        Content = _host;
        Opened += OnOpened;
        Closed += (_, _) => DisposeHost();
    }

    public async Task<WebAuthSession?> WaitForSessionAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (!await _host.InitializeAsync().ConfigureAwait(true))
        {
            return null;
        }

        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var session = await TryReadSessionAsync().ConfigureAwait(true);
            if (session is { IsUsable: true })
            {
                return session;
            }

            await Task.Delay(500, cancellationToken).ConfigureAwait(true);
        }

        return null;
    }

    public async Task<WebAuthSession?> RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (!await _host.InitializeAsync().ConfigureAwait(true))
        {
            return null;
        }

        var core = _host.Core;
        if (core is null)
        {
            return null;
        }

        if (!core.Source.StartsWith("https://onedrive.live.com", StringComparison.OrdinalIgnoreCase))
        {
            core.Navigate(OneDriveUrl);
        }
        else
        {
            core.Reload();
        }

        var session = await WaitForSessionAsync(TimeSpan.FromSeconds(18), cancellationToken)
            .ConfigureAwait(true);
        if (session is { IsUsable: true })
        {
            return session;
        }

        core.Navigate(OneDriveUrl);
        return await WaitForSessionAsync(TimeSpan.FromSeconds(18), cancellationToken)
            .ConfigureAwait(true);
    }

    public async Task ClearSessionAsync(CancellationToken cancellationToken = default)
    {
        if (!await _host.InitializeAsync().ConfigureAwait(true))
        {
            return;
        }

        var core = _host.Core;
        if (core is null)
        {
            return;
        }

        try
        {
            await core.ExecuteScriptAsync(
                "try { localStorage.clear(); sessionStorage.clear(); } catch {}")
                .ConfigureAwait(true);
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllProfile)
                .ConfigureAwait(true);
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not clear the OneDrive WebView2 profile.", ex);
            throw;
        }
    }

    private async void OnOpened(object? sender, EventArgs e)
    {
        try
        {
            if (await _host.InitializeAsync().ConfigureAwait(true))
            {
                _host.Navigate(OneDriveUrl);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not initialize the off-screen OneDrive session host.", ex);
        }
    }

    private async Task<WebAuthSession?> TryReadSessionAsync()
    {
        var core = _host.Core;
        if (core is null)
        {
            return null;
        }

        try
        {
            var session = await WebView2SessionReader.ReadAsync(core);
            if (session is { IsUsable: true })
            {
                AppLog.Info("Read the OneDrive web session from the embedded browser profile.");
            }

            return session;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Info("The OneDrive web session is not available yet: " + ex.GetType().Name);
            return null;
        }
    }

    private void DisposeHost()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _host.Close();
        }
        catch (Exception ex)
        {
            AppLog.Info("WebView2 token host close failed: " + ex.GetType().Name);
        }
    }
}