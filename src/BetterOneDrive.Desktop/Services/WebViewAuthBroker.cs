using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Runs the authentication WebView2 in a short-lived child process. The main Avalonia window
/// and its message loop can make an in-process WebView2 controller creation fail with
/// RPC_E_DISCONNECTED; a clean child process has none of that state and is disposed after use.
/// </summary>
internal static class WebViewAuthBroker
{
    internal const string HelperArgument = "--webview-auth-helper";

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static async Task<WebAuthSession?> RunAsync(
        string userDataFolder,
        IReadOnlyList<BrowserCookie>? cookies,
        bool visible,
        bool clearProfile,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        string? startUrl = null)
    {
        var tempDirectory = Path.Combine(
            Path.GetTempPath(),
            "BetterOneDrive",
            "auth-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var requestPath = Path.Combine(tempDirectory, "request.json");
        var responsePath = Path.Combine(tempDirectory, "response.json");
        var pidPath = Path.Combine(tempDirectory, "helper.pid");

        try
        {
            var request = new HelperRequest(
                userDataFolder,
                visible,
                clearProfile,
                (int)Math.Ceiling(timeout.TotalSeconds),
                startUrl,
                ToHelperCookies(cookies),
                pidPath);
            await File.WriteAllTextAsync(
                    requestPath,
                    JsonSerializer.Serialize(request),
                    cancellationToken)
                .ConfigureAwait(false);

            using var process = StartHelper(requestPath, responsePath);
            using var registration = cancellationToken.Register(
                () => TryKillHelper(process, pidPath));
            try
            {
                var startDeadline = DateTime.UtcNow.AddSeconds(20);
                while (!File.Exists(pidPath)
                       && !File.Exists(responsePath)
                       && DateTime.UtcNow < startDeadline)
                {
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                }

                if (!File.Exists(pidPath) && !File.Exists(responsePath))
                {
                    TryKillHelper(process, pidPath);
                    throw new CookieLoginException(
                        "内嵌登录进程没有启动成功，请重试。");
                }

                var responseDeadline = DateTime.UtcNow + timeout + TimeSpan.FromMinutes(2);
                while (!File.Exists(responsePath) && DateTime.UtcNow < responseDeadline)
                {
                    await Task.Delay(100, cancellationToken).ConfigureAwait(false);
                }

                if (!File.Exists(responsePath))
                {
                    TryKillHelper(process, pidPath);
                    throw new CookieLoginException(
                        "内嵌登录进程等待超时，请关闭登录窗口后重试。");
                }
            }
            catch (OperationCanceledException)
            {
                TryKillHelper(process, pidPath);
                throw;
            }
            finally
            {
                // The helper writes its response before it exits; killing it here also cleans
                // up a helper that is stuck after writing.
                TryKillHelper(process, pidPath);
            }

            var response = JsonSerializer.Deserialize<HelperResponse>(
                await File.ReadAllTextAsync(responsePath, cancellationToken).ConfigureAwait(false));
            if (response is null)
            {
                throw new CookieLoginException("内嵌登录进程返回了空结果，请重试。");
            }

            if (!response.Ok)
            {
                throw new CookieLoginException(
                    "内嵌登录失败：" + (response.Error ?? "未知错误"));
            }

            if (string.IsNullOrWhiteSpace(response.AccessToken)
                || string.IsNullOrWhiteSpace(response.CookieHeader))
            {
                return null;
            }

            return new WebAuthSession(
                response.AccessToken,
                response.ExpiresAtUtc,
                response.CookieHeader);
        }
        finally
        {
            TryDeleteDirectory(tempDirectory);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static Process StartHelper(string requestPath, string responsePath)
    {
        var processPath = Environment.ProcessPath
                          ?? throw new CookieLoginException("无法定位 BetterOneDrive 可执行文件。");
        var entryAssembly = string.Equals(
            Path.GetFileNameWithoutExtension(processPath),
            "dotnet",
            StringComparison.OrdinalIgnoreCase)
            ? Assembly.GetEntryAssembly()?.Location
            : null;

        if (IsElevated())
        {
            // WebView2 cannot reliably host a browser process in an elevated application.
            // Drop the login helper to a normal user token; the helper only needs the user's
            // browser profile, temp files and its own WebView2 data folder.
            var command = new StringBuilder();
            command.Append(Quote(processPath));
            if (!string.IsNullOrWhiteSpace(entryAssembly))
            {
                command.Append(' ').Append(Quote(entryAssembly));
            }

            command.Append(' ').Append(HelperArgument)
                .Append(' ').Append(Quote(requestPath))
                .Append(' ').Append(Quote(responsePath));
            var runAsInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "runas.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory
            };
            runAsInfo.ArgumentList.Add("/trustlevel:0x20000");
            runAsInfo.ArgumentList.Add(command.ToString());
            var runAs = Process.Start(runAsInfo);
            if (runAs is null)
            {
                throw new CookieLoginException("无法启动降权后的内嵌登录进程。");
            }

            AppLog.Info("Started the authentication helper through runas (non-elevated).");
            return runAs;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = processPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (!string.IsNullOrWhiteSpace(entryAssembly))
        {
            startInfo.ArgumentList.Add(entryAssembly);
        }

        startInfo.ArgumentList.Add(HelperArgument);
        startInfo.ArgumentList.Add(requestPath);
        startInfo.ArgumentList.Add(responsePath);
        var process = Process.Start(startInfo);
        return process ?? throw new CookieLoginException("无法启动内嵌登录进程。");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool IsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity)
                .IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static string Quote(string value)
    {
        return "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }

    private static List<HelperCookie>? ToHelperCookies(IReadOnlyList<BrowserCookie>? cookies)
    {
        if (cookies is null)
        {
            return null;
        }

        var result = new List<HelperCookie>(cookies.Count);
        foreach (var cookie in cookies)
        {
            result.Add(new HelperCookie(
                cookie.Name,
                cookie.Value,
                cookie.Domain,
                cookie.Path,
                cookie.ExpiresUtc,
                cookie.Secure,
                cookie.HttpOnly));
        }

        return result;
    }

    private static void TryKillHelper(Process process, string pidPath)
    {
        try
        {
            if (File.Exists(pidPath)
                && int.TryParse(File.ReadAllText(pidPath).Trim(), out var pid)
                && pid > 0)
            {
                try
                {
                    using var helper = Process.GetProcessById(pid);
                    helper.Kill(entireProcessTree: true);
                }
                catch
                {
                    // The helper may already have exited.
                }
            }

            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Best effort cleanup only.
        }
    }

    private static void TryDeleteDirectory(string directory)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                Directory.Delete(directory, recursive: true);
                return;
            }
            catch
            {
                Thread.Sleep(150);
            }
        }
    }

    internal sealed record HelperRequest(
        string UserDataFolder,
        bool Visible,
        bool ClearProfile,
        int TimeoutSeconds,
        string? StartUrl,
        List<HelperCookie>? Cookies,
        string? PidFile);

    internal sealed record HelperCookie(
        string Name,
        string Value,
        string Domain,
        string Path,
        DateTimeOffset? ExpiresUtc,
        bool Secure,
        bool HttpOnly);

    internal sealed record HelperResponse(
        bool Ok,
        string? Error,
        string? AccessToken,
        DateTimeOffset ExpiresAtUtc,
        string? CookieHeader);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void RunHelperSynchronously(string requestPath, string responsePath)
    {
        HelperResponse response;
        try
        {
            var request = JsonSerializer.Deserialize<HelperRequest>(
                File.ReadAllText(requestPath));
            if (request is null)
            {
                throw new InvalidOperationException("The authentication request was empty.");
            }

            if (!string.IsNullOrWhiteSpace(request.PidFile))
            {
                try
                {
                    File.WriteAllText(request.PidFile, Environment.ProcessId.ToString());
                }
                catch
                {
                    // The parent can still wait for the response without the pid file.
                }
            }

            var cookies = request.Cookies?.Select(cookie => new BrowserCookie(
                    cookie.Name,
                    cookie.Value,
                    cookie.Domain,
                    cookie.Path,
                    cookie.ExpiresUtc,
                    cookie.Secure,
                    cookie.HttpOnly))
                .ToArray();

            var session = NativeWebView2Session.RunAsync(
                    request.UserDataFolder,
                    cookies,
                    request.Visible,
                    request.ClearProfile,
                    TimeSpan.FromSeconds(Math.Max(5, request.TimeoutSeconds)),
                    CancellationToken.None,
                    request.StartUrl)
                .GetAwaiter()
                .GetResult();

            response = session is { IsUsable: true }
                ? new HelperResponse(
                    true,
                    null,
                    session.AccessToken,
                    session.ExpiresAtUtc,
                    session.CookieHeader)
                : new HelperResponse(true, null, null, default, null);
        }
        catch (Exception ex)
        {
            response = new HelperResponse(false, ex.Message, null, default, null);
        }

        try
        {
            var temporaryResponse = responsePath + ".tmp";
            File.WriteAllText(temporaryResponse, JsonSerializer.Serialize(response));
            File.Move(temporaryResponse, responsePath, overwrite: true);
        }
        catch
        {
            // The parent reports a missing response if the helper cannot write it.
        }
    }
}