using System.Threading;
using System.Threading.Tasks;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Desktop.Services;

internal sealed class UnavailableWebAuthProvider : IWebAuthProvider
{
    public bool IsAvailable => false;

    public Task<WebAuthSession> SignInAsync(CancellationToken cancellationToken = default)
    {
        throw new CookieLoginException("当前平台尚未实现 Microsoft WebView2 浏览器登录。");
    }

    public Task<WebAuthSession?> RestoreAsync(CancellationToken cancellationToken = default)
    {
        return Task.FromResult<WebAuthSession?>(null);
    }

    public Task<WebAuthSession> RefreshAsync(CancellationToken cancellationToken = default)
    {
        throw new AuthenticationRequiredException("当前平台无法刷新 OneDrive 登录会话。");
    }

    public Task SignOutAsync(CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}