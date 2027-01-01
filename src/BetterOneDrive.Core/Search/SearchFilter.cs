using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Storage;

namespace BetterOneDrive.Core.Search;

/// <summary>Client-side advanced filter applied to OneDrive search results.</summary>
public sealed class SearchFilter
{
    /// <summary>all, image, video, audio, document, archive, code or other.</summary>
    public string Kind { get; set; } = "all";

    /// <summary>any, 7d, 30d, 90d or 1y.</summary>
    public string TimeRange { get; set; } = "any";

    public long MinSizeBytes { get; set; }

    /// <summary>Zero means no upper bound.</summary>
    public long MaxSizeBytes { get; set; }

    public bool IsDefault => string.Equals(Kind, "all", StringComparison.OrdinalIgnoreCase)
                             && string.Equals(TimeRange, "any", StringComparison.OrdinalIgnoreCase)
                             && MinSizeBytes <= 0
                             && MaxSizeBytes <= 0;

    public static TimeSpan? ResolveRange(string? range) => range?.ToLowerInvariant() switch
    {
        "7d" => TimeSpan.FromDays(7),
        "30d" or "1m" => TimeSpan.FromDays(30),
        "90d" or "3m" => TimeSpan.FromDays(90),
        "1y" or "year" => TimeSpan.FromDays(365),
        _ => null
    };

    public bool Matches(DriveItem item, DateTimeOffset now)
    {
        var effective = item.Effective;
        if (effective.Folder is not null)
        {
            // Folders only pass an unfiltered search.
            return IsDefault;
        }

        var requested = FileCategories.FromFilterKey(Kind);
        if (requested is { } category && FileCategories.OfNameOrMime(effective.Name, effective.File?.MimeType) != category)
        {
            return false;
        }

        if (ResolveRange(TimeRange) is { } span)
        {
            if (effective.LastModifiedDateTime is not { } modified || modified < now - span)
            {
                return false;
            }
        }

        if (MinSizeBytes > 0 && effective.Size < MinSizeBytes)
        {
            return false;
        }

        if (MaxSizeBytes > 0 && effective.Size > MaxSizeBytes)
        {
            return false;
        }

        return true;
    }
}
