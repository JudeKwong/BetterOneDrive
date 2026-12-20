using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.Core.Island;

/// <summary>What finished, from the island card's point of view.</summary>
public enum IslandNoticeKind
{
    Upload,
    Download,
    Sync
}

/// <summary>
/// One completed transfer/sync, ready to be turned into an island card.
/// <paramref name="Subject"/> is the file, folder or sync folder name; <paramref name="Detail"/>
/// carries the size/count/secondary line; <paramref name="Location"/> is the remote folder for an
/// upload or the local folder for a download; <paramref name="LocalFolder"/> enables the
/// "打开文件夹" button when it points at an existing local directory.
/// </summary>
public sealed record IslandNotice(
    IslandNoticeKind Kind,
    string Subject,
    string? Detail = null,
    string? Location = null,
    string? LocalFolder = null,
    bool IsFolder = false,
    int FileCount = 1);

/// <summary>
/// Turns completed transfers into WinIslands cards. Pure functions so the wording and the wire
/// contract can be unit tested without a running WinIslands instance.
/// </summary>
public static class IslandCardBuilder
{
    /// <summary>Segoe MDL2 glyphs understood by WinIslands.</summary>
    public const string UploadIcon = "\uE898";

    public const string DownloadIcon = "\uE896";

    public const string SyncIcon = "\uE895";

    private const int MaxSubjectLength = 46;
    private const int MaxMergedLines = 3;

    /// <summary>
    /// Composes one card. A single completed transfer keeps its own wording; several transfers that
    /// finish inside the merge window (a batch download, a folder sync) collapse into one card so
    /// the island is not overwritten once per file.
    /// </summary>
    public static IslandPushRequest Build(
        IReadOnlyList<IslandNotice> notices,
        string? cardId = null,
        int durationSeconds = 8,
        bool includeOpenFolderButton = true)
    {
        ArgumentNullException.ThrowIfNull(notices);
        if (notices.Count == 0)
        {
            throw new ArgumentException("至少需要一条通知。", nameof(notices));
        }

        var duration = Math.Clamp(
            durationSeconds,
            IslandDefaults.MinDurationSeconds,
            IslandDefaults.MaxDurationSeconds);
        return notices.Count == 1
            ? BuildSingle(notices[0], cardId, duration, includeOpenFolderButton)
            : BuildMerged(notices, cardId, duration);
    }

    /// <summary>Card used by the settings window to check the connection without transferring a file.</summary>
    public static IslandPushRequest BuildTestCard(int durationSeconds = 6) => new()
    {
        Id = "betteronedrive-test-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        Title = "上岛测试",
        Subtitle = "BetterOneDrive 已连接 WinIslands",
        Body = "传输完成后，BetterOneDrive 会用同样的方式提醒你。",
        Icon = UploadIcon,
        Type = "info",
        DurationSeconds = Math.Clamp(
            durationSeconds,
            IslandDefaults.MinDurationSeconds,
            IslandDefaults.MaxDurationSeconds)
    };

    /// <summary>Plain-text summary, used for the in-app toast when the island is unreachable.</summary>
    public static string BuildSummary(IReadOnlyList<IslandNotice> notices)
    {
        ArgumentNullException.ThrowIfNull(notices);
        if (notices.Count == 0)
        {
            return "传输已完成";
        }

        if (notices.Count == 1)
        {
            return $"{Headline(notices[0])}：{notices[0].Subject}";
        }

        return $"{notices.Count} 项任务已完成：{Describe(notices)}";
    }

    private static IslandPushRequest BuildSingle(
        IslandNotice notice,
        string? cardId,
        int duration,
        bool includeOpenFolderButton)
    {
        var body = new List<string>();
        if (!string.IsNullOrWhiteSpace(notice.Detail))
        {
            body.Add(notice.Detail!.Trim());
        }

        if (!string.IsNullOrWhiteSpace(notice.Location))
        {
            body.Add(notice.Location!.Trim());
        }

        var request = new IslandPushRequest
        {
            Id = cardId,
            Title = Headline(notice),
            Subtitle = Shorten(notice.Subject),
            Body = body.Count == 0 ? null : string.Join("\n", body),
            Icon = IconFor(notice.Kind),
            Type = "success",
            Priority = "normal",
            DurationSeconds = duration
        };

        if (includeOpenFolderButton && notice.LocalFolder is { Length: > 0 } folder)
        {
            request.Buttons = [OpenFolderButton(folder)];
        }

        return request;
    }

    private static IslandPushRequest BuildMerged(
        IReadOnlyList<IslandNotice> notices,
        string? cardId,
        int duration)
    {
        var lines = notices
            .Take(MaxMergedLines)
            .Select(notice => $"{KindLabel(notice.Kind)} · {Shorten(notice.Subject)}")
            .ToList();
        if (notices.Count > MaxMergedLines)
        {
            lines.Add($"等 {notices.Count} 项");
        }

        var hasSync = notices.Any(notice => notice.Kind == IslandNoticeKind.Sync);
        return new IslandPushRequest
        {
            Id = cardId,
            Title = hasSync ? $"{notices.Count} 项任务已完成" : $"{notices.Count} 项传输完成",
            Subtitle = Describe(notices),
            Body = string.Join("\n", lines),
            Icon = IconFor(notices[0].Kind),
            Type = "success",
            Priority = "normal",
            DurationSeconds = duration
        };
    }

    private static string Headline(IslandNotice notice) => notice.Kind switch
    {
        IslandNoticeKind.Upload => notice.IsFolder ? "文件夹上传完成" : "上传完成",
        IslandNoticeKind.Download => notice.IsFolder ? "文件夹下载完成" : "下载完成",
        _ => "同步完成"
    };

    private static string IconFor(IslandNoticeKind kind) => kind switch
    {
        IslandNoticeKind.Upload => UploadIcon,
        IslandNoticeKind.Download => DownloadIcon,
        _ => SyncIcon
    };

    private static string KindLabel(IslandNoticeKind kind) => kind switch
    {
        IslandNoticeKind.Upload => "上传",
        IslandNoticeKind.Download => "下载",
        _ => "同步"
    };

    /// <summary>e.g. "上传 2 · 下载 1" — the compact breakdown of a merged card.</summary>
    private static string Describe(IReadOnlyList<IslandNotice> notices)
    {
        var parts = new List<string>();
        foreach (var kind in new[]
                 {
                     IslandNoticeKind.Upload, IslandNoticeKind.Download, IslandNoticeKind.Sync
                 })
        {
            var count = notices.Count(notice => notice.Kind == kind);
            if (count > 0)
            {
                parts.Add($"{KindLabel(kind)} {count}");
            }
        }

        if (parts.Count == 0)
        {
            return string.Empty;
        }

        var bytes = notices.Where(notice => notice.FileCount <= 1)
            .Select(notice => ParseDetailBytes(notice.Detail))
            .Sum();
        return bytes > 0 ? $"{string.Join(" · ", parts)} · {FileSizeFormatter.Format(bytes)}" : string.Join(" · ", parts);
    }

    /// <summary>Details are human-readable; only an unambiguous "1.2 MB"-style leading size is summed.</summary>
    private static long ParseDetailBytes(string? detail)
    {
        if (string.IsNullOrWhiteSpace(detail))
        {
            return 0;
        }

        var token = detail.Split('·', '\n', StringSplitOptions.TrimEntries)[0];
        var match = System.Text.RegularExpressions.Regex.Match(token, @"^(\d+(?:\.\d+)?)\s*(B|KB|MB|GB|TB)$");
        if (!match.Success || !double.TryParse(
                match.Groups[1].Value,
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var value))
        {
            return 0;
        }

        var multiplier = match.Groups[2].Value switch
        {
            "KB" => 1024d,
            "MB" => 1024d * 1024,
            "GB" => 1024d * 1024 * 1024,
            "TB" => 1024d * 1024 * 1024 * 1024,
            _ => 1d
        };
        return (long)(value * multiplier);
    }

    private static IslandPushButton OpenFolderButton(string folder) => new()
    {
        Label = "打开文件夹",
        // WinIslands runs "command" through cmd /c, which keeps paths with spaces intact.
        Action = "command",
        Value = "explorer.exe \"" + folder.TrimEnd('\\', '/') + "\""
    };

    private static string Shorten(string value)
    {
        var text = (value ?? string.Empty).Trim().Replace('\n', ' ').Replace('\r', ' ');
        if (text.Length <= MaxSubjectLength)
        {
            return text;
        }

        return text[..(MaxSubjectLength - 1)] + "…";
    }
}
