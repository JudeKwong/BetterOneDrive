namespace BetterOneDrive.Core.Photos;

public enum PhotoMemoryKind
{
    /// <summary>Photos taken on today's month/day in an earlier year.</summary>
    OnThisDay = 0,

    /// <summary>Photos taken in today's month of an earlier year (excluding pure OnThisDay duplicates).</summary>
    EarlierThisMonth = 1,

    /// <summary>Photos from the most recent days relative to "now".</summary>
    RecentDays = 2
}

public sealed class PhotoMemory
{
    public string Id { get; init; } = string.Empty;

    public PhotoMemoryKind Kind { get; init; }

    public string Title { get; init; } = string.Empty;

    public string Subtitle { get; init; } = string.Empty;

    /// <summary>Photo keys in display order; the first entry is the cover.</summary>
    public IReadOnlyList<string> PhotoKeys { get; init; } = [];

    public string? CoverKey => PhotoKeys.Count > 0 ? PhotoKeys[0] : null;

    public int Count => PhotoKeys.Count;
}

/// <summary>
/// Pure, read-only builder for the "回忆" view. It only uses timestamps and photo keys that are
/// already in the local index, so generating memories never touches OneDrive. Videos are not
/// included because memories open in the image-only lightbox.
/// </summary>
public static class PhotoMemoryBuilder
{
    public const int DefaultRecentDays = 30;
    public const int DefaultMaxPerKind = 6;

    public static IReadOnlyList<PhotoMemory> Build(
        IEnumerable<PhotoItem> photos,
        DateTimeOffset now,
        TimeZoneInfo? timeZone = null,
        int recentDays = DefaultRecentDays,
        int maxPerKind = DefaultMaxPerKind)
    {
        ArgumentNullException.ThrowIfNull(photos);
        var zone = timeZone ?? TimeZoneInfo.Local;
        var today = TimeZoneInfo.ConvertTime(now, zone).DateTime.Date;
        var days = Math.Clamp(recentDays, 1, 366);
        var limit = Math.Max(1, maxPerKind);

        var entries = new List<(PhotoItem Photo, DateTime LocalDate)>();
        foreach (var photo in photos)
        {
            if (photo.IsInvalid || photo.IsVideo || photo.EffectiveDateTime is not { } moment)
            {
                continue;
            }

            entries.Add((photo, TimeZoneInfo.ConvertTime(moment, zone).DateTime.Date));
        }

        entries.Sort((left, right) =>
        {
            var byTime = (right.Photo.EffectiveDateTime ?? DateTimeOffset.MinValue)
                .CompareTo(left.Photo.EffectiveDateTime ?? DateTimeOffset.MinValue);
            return byTime != 0 ? byTime : string.CompareOrdinal(left.Photo.Name, right.Photo.Name);
        });

        var memories = new List<PhotoMemory>();
        var onThisDayByYear = entries
            .Where(entry => entry.LocalDate.Year < today.Year
                            && entry.LocalDate.Month == today.Month
                            && entry.LocalDate.Day == today.Day)
            .GroupBy(entry => entry.LocalDate.Year)
            .OrderByDescending(group => group.Key)
            .Take(limit)
            .ToList();

        foreach (var group in onThisDayByYear)
        {
            var keys = group.Select(entry => entry.Photo.Key).ToList();
            memories.Add(new PhotoMemory
            {
                Id = $"on-this-day:{group.Key:0000}-{today.Month:00}-{today.Day:00}",
                Kind = PhotoMemoryKind.OnThisDay,
                Title = $"{group.Key} 年的今天",
                Subtitle = $"那年今日 · {keys.Count} 张照片",
                PhotoKeys = keys
            });
        }

        var sameDaySets = onThisDayByYear.ToDictionary(
            group => group.Key,
            group => group.Select(entry => entry.Photo.Key).ToHashSet(StringComparer.Ordinal));

        var earlierMonthByYear = entries
            .Where(entry => entry.LocalDate.Year < today.Year && entry.LocalDate.Month == today.Month)
            .GroupBy(entry => entry.LocalDate.Year)
            .OrderByDescending(group => group.Key)
            .Take(limit)
            .ToList();

        foreach (var group in earlierMonthByYear)
        {
            var keys = group.Select(entry => entry.Photo.Key).ToList();
            // When a year only has photos from today's day, the "往年本月" card would repeat
            // the "那年今日" card exactly; keep just the more specific one.
            if (sameDaySets.TryGetValue(group.Key, out var sameDay) && sameDay.SetEquals(keys))
            {
                continue;
            }

            memories.Add(new PhotoMemory
            {
                Id = $"earlier-this-month:{group.Key:0000}-{today.Month:00}",
                Kind = PhotoMemoryKind.EarlierThisMonth,
                Title = $"{group.Key} 年 {today.Month} 月",
                Subtitle = $"往年本月 · {keys.Count} 张照片",
                PhotoKeys = keys
            });
        }

        var start = today.AddDays(-(days - 1));
        var recent = entries
            .Where(entry => entry.LocalDate >= start && entry.LocalDate <= today)
            .ToList();
        if (recent.Count > 0)
        {
            var keys = recent.Select(entry => entry.Photo.Key).ToList();
            memories.Add(new PhotoMemory
            {
                Id = $"recent:{days}",
                Kind = PhotoMemoryKind.RecentDays,
                Title = $"最近 {days} 天",
                Subtitle = $"最近的时光 · {keys.Count} 张照片",
                PhotoKeys = keys
            });
        }

        return memories;
    }
}
