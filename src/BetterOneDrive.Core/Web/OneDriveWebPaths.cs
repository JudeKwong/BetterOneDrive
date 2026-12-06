namespace BetterOneDrive.Core.Web;

/// <summary>
/// Builds paths for Microsoft's OneDrive web API (the same _api/v2.0 endpoints used by the
/// official page). Paths are relative to https://onedrive.live.com/_api/v2.0.
/// </summary>
public static class OneDriveWebPaths
{
    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        return string.Join(
            '/',
            path.Replace('\\', '/')
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public static string Combine(string? parentPath, string name)
    {
        var parent = Normalize(parentPath);
        var child = Normalize(name);
        if (string.IsNullOrEmpty(parent))
        {
            return child;
        }

        return string.IsNullOrEmpty(child) ? parent : parent + "/" + child;
    }

    public static string Parent(string? path)
    {
        var normalized = Normalize(path);
        var separator = normalized.LastIndexOf('/');
        return separator < 0 ? string.Empty : normalized[..separator];
    }

    public static string LeafName(string? path)
    {
        var normalized = Normalize(path);
        var separator = normalized.LastIndexOf('/');
        return separator < 0 ? normalized : normalized[(separator + 1)..];
    }

    public static string RootOrItemPath(string? path)
    {
        var normalized = Normalize(path);
        return string.IsNullOrEmpty(normalized)
            ? "/drive/root"
            : $"/drive/root:/{EscapePath(normalized)}:";
    }

    public static string Children(string? folderPath)
    {
        var normalized = Normalize(folderPath);
        return string.IsNullOrEmpty(normalized)
            ? "/drive/root/children"
            : $"/drive/root:/{EscapePath(normalized)}:/children";
    }

    public static string Content(string remoteFilePath)
    {
        var normalized = Normalize(remoteFilePath);
        return $"/drive/root:/{EscapePath(normalized)}:/content";
    }

    public static string UploadSession(string remoteFilePath)
    {
        var normalized = Normalize(remoteFilePath);
        return $"/drive/root:/{EscapePath(normalized)}:/createUploadSession";
    }

    public static string ParentReferencePath(string? folderPath)
    {
        var normalized = Normalize(folderPath);
        return string.IsNullOrEmpty(normalized)
            ? "/drive/root:"
            : $"/drive/root:/{EscapePath(normalized)}";
    }

    public static string Item(string itemId)
    {
        return $"/drive/items/{Uri.EscapeDataString(itemId)}";
    }

    public static string ItemChildren(string itemId)
    {
        return Item(itemId) + "/children";
    }

    public static string ItemContent(string itemId)
    {
        return Item(itemId) + "/content";
    }

    private static string EscapePath(string normalizedPath)
    {
        return string.Join(
            '/',
            normalizedPath.Split('/').Select(Uri.EscapeDataString));
    }
}