using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class GraphPathTests
{
    [Fact]
    public void RootAndChildren_UseMeDriveForPersonalItems()
    {
        Assert.Equal("/me/drive/root", GraphPath.Root(ItemRef.Root));
        Assert.StartsWith("/me/drive/root/children", GraphPath.Children(ItemRef.Root));
    }

    [Fact]
    public void Children_UseDriveIdForSharedItems()
    {
        var item = new ItemRef("drive-1", "item-1");

        Assert.Equal("/drives/drive-1/items/item-1/children?$select=id,name,size,createdDateTime,lastModifiedDateTime,webUrl,eTag,cTag,folder,file,parentReference,remoteItem&$top=200&$orderby=name", GraphPath.Children(item));
    }

    [Fact]
    public void Upload_EscapesFileNameAndAddsConflictBehavior()
    {
        var path = GraphPath.Upload(new ItemRef(null, "folder id"), "报告 2026#1.txt");

        Assert.Equal("/me/drive/items/folder%20id:/%E6%8A%A5%E5%91%8A%202026%231.txt:/content?@microsoft.graph.conflictBehavior=rename", path);
    }

    [Fact]
    public void Search_EscapesApostrophes()
    {
        var path = GraphPath.Search("O'Brien");

        Assert.Contains("O%27%27Brien", path);
    }

    [Fact]
    public void CreateFolder_UsesRootChildrenForPersonalDrive()
    {
        Assert.Equal("/me/drive/root/children", GraphPath.CreateFolder(ItemRef.Root));
    }

    [Fact]
    public void CreateFolder_UsesDriveItemsForSharedDrive()
    {
        Assert.Equal(
            "/drives/drive-1/items/item-1/children",
            GraphPath.CreateFolder(new ItemRef("drive-1", "item-1")));
    }

    [Fact]
    public void Restore_EscapesItemIdAndUsesRestoreEndpoint()
    {
        Assert.Equal("/me/drive/items/item%201/restore", GraphPath.Restore(new ItemRef(null, "item 1")));
    }

    [Fact]
    public void Restore_UsesDriveScopedItemForSharedDrive()
    {
        Assert.Equal(
            "/drives/drive-1/items/item-1/restore",
            GraphPath.Restore(new ItemRef("drive-1", "item-1")));
    }
}
