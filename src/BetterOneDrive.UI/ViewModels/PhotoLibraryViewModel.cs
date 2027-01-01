using System.Collections.ObjectModel;
using System.Globalization;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterOneDrive.UI.ViewModels;

/// <summary>
/// View model for the photo library page. It is local-index first: cached photos remain
/// browsable when offline, and scan failures are shown as errors rather than as an empty library.
/// </summary>
public sealed class PhotoLibraryViewModel : ObservableObject, IPhotoViewerHost, IPhotoSettingsService, IDisposable
{
    private const string GalleryView = "gallery";
    private const string FavoritesView = "favorites";
    private const string AlbumsView = "albums";
    private const double GridGap = 6;
    private const double DefaultViewportWidth = 900;

    private readonly PhotoLibraryStore _store;
    private readonly IPhotoThumbnailService _thumbnails;
    private readonly IPhotoViewerService _viewer;
    private readonly IUserDialogService _dialogs;
    private readonly PhotoLibraryScanner _scanner;

    private AppSettings _settings = new();
    private Func<Task> _saveSettings = () => Task.CompletedTask;
    private Dictionary<string, PhotoItemViewModel> _allByKey = new(StringComparer.Ordinal);
    private List<PhotoItemViewModel> _filtered = [];
    private HashSet<string> _favoriteKeys = new(StringComparer.Ordinal);
    private List<PhotoAlbum> _albums = [];
    private readonly HashSet<string> _selectedKeys = new(StringComparer.Ordinal);
    private string? _selectionAnchorKey;
    private string _driveId = string.Empty;
    private string _subView = GalleryView;
    private string _searchText = string.Empty;
    private string _thumbnailSize = "medium";
    private bool _sortNewestFirst = true;
    private bool _initialized;
    private bool _isScanning;
    private PhotoScanState _scanState = new();
    private int _activePhotoCount;
    private int _invalidPhotoCount;
    private string? _scanErrorOverride;
    private string _photoStatusText = string.Empty;
    private string _scanProgressText = string.Empty;
    private string? _selectedAlbumId;
    private int _lastColumns = 4;
    private double _lastCellWidth = 152;
    private double _lastViewportWidth;
    private bool _autoScanAttempted;
    private bool _disposed;
    private PhotoScanFailureKind? _initializationError;
    private int _progressScannedFolders;
    private int _progressFoundPhotos;
    private CancellationTokenSource? _scanCts;

    public PhotoLibraryViewModel(
        PhotoLibraryStore store,
        IOneDrivePhotoSource source,
        IPhotoThumbnailService thumbnails,
        IPhotoViewerService viewer,
        IUserDialogService dialogs)
    {
        _store = store;
        _thumbnails = thumbnails;
        _viewer = viewer;
        _dialogs = dialogs;
        _scanner = new PhotoLibraryScanner(store, source, maxConcurrency: 3);

        ScanCommand = new AsyncRelayCommand(ScanAsync);
        CancelScanCommand = new RelayCommand(CancelScan);
        SetSubViewCommand = new AsyncRelayCommand<string?>(SetSubViewAsync);
        SetThumbnailSizeCommand = new AsyncRelayCommand<string?>(SetThumbnailSizeAsync);
        SetSortOrderCommand = new AsyncRelayCommand<string?>(SetSortOrderAsync);
        OpenPhotoCommand = new AsyncRelayCommand<PhotoItemViewModel?>(OpenPhotoAsync);
        ClearSelectionCommand = new RelayCommand(ClearSelection);
        ClearSearchCommand = new RelayCommand(ClearSearch);
        ToggleFavoriteSelectedCommand = new AsyncRelayCommand(ToggleFavoriteSelectedAsync);
        AddSelectedToAlbumCommand = new AsyncRelayCommand(AddSelectedToAlbumAsync);
        RemoveSelectedFromAlbumCommand = new AsyncRelayCommand(RemoveSelectedFromAlbumAsync);
        CreateAlbumCommand = new AsyncRelayCommand(CreateAlbumAsync);
        RenameAlbumCommand = new AsyncRelayCommand(RenameAlbumAsync);
        DeleteAlbumCommand = new AsyncRelayCommand(DeleteAlbumAsync);
        SelectAlbumCommand = new RelayCommand<PhotoAlbumViewModel?>(SelectAlbum);
        CleanupInvalidCommand = new AsyncRelayCommand(CleanupInvalidFromUiAsync);
    }

    public event EventHandler<Exception>? AuthenticationRequired;

    public ObservableCollection<PhotoGridRow> Rows { get; } = [];

    public ObservableCollection<PhotoAlbumViewModel> AlbumCards { get; } = [];

    public AsyncRelayCommand ScanCommand { get; }

    public RelayCommand CancelScanCommand { get; }

    public AsyncRelayCommand<string?> SetSubViewCommand { get; }

    public AsyncRelayCommand<string?> SetThumbnailSizeCommand { get; }

    public AsyncRelayCommand<string?> SetSortOrderCommand { get; }

    public AsyncRelayCommand<PhotoItemViewModel?> OpenPhotoCommand { get; }

    public RelayCommand ClearSelectionCommand { get; }

    public RelayCommand ClearSearchCommand { get; }

    public AsyncRelayCommand ToggleFavoriteSelectedCommand { get; }

    public AsyncRelayCommand AddSelectedToAlbumCommand { get; }

    public AsyncRelayCommand RemoveSelectedFromAlbumCommand { get; }

    public AsyncRelayCommand CreateAlbumCommand { get; }

    public AsyncRelayCommand RenameAlbumCommand { get; }

    public AsyncRelayCommand DeleteAlbumCommand { get; }

    public RelayCommand<PhotoAlbumViewModel?> SelectAlbumCommand { get; }

    public AsyncRelayCommand CleanupInvalidCommand { get; }

    public string SearchText
    {
        get => _searchText;
        set
        {
            var normalized = value ?? string.Empty;
            if (SetProperty(ref _searchText, normalized))
            {
                ClearSelection();
                ApplyFilterAndRebuild();
            }
        }
    }

    public bool IsGalleryView => _subView == GalleryView;

    public bool IsFavoritesView => _subView == FavoritesView;

    public bool IsAlbumsView => _subView == AlbumsView;

    public bool IsSmallThumbnails => _thumbnailSize == "small";

    public bool IsMediumThumbnails => _thumbnailSize == "medium";

    public bool IsLargeThumbnails => _thumbnailSize == "large";

    public bool IsSortNewest => _sortNewestFirst;

    public bool IsSortOldest => !_sortNewestFirst;

    public string ThumbnailSizeLabel => _thumbnailSize switch
    {
        "small" => "小号",
        "large" => "大号",
        _ => "中号"
    };

    public string SortOrderLabel => _sortNewestFirst ? "最新优先" : "最早优先";

    public string ViewDescriptionText => $"{ThumbnailSizeLabel}缩略图 · {SortOrderLabel}";

    public bool IsSearchActive => !string.IsNullOrWhiteSpace(_searchText);

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (SetProperty(ref _isScanning, value))
            {
                NotifyUiState();
            }
        }
    }

    public bool HasScanError =>
        !_isScanning
        && (_scanErrorOverride is not null
            || _scanState.ErrorKind.HasValue
            || _scanState.Status == PhotoScanStatus.Failed);

    public string ScanErrorText =>
        _scanErrorOverride
        ?? _scanState.ErrorMessage
        ?? "扫描 OneDrive 照片时发生错误，请重试。";

    public string ScanProgressText
    {
        get => _scanProgressText;
        private set => SetProperty(ref _scanProgressText, value);
    }

    public string PhotoStatusText
    {
        get => _photoStatusText;
        private set => SetProperty(ref _photoStatusText, value);
    }

    public bool HasVisiblePhotos => _filtered.Count > 0;

    public bool ShowGrid => HasVisiblePhotos;

    public bool ShowScanningBanner => IsScanning;

    public bool ShowScanningEmpty => IsScanning && !HasVisiblePhotos;

    public bool ShowErrorBanner => HasScanError && HasVisiblePhotos;

    public bool ShowErrorEmpty => HasScanError && !IsScanning && !HasVisiblePhotos;

    public bool ShowNeverScanned =>
        !IsScanning
        && !HasScanError
        && _scanState.Status == PhotoScanStatus.Never
        && !HasVisiblePhotos
        && !IsAlbumsView;

    public bool ShowEmptyState =>
        !IsScanning && !HasScanError && !ShowNeverScanned && !HasVisiblePhotos;

    public bool CanCreateAlbumFromEmpty => ShowEmptyState && IsAlbumsView && AlbumCards.Count == 0;

    public bool CanClearSearchFromEmpty => ShowEmptyState && IsSearchActive;

    public bool CanRescanFromEmpty =>
        ShowEmptyState
        && IsGalleryView
        && !IsSearchActive
        && _activePhotoCount == 0
        && (_scanState.Status == PhotoScanStatus.Completed
            || _scanState.Status is PhotoScanStatus.Paused or PhotoScanStatus.Failed);

    public string ScanButtonText
    {
        get
        {
            if (_scanState.IsResumable)
            {
                return "继续扫描";
            }

            return _scanState.LastCompletedUtc is not null || _activePhotoCount > 0
                ? "重新扫描"
                : "扫描 OneDrive 照片";
        }
    }

    public string LastScanText
    {
        get
        {
            if (_scanState.LastCompletedUtc is { } completed)
            {
                return "上次扫描：" + completed.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture);
            }

            return _scanState.Status switch
            {
                PhotoScanStatus.Running or PhotoScanStatus.Paused => "扫描尚未完成，可从上次进度继续",
                PhotoScanStatus.Failed => "上次扫描失败",
                _ => "尚未扫描 OneDrive 照片"
            };
        }
    }

    public string EmptyTitle
    {
        get
        {
            if (IsSearchActive)
            {
                return "没有匹配的照片";
            }

            if (IsFavoritesView)
            {
                return "还没有收藏";
            }

            if (IsAlbumsView)
            {
                return AlbumCards.Count == 0 ? "还没有相簿" : "这个相簿还是空的";
            }

            if (_scanState.Status is PhotoScanStatus.Paused or PhotoScanStatus.Running)
            {
                return "扫描尚未完成";
            }

            return _activePhotoCount == 0 ? "没有找到照片" : "当前没有可显示的照片";
        }
    }

    public string EmptyDescription
    {
        get
        {
            if (IsSearchActive)
            {
                return "试试文件名或文件夹路径的其他关键字。";
            }

            if (IsFavoritesView)
            {
                return "在图库中选中照片后收藏，它们会出现在这里。收藏只保存在本机。";
            }

            if (IsAlbumsView)
            {
                return AlbumCards.Count == 0
                    ? "使用“新建相簿”整理照片；相簿只保存在本机，不会写入 OneDrive。"
                    : "在图库中选中照片，再点击“加入相簿”即可添加到这里。";
            }

            if (_scanState.Status is PhotoScanStatus.Paused or PhotoScanStatus.Running)
            {
                return "点击“继续扫描”从上次进度继续；已扫描到的照片会保留。";
            }

            return _activePhotoCount == 0
                ? "当前 OneDrive 账号的文件树中没有受支持的图片。视频、回收站和共享项不会被收录。"
                : "调整排序、搜索词或缩略图大小后再试。";
        }
    }

    public string PhotoCountText => _filtered.Count == _allByKey.Count
        ? $"{_filtered.Count:N0} 张照片"
        : $"{_filtered.Count:N0} / {_allByKey.Count:N0} 张照片";

    public string LibrarySummaryText => _activePhotoCount == 0
        ? "仅读取当前 OneDrive 账号的文件树"
        : $"共 {_activePhotoCount:N0} 张照片"
            + (_invalidPhotoCount > 0 ? $" · {_invalidPhotoCount:N0} 条失效记录" : string.Empty)
            + " · 索引与收藏仅保存在本机";

    public PhotoAlbumViewModel? SelectedAlbum => AlbumCards.FirstOrDefault(album => album.IsSelected);

    public bool HasAlbums => AlbumCards.Count > 0;

    public bool HasSelectedAlbum => SelectedAlbum is not null;

    public int SelectedCount => _selectedKeys.Count;

    public bool HasSelection => _selectedKeys.Count > 0;

    public string SelectionSummary => HasSelection ? $"已选 {SelectedCount:N0} 张" : "未选择照片";

    public string FavoriteSelectedButtonText
    {
        get
        {
            if (_selectedKeys.Count == 0)
            {
                return "收藏";
            }

            return _selectedKeys.All(_favoriteKeys.Contains) ? "取消收藏" : "收藏";
        }
    }

    public bool CanRemoveSelectedFromAlbum => IsAlbumsView && SelectedAlbum is not null && HasSelection;

    public async Task InitializeAsync(AppSettings settings, Func<Task> saveSettings)
    {
        _settings = settings;
        _saveSettings = saveSettings;
        _thumbnailSize = NormalizeThumbnailSize(settings.PhotoThumbnailSize);
        _sortNewestFirst = !string.Equals(settings.PhotoSortOrder, "oldest", StringComparison.OrdinalIgnoreCase);
        try
        {
            await _store.InitializeAsync();
            _initialized = true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _initializationError = PhotoScanFailure.Classify(ex);
            _scanErrorOverride = PhotoScanFailure.MessageFor(_initializationError.Value);
            AppLog.Info("Photo library initialization failed: " + ex.GetType().Name);
        }
    }

    public async Task SetDriveIdAsync(string? driveId)
    {
        if (string.IsNullOrWhiteSpace(driveId))
        {
            return;
        }

        var changed = !string.Equals(_driveId, driveId, StringComparison.Ordinal);
        _driveId = driveId;
        if (!changed)
        {
            return;
        }

        _autoScanAttempted = false;
        _scanErrorOverride = null;
        _selectedKeys.Clear();
        _selectionAnchorKey = null;
        if (_initialized && !_disposed)
        {
            try
            {
                await _store.SetLastDriveIdAsync(driveId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                AppLog.Info("Could not remember the photo drive id: " + ex.GetType().Name);
            }
        }
    }

    public async Task ActivateAsync(string? driveId = null)
    {
        if (_disposed)
        {
            return;
        }

        if (!_initialized)
        {
            await InitializeAsync(_settings, _saveSettings);
        }

        if (!string.IsNullOrWhiteSpace(driveId))
        {
            await SetDriveIdAsync(driveId);
        }

        if (string.IsNullOrWhiteSpace(_driveId))
        {
            _driveId = await _store.GetLastDriveIdAsync() ?? string.Empty;
        }

        if (_initializationError is not null)
        {
            NotifyUiState();
            return;
        }

        await ReloadFromStoreAsync();
        if (!_autoScanAttempted && !string.IsNullOrWhiteSpace(_driveId) && _scanState.Status == PhotoScanStatus.Never)
        {
            _autoScanAttempted = true;
            await ScanAsync();
        }
    }

    public async Task ScanAsync()
    {
        if (_disposed || _isScanning)
        {
            return;
        }

        if (!_initialized)
        {
            await InitializeAsync(_settings, _saveSettings);
        }

        if (_initializationError is not null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(_driveId))
        {
            _driveId = await _store.GetLastDriveIdAsync() ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(_driveId))
        {
            _scanErrorOverride = PhotoScanFailure.MessageFor(PhotoScanFailureKind.NotSignedIn);
            PhotoStatusText = _scanErrorOverride;
            NotifyUiState();
            return;
        }

        _scanErrorOverride = null;
        PhotoStatusText = "正在扫描 OneDrive 照片…";
        ScanProgressText = "正在扫描… 已扫描 0 个文件夹 / 找到 0 张照片";
        _progressScannedFolders = 0;
        _progressFoundPhotos = 0;
        IsScanning = true;
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        try
        {
            var progress = new Progress<PhotoScanProgress>(UpdateScanProgress);
            var result = await _scanner.ScanAsync(_driveId, forceNew: false, progress, cts.Token);
            if (result.Status == PhotoScanStatus.Paused)
            {
                PhotoStatusText = $"扫描已取消，已保留已扫描到的照片（{result.FoundPhotos:N0} 张）。";
            }
            else if (result.RootUnchanged)
            {
                PhotoStatusText = "扫描完成，没有变化。";
            }
            else
            {
                PhotoStatusText = $"扫描完成：已扫描 {result.ScannedFolders:N0} 个文件夹，找到 {result.FoundPhotos:N0} 张照片。";
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            PhotoStatusText = "扫描已取消，已保留已扫描到的照片。";
        }
        catch (PhotoScanException ex)
        {
            _scanErrorOverride = ex.Message;
            PhotoStatusText = ex.Message;
            if (ex.Kind == PhotoScanFailureKind.NotSignedIn)
            {
                AuthenticationRequired?.Invoke(this, ex);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            var failure = PhotoScanFailure.From(ex);
            _scanErrorOverride = failure.Message;
            PhotoStatusText = failure.Message;
            AppLog.Info("Photo scan failed: " + ex.GetType().Name);
        }
        finally
        {
            IsScanning = false;
            _scanCts = null;
            cts.Dispose();
            if (!_disposed)
            {
                await ReloadFromStoreAsync();
            }

            NotifyUiState();
        }
    }

    public void CancelScan()
    {
        if (_scanCts is null)
        {
            return;
        }

        PhotoStatusText = "正在取消扫描…";
        _scanCts.Cancel();
    }

    public async Task RefreshAfterExternalSettingsAsync()
    {
        _thumbnailSize = NormalizeThumbnailSize(_settings.PhotoThumbnailSize);
        _sortNewestFirst = !string.Equals(_settings.PhotoSortOrder, "oldest", StringComparison.OrdinalIgnoreCase);
        ApplyLayoutMetrics();
        ApplyFilterAndRebuild(preserveSelection: true);
        NotifyUiState();
        await Task.CompletedTask;
    }

    public void SetViewportWidth(double width)
    {
        if (width <= 0 || Math.Abs(width - _lastViewportWidth) < 0.5)
        {
            return;
        }

        _lastViewportWidth = width;
        ApplyLayoutMetrics();
        if (Rows.Count > 0 || _filtered.Count > 0)
        {
            RebuildRows();
        }
    }

    public async Task OpenPhotoAsync(PhotoItemViewModel? item)
    {
        if (item is null || _disposed)
        {
            return;
        }

        if (!_viewer.IsAvailable)
        {
            await _dialogs.ShowMessageAsync("照片查看器", "当前平台尚未实现照片查看器。");
            return;
        }

        var sequence = _filtered.Select(candidate => candidate.Item).ToList();
        var index = _filtered.FindIndex(candidate => candidate.Key == item.Key);
        if (index < 0)
        {
            sequence.Insert(0, item.Item);
            index = 0;
        }

        try
        {
            await _viewer.ShowAsync(item.Item, sequence, index, this);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            AppLog.Info("Photo viewer failed: " + ex.GetType().Name);
            await _dialogs.ShowMessageAsync("照片查看器", "无法打开照片查看器：" + ex.Message);
        }
        finally
        {
            ApplyFilterAndRebuild();
        }
    }

    public void OnPhotoCellPointerPressed(PhotoItemViewModel item, bool control, bool shift, bool isDoubleClick)
    {
        if (isDoubleClick)
        {
            _ = OpenPhotoAsync(item);
            return;
        }

        if (shift && _selectionAnchorKey is not null)
        {
            var start = _filtered.FindIndex(candidate => candidate.Key == _selectionAnchorKey);
            var end = _filtered.FindIndex(candidate => candidate.Key == item.Key);
            if (start >= 0 && end >= 0)
            {
                if (!control)
                {
                    ClearSelection(notify: false);
                }

                var from = Math.Min(start, end);
                var to = Math.Max(start, end);
                for (var index = from; index <= to; index++)
                {
                    _selectedKeys.Add(_filtered[index].Key);
                    _filtered[index].IsSelected = true;
                }

                NotifySelectionChanged();
                return;
            }
        }

        if (control)
        {
            if (_selectedKeys.Remove(item.Key))
            {
                item.IsSelected = false;
                if (_selectionAnchorKey == item.Key)
                {
                    _selectionAnchorKey = _selectedKeys.LastOrDefault();
                }
            }
            else
            {
                _selectedKeys.Add(item.Key);
                item.IsSelected = true;
                _selectionAnchorKey = item.Key;
            }
        }
        else
        {
            ClearSelection(notify: false);
            _selectedKeys.Add(item.Key);
            item.IsSelected = true;
            _selectionAnchorKey = item.Key;
        }

        NotifySelectionChanged();
    }

    public void ClearSelection()
    {
        ClearSelection(notify: true);
    }

    public async Task<PhotoSettingsInfo> GetSettingsInfoAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized)
        {
            return new PhotoSettingsInfo(null, null, "照片索引尚未初始化", 0, 0, 0, 0, false);
        }

        try
        {
            var stats = string.IsNullOrWhiteSpace(_driveId)
                ? new PhotoLibraryStatistics()
                : await _store.GetStatisticsAsync(_driveId, cancellationToken);
            var cache = await _thumbnails.GetCacheInfoAsync(cancellationToken);
            var state = stats.Scan;
            var status = state.Status switch
            {
                PhotoScanStatus.Running => "正在扫描",
                PhotoScanStatus.Paused => "上次扫描已暂停，可继续",
                PhotoScanStatus.Completed => "已完成",
                PhotoScanStatus.Failed => state.ErrorMessage ?? "扫描失败",
                _ => "尚未扫描"
            };
            return new PhotoSettingsInfo(
                state.LastCompletedUtc ?? stats.LastCompletedUtc,
                state.UpdatedUtc,
                status,
                stats.ActivePhotos,
                stats.InvalidPhotos,
                cache.TotalBytes,
                cache.FileCount,
                IsScanning);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PhotoSettingsInfo(null, null, "读取失败：" + ex.Message, 0, 0, 0, 0, IsScanning);
        }
    }

    public async Task<PhotoSettingsOperationResult> RescanAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized)
        {
            return new PhotoSettingsOperationResult(false, "照片索引尚未初始化。");
        }

        if (IsScanning)
        {
            return new PhotoSettingsOperationResult(false, "正在扫描 OneDrive 照片，请稍候。");
        }

        await ScanAsync();
        return HasScanError
            ? new PhotoSettingsOperationResult(false, ScanErrorText)
            : new PhotoSettingsOperationResult(true, "扫描完成，已刷新照片索引。");
    }

    public async Task<PhotoSettingsOperationResult> RebuildIndexAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized)
        {
            return new PhotoSettingsOperationResult(false, "照片索引尚未初始化。");
        }

        if (IsScanning)
        {
            return new PhotoSettingsOperationResult(false, "正在扫描 OneDrive 照片，请先取消扫描或稍候。");
        }

        if (string.IsNullOrWhiteSpace(_driveId))
        {
            return new PhotoSettingsOperationResult(false, "无法确定当前 OneDrive 账号，请重新登录后再试。");
        }

        try
        {
            await _store.ResetPhotoIndexAsync(_driveId, cancellationToken);
            await ReloadFromStoreAsync(cancellationToken);
            await ScanAsync();
            return HasScanError
                ? new PhotoSettingsOperationResult(false, ScanErrorText)
                : new PhotoSettingsOperationResult(true, "照片索引已重建；收藏与相簿已保留。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PhotoSettingsOperationResult(false, "重建索引失败：" + ex.Message);
        }
    }

    public async Task<PhotoSettingsOperationResult> CleanupInvalidAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized)
        {
            return new PhotoSettingsOperationResult(false, "照片索引尚未初始化。");
        }

        if (IsScanning)
        {
            return new PhotoSettingsOperationResult(false, "正在扫描 OneDrive 照片，请稍后再清理失效条目。");
        }

        try
        {
            var removed = string.IsNullOrWhiteSpace(_driveId)
                ? 0
                : await _store.CleanupInvalidPhotosAsync(_driveId, cancellationToken);
            await ReloadFromStoreAsync(cancellationToken);
            return new PhotoSettingsOperationResult(true, removed > 0 ? $"已清理 {removed:N0} 条失效照片记录。" : "没有需要清理的失效条目。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PhotoSettingsOperationResult(false, "清理失效条目失败：" + ex.Message);
        }
    }

    public async Task<PhotoSettingsOperationResult> ClearThumbnailCacheAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _thumbnails.ClearCacheAsync(cancellationToken);
            foreach (var photo in _allByKey.Values)
            {
                photo.RefreshThumbnail();
            }

            return new PhotoSettingsOperationResult(true, "照片缩略图缓存已清理；索引、收藏与相簿不受影响。");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PhotoSettingsOperationResult(false, "清理缩略图缓存失败：" + ex.Message);
        }
    }

    public bool IsFavorite(string photoKey) => _favoriteKeys.Contains(photoKey);

    public IReadOnlyList<PhotoAlbum> GetAlbums() => _albums;

    public async Task ToggleFavoriteAsync(PhotoItem photo)
    {
        _allByKey.TryGetValue(photo.Key, out var viewModel);
        var favorite = !_favoriteKeys.Contains(photo.Key);
        await _store.SetFavoriteAsync(photo, favorite);
        if (favorite)
        {
            _favoriteKeys.Add(photo.Key);
        }
        else
        {
            _favoriteKeys.Remove(photo.Key);
        }

        if (viewModel is not null)
        {
            viewModel.IsFavorite = favorite;
        }

        NotifySelectionChanged();
    }

    public async Task<PhotoAlbum?> CreateAlbumAsync(string name)
    {
        var album = await _store.CreateAlbumAsync(name);
        // Creating an album from the viewer must not silently change the album behind it.
        await RefreshAlbumsAsync(_selectedAlbumId ?? album.Id);
        return _albums.FirstOrDefault(item => item.Id == album.Id) ?? album;
    }

    public async Task<bool> AddToAlbumAsync(PhotoItem photo, string albumId)
    {
        await _store.AddToAlbumAsync(albumId, [photo.Key]);
        await RefreshAlbumsAsync(_selectedAlbumId);
        if (IsAlbumsView)
        {
            ApplyFilterAndRebuild(preserveSelection: true);
        }

        return true;
    }

    public void OpenInWeb(PhotoItem photo)
    {
        _dialogs.OpenUrl(string.IsNullOrWhiteSpace(photo.WebUrl) ? "https://onedrive.live.com/" : photo.WebUrl);
    }

    public Task CopyTextAsync(string text) => _dialogs.SetClipboardTextAsync(text);

    public async Task CleanupInvalidFromUiAsync()
    {
        var result = await CleanupInvalidAsync();
        if (!result.Success)
        {
            await _dialogs.ShowMessageAsync("清理失效照片", result.Message);
        }
        else
        {
            PhotoStatusText = result.Message;
            NotifyUiState();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _scanCts?.Cancel();
        _scanCts?.Dispose();
        _scanCts = null;
        foreach (var photo in _allByKey.Values)
        {
            photo.ReleaseAllThumbnails();
        }

        try
        {
            _viewer.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo viewer shutdown failed: " + ex.GetType().Name);
        }

        try
        {
            _thumbnails.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo thumbnail shutdown failed: " + ex.GetType().Name);
        }

        try
        {
            _store.Dispose();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo store shutdown failed: " + ex.GetType().Name);
        }
    }

    private async Task SetSubViewAsync(string? view)
    {
        var normalized = view is FavoritesView or AlbumsView ? view : GalleryView;
        if (_subView == normalized)
        {
            return;
        }

        _subView = normalized;
        ClearSelection();
        ApplyFilterAndRebuild();
        OnPropertyChanged(nameof(IsGalleryView));
        OnPropertyChanged(nameof(IsFavoritesView));
        OnPropertyChanged(nameof(IsAlbumsView));
        NotifyUiState();
        await Task.CompletedTask;
    }

    private async Task SetThumbnailSizeAsync(string? size)
    {
        var normalized = NormalizeThumbnailSize(size);
        if (_thumbnailSize == normalized)
        {
            return;
        }

        _thumbnailSize = normalized;
        _settings.PhotoThumbnailSize = normalized;
        ApplyLayoutMetrics();
        ApplyFilterAndRebuild(preserveSelection: true);
        NotifyUiState();
        await SaveSettingsSafeAsync();
    }

    private async Task SetSortOrderAsync(string? order)
    {
        var newest = !string.Equals(order, "oldest", StringComparison.OrdinalIgnoreCase);
        if (_sortNewestFirst == newest)
        {
            return;
        }

        _sortNewestFirst = newest;
        _settings.PhotoSortOrder = newest ? "newest" : "oldest";
        ApplyFilterAndRebuild(preserveSelection: true);
        NotifyUiState();
        await SaveSettingsSafeAsync();
    }

    private void ClearSearch()
    {
        SearchText = string.Empty;
    }

    private void ClearSelection(bool notify = true)
    {
        foreach (var key in _selectedKeys)
        {
            if (_allByKey.TryGetValue(key, out var viewModel))
            {
                viewModel.IsSelected = false;
            }
        }

        _selectedKeys.Clear();
        _selectionAnchorKey = null;
        if (notify)
        {
            NotifySelectionChanged();
        }
    }

    private void SelectAlbum(PhotoAlbumViewModel? album)
    {
        if (album is null || !IsAlbumsView)
        {
            return;
        }

        _selectedAlbumId = album.Id;
        foreach (var card in AlbumCards)
        {
            card.IsSelected = string.Equals(card.Id, album.Id, StringComparison.Ordinal);
        }

        ClearSelection();
        ApplyFilterAndRebuild();
        NotifyUiState();
    }

    private async Task ToggleFavoriteSelectedAsync()
    {
        var items = GetSelectedPhotos();
        if (items.Count == 0)
        {
            return;
        }

        var favorite = !items.All(item => _favoriteKeys.Contains(item.Key));
        await _store.SetFavoritesAsync(items, favorite);
        foreach (var item in items)
        {
            if (favorite)
            {
                _favoriteKeys.Add(item.Key);
            }
            else
            {
                _favoriteKeys.Remove(item.Key);
            }

            if (_allByKey.TryGetValue(item.Key, out var viewModel))
            {
                viewModel.IsFavorite = favorite;
            }
        }

        PhotoStatusText = favorite ? $"已收藏 {items.Count:N0} 张照片。" : $"已取消收藏 {items.Count:N0} 张照片。";
        if (IsFavoritesView)
        {
            ClearSelection();
            ApplyFilterAndRebuild();
        }
        else
        {
            NotifySelectionChanged();
        }

        NotifyUiState();
    }

    private async Task AddSelectedToAlbumAsync()
    {
        var items = GetSelectedPhotos();
        if (items.Count == 0)
        {
            return;
        }

        try
        {
            string? albumId;
            if (_albums.Count == 0)
            {
                var name = await _dialogs.PromptTextAsync(
                    "新建相簿",
                    "还没有相簿。先为选中的照片创建一个；相簿只保存在本机，不会上传到 OneDrive。",
                    placeholder: "相簿名称");
                if (name is null)
                {
                    return;
                }

                var created = await CreateAlbumCoreAsync(name);
                albumId = created.Id;
            }
            else
            {
                var picked = await _dialogs.PickPhotoAlbumAsync(_albums);
                if (picked is null)
                {
                    return;
                }

                if (picked.IsNew)
                {
                    var created = await CreateAlbumCoreAsync(picked.NewAlbumName!);
                    albumId = created.Id;
                }
                else
                {
                    albumId = picked.AlbumId;
                }
            }

            if (string.IsNullOrWhiteSpace(albumId))
            {
                return;
            }

            await _store.AddToAlbumAsync(albumId, items.Select(item => item.Key));
            await RefreshAlbumsAsync(_selectedAlbumId);
            PhotoStatusText = $"已将 {items.Count:N0} 张照片加入相簿。";
            if (IsAlbumsView)
            {
                ApplyFilterAndRebuild(preserveSelection: true);
            }

            NotifyUiState();
        }
        catch (PhotoAlbumException ex)
        {
            await _dialogs.ShowMessageAsync("加入相簿", ex.Message);
        }
    }

    private async Task RemoveSelectedFromAlbumAsync()
    {
        if (SelectedAlbum is not { } album || _selectedKeys.Count == 0)
        {
            return;
        }

        await _store.RemoveFromAlbumAsync(album.Id, _selectedKeys);
        ClearSelection();
        await RefreshAlbumsAsync(album.Id);
        ApplyFilterAndRebuild();
        PhotoStatusText = "已从相簿移出选中的照片；OneDrive 中的文件未改动。";
        NotifyUiState();
    }

    private async Task CreateAlbumAsync()
    {
        var name = await _dialogs.PromptTextAsync(
            "新建相簿",
            "请输入相簿名称。相簿只保存在本机索引中，不会写入 OneDrive。",
            placeholder: "相簿名称");
        if (name is null)
        {
            return;
        }

        try
        {
            var album = await CreateAlbumCoreAsync(name);
            _selectedAlbumId = album.Id;
            await RefreshAlbumsAsync(album.Id);
            if (IsAlbumsView)
            {
                ApplyFilterAndRebuild();
            }

            PhotoStatusText = $"已创建相簿“{album.Name}”。";
            NotifyUiState();
        }
        catch (PhotoAlbumException ex)
        {
            await _dialogs.ShowMessageAsync("新建相簿", ex.Message);
        }
    }

    private async Task RenameAlbumAsync()
    {
        if (SelectedAlbum is not { } album)
        {
            return;
        }

        var name = await _dialogs.PromptTextAsync(
            "重命名相簿",
            "请输入新的相簿名称。",
            album.Name,
            "相簿名称");
        if (name is null)
        {
            return;
        }

        try
        {
            var renamed = await _store.RenameAlbumAsync(album.Id, name);
            await RefreshAlbumsAsync(renamed.Id);
            PhotoStatusText = $"相簿已重命名为“{renamed.Name}”。";
            NotifyUiState();
        }
        catch (PhotoAlbumException ex)
        {
            await _dialogs.ShowMessageAsync("重命名相簿", ex.Message);
        }
    }

    private async Task DeleteAlbumAsync()
    {
        if (SelectedAlbum is not { } album)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "删除相簿",
            $"确定删除本机相簿“{album.Name}”吗？\n\n只会删除相簿本身，不会删除或修改 OneDrive 中的照片。",
            "删除相簿",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        await _store.DeleteAlbumAsync(album.Id);
        _selectedAlbumId = null;
        await RefreshAlbumsAsync();
        ApplyFilterAndRebuild();
        PhotoStatusText = "已删除本机相簿；OneDrive 中的照片未改动。";
        NotifyUiState();
    }

    private async Task<PhotoAlbum> CreateAlbumCoreAsync(string name)
    {
        var album = await _store.CreateAlbumAsync(name);
        await RefreshAlbumsAsync(album.Id);
        return _albums.FirstOrDefault(item => item.Id == album.Id) ?? album;
    }

    private List<PhotoItem> GetSelectedPhotos()
    {
        return _selectedKeys
            .Select(key => _allByKey.TryGetValue(key, out var viewModel) ? viewModel.Item : null)
            .Where(item => item is not null)
            .Select(item => item!)
            .ToList();
    }

    private async Task ReloadFromStoreAsync(CancellationToken cancellationToken = default)
    {
        if (!_initialized || string.IsNullOrWhiteSpace(_driveId))
        {
            return;
        }

        var stats = await _store.GetStatisticsAsync(_driveId, cancellationToken);
        var photos = await _store.GetActivePhotosAsync(_driveId, cancellationToken);
        var favorites = await _store.GetFavoriteKeysAsync(cancellationToken);
        var albums = await _store.GetAlbumsAsync(cancellationToken);
        _activePhotoCount = stats.ActivePhotos;
        _invalidPhotoCount = stats.InvalidPhotos;
        _scanState = stats.Scan;
        _favoriteKeys = new HashSet<string>(favorites, StringComparer.Ordinal);

        foreach (var old in _allByKey.Values)
        {
            old.ReleaseAllThumbnails();
        }

        var byKey = new Dictionary<string, PhotoItemViewModel>(photos.Count, StringComparer.Ordinal);
        foreach (var photo in photos)
        {
            var viewModel = new PhotoItemViewModel(photo, _thumbnails)
            {
                IsFavorite = _favoriteKeys.Contains(photo.Key),
                CellWidth = _lastCellWidth
            };
            byKey[photo.Key] = viewModel;
        }

        _allByKey = byKey;
        _selectedKeys.RemoveWhere(key => !byKey.ContainsKey(key));
        _selectionAnchorKey = null;
        _albums = FilterAlbumsForCurrentDrive(albums);
        RebuildAlbumCards();
        ApplyFilterAndRebuild(preserveSelection: true);
        NotifyUiState();
    }

    private async Task RefreshAlbumsAsync(string? selectId = null)
    {
        var albums = await _store.GetAlbumsAsync();
        _albums = FilterAlbumsForCurrentDrive(albums);
        if (!string.IsNullOrWhiteSpace(selectId))
        {
            _selectedAlbumId = selectId;
        }

        RebuildAlbumCards();
        NotifyUiState();
    }

    private List<PhotoAlbum> FilterAlbumsForCurrentDrive(IReadOnlyList<PhotoAlbum> albums)
    {
        var activeKeys = _allByKey.Keys.ToHashSet(StringComparer.Ordinal);
        var filtered = new List<PhotoAlbum>(albums.Count);
        foreach (var album in albums)
        {
            filtered.Add(new PhotoAlbum
            {
                Id = album.Id,
                Name = album.Name,
                CreatedUtc = album.CreatedUtc,
                UpdatedUtc = album.UpdatedUtc,
                PhotoKeys = album.PhotoKeys.Where(activeKeys.Contains).ToList(),
                InvalidPhotoCount = album.InvalidPhotoCount
            });
        }

        return filtered;
    }

    private void RebuildAlbumCards()
    {
        if (string.IsNullOrWhiteSpace(_selectedAlbumId) || _albums.All(album => album.Id != _selectedAlbumId))
        {
            _selectedAlbumId = _albums.FirstOrDefault()?.Id;
        }

        AlbumCards.Clear();
        foreach (var album in _albums)
        {
            PhotoItemViewModel? cover = null;
            if (album.CoverKey is not null)
            {
                _allByKey.TryGetValue(album.CoverKey, out cover);
            }

            AlbumCards.Add(new PhotoAlbumViewModel(
                album.Id,
                album.Name,
                $"{album.ActiveCount:N0} 张",
                cover,
                album.CoverKey)
            {
                IsSelected = string.Equals(album.Id, _selectedAlbumId, StringComparison.Ordinal)
            });
        }

        OnPropertyChanged(nameof(SelectedAlbum));
    }

    private void ApplyFilterAndRebuild(bool preserveSelection = false)
    {
        if (!preserveSelection)
        {
            ClearSelection(notify: false);
        }

        IEnumerable<PhotoItemViewModel> query = _allByKey.Values;
        if (IsFavoritesView)
        {
            query = query.Where(photo => _favoriteKeys.Contains(photo.Key));
        }
        else if (IsAlbumsView)
        {
            var album = _albums.FirstOrDefault(item => string.Equals(item.Id, _selectedAlbumId, StringComparison.Ordinal));
            var keys = album?.PhotoKeys.ToHashSet(StringComparer.Ordinal) ?? [];
            query = query.Where(photo => keys.Contains(photo.Key));
        }

        if (IsSearchActive)
        {
            var term = _searchText.Trim();
            query = query.Where(photo =>
                photo.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || photo.FolderDisplayPath.Contains(term, StringComparison.OrdinalIgnoreCase)
                || photo.Item.Path.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        query = _sortNewestFirst
            ? query.OrderByDescending(photo => photo.EffectiveDateTime ?? DateTimeOffset.MinValue)
                .ThenBy(photo => photo.Name, StringComparer.OrdinalIgnoreCase)
            : query.OrderBy(photo => photo.EffectiveDateTime ?? DateTimeOffset.MinValue)
                .ThenBy(photo => photo.Name, StringComparer.OrdinalIgnoreCase);
        _filtered = query.ToList();

        if (_lastViewportWidth <= 0)
        {
            ApplyLayoutMetrics(DefaultViewportWidth);
        }

        RebuildRows();
        NotifySelectionChanged();
        NotifyUiState();
    }

    private void RebuildRows()
    {
        Rows.Clear();
        var columns = Math.Max(1, _lastColumns);
        foreach (var group in _filtered.GroupBy(photo => photo.MonthGroupKey))
        {
            var items = group.ToList();
            Rows.Add(new PhotoGridRow
            {
                IsHeader = true,
                HeaderText = group.Key,
                HeaderCountText = $"{items.Count:N0} 张"
            });
            for (var index = 0; index < items.Count; index += columns)
            {
                Rows.Add(new PhotoGridRow
                {
                    Items = items.GetRange(index, Math.Min(columns, items.Count - index))
                });
            }
        }
    }

    private void ApplyLayoutMetrics(double? viewportWidth = null)
    {
        var width = viewportWidth ?? (_lastViewportWidth > 0 ? _lastViewportWidth : DefaultViewportWidth);
        var available = Math.Max(240, width - 44);
        var baseSize = _thumbnailSize switch
        {
            "small" => 112d,
            "large" => 208d,
            _ => 152d
        };
        var columns = Math.Max(1, (int)Math.Floor((available + GridGap) / (baseSize + GridGap)));
        var cellWidth = (available - GridGap * (columns - 1)) / columns;
        _lastColumns = columns;
        _lastCellWidth = Math.Clamp(cellWidth, baseSize * 0.82, baseSize * 1.35);
        foreach (var photo in _allByKey.Values)
        {
            photo.CellWidth = _lastCellWidth;
        }
    }

    private void UpdateScanProgress(PhotoScanProgress progress)
    {
        if (!IsScanning)
        {
            return;
        }

        _progressScannedFolders = Math.Max(_progressScannedFolders, progress.ScannedFolders);
        _progressFoundPhotos = Math.Max(_progressFoundPhotos, progress.FoundPhotos);
        ScanProgressText =
            $"正在扫描… 已扫描 {_progressScannedFolders:N0} 个文件夹 / 找到 {_progressFoundPhotos:N0} 张照片";
    }

    private async Task SaveSettingsSafeAsync()
    {
        try
        {
            await _saveSettings();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            AppLog.Info("Photo settings save failed: " + ex.GetType().Name);
        }
    }

    private static string NormalizeThumbnailSize(string? value)
    {
        return value?.ToLowerInvariant() switch
        {
            "small" => "small",
            "large" => "large",
            _ => "medium"
        };
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(FavoriteSelectedButtonText));
        OnPropertyChanged(nameof(CanRemoveSelectedFromAlbum));
    }

    private void NotifyUiState()
    {
        OnPropertyChanged(nameof(IsGalleryView));
        OnPropertyChanged(nameof(IsFavoritesView));
        OnPropertyChanged(nameof(IsAlbumsView));
        OnPropertyChanged(nameof(IsSmallThumbnails));
        OnPropertyChanged(nameof(IsMediumThumbnails));
        OnPropertyChanged(nameof(IsLargeThumbnails));
        OnPropertyChanged(nameof(IsSortNewest));
        OnPropertyChanged(nameof(IsSortOldest));
        OnPropertyChanged(nameof(ThumbnailSizeLabel));
        OnPropertyChanged(nameof(SortOrderLabel));
        OnPropertyChanged(nameof(ViewDescriptionText));
        OnPropertyChanged(nameof(IsSearchActive));
        OnPropertyChanged(nameof(HasScanError));
        OnPropertyChanged(nameof(ScanErrorText));
        OnPropertyChanged(nameof(HasVisiblePhotos));
        OnPropertyChanged(nameof(ShowGrid));
        OnPropertyChanged(nameof(ShowScanningBanner));
        OnPropertyChanged(nameof(ShowScanningEmpty));
        OnPropertyChanged(nameof(ShowErrorBanner));
        OnPropertyChanged(nameof(ShowErrorEmpty));
        OnPropertyChanged(nameof(ShowNeverScanned));
        OnPropertyChanged(nameof(ShowEmptyState));
        OnPropertyChanged(nameof(CanCreateAlbumFromEmpty));
        OnPropertyChanged(nameof(CanClearSearchFromEmpty));
        OnPropertyChanged(nameof(CanRescanFromEmpty));
        OnPropertyChanged(nameof(ScanButtonText));
        OnPropertyChanged(nameof(LastScanText));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyDescription));
        OnPropertyChanged(nameof(PhotoCountText));
        OnPropertyChanged(nameof(LibrarySummaryText));
        OnPropertyChanged(nameof(SelectedAlbum));
        OnPropertyChanged(nameof(HasAlbums));
        OnPropertyChanged(nameof(HasSelectedAlbum));
        OnPropertyChanged(nameof(CanRemoveSelectedFromAlbum));
        NotifySelectionChanged();
    }
}
