namespace BetterOneDrive.Core.Models;

/// <summary>
/// Identifies an item independently from the current user's default drive.
/// Personal OneDrive items usually only need ItemId; shared items also need DriveId.
/// </summary>
public readonly record struct ItemRef(string? DriveId, string? ItemId)
{
    public static readonly ItemRef Root = new(null, null);

    public bool IsRoot => string.IsNullOrWhiteSpace(ItemId);
}