using BetterOneDrive.Core.Models;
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
    public void TokenSet_ExpiresWithinTwoMinuteBuffer()
    {
        var token = new TokenSet { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(1) };
        Assert.True(token.IsExpired);

        token.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10);
        Assert.False(token.IsExpired);
    }
}