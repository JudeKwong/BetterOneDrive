using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class PhotoAlbumViewModel : ObservableObject
{
    private bool _isSelected;

    public PhotoAlbumViewModel(
        string id,
        string name,
        string countText,
        PhotoItemViewModel? cover,
        string? coverKey)
    {
        Id = id;
        Name = name;
        CountText = countText;
        Cover = cover;
        CoverKey = coverKey;
    }

    public string Id { get; }

    public string Name { get; }

    public string CountText { get; }

    public PhotoItemViewModel? Cover { get; }

    public string? CoverKey { get; }

    public bool HasCover => Cover is not null;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public override string ToString() => Name;
}
