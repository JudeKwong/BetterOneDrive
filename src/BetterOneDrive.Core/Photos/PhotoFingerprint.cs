using System.Numerics;

namespace BetterOneDrive.Core.Photos;

/// <summary>
/// 64-bit difference hash (dHash) of a 9x8 luminance sample grid. The hash is computed only
/// from locally decoded thumbnails; it never leaves the device and is not a security primitive.
/// </summary>
public static class PerceptualHash
{
    public const int SampleWidth = 9;
    public const int SampleHeight = 8;
    public const int SampleCount = SampleWidth * SampleHeight;
    public const int MinimumContrast = 8;

    /// <summary>
    /// Builds a dHash from row-major 9x8 luminance samples (0..255). Near-uniform images carry
    /// no visual information for similarity, so they are reported as unusable instead of all
    /// collapsing onto the same hash.
    /// </summary>
    public static bool TryComputeDHash(ReadOnlySpan<byte> luminance, out ulong hash)
    {
        hash = 0;
        if (luminance.Length < SampleCount)
        {
            return false;
        }

        byte minimum = byte.MaxValue;
        byte maximum = byte.MinValue;
        for (var index = 0; index < SampleCount; index++)
        {
            var value = luminance[index];
            if (value < minimum)
            {
                minimum = value;
            }

            if (value > maximum)
            {
                maximum = value;
            }
        }

        if (maximum - minimum < MinimumContrast)
        {
            return false;
        }

        var bits = 0UL;
        var bit = 0;
        for (var y = 0; y < SampleHeight; y++)
        {
            for (var x = 0; x < SampleWidth - 1; x++)
            {
                if (luminance[y * SampleWidth + x] > luminance[y * SampleWidth + x + 1])
                {
                    bits |= 1UL << bit;
                }

                bit++;
            }
        }

        hash = bits;
        return true;
    }

    public static int HammingDistance(ulong left, ulong right) => BitOperations.PopCount(left ^ right);

    public static int SimilarityPercent(int hammingDistance)
    {
        var clamped = Math.Clamp(hammingDistance, 0, 64);
        return (int)Math.Round((64 - clamped) * 100d / 64d, MidpointRounding.AwayFromZero);
    }
}

/// <summary>One persisted fingerprint for a photo key (driveId + separator + itemId).</summary>
public sealed record PhotoFingerprint(string PhotoKey, string? ETag, ulong Hash, DateTimeOffset ComputedUtc);

/// <summary>Fingerprint row to upsert. Null ETag means the item had no valid version token.</summary>
public sealed record PhotoFingerprintWrite(string PhotoKey, string? ETag, ulong Hash, DateTimeOffset ComputedUtc);

public sealed record PhotoFingerprintCandidate(string PhotoKey, ulong Hash);

public sealed class SimilarPhotoGroup
{
    /// <summary>Photo keys of the group in the same order as the input candidates.</summary>
    public IReadOnlyList<string> PhotoKeys { get; init; } = [];

    /// <summary>Largest pairwise Hamming distance inside the group (lower is more alike).</summary>
    public int WorstDistance { get; init; }

    public int SimilarityPercent => PerceptualHash.SimilarityPercent(WorstDistance);

    public int Count => PhotoKeys.Count;
}

/// <summary>
/// Groups perceptually similar photos with single-linkage clustering over 64-bit dHash values.
/// Two photos belong together when their Hamming distance is at or below the threshold; groups
/// are transitive, ordered by size and then by first appearance in the input.
/// </summary>
public static class SimilarPhotoGrouper
{
    public const int StrictDistance = 6;
    public const int StandardDistance = 10;
    public const int LooseDistance = 14;
    public const int MaximumSupportedDistance = 24;

    public static int NormalizeThreshold(int maxDistance) =>
        Math.Clamp(maxDistance, 0, MaximumSupportedDistance);

    public static IReadOnlyList<SimilarPhotoGroup> Group(
        IReadOnlyList<PhotoFingerprintCandidate> candidates,
        int maxDistance = StandardDistance,
        int minGroupSize = 2)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var threshold = NormalizeThreshold(maxDistance);
        var minimum = Math.Max(2, minGroupSize);
        var count = candidates.Count;
        if (count < minimum)
        {
            return [];
        }

        var parent = new int[count];
        for (var index = 0; index < count; index++)
        {
            parent[index] = index;
        }

        int Find(int value)
        {
            while (parent[value] != value)
            {
                parent[value] = parent[parent[value]];
                value = parent[value];
            }

            return value;
        }

        void Union(int left, int right)
        {
            var leftRoot = Find(left);
            var rightRoot = Find(right);
            if (leftRoot == rightRoot)
            {
                return;
            }

            var low = Math.Min(leftRoot, rightRoot);
            var high = Math.Max(leftRoot, rightRoot);
            parent[high] = low;
        }

        for (var left = 0; left < count; left++)
        {
            for (var right = left + 1; right < count; right++)
            {
                if (PerceptualHash.HammingDistance(candidates[left].Hash, candidates[right].Hash) <= threshold)
                {
                    Union(left, right);
                }
            }
        }

        var members = new Dictionary<int, List<int>>();
        for (var index = 0; index < count; index++)
        {
            var root = Find(index);
            if (!members.TryGetValue(root, out var list))
            {
                list = [];
                members[root] = list;
            }

            list.Add(index);
        }

        var groups = new List<(int FirstIndex, SimilarPhotoGroup Group)>();
        foreach (var list in members.Values)
        {
            if (list.Count < minimum)
            {
                continue;
            }

            var worst = 0;
            for (var left = 0; left < list.Count; left++)
            {
                for (var right = left + 1; right < list.Count; right++)
                {
                    var distance = PerceptualHash.HammingDistance(
                        candidates[list[left]].Hash,
                        candidates[list[right]].Hash);
                    if (distance > worst)
                    {
                        worst = distance;
                    }
                }
            }

            groups.Add((
                list[0],
                new SimilarPhotoGroup
                {
                    PhotoKeys = list.Select(index => candidates[index].PhotoKey).ToList(),
                    WorstDistance = worst
                }));
        }

        return groups
            .OrderByDescending(entry => entry.Group.Count)
            .ThenBy(entry => entry.FirstIndex)
            .Select(entry => entry.Group)
            .ToList();
    }
}
