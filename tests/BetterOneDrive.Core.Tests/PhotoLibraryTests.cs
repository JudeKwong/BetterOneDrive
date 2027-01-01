using System.Net;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using Microsoft.Data.Sqlite;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class PhotoLibraryTests
{
    private const string DriveId = "drive-1";

    [Fact]
    public void ImageRecognition_PrefersImageMimeRejectsVideoAndFallsBackToExtensions()
    {
        Assert.True(PhotoImageRules.IsImage(PhotoFile("mime", "whatever.bin", "image/heic")));
        Assert.True(PhotoImageRules.IsImage(PhotoFile("ext", "holiday.JPEG", "application/octet-stream")));
        Assert.True(PhotoImageRules.IsImage(PhotoFile("tif", "scan.tif", "application/octet-stream")));
        Assert.False(PhotoImageRules.IsImage(PhotoFile("video", "fake.jpg", "video/mp4")));
        Assert.False(PhotoImageRules.IsImage(PhotoFile("plain", "notes.txt", "text/plain")));
        Assert.False(PhotoImageRules.IsImage(Folder("folder", "Pictures")));

        var shared = PhotoFile("shared", "shared.jpg", "image/jpeg");
        shared.RemoteItem = new DriveItem { Id = "remote", Name = "shared.jpg" };
        Assert.False(PhotoImageRules.IsImage(shared));
    }

    [Fact]
    public void TimeSource_FallsBackFromTakenToCreatedToModified()
    {
        var taken = new DateTimeOffset(2020, 5, 1, 12, 0, 0, TimeSpan.Zero);
        var created = new DateTimeOffset(2021, 6, 2, 13, 0, 0, TimeSpan.Zero);
        var modified = new DateTimeOffset(2022, 7, 3, 14, 0, 0, TimeSpan.Zero);

        var withTaken = PhotoFile("taken", "a.jpg");
        withTaken.CreatedDateTime = created;
        withTaken.LastModifiedDateTime = modified;
        withTaken.Photo = new DriveItemPhoto { TakenDateTime = taken };
        Assert.Equal(PhotoTimeSource.Taken, PhotoImageRules.DetectTimeSource(withTaken));
        var takenPhoto = PhotoItemFactory.Create(withTaken, DriveId, "root", "", "a.jpg", modified);
        Assert.Equal(taken, takenPhoto.EffectiveDateTime);
        Assert.Equal("拍摄时间", takenPhoto.TimeSourceLabel);
        Assert.Equal(PhotoTimeSource.Taken, takenPhoto.TimeSource);

        var withCreated = PhotoFile("created", "b.jpg");
        withCreated.CreatedDateTime = created;
        withCreated.LastModifiedDateTime = modified;
        Assert.Equal(PhotoTimeSource.Created, PhotoImageRules.DetectTimeSource(withCreated));
        var createdPhoto = PhotoItemFactory.Create(withCreated, DriveId, "root", "", "b.jpg", modified);
        Assert.Equal(created, createdPhoto.EffectiveDateTime);
        Assert.Equal("创建时间", createdPhoto.TimeSourceLabel);

        var modifiedOnly = PhotoFile("modified", "c.jpg");
        modifiedOnly.CreatedDateTime = null;
        modifiedOnly.LastModifiedDateTime = modified;
        Assert.Equal(PhotoTimeSource.Modified, PhotoImageRules.DetectTimeSource(modifiedOnly));
        var modifiedPhoto = PhotoItemFactory.Create(modifiedOnly, DriveId, "root", "", "c.jpg", modified);
        Assert.Equal(modified, modifiedPhoto.EffectiveDateTime);
        Assert.Equal("修改时间", modifiedPhoto.TimeSourceLabel);
        Assert.Equal("修改", modifiedPhoto.TimeSourceShortLabel);
    }

    [Fact]
    public async Task Scan_DeduplicatesSameItemIdAndKeepsSingleIndexEntry()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        source.SetChildren(string.Empty, _ => Page(PhotoFile("same", "same.jpg", "image/jpeg", "e1"), PhotoFile("same", "same.jpg", "image/jpeg", "e1")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);

        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var photos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);

        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.Single(photos);
        Assert.Equal("same", photos[0].ItemId);
        Assert.Equal(1, result.FoundPhotos);
        Assert.Single(source.ChildrenCalls);
    }

    [Fact]
    public async Task IncrementalScan_SkipsUnchangedRootAndUnchangedFolder()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        source.SetChildren(string.Empty, _ => Page(PhotoFile("root-image", "root.jpg", "image/jpeg", "e1"), Folder("sub", "Sub", "sub-c1")));
        source.SetChildren("Sub", _ => Page(PhotoFile("sub-image", "sub.jpg", "image/jpeg", "e1")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);

        await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var firstPhotos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
        var firstRootImage = firstPhotos.Single(photo => photo.ItemId == "root-image");
        Assert.Equal(1, source.ChildCallCount("Sub"));

        // Same cTag: the whole tree is considered unchanged and no child page is requested.
        var unchanged = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(unchanged.RootUnchanged);
        Assert.Equal(1, source.ChildCallCount("Sub"));
        Assert.Equal(2, source.ChildrenCalls.Count);
        var afterUnchanged = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(2, afterUnchanged.Count);
        Assert.Equal(firstRootImage.IndexedAt, afterUnchanged.Single(photo => photo.ItemId == "root-image").IndexedAt);

        // Root changed but child folder cTag is the same: list root only, skip the child subtree.
        source.Root = Root("root-c2");
        var callsBefore = source.ChildrenCalls.Count;
        var folderSkipped = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(folderSkipped.RootUnchanged);
        Assert.Equal(1, folderSkipped.SkippedFolders);
        Assert.Equal(1, source.ChildCallCount("Sub"));
        Assert.Equal(callsBefore + 1, source.ChildrenCalls.Count);
        Assert.Equal(2, (await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken)).Count);

        // A changed root image eTag updates metadata; a changed child folder cTag rescans it.
        source.Root = Root("root-c3");
        source.SetChildren(string.Empty, _ => Page(
            PhotoFile("root-image", "root-renamed.jpg", "image/jpeg", "e2"),
            Folder("sub", "Sub", "sub-c2")));
        source.SetChildren("Sub", _ => Page(PhotoFile("sub-image", "sub.jpg", "image/jpeg", "e1")));
        var updated = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var updatedPhotos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(PhotoScanStatus.Completed, updated.Status);
        Assert.Equal(2, source.ChildCallCount("Sub"));
        Assert.Equal("e2", updatedPhotos.Single(photo => photo.ItemId == "root-image").ETag);
        Assert.Equal("root-renamed.jpg", updatedPhotos.Single(photo => photo.ItemId == "root-image").Name);
        Assert.Equal(2, updatedPhotos.Count);
    }

    [Fact]
    public async Task DeletedPhoto_IsMarkedInvalid_AndCanBeCleanedWithAlbumMembership()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        source.SetChildren(string.Empty, _ => Page(
            PhotoFile("keep", "keep.jpg", "image/jpeg", "e1"),
            PhotoFile("gone", "gone.jpg", "image/jpeg", "e1")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);
        var scan = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PhotoScanStatus.Completed, scan.Status);

        var initial = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
        var keep = initial.Single(photo => photo.ItemId == "keep");
        var gone = initial.Single(photo => photo.ItemId == "gone");
        await store.SetFavoriteAsync(keep, true, TestContext.Current.CancellationToken);
        await store.SetFavoriteAsync(gone, true, TestContext.Current.CancellationToken);
        var album = await store.CreateAlbumAsync("旅行", TestContext.Current.CancellationToken);
        await store.AddToAlbumAsync(album.Id, [keep.Key, gone.Key], TestContext.Current.CancellationToken);

        source.Root = Root("root-c2");
        source.SetChildren(string.Empty, _ => Page(PhotoFile("keep", "keep.jpg", "image/jpeg", "e1")));
        var second = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, second.InvalidatedPhotos);

        var stats = await store.GetStatisticsAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(1, stats.ActivePhotos);
        Assert.Equal(1, stats.InvalidPhotos);
        var all = await store.GetAllPhotosAsync(DriveId, includeInvalid: true, TestContext.Current.CancellationToken);
        Assert.True(all.Single(photo => photo.ItemId == "gone").IsInvalid);
        var albums = await store.GetAlbumsAsync(TestContext.Current.CancellationToken);
        Assert.Equal([keep.Key], albums[0].PhotoKeys);
        Assert.Equal(1, albums[0].InvalidPhotoCount);
        Assert.Equal(keep.Key, albums[0].CoverKey);

        var removed = await store.CleanupInvalidPhotosAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(1, removed);
        Assert.Equal(0, (await store.GetStatisticsAsync(DriveId, TestContext.Current.CancellationToken)).InvalidPhotos);
        Assert.DoesNotContain(gone.Key, await store.GetFavoriteKeysAsync(TestContext.Current.CancellationToken));
        Assert.Contains(keep.Key, await store.GetFavoriteKeysAsync(TestContext.Current.CancellationToken));
        var afterCleanup = await store.GetAlbumsAsync(TestContext.Current.CancellationToken);
        Assert.Equal([keep.Key], afterCleanup[0].PhotoKeys);
        Assert.Equal(0, afterCleanup[0].InvalidPhotoCount);
    }

    [Fact]
    public async Task FavoritesAndAlbums_PersistAcrossStoreReopen_AndAlbumDeleteDoesNotTouchPhotos()
    {
        using var dir = new TempDirectory();
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        source.SetChildren(string.Empty, _ => Page(
            PhotoFile("first", "first.jpg", "image/jpeg", "e1"),
            PhotoFile("second", "second.jpg", "image/jpeg", "e1")));

        string albumId;
        var firstKey = PhotoKey.For(DriveId, "first");
        var secondKey = PhotoKey.For(DriveId, "second");
        using (var store = await CreateStoreAsync(dir))
        {
            var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);
            await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
            var photos = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
            await store.SetFavoriteAsync(photos[0], true, TestContext.Current.CancellationToken);
            var album = await store.CreateAlbumAsync("家庭", TestContext.Current.CancellationToken);
            albumId = album.Id;
            await store.AddToAlbumAsync(album.Id, [firstKey, secondKey], TestContext.Current.CancellationToken);
            var renamed = await store.RenameAlbumAsync(album.Id, "家人", TestContext.Current.CancellationToken);
            Assert.Equal("家人", renamed.Name);
            await Assert.ThrowsAsync<PhotoAlbumException>(() => store.CreateAlbumAsync("家人", TestContext.Current.CancellationToken));
        }

        using (var reopened = await CreateStoreAsync(dir))
        {
            Assert.Contains(firstKey, await reopened.GetFavoriteKeysAsync(TestContext.Current.CancellationToken));
            var albums = await reopened.GetAlbumsAsync(TestContext.Current.CancellationToken);
            var album = Assert.Single(albums);
            Assert.Equal(albumId, album.Id);
            Assert.Equal("家人", album.Name);
            Assert.Equal([firstKey, secondKey], album.PhotoKeys);
            Assert.Equal(firstKey, album.CoverKey);

            await reopened.RemoveFromAlbumAsync(album.Id, [firstKey], TestContext.Current.CancellationToken);
            var afterRemove = Assert.Single(await reopened.GetAlbumsAsync(TestContext.Current.CancellationToken));
            Assert.Equal(secondKey, afterRemove.CoverKey);
            await reopened.DeleteAlbumAsync(album.Id, TestContext.Current.CancellationToken);
            Assert.Empty(await reopened.GetAlbumsAsync(TestContext.Current.CancellationToken));
            var photos = await reopened.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);
            Assert.Equal(2, photos.Count);
        }
    }

    [Fact]
    public async Task CanceledScan_ResumesFromSavedNextLink_WithoutRestartingCompletedFolders()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        source.SetChildren(string.Empty, _ => Page(Folder("big", "Big", "big-c1"), Folder("second", "Second", "second-c1")));
        using var firstCts = new CancellationTokenSource();
        var canceled = false;
        source.Children["Big"] = (nextLink, _) =>
        {
            if (nextLink is null)
            {
                return Task.FromResult(PageWithNext(PhotoFile("big-1", "one.jpg", "image/jpeg", "e1"), nextLink: "big-next"));
            }

            if (!canceled)
            {
                canceled = true;
                firstCts.Cancel();
                firstCts.Token.ThrowIfCancellationRequested();
            }

            return Task.FromResult(Page(PhotoFile("big-2", "two.jpg", "image/jpeg", "e1")));
        };
        source.SetChildren("Second", _ => Page(PhotoFile("second-1", "three.jpg", "image/jpeg", "e1")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);

        var paused = await scanner.ScanAsync(DriveId, cancellationToken: firstCts.Token);
        Assert.Equal(PhotoScanStatus.Paused, paused.Status);
        Assert.Equal(1, paused.ScannedFolders);
        Assert.Single(await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken));
        var state = await store.GetScanStateAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.Equal(PhotoScanStatus.Paused, state.Status);
        Assert.True(state.IsResumable);
        var rootFetches = source.RootFetches;
        var callsBeforeResume = source.ChildrenCalls.ToList();

        var resumed = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        var active = await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken);

        Assert.Equal(PhotoScanStatus.Completed, resumed.Status);
        Assert.Equal(rootFetches, source.RootFetches);
        Assert.Equal(3, active.Count);
        Assert.Equal("big-next", callsBeforeResume.Last(call => call.Path == "Big").NextLink);
        Assert.Equal("big-next", source.ChildrenCalls.First(call => call.Path == "Big" && call.NextLink is not null).NextLink);
        Assert.Equal(1, source.ChildCallCount("Second"));
    }

    [Fact]
    public async Task Scan_UsesBoundedPageConcurrencyAndProcessesEveryFolder()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        var folders = Enumerable.Range(0, 7)
            .Select(index => Folder("folder-" + index, "Folder" + index, "folder-c" + index))
            .ToArray();
        source.SetChildren(string.Empty, _ => Page(folders));

        var active = 0;
        var maxActive = 0;
        foreach (var folder in folders)
        {
            var captured = folder;
            source.Children[captured.Name] = async (_, token) =>
            {
                var current = Interlocked.Increment(ref active);
                int observed;
                do
                {
                    observed = Volatile.Read(ref maxActive);
                } while (current > observed
                         && Interlocked.CompareExchange(ref maxActive, current, observed) != observed);

                try
                {
                    await Task.Delay(70, token);
                    return Page(PhotoFile("img-" + captured.Id, captured.Name + ".jpg", "image/jpeg", "etag-" + captured.Id));
                }
                finally
                {
                    Interlocked.Decrement(ref active);
                }
            };
        }

        var scanner = new PhotoLibraryScanner(store, source, maxConcurrency: 3);
        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.InRange(Volatile.Read(ref maxActive), 2, 3);
        Assert.Equal(8, result.ScannedFolders);
        Assert.Equal(7, result.FoundPhotos);
        Assert.Equal(7, (await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken)).Count);
    }

    [Fact]
    public async Task OldQueueSchema_WithInProgressPage_MigratesAndResumes()
    {
        using var dir = new TempDirectory();
        var database = Path.Combine(dir.Path, "photos.db");
        using (var initial = new PhotoLibraryStore(database))
        {
            await initial.InitializeAsync(TestContext.Current.CancellationToken);
        }

        // Simulate the on-disk shape produced by the first beta3 build while a scan was active:
        // scan_queue had no next_link/in_flight and the saved page lived in scan_state.
        await using (var connection = new SqliteConnection("Data Source=" + database))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using (var replaceQueue = connection.CreateCommand())
            {
                replaceQueue.CommandText = """
                    DROP TABLE scan_queue;
                    CREATE TABLE scan_queue (
                        seq INTEGER PRIMARY KEY AUTOINCREMENT,
                        drive_id TEXT NOT NULL,
                        folder_id TEXT NOT NULL,
                        path TEXT NOT NULL,
                        ctag TEXT NULL,
                        etag TEXT NULL,
                        UNIQUE (drive_id, folder_id)
                    );
                    """;
                await replaceQueue.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }

            await using (var state = connection.CreateCommand())
            {
                state.CommandText = """
                    INSERT INTO scan_state
                        (drive_id, scan_id, status, started_utc, updated_utc, scanned_folders,
                         found_photos, current_folder_id, current_folder_path,
                         current_folder_ctag, next_link)
                    VALUES
                        ($drive, 'old-scan', 'running', $now, $now, 1, 0,
                         'sub', 'Sub', 'sub-c1', 'https://onedrive.live.com/_api/v2.0/next-old');
                    INSERT INTO scan_queue (drive_id, folder_id, path, ctag)
                    VALUES ($drive, 'sub', 'Sub', 'sub-c1');
                    """;
                state.Parameters.AddWithValue("$drive", DriveId);
                state.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
                await state.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
            }
        }

        using var store = new PhotoLibraryStore(database);
        await store.InitializeAsync(TestContext.Current.CancellationToken);
        var resumable = await store.GetResumableScanAsync(DriveId, TestContext.Current.CancellationToken);
        Assert.NotNull(resumable);
        Assert.True(resumable!.IsResumable);

        var source = new FakePhotoSource();
        source.Root = Root("unused-root");
        source.Children["Sub"] = (nextLink, _) => Task.FromResult(
            Page(PhotoFile("resume", "resume.jpg", "image/jpeg", "e1")));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);
        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.Equal(0, source.RootFetches);
        Assert.Equal("https://onedrive.live.com/_api/v2.0/next-old", Assert.Single(source.ChildrenCalls).NextLink);
        Assert.Equal(2, result.ScannedFolders);
        Assert.Equal(1, result.FoundPhotos);
        Assert.Single(await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken));
        Assert.Equal(0, (await store.GetStatisticsAsync(DriveId, TestContext.Current.CancellationToken)).Scan.PendingFolders);

        await using var verify = new SqliteConnection("Data Source=" + database);
        await verify.OpenAsync(TestContext.Current.CancellationToken);
        await using var columns = verify.CreateCommand();
        columns.CommandText = "PRAGMA table_info(scan_queue);";
        await using var reader = await columns.ExecuteReaderAsync(TestContext.Current.CancellationToken);
        var names = new List<string>();
        while (await reader.ReadAsync(TestContext.Current.CancellationToken))
        {
            names.Add(reader.GetString(1));
        }

        Assert.Contains("next_link", names);
        Assert.Contains("in_flight", names);
    }

    [Fact]
    public async Task RateLimit_UsesRetryAfterBeforeRetrying()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        var calls = 0;
        source.SetChildren(string.Empty, _ =>
        {
            calls++;
            if (calls == 1)
            {
                throw new GraphException(
                    HttpStatusCode.TooManyRequests,
                    "throttled",
                    "slow down",
                    TimeSpan.FromMilliseconds(37));
            }

            return Page(PhotoFile("rate", "rate.jpg", "image/jpeg", "e1"));
        });
        var delays = new List<TimeSpan>();
        var scanner = new PhotoLibraryScanner(
            store,
            source,
            (delay, _) =>
            {
                delays.Add(delay);
                return Task.CompletedTask;
            });

        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.Equal([TimeSpan.FromMilliseconds(37)], delays);
        Assert.Equal(2, calls);
    }

    [Fact]
    public async Task Scan_IgnoresSharedShortcutsAndForeignDriveItems()
    {
        using var dir = new TempDirectory();
        using var store = await CreateStoreAsync(dir);
        var source = new FakePhotoSource();
        source.Root = Root("root-c1");
        var sharedFolder = Folder("shared-folder", "Shared", "sc1");
        sharedFolder.RemoteItem = new DriveItem { Id = "remote-folder", Name = "Shared", Folder = new DriveItemFolder() };
        var foreignImage = PhotoFile("foreign", "other.jpg", "image/jpeg", "e1");
        foreignImage.ParentReference = new ParentReference { DriveId = "another-drive" };
        source.SetChildren(string.Empty, _ => Page(sharedFolder, foreignImage));
        source.SetChildren("Shared", _ => throw new InvalidOperationException("shared subtree must never be scanned"));
        var scanner = new PhotoLibraryScanner(store, source, (_, _) => Task.CompletedTask);

        var result = await scanner.ScanAsync(DriveId, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(PhotoScanStatus.Completed, result.Status);
        Assert.Empty(await store.GetActivePhotosAsync(DriveId, TestContext.Current.CancellationToken));
        Assert.DoesNotContain(source.ChildrenCalls, call => call.Path == "Shared");
    }

    [Fact]
    public async Task ThumbnailDiskCache_KeysByETag_AndClearOnlyRemovesOwnFiles()
    {
        using var dir = new TempDirectory();
        var cacheRoot = Path.Combine(dir.Path, "thumbs");
        var source = new FakePhotoSource { Thumbnail = [1, 2, 3, 4] };
        var cache = new PhotoThumbnailDiskCache(cacheRoot, source);
        var item = PhotoItemFactory.Create(PhotoFile("photo", "photo.jpg", "image/jpeg", "etag-1"), DriveId, "root", "", "photo.jpg", DateTimeOffset.UtcNow);

        var first = await cache.GetOrFetchAsync(item, TestContext.Current.CancellationToken);
        var second = await cache.GetOrFetchAsync(item, TestContext.Current.CancellationToken);
        Assert.Equal(source.Thumbnail, first);
        Assert.Equal(source.Thumbnail, second);
        Assert.Equal(1, source.ThumbnailFetches);
        Assert.Single(Directory.GetFiles(cacheRoot, "*.thumb"));

        item.ETag = "etag-2";
        await cache.GetOrFetchAsync(item, TestContext.Current.CancellationToken);
        Assert.Equal(2, source.ThumbnailFetches);
        Assert.Equal(2, Directory.GetFiles(cacheRoot, "*.thumb").Length);
        Assert.Equal(8, (await cache.GetInfoAsync(TestContext.Current.CancellationToken)).TotalBytes);

        var unrelated = Path.Combine(cacheRoot, "keep.txt");
        await File.WriteAllTextAsync(unrelated, "not a thumbnail", TestContext.Current.CancellationToken);
        await cache.ClearAsync(TestContext.Current.CancellationToken);
        Assert.Empty(Directory.GetFiles(cacheRoot, "*.thumb"));
        Assert.True(System.IO.File.Exists(unrelated));
        Assert.Equal(0, (await cache.GetInfoAsync(TestContext.Current.CancellationToken)).TotalBytes);
    }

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

    private static DriveItem Folder(string id, string name, string ctag = "folder-c1")
    {
        var item = new DriveItem
        {
            Id = id,
            Name = name,
            CTag = ctag,
            Folder = new DriveItemFolder(),
            ParentReference = new ParentReference { DriveId = DriveId }
        };
        return item;
    }

    private static DriveItem PhotoFile(string id, string name, string mime = "image/jpeg", string? etag = "e1")
    {
        return new DriveItem
        {
            Id = id,
            Name = name,
            Size = 100,
            ETag = etag,
            CreatedDateTime = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
            LastModifiedDateTime = new DateTimeOffset(2024, 1, 2, 0, 0, 0, TimeSpan.Zero),
            WebUrl = "https://onedrive.live.com/?id=" + id,
            File = new DriveItemFile { MimeType = mime },
            ParentReference = new ParentReference { DriveId = DriveId, Id = "root", Path = "/drive/root:" }
        };
    }

    private static DriveItemPage Page(params DriveItem[] items) => new() { Value = [.. items] };

    private static DriveItemPage PageWithNext(DriveItem item, string nextLink) => new()
    {
        Value = [item],
        NextLink = nextLink
    };

    private sealed class FakePhotoSource : IOneDrivePhotoSource
    {
        public DriveItem Root { get; set; } = new() { Id = "root", Name = "root", Folder = new DriveItemFolder() };

        public Dictionary<string, Func<string?, CancellationToken, Task<DriveItemPage>>> Children { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        public List<(string Path, string? NextLink)> ChildrenCalls { get; } = [];

        public int RootFetches { get; private set; }

        public byte[] Thumbnail { get; set; } = [9, 8, 7];

        public int ThumbnailFetches { get; private set; }

        public void SetChildren(string path, Func<CancellationToken, DriveItemPage> handler)
        {
            Children[path] = (_, token) => Task.FromResult(handler(token));
        }

        public Task<DriveItem> GetPhotoRootAsync(CancellationToken cancellationToken = default)
        {
            RootFetches++;
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Root);
        }

        public Task<DriveItemPage> GetPhotoChildrenPageAsync(
            string folderPath,
            string? nextLink,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ChildrenCalls.Add((folderPath, nextLink));
            if (!Children.TryGetValue(folderPath, out var handler))
            {
                throw new InvalidOperationException("Unexpected folder request: " + folderPath);
            }

            return handler(nextLink, cancellationToken);
        }

        public Task<byte[]?> GetThumbnailAsync(
            string itemId,
            string size = "large",
            CancellationToken cancellationToken = default)
        {
            ThumbnailFetches++;
            return Task.FromResult<byte[]?>(Thumbnail);
        }

        public int ChildCallCount(string path) =>
            ChildrenCalls.Count(call => string.Equals(call.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "bod-photo-tests-" + Guid.NewGuid().ToString("N"));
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
