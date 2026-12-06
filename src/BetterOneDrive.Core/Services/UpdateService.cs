using System.Net.Http.Json;
using System.Text.Json;
using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Services;

public sealed class UpdateService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<AppUpdateInfo?> CheckAsync(
        string manifestUrl,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(manifestUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("https" or "http"))
        {
            throw new InvalidOperationException("更新清单地址必须是有效的 HTTP / HTTPS 地址。");
        }

        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var info = await client.GetFromJsonAsync<AppUpdateInfo>(uri, JsonOptions, cancellationToken)
            .ConfigureAwait(false);
        if (info is null || string.IsNullOrWhiteSpace(info.Version) || string.IsNullOrWhiteSpace(info.DownloadUrl))
        {
            throw new InvalidOperationException("更新清单格式无效。");
        }

        return info;
    }
}