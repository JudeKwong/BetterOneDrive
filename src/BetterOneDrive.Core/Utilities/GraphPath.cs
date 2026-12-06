using BetterOneDrive.Core.Models;

namespace BetterOneDrive.Core.Utilities;

public static class GraphPath
{
    public const string ItemSelect = "id,name,size,createdDateTime,lastModifiedDateTime,webUrl,eTag,cTag,folder,file,parentReference,remoteItem";

    public static string Root(ItemRef item)
    {
        return item.DriveId is null
            ? "/me/drive/root"
            : $"/drives/{Uri.EscapeDataString(item.DriveId)}/root";
    }

    public static string Item(ItemRef item)
    {
        if (item.ItemId is null)
        {
            return Root(item);
        }

        return item.DriveId is null
            ? $"/me/drive/items/{Uri.EscapeDataString(item.ItemId)}"
            : $"/drives/{Uri.EscapeDataString(item.DriveId)}/items/{Uri.EscapeDataString(item.ItemId)}";
    }

    public static string Children(ItemRef parent, int top = 200)
    {
        var path = parent.ItemId is null ? Root(parent) : Item(parent);
        return $"{path}/children?$select={ItemSelect}&$top={top}&$orderby=name";
    }

    public static string Content(ItemRef item) => $"{Item(item)}/content";

    public static string Upload(ItemRef parent, string fileName, bool conflictRename = true)
    {
        var path = parent.ItemId is null ? Root(parent) : Item(parent);
        var name = Uri.EscapeDataString(fileName);
        var conflict = conflictRename ? "?@microsoft.graph.conflictBehavior=rename" : string.Empty;
        return $"{path}:/{name}:/content{conflict}";
    }

    public static string UploadSession(ItemRef parent, string fileName)
    {
        var path = parent.ItemId is null ? Root(parent) : Item(parent);
        var name = Uri.EscapeDataString(fileName);
        return $"{path}:/{name}:/createUploadSession";
    }

    public static string Search(string query)
    {
        var escaped = query.Replace("'", "''", StringComparison.Ordinal);
        return $"/me/drive/root/search(q='{Uri.EscapeDataString(escaped)}')?$select={ItemSelect}&$top=100";
    }

    public static string Recent() => $"/me/drive/recent?$select={ItemSelect}&$top=100";

    public static string SharedWithMe() => $"/me/drive/sharedWithMe?$select={ItemSelect}&$top=100";

    public static string RecycleBin() => $"/me/drive/special/recycleBin/children?$select={ItemSelect}&$top=200";

    public static string CreateFolder(ItemRef parent)
    {
        var path = parent.ItemId is null ? Root(parent) : Item(parent);
        return $"{path}/children";
    }

    public static string CreateShareLink(ItemRef item) => $"{Item(item)}/createLink";

    public static string Restore(ItemRef item) => $"{Item(item)}/restore";
}