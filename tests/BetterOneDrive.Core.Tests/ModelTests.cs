using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class ModelTests
{
    [Fact]
    public void RemoteItem_IsUsedForMetadataAndReference()
    {
        var remote = new DriveItem
        {
            Id = "remote-id",
            Name = "Shared folder",
            Folder = new DriveItemFolder(),
            ParentReference = new ParentReference { DriveId = "remote-drive" }
        };
        var wrapper = new DriveItem
        {
            Id = "wrapper-id",
            Name = "wrapper",
            RemoteItem = remote
        };

        Assert.True(wrapper.IsFolder);
        Assert.Equal("Shared folder", wrapper.Effective.Name);
        Assert.Equal(new ItemRef("remote-drive", "remote-id"), wrapper.ToItemRef());
    }

    [Fact]
    public void AppSettings_CloseToTrayDefaultsToDisabled()
    {
        var settings = new AppSettings();

        Assert.False(settings.CloseToTray);
        Assert.Equal(64, settings.PreloadFolderCount);
    }

    [Fact]
    public async Task SettingsStore_LoadsOldConfigWithPhotoDefaults()
    {
        var dir = Path.Combine(Path.GetTempPath(), "bod-old-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(dir, "settings.json"),
                """{ "theme": "Dark", "lastSection": "files", "preloadFolderCount": 64 }""",
                TestContext.Current.CancellationToken);
            var store = new SettingsStore(new DefaultAppPaths(dir));
            var settings = await store.LoadAsync(TestContext.Current.CancellationToken);
            Assert.Equal("Dark", settings.Theme);
            Assert.Equal("files", settings.LastSection);
            Assert.Equal("medium", settings.PhotoThumbnailSize);
            Assert.Equal("newest", settings.PhotoSortOrder);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
    [Fact]
    public void TokenSet_ExpiresWithinTwoMinuteBuffer()
    {
        var token = new TokenSet { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1) };
        Assert.True(token.IsExpired);

        token.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10);
        Assert.False(token.IsExpired);
    }
}
