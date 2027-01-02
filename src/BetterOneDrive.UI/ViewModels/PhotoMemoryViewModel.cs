namespace BetterOneDrive.UI.ViewModels;

/// <summary>One card in the "回忆" view; Cover is the first photo of the memory.</summary>
public sealed class PhotoMemoryViewModel
{
    public PhotoMemoryViewModel(
        string id,
        string title,
        string subtitle,
        PhotoItemViewModel? cover,
        string? coverKey,
        IReadOnlyList<string> photoKeys)
    {
        Id = id;
        Title = title;
        Subtitle = subtitle;
        Cover = cover;
        CoverKey = coverKey;
        PhotoKeys = photoKeys;
    }

    public string Id { get; }

    public string Title { get; }

    public string Subtitle { get; }

    public PhotoItemViewModel? Cover { get; }

    public string? CoverKey { get; }

    public IReadOnlyList<string> PhotoKeys { get; }

    public bool HasCover => Cover is not null;

    public override string ToString() => Title;
}
