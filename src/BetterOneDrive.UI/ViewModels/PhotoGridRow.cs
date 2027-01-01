namespace BetterOneDrive.UI.ViewModels;

public sealed class PhotoGridRow
{
    public bool IsHeader { get; init; }

    public string HeaderText { get; init; } = string.Empty;

    public string HeaderCountText { get; init; } = string.Empty;

    public IReadOnlyList<PhotoItemViewModel> Items { get; init; } = [];
}
