using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class PhotoLibraryV2Tests
{
    private const string DriveId = "drive-v2";

    [Fact]
    public void VideoRecognition_UsesMimeFirstThenExtensions_AndNeverIndexesSharedItems()
    {
        var mp4 = MediaFile("mp4", "clip.mp4", "video/mp4");
        Assert.True(PhotoImageRules.IsVideo(mp4));
        Assert.False(PhotoImageRules.IsImage(mp4));
        Assert.Equal(PhotoMediaKind.Video, PhotoImageRules.Classify(mp4));

        var genericMime = MediaFile("mov", "clip.MOV", "application/octet-stream");
        Assert.True(PhotoImageRules.IsVideo(genericMime));
        Assert.True(PhotoImageRules.IsSupportedMedia(genericMime));

        var imageMimeWithVideoExtension = MediaFile("fake-video", "fake.mp4", "image/jpeg");
        Assert.True(PhotoImageRules.IsImage(imageMimeWithVideoExtension));
        Assert.False(PhotoImageRules.IsVideo(imageMimeWithVideoExtension));

        var videoMimeWithImageExtension = MediaFile("fake-image", "fake.jpg", "video/mp4");
        Assert.True(PhotoImageRules.IsVideo(videoMimeWithImageExtension));
        Assert.False(PhotoImageRules.IsImage(videoMimeWithImageExtension));

        Assert.Equal(PhotoMediaKind.Video, PhotoImageRules.Classify(MediaFile("mkv", "movie.mkv", null)));
        Assert.Equal(PhotoMediaKind.Video, PhotoImageRules.Classify(MediaFile("webm", "clip.webm", "")));
        Assert.Null(PhotoImageRules.Classify(MediaFile("text", "notes.txt", "text/plain")));
        // .ts is far more often a TypeScript source file than an MPEG transport stream.
        Assert.Null(PhotoImageRules.Classify(MediaFile("ts-generic", "types.ts", "text/plain")));
        Assert.Null(PhotoImageRules.Classify(MediaFile("ts-unknown", "types.ts", null)));
        Assert.Null(PhotoImageRules.Classify(MediaFile("mts", "types.mts", "text/plain")));
        // An explicit video MIME still wins for a transport stream.
        Assert.Equal(PhotoMediaKind.Video, PhotoImageRules.Classify(MediaFile("ts-video", "stream.ts", "video/mp2t")));
        Assert.Null(PhotoImageRules.Classify(Folder("folders", "Clips")));

        var shared = MediaFile("shared", "shared.mp4", "video/mp4");
        shared.RemoteItem = new DriveItem { Id = "remote", Name = "shared.mp4" };
        Assert.Null(PhotoImageRules.Classify(shared));
        Assert.False(PhotoImageRules.IsVideo(shared));
    }

    [Fact]
    public void PhotoItemFactory_MapsVideoFacetAndDurationText()
    {
        var video = MediaFile("video", "holiday.mp4", "video/mp4");
        video.Photo = new DriveItemPhoto { TakenDateTime = new DateTimeOffset(2025, 5, 1, 12, 0, 0, TimeSpan.Zero) };
        video.Video = new DriveItemVideo { Duration = 83_000, Width = 1920, Height = 1080 };

        var item = PhotoItemFactory.Create(video, DriveId, "root", "", "holiday.mp4", DateTimeOffset.UtcNow);

        Assert.Equal(PhotoMediaKind.Video, item.MediaKind);
        Assert.True(item.IsVideo);
        Assert.Equal(83_000, item.DurationMs);
        Assert.Equal("1:23", item.DurationText);
        Assert.Equal(1920, item.Width);
        Assert.Equal(1080, item.Height);
        Assert.Equal("1920 × 1080", item.DimensionsText);
        Assert.Equal("视频", item.MediaKindLabel);
        Assert.Equal(PhotoTimeSource.Taken, item.TimeSource);

        var image = PhotoItemFactory.Create(MediaFile("image", "a.jpg", "image/jpeg"), DriveId, "root", "", "a.jpg", DateTimeOffset.UtcNow);
        Assert.Equal(PhotoMediaKind.Image, image.MediaKind);
        Assert.False(image.IsVideo);
        Assert.Null(image.DurationMs);
        Assert.Equal(string.Empty, image.DurationText);

        var durationVideo = MediaFile("long", "long.mp4", "video/mp4");
        durationVideo.Video = new DriveItemVideo { Duration = 3_723_000 };
        Assert.Equal("1:02:03", PhotoItemFactory.Create(durationVideo, DriveId, "root", "", "long.mp4", DateTimeOffset.UtcNow).DurationText);
        Assert.Equal("0:05", PhotoItem.FormatDuration(5_000));
        Assert.Equal(string.Empty, PhotoItem.FormatDuration(null));
        Assert.Equal(string.Empty, PhotoItem.FormatDuration(0));
    }

    [Fact]
    public async Task Scan_IndexesImagesAndVideos_WithKindDurationAndSeparateStatistics()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource { Root = Root("root-c1") };
        source.SetChildren(string.Empty, _ => Page(
            MediaFile("image-a", "a.jpg", "image/jpeg"),
            MediaFile("video-v", "v.mp4", "video/mp4", video: new DriveItemVideo { Duration = 83_000, Width = 1920, Height = 1080 }),
            MediaFile("notes", "notes.txt", "text/plain"),
            Folder("clips", "Clips", "clips-c1")));
        source.SetChildren("Clips", _ => Page(MediaFile("video-mov", "b.mov", "application/octet-stream")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);

        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var photos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
        var stats = await store.GetStatisticsAsync(DriveId, TestContext.Current.CancellationToken);

        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.Equal(3, result.FoundPhotos);
        Assert.Equal(3, photos.Count);
        Assert.Equal(PhotoMediaKind.Image, photos.Single(photo => photo.ItemId == "image-a").MediaKind);
        var mp4 = photos.Single(photo => photo.ItemId == "video-v");
        Assert.True(mp4.IsVideo);
        Assert.Equal(83_000, mp4.DurationMs);
        Assert.Equal("1:23", mp4.DurationText);
        Assert.Equal(1920, mp4.Width);
        Assert.Equal(string.Empty, mp4.FolderPath);
        var mov = photos.Single(photo => photo.ItemId == "video-mov");
        Assert.True(mov.IsVideo);
        Assert.Null(mov.DurationMs);
        Assert.Equal("Clips", mov.FolderPath);
        Assert.Equal("Clips/b.mov", mov.Path);

        Assert.Equal(3, stats.ActivePhotos);
        Assert.Equal(1, stats.ActiveImages);
        Assert.Equal(2, stats.ActiveVideos);

        // Reopening keeps media_kind and duration_ms; a second scan with the same root cTag is a no-op.
        Assert.DoesNotContain(photos, photo => photo.ItemId == "notes");
        var second = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(second.RootUnchanged);
        Assert.Equal(3, (await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task OldPhotoSchema_IsMigratedAndForcesRescanThatPicksUpVideos()
    {
        using var dir = new TempDirectory();
        var database = Path.Combine(dir.Path, "photos.db");
        var source = new FakePhotoSource { Root = Root("root-c1") };
        source.SetChildren(string.Empty, _ => Page(
            MediaFile("old-image", "old.jpg", "image/jpeg", "e1"),
            Folder("clips", "Clips", "clips-c1")));
        source.SetChildren("Clips", _ => Page(MediaFile("old-clip-image", "old-clip.jpg", "image/jpeg", "e1")));

        using (var initial = new PhotoLibraryStore(database))
        {
            await initial.InitializeAsync(TestContext.Current.CancellationToken);
            var scanner = new PhotoLibraryScanner(initial, source, (_, _) => Task.CompletedTask);
            Assert.Equal(PhotoScanStatus.Completed, (await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken)).Status);
        }

        // Simulate a pre-2.0 photos table: no media_kind / duration_ms columns.
        await using (var connection = new SqliteConnection("Data Source=" + database))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var drop = connection.CreateCommand();
            drop.CommandText = "ALTER TABLE photos DROP COLUMN media_kind; ALTER TABLE photos DROP COLUMN duration_ms;";
            await drop.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        using var store = new PhotoLibraryStore(database);
        await store.InitializeAsync(TestContext.Current.CancellationToken);

        await using (var verify = new SqliteConnection("Data Source=" + database))
        {
            await verify.OpenAsync(TestContext.Current.CancellationToken);
            await using (var columns = verify.CreateCommand())
            {
                columns.CommandText = "PRAGMA table_info(photos);";
                await using var reader = await columns.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                var names = new List<string>();
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                {
                    names.Add(reader.GetString(1));
                }

                Assert.Contains("media_kind", names);
                Assert.Contains("duration_ms", names);
            }

            await using (var folders = verify.CreateCommand())
            {
                // Every folder signature is cleared, not just the root: a video can live in a
                // subfolder whose cTag did not change when the library only indexed images.
                folders.CommandText = "SELECT COUNT(*) FROM folders WHERE drive_id=$drive AND (ctag IS NOT NULL OR etag IS NOT NULL);";
                folders.Parameters.AddWithValue("$drive", DriveId);
                Assert.Equal(0L, (long)(await folders.ExecuteScalarAsync(TestContext.Current.CancellationToken))!);
            }
        }

        // The server still reports the same folder cTags. The cleared cache must force a real
        // listing so videos, which the old library never indexed, are discovered at every depth.
        source.SetChildren(string.Empty, _ => Page(
            MediaFile("old-image", "old.jpg", "image/jpeg", "e1"),
            Folder("clips", "Clips", "clips-c1")));
        source.SetChildren("Clips", _ => Page(
            MediaFile("old-clip-image", "old-clip.jpg", "image/jpeg", "e1"),
            MediaFile("new-video", "new.mp4", "video/mp4", video: new DriveItemVideo { Duration = 4_000 })));
        var rescan = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);
        var result = await rescan.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var photos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);

        Assert.False(result.RootUnchanged);
        Assert.Equal(3, photos.Count);
        Assert.Equal(2, photos.Count(photo => photo.MediaKind == PhotoMediaKind.Image));
        var video = photos.Single(photo => photo.ItemId == "new-video");
        Assert.True(video.IsVideo);
        Assert.Equal(4_000, video.DurationMs);
        Assert.Equal("Clips", video.FolderPath);
        Assert.Equal("Clips/new.mp4", video.Path);
        var stats = await store.GetStatisticsAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(2, stats.ActiveImages);
        Assert.Equal(1, stats.ActiveVideos);

        // A following scan with the same root cTag is incremental again.
        var third = await rescan.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(third.RootUnchanged);
    }

    [Fact]
    public async Task Fingerprints_PersistPerPhoto_IgnoreVideosAndInvalidItems_AndAreCleanedUp()
    {
        using var dir = new TempDirectory();
        var database = Path.Combine(dir.Path, "photos.db");
        using var store = new PhotoLibraryStore(database);
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        var source = new FakePhotoSource { Root = Root("root-c1") };
        source.SetChildren(string.Empty, _ => Page(
            MediaFile("keep", "keep.jpg", "image/jpeg", "etag-keep"),
            MediaFile("gone", "gone.jpg", "image/jpeg", "etag-gone"),
            MediaFile("video", "video.mp4", "video/mp4", "etag-video")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);
        await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);

        var keepKey = PhotoKey.For(DriveId, "keep");
        var goneKey = PhotoKey.For(DriveId, "gone");
        var videoKey = PhotoKey.For(DriveId, "video");
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        await store.SaveFingerprintsAsync(
            [
                new PhotoFingerprintWrite(keepKey, "etag-keep", 0x0123456789ABCDEFUL, now),
                new PhotoFingerprintWrite(goneKey, "etag-gone", 0, now),
                new PhotoFingerprintWrite(videoKey, "etag-video", 0xFFFFUL, now)
            ],
            TestContext.Current.CancellationToken);

        var fingerprints = await store.GetFingerprintsAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(2, fingerprints.Count);
        Assert.Equal(0x0123456789ABCDEFUL, fingerprints[keepKey].Hash);
        Assert.Equal("etag-keep", fingerprints[keepKey].ETag);
        Assert.Equal(now, fingerprints[keepKey].ComputedUtc);
        // A hash of zero is a valid dHash (e.g. a pure horizontal gradient) and must survive.
        Assert.True(fingerprints.ContainsKey(goneKey));
        Assert.Equal(0UL, fingerprints[goneKey].Hash);
        Assert.False(fingerprints.ContainsKey(videoKey));

        // Upsert replaces the previous fingerprint for the same photo.
        await store.SaveFingerprintsAsync(
            [new PhotoFingerprintWrite(keepKey, "etag-keep-2", 0x0F0F0F0F0F0F0F0FUL, now.AddMinutes(1))],
            TestContext.Current.CancellationToken);
        fingerprints = await store.GetFingerprintsAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(0x0F0F0F0F0F0F0F0FUL, fingerprints[keepKey].Hash);
        Assert.Equal("etag-keep-2", fingerprints[keepKey].ETag);

        // Removing the photo from the drive invalidates it; its fingerprint is no longer returned.
        source.Root = Root("root-c2");
        source.SetChildren(string.Empty, _ => Page(
            MediaFile("keep", "keep.jpg", "image/jpeg", "etag-keep-2"),
            MediaFile("video", "video.mp4", "video/mp4", "etag-video")));
        await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        fingerprints = await store.GetFingerprintsAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Single(fingerprints);
        Assert.True(fingerprints.ContainsKey(keepKey));

        // Cleaning invalid entries also removes their orphaned fingerprint rows.
        await store.CleanupInvalidPhotosAsync(DriveId, TestContext.Current.CancellationToken);
        await using (var connection = new SqliteConnection("Data Source=" + database))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var count = connection.CreateCommand();
            count.CommandText = "SELECT COUNT(*) FROM photo_fingerprints WHERE photo_key=$key;";
            count.Parameters.AddWithValue("$key", goneKey);
            Assert.Equal(0L, (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))!);
        }

        await store.ResetPhotoIndexAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Empty(await store.GetFingerprintsAsync(DriveId, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void DHash_ComputesStableBits_RejectsFlatImages_AndScoresDistances()
    {
        Assert.False(PerceptualHash.TryComputeDHash(new byte[PerceptualHash.SampleCount - 1], out _));
        Assert.False(PerceptualHash.TryComputeDHash(Fill((_, _) => 128), out _));

        // Strictly increasing along each row: no left pixel is greater than its right neighbour.
        Assert.True(PerceptualHash.TryComputeDHash(Fill((x, _) => (byte)(x * 28)), out var gradient));
        Assert.Equal(0UL, gradient);

        // Strictly decreasing along each row: every comparison sets its bit.
        Assert.True(PerceptualHash.TryComputeDHash(Fill((x, _) => (byte)(255 - x * 28)), out var inverse));
        Assert.Equal(ulong.MaxValue, inverse);

        // Alternating columns: left > right only at x = 0, 2, 4, 6 on every row.
        Assert.True(PerceptualHash.TryComputeDHash(Fill((x, y) => (byte)((x % 2 == 0 ? 200 : 50) + (y % 2))), out var alternating));
        var expected = 0UL;
        for (var y = 0; y < PerceptualHash.SampleHeight; y++)
        {
            foreach (var x in new[] { 0, 2, 4, 6 })
            {
                expected |= 1UL << (y * 8 + x);
            }
        }

        Assert.Equal(expected, alternating);
        Assert.Equal(0, PerceptualHash.HammingDistance(alternating, alternating));
        Assert.Equal(64, PerceptualHash.HammingDistance(0UL, ulong.MaxValue));
        Assert.Equal(100, PerceptualHash.SimilarityPercent(0));
        Assert.Equal(84, PerceptualHash.SimilarityPercent(10));
        Assert.Equal(50, PerceptualHash.SimilarityPercent(32));
        Assert.Equal(0, PerceptualHash.SimilarityPercent(64));
        Assert.Equal(0, PerceptualHash.SimilarityPercent(99));
    }

    [Fact]
    public void SimilarGrouper_ClustersTransitively_OrdersBySize_AndHonoursThresholds()
    {
        // A-B = 2, B-C = 2, A-C = 4 (so C joins A only through B); D-E = 2; the clusters are far apart.
        var candidates = new[]
        {
            new PhotoFingerprintCandidate("a", 0x0UL),
            new PhotoFingerprintCandidate("b", 0x3UL),
            new PhotoFingerprintCandidate("c", 0xFUL),
            new PhotoFingerprintCandidate("d", 0xFFFF_FFFF_FFFF_FFFFUL),
            new PhotoFingerprintCandidate("e", 0xFFFF_FFFF_FFFF_FFFCUL)
        };

        var groups = SimilarPhotoGrouper.Group(candidates, maxDistance: 2);
        Assert.Equal(2, groups.Count);
        Assert.Equal(["a", "b", "c"], groups[0].PhotoKeys);
        Assert.Equal(4, groups[0].WorstDistance);
        Assert.Equal(94, groups[0].SimilarityPercent);
        Assert.Equal(["d", "e"], groups[1].PhotoKeys);
        Assert.Equal(2, groups[1].WorstDistance);
        Assert.Equal(97, groups[1].SimilarityPercent);

        Assert.Empty(SimilarPhotoGrouper.Group(candidates, maxDistance: 1));
        var onlyLarge = SimilarPhotoGrouper.Group(candidates, maxDistance: 2, minGroupSize: 3);
        Assert.Single(onlyLarge);
        Assert.Equal(["a", "b", "c"], onlyLarge[0].PhotoKeys);

        // Groups are ordered by size first, then by first appearance in the input.
        var reversed = candidates.Reverse().ToList();
        var bySize = SimilarPhotoGrouper.Group(reversed, maxDistance: 2);
        Assert.Equal(["c", "b", "a"], bySize[0].PhotoKeys);
        Assert.Equal(["e", "d"], bySize[1].PhotoKeys);

        // Threshold 4 links A and C directly as well; scores reflect the worst pair.
        var strict = SimilarPhotoGrouper.Group(
            [new PhotoFingerprintCandidate("x", 0), new PhotoFingerprintCandidate("y", 0x1F), new PhotoFingerprintCandidate("z", 0xFFFFFF)],
            maxDistance: 4);
        Assert.Empty(strict);
        Assert.Empty(SimilarPhotoGrouper.Group([]));
        Assert.Equal(24, SimilarPhotoGrouper.NormalizeThreshold(100));
        Assert.Equal(0, SimilarPhotoGrouper.NormalizeThreshold(-3));
    }

    [Fact]
    public void Memories_BuildOnThisDayEarlierMonthAndRecent_UsingLocalDatesAndActiveImagesOnly()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("bod-test-utc+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var now = new DateTimeOffset(2026, 7, 15, 10, 0, 0, TimeSpan.Zero);
        var photos = new[]
        {
            Photo("p1-2025-07-15", new DateTimeOffset(2025, 7, 15, 8, 0, 0, TimeSpan.Zero)),
            Photo("p2-2025-07-10", new DateTimeOffset(2025, 7, 10, 8, 0, 0, TimeSpan.Zero)),
            Photo("p3-2023-07-15", new DateTimeOffset(2023, 7, 15, 8, 0, 0, TimeSpan.Zero)),
            Photo("p4-2023-07-15", new DateTimeOffset(2023, 7, 15, 9, 0, 0, TimeSpan.Zero)),
            Photo("p5-2024-07-20", new DateTimeOffset(2024, 7, 20, 8, 0, 0, TimeSpan.Zero)),
            Photo("p6-2026-07-01", new DateTimeOffset(2026, 7, 1, 8, 0, 0, TimeSpan.Zero)),
            Photo("p7-2026-07-15", new DateTimeOffset(2026, 7, 15, 9, 0, 0, TimeSpan.Zero)),
            Photo("p8-2026-06-20", new DateTimeOffset(2026, 6, 20, 8, 0, 0, TimeSpan.Zero)),
            Photo("p9-2026-06-01", new DateTimeOffset(2026, 6, 1, 8, 0, 0, TimeSpan.Zero)),
            Photo("p10-video", new DateTimeOffset(2026, 7, 15, 8, 0, 0, TimeSpan.Zero), video: true),
            Photo("p11-invalid", new DateTimeOffset(2025, 7, 15, 8, 0, 0, TimeSpan.Zero), invalid: true),
            // 2025-07-14T20:00Z is 2025-07-15 04:00 in UTC+8: it belongs to "on this day" locally.
            Photo("p12-2025-07-15-local", new DateTimeOffset(2025, 7, 14, 20, 0, 0, TimeSpan.Zero)),
            Photo("p13-2025-02", new DateTimeOffset(2025, 2, 20, 8, 0, 0, TimeSpan.Zero)),
            Photo("p14-no-date", null)
        };

        var memories = PhotoMemoryBuilder.Build(photos, now, zone);

        Assert.Equal(
            ["on-this-day:2025-07-15", "on-this-day:2023-07-15", "earlier-this-month:2025-07", "earlier-this-month:2024-07", "recent:30"],
            memories.Select(memory => memory.Id).ToArray());
        Assert.Equal(
            [PhotoMemoryKind.OnThisDay, PhotoMemoryKind.OnThisDay, PhotoMemoryKind.EarlierThisMonth, PhotoMemoryKind.EarlierThisMonth, PhotoMemoryKind.RecentDays],
            memories.Select(memory => memory.Kind).ToArray());

        var today2025 = memories[0];
        Assert.Equal("2025 年的今天", today2025.Title);
        Assert.Equal("那年今日 · 2 张照片", today2025.Subtitle);
        Assert.Equal([Key("p1-2025-07-15"), Key("p12-2025-07-15-local")], today2025.PhotoKeys);
        Assert.Equal(Key("p1-2025-07-15"), today2025.CoverKey);

        Assert.Equal([Key("p4-2023-07-15"), Key("p3-2023-07-15")], memories[1].PhotoKeys);
        // 2023 only has photos from the 15th, so the month card would repeat the day card and is skipped.
        Assert.Equal([Key("p1-2025-07-15"), Key("p12-2025-07-15-local"), Key("p2-2025-07-10")], memories[2].PhotoKeys);
        Assert.Equal("2024 年 7 月", memories[3].Title);
        Assert.Equal([Key("p5-2024-07-20")], memories[3].PhotoKeys);

        Assert.Equal("最近 30 天", memories[4].Title);
        Assert.Equal([Key("p7-2026-07-15"), Key("p6-2026-07-01"), Key("p8-2026-06-20")], memories[4].PhotoKeys);
        Assert.DoesNotContain(memories.SelectMany(memory => memory.PhotoKeys), key => key is not null && new[] { "p10-video", "p11-invalid", "p9-2026-06-01", "p13-2025-02", "p14-no-date" }.Any(bad => key == Key(bad)));

        var shortWindow = PhotoMemoryBuilder.Build(photos, now, zone, recentDays: 16);
        Assert.Equal([Key("p7-2026-07-15"), Key("p6-2026-07-01")], shortWindow.Single(memory => memory.Kind == PhotoMemoryKind.RecentDays).PhotoKeys);

        var onePerKind = PhotoMemoryBuilder.Build(photos, now, zone, maxPerKind: 1);
        Assert.Equal(
            ["on-this-day:2025-07-15", "earlier-this-month:2025-07", "recent:30"],
            onePerKind.Select(memory => memory.Id).ToArray());

        // No matching history: only recent photos remain, and no photos at all yields an empty list.
        Assert.Empty(PhotoMemoryBuilder.Build([], now, zone));
        var onlyOld = PhotoMemoryBuilder.Build([Photo("old", new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero))], now, zone);
        Assert.Empty(onlyOld);
    }

    private static string Key(string itemId) => PhotoKey.For(DriveId, itemId);

    private static byte[] Fill(Func<int, int, byte> value)
    {
        var samples = new byte[PerceptualHash.SampleCount];
        for (var y = 0; y < PerceptualHash.SampleHeight; y++)
        {
            for (var x = 0; x < PerceptualHash.SampleWidth; x++)
            {
                samples[y * PerceptualHash.SampleWidth + x] = value(x, y);
            }
        }

        return samples;
    }

    private static PhotoItem Photo(string id, DateTimeOffset? taken, bool video = false, bool invalid = false) => new()
    {
        DriveId = DriveId,
        ItemId = id,
        Name = id + (video ? ".mp4" : ".jpg"),
        MediaKind = video ? PhotoMediaKind.Video : PhotoMediaKind.Image,
        TakenDateTime = taken,
        TimeSource = PhotoTimeSource.Taken,
        IsInvalid = invalid
    };

    private static async Task<PhotoLibraryStore> CreateStoreAsync(TempDirectory dir)
    {
        var store = new PhotoLibraryStore(Path.Combine(dir.Path, "photos.db"));
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        return store;
    }

    private static DriveItem Root(string ctag) => new()
    {
        Id = "root",
        Name = "root",
        CTag = ctag,
        ETag = ctag,
        Folder = new DriveItemFolder(),
        ParentReference = new ParentReference { DriveId = DriveId }
    };

    private static DriveItem Folder(string id, string name, string ctag = "folder-c1") => new()
    {
        Id = id,
        Name = name,
        CTag = ctag,
        Folder = new DriveItemFolder(),
        ParentReference = new ParentReference { DriveId = DriveId }
    };

    private static DriveItem MediaFile(
        string id,
        string name,
        string? mime,
        string? etag = "e1",
        DriveItemVideo? video = null) => new()
    {
        Id = id,
        Name = name,
        Size = 100,
        ETag = etag,
        CreatedDateTime = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
        LastModifiedDateTime = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
        WebUrl = "https://onedrive.live.com/?id=" + id,
        File = new DriveItemFile { MimeType = mime },
        Video = video,
        ParentReference = new ParentReference { DriveId = DriveId, Id = "root", Path = "/drive/root:" }
    };

    private static DriveItemPage Page(params DriveItem[] items) => new() { Value = [.. items] };

    private sealed class FakePhotoSource : IOneDrivePhotoSource
    {
        public DriveItem Root { get; set; } = new() { Id = "root", Name = "root", Folder = new DriveItemFolder() };

        public Dictionary<string, Func<string?, CancellationToken, Task<DriveItemPage>>> Children { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public void SetChildren(string path, Func<CancellationToken, DriveItemPage> handler)
        {
            Children[path] = (_, token) => Task.FromResult(handler(token));
        }

        public Task<DriveItem> GetPhotoRootAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Root);
        }

        public Task<DriveItemPage> GetPhotoChildrenPageAsync(
            string folderPath,
            string? nextLink,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Children.TryGetValue(folderPath, out var handler))
            {
                throw new InvalidOperationException("Unexpected folder request: " + folderPath);
            }

            return handler(nextLink, cancellationToken);
        }

        public Task<byte[]?> GetThumbnailAsync(
            string itemId,
            string size = "large",
            CancellationToken cancellationToken = default) =>
            Task.FromResult<byte[]?>(null);
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "bod-photo-v2-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(Path))
                {
                    Directory.Delete(Path, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
