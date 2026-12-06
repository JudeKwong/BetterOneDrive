using System.Net;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Services;

public static class UserFacingError
{
    public static string From(Exception exception)
    {
        return exception switch
        {
            AuthenticationRequiredException auth => auth.Message,
            OAuthException oauth => FromOAuth(oauth),
            GraphException graph => FromGraph(graph),
            HttpRequestException => "无法连接 Microsoft 服务，请检查网络后重试。",
            TaskCanceledException => "操作超时或已取消，请重试。",
            UnauthorizedAccessException => "没有权限访问所选文件或目录。",
            IOException io => $"文件读写失败：{io.Message}",
            _ => string.IsNullOrWhiteSpace(exception.Message) ? "操作失败，请重试。" : exception.Message
        };
    }

    private static string FromOAuth(OAuthException exception)
    {
        var description = exception.Description;
        if (description.Contains("AADSTS50011", StringComparison.OrdinalIgnoreCase))
        {
            return "重定向 URI 不匹配。请在 Azure 应用注册的“身份验证”中添加平台“移动和桌面应用程序”，并勾选 http://localhost。";
        }

        if (description.Contains("AADSTS700016", StringComparison.OrdinalIgnoreCase))
        {
            return "找不到该应用。请确认客户端 ID 正确，并选择与注册应用一致的账户类型。";
        }

        if (description.Contains("AADSTS65001", StringComparison.OrdinalIgnoreCase))
        {
            return "尚未授予 Microsoft Graph 权限。请在应用注册中授予 Files.ReadWrite.All 与 User.Read 的委托权限。";
        }

        if (description.Contains("AADSTS900971", StringComparison.OrdinalIgnoreCase)
            || description.Contains("AADSTS50059", StringComparison.OrdinalIgnoreCase))
        {
            return "账户类型与应用注册不匹配。个人账户请选择 common 或 consumers，工作账户请选择 organizations。";
        }

        if (exception.ErrorCode == "timeout")
        {
            return "等待浏览器授权超时。请重新点击登录，并在浏览器中完成授权。";
        }

        if (exception.ErrorCode is "access_denied" or "consent_required")
        {
            return "登录授权被取消或需要管理员同意。请联系组织管理员，或使用个人账户重试。";
        }

        return string.IsNullOrWhiteSpace(description)
            ? "Microsoft 登录失败，请重试。"
            : $"Microsoft 登录失败：{Trim(description)}";
    }

    private static string FromGraph(GraphException exception)
    {
        return exception.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Microsoft 登录已过期，请重新登录。",
            HttpStatusCode.Forbidden => "当前账户没有执行此操作的权限。",
            HttpStatusCode.NotFound => "文件或目录不存在，可能已被移动或删除。",
            HttpStatusCode.Conflict => "目标位置存在同名项目，或该项目正在被占用。",
            HttpStatusCode.TooManyRequests => "请求过于频繁，请稍后再试。",
            HttpStatusCode.InsufficientStorage => "OneDrive 空间不足，无法完成上传。",
            _ when (int)exception.StatusCode >= 500 => "Microsoft 服务暂时不可用，请稍后重试。",
            _ => string.IsNullOrWhiteSpace(exception.Message) ? "OneDrive 操作失败。" : exception.Message
        };
    }

    private static string Trim(string value)
    {
        var singleLine = value.Replace("\r", " ", StringComparison.Ordinal)
            .Replace("\n", " ", StringComparison.Ordinal)
            .Trim();
        return singleLine.Length <= 220 ? singleLine : singleLine[..220] + "…";
    }
}