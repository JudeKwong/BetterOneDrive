using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class PhotoItemViewModel : ObservableObject
{
    private readonly IPhotoThumbnailService _thumbnails;
    private Bitmap? _thumbnail;
    private CancellationTokenSource? _loadCts;
    private int _loadVersion;
    private int _attachCount;
    private bool _isSelected;
    private bool _isFavorite;
    private bool _thumbnailFailed;
    private double _cellWidth = 152;

    public PhotoItemViewModel(PhotoItem item, IPhotoThumbnailService thumbnails)
    {
        Item = item;
        _thumbnails = thumbnails;
    }

    public PhotoItem Item { get; }

    public string Key => Item.Key;

    public string Name => Item.Name;

    public string TimeCaption => Item.TimeCaption;

    public string TimeText => Item.TimeText;

    public string TimeSourceLabel => Item.TimeSourceLabel;

    public string FullPathDisplay => Item.FullPathDisplay;

    public string FolderDisplayPath => Item.FolderDisplayPath;

    public string SizeText => Item.SizeText;

    public string DimensionsText => Item.DimensionsText;

    public string ExifText => Item.ExifText;

    public string MonthGroupKey => Item.MonthGroupKey;

    public bool IsVideo => Item.IsVideo;

    public string DurationText => Item.DurationText;

    public string MediaKindLabel => Item.MediaKindLabel;

    public string VideoBadgeText => string.IsNullOrEmpty(DurationText) ? "视频" : DurationText;

    public string ToolTipText => IsVideo
        ? Name + "\n视频" + (string.IsNullOrEmpty(DurationText) ? string.Empty : " · " + DurationText)
          + "\n" + TimeText + "（" + TimeSourceLabel + "）\n" + FullPathDisplay
        : Name + "\n" + TimeText + "（" + TimeSourceLabel + "）\n" + FullPathDisplay;

    public DateTimeOffset? EffectiveDateTime => Item.EffectiveDateTime;

    public Bitmap? Thumbnail
    {
        get => _thumbnail;
        private set => SetThumbnail(value);
    }

    public bool HasThumbnail => _thumbnail is not null;

    public bool ShowImagePlaceholder => !IsVideo && _thumbnail is null;

    public bool ShowVideoPlaceholder => IsVideo && _thumbnail is null;

    public bool ThumbnailFailed
    {
        get => _thumbnailFailed;
        private set => SetProperty(ref _thumbnailFailed, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public bool IsFavorite
    {
        get => _isFavorite;
        set => SetProperty(ref _isFavorite, value);
    }

    public double CellWidth
    {
        get => _cellWidth;
        set => SetProperty(ref _cellWidth, value);
    }

    /// <summary>
    /// Called when a virtualized cell enters the visual tree. Only attached cells hold a
    /// decoded bitmap; scrolling far away drops the bitmap and keeps memory bounded.
    /// </summary>
    public void AttachThumbnail()
    {
        _attachCount++;
        if (_attachCount == 1)
        {
            _ = LoadThumbnailAsync(force: false);
        }
    }

    public void DetachThumbnail()
    {
        if (_attachCount > 0)
        {
            _attachCount--;
        }

        if (_attachCount == 0)
        {
            ReleaseThumbnail();
        }
    }

    public void RefreshThumbnail()
    {
        if (_attachCount == 0)
        {
            return;
        }

        _ = LoadThumbnailAsync(force: true);
    }

    public void ReleaseAllThumbnails()
    {
        _attachCount = 0;
        ReleaseThumbnail();
    }

    public override string ToString() => Name;

    private async Task LoadThumbnailAsync(bool force)
    {
        var version = ++_loadVersion;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        if (force)
        {
            SetThumbnail(null);
        }

        ThumbnailFailed = false;
        try
        {
            var bitmap = await _thumbnails.LoadThumbnailAsync(Item, token);
            if (bitmap is null)
            {
                if (version == _loadVersion)
                {
                    ThumbnailFailed = true;
                }

                return;
            }

            if (token.IsCancellationRequested || version != _loadVersion || _attachCount == 0)
            {
                bitmap.Dispose();
                return;
            }

            SetThumbnail(bitmap);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (version == _loadVersion)
            {
                ThumbnailFailed = true;
            }

            AppLog.Info("Photo thumbnail load failed: " + ex.GetType().Name);
        }
    }

    private void ReleaseThumbnail()
    {
        _loadVersion++;
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;
        SetThumbnail(null);
        ThumbnailFailed = false;
    }

    private void SetThumbnail(Bitmap? value)
    {
        var previous = _thumbnail;
        if (ReferenceEquals(previous, value))
        {
            return;
        }

        _thumbnail = value;
        OnPropertyChanged(nameof(Thumbnail));
        OnPropertyChanged(nameof(HasThumbnail));
        OnPropertyChanged(nameof(ShowImagePlaceholder));
        OnPropertyChanged(nameof(ShowVideoPlaceholder));
        previous?.Dispose();
    }
}
