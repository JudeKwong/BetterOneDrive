using System.Collections.Concurrent;
using System.Diagnostics;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Archives;
using BetterOneDrive.Core.Island;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Network;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterOneDrive.UI.ViewModels;

/// <summary>
/// Native OneDrive file manager. Microsoft Edge WebView2 is used only for the official sign-in
/// flow and for refreshing the web session token; the file list and every file operation are
/// native BetterOneDrive controls.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private const string FilesSection = "files";
    private const string PhotosSection = "photos";
    private const string RecentSection = "recent";
    private const string SharedSection = "shared";
    private const string TransferSection = "transfers";
    private const string StorageSection = "storage";
    private const string RecycleSection = "recycle";
    private const string FavoritesSection = "favorites";
    private const string SyncSection = "sync";
    private const string SearchSection = "search";
    private const string OfflineSection = "offline";

    private readonly SettingsStore _settingsStore;
    private readonly WebAuthService _auth;
    private readonly IOneDriveClient _client;
    private readonly IUserDialogService _dialogs;
    private readonly IFilePreviewService _preview;
    private readonly IPreviewCacheService _previewCache;
    private readonly FolderDownloadService _folderDownloader;
    private readonly StorageUsageService _storageUsage;
    private readonly FolderSyncService _folderSync;
    private readonly IslandTransferNotifier _island;

    private readonly List<DriveItemViewModel> _allItems = [];
    private AppSettings _settings = new();
    private bool _initialized;
    private bool _disposed;
    private bool _isInitializing = true;
    private bool _isSignedIn;
    private bool _isBusy;
    private bool _isPreviewing;
    private bool _isStorageScanning;
    private bool _storageLoaded;
    private long _storageUsed;
    private long _storageTotal;
    private long _storageRemaining;
    private long _storageFileCount;
    private string _storageStatus = "尚未分析";
    private bool _isDarkTheme = true;
    private string? _errorText;
    private string _statusText = "准备就绪";
    private string _searchText = string.Empty;
    private string _currentSectionKey = FilesSection;
    private string _currentSectionTitle = "我的文件";
    private string _currentFolderPath = string.Empty;
    private string _pathInput = string.Empty;
    private string _accountName = "OneDrive";
    private long _quotaUsed;
    private long _quotaTotal;
    private DriveItemViewModel? _selectedItem;
    private readonly ConcurrentDictionary<string, IReadOnlyList<DriveItem>> _folderCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<DriveItem>>>> _folderLoads = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentQueue<string> _folderCacheOrder = new();
    private readonly object _prefetchSync = new();
    private CancellationTokenSource? _prefetchCts;
    private readonly object _previewPrefetchSync = new();
    private CancellationTokenSource? _previewPrefetchCts;
    private int _folderCacheEpoch;
    private const int MaxFolderCacheEntries = 256;
    private readonly List<(string Id, string Name)> _clipboardItems = [];
    private readonly List<DriveItemViewModel> _selectedItems = [];
    private readonly Stack<string> _backHistory = [];
    private readonly Stack<string> _forwardHistory = [];
    private bool _clipboardCut;
    private bool _isDownloadTab = true;
    private IReadOnlyList<string> _pendingStartupUploads = [];
    private bool _isGridView;
    private bool _isSearchResults;
    private bool _isSyncRunning;
    private string _syncStatus = "尚未配置同步文件夹";
    private System.Threading.Timer? _syncTimer;

    public MainWindowViewModel(
        SettingsStore settingsStore,
        WebAuthService auth,
        IOneDriveClient client,
        IUserDialogService dialogs,
        IFilePreviewService preview,
        IPreviewCacheService previewCache,
        PhotoLibraryStore photoStore,
        IOneDrivePhotoSource photoSource,
        IPhotoThumbnailService photoThumbnails,
        IPhotoViewerService photoViewer,
        INetworkMonitor? networkMonitor = null,
        IIdleStateProvider? idleProvider = null,
        SyncHistoryStore? syncHistory = null,
        SyncBackupStore? syncBackups = null,
        ArchiveService? archiveService = null,
        ISyncStateSink? syncStateSink = null)
    {
        _settingsStore = settingsStore;
        _auth = auth;
        _client = client;
        _dialogs = dialogs;
        _preview = preview;
        _previewCache = previewCache;
        _folderDownloader = new FolderDownloadService(client);
        _storageUsage = new StorageUsageService(client);
        _folderSync = new FolderSyncService(client, syncHistory, syncBackups, syncStateSink);
        InitializeFeatureServices(client, networkMonitor, idleProvider, syncHistory, syncBackups, archiveService);
        _island = new IslandTransferNotifier(() => _settings);
        _island.DeliveryFailed = OnIslandDeliveryFailed;
        PhotoLibrary = new PhotoLibraryViewModel(photoStore, photoSource, photoThumbnails, photoViewer, dialogs);
        PhotoLibrary.AuthenticationRequired += OnPhotoAuthenticationRequired;

        Login = new LoginViewModel(auth);
        Login.SignedIn += OnLoginSignedIn;

        Items = [];
        SelectedItems = [];
        SyncFolders = [];
        RecentSearches = [];
        OfflineFiles = [];

        DownloadTransfers = [];
        UploadTransfers = [];
        StorageCategories = [];
        StoragePlans = [];
        Breadcrumbs = [];
        NavItems =
        [
            new NavItemViewModel(FilesSection, "我的文件", IconoirIcons.FolderOpen),
            new NavItemViewModel(PhotosSection, "照片", IconoirIcons.Eye),
            new NavItemViewModel(RecycleSection, "回收站", IconoirIcons.Trash),
            new NavItemViewModel(SyncSection, "同步空间", IconoirIcons.Swap),
            new NavItemViewModel(TransferSection, "传输任务", IconoirIcons.Time),
        ];
        LogoutCommand = new AsyncRelayCommand(LogoutAsync);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        UploadCommand = new AsyncRelayCommand(UploadAsync);
        NewFolderCommand = new AsyncRelayCommand(NewFolderAsync);
        NavigatePathCommand = new AsyncRelayCommand(NavigatePathAsync);
        GoUpCommand = new AsyncRelayCommand(GoUpAsync);
        PreviewItemCommand = new AsyncRelayCommand<DriveItemViewModel>(PreviewItemAsync);
        OpenSettingsCommand = new AsyncRelayCommand(OpenSettingsAsync);
        ManageStorageCommand = new RelayCommand(OpenStorageManagement);
        OpenStorageCommand = new RelayCommand(() => _ = SelectSectionAsync(StorageSection));
        CutSelectedCommand = new AsyncRelayCommand(CutSelectedAsync);
        CopySelectedCommand = new AsyncRelayCommand(CopySelectedAsync);
        PasteCommand = new AsyncRelayCommand(PasteAsync);
        MoveToFolderCommand = new AsyncRelayCommand(MoveToFolderAsync);
        SelectDownloadTabCommand = new RelayCommand(() => SetTransferTab(true));
        SelectUploadTabCommand = new RelayCommand(() => SetTransferTab(false));
        DownloadItemCommand = new AsyncRelayCommand<DriveItemViewModel>(DownloadItemAsync);
        RenameItemCommand = new AsyncRelayCommand<DriveItemViewModel>(RenameItemAsync);
        DeleteItemCommand = new AsyncRelayCommand<DriveItemViewModel>(DeleteItemAsync);
        OpenItemCommand = new AsyncRelayCommand<DriveItemViewModel>(OpenItemAsync);
        SelectSectionCommand = new AsyncRelayCommand<string?>(SelectSectionAsync);
        NavigateCommand = new AsyncRelayCommand<string?>(NavigateToAsync);
        OpenInWebCommand = new RelayCommand(OpenInWeb);
        ToggleThemeCommand = new RelayCommand(ToggleTheme);
        AboutCommand = new AsyncRelayCommand(ShowAboutAsync);
        DismissErrorCommand = new RelayCommand(() => ErrorText = null);
        ClearTransfersCommand = new RelayCommand(ClearTransfers);
        ClearDownloadTransfersCommand = new RelayCommand(ClearDownloadTransfers);
        ClearUploadTransfersCommand = new RelayCommand(ClearUploadTransfers);
        UploadFolderCommand = new AsyncRelayCommand(UploadFolderAsync);
        SearchGlobalCommand = new AsyncRelayCommand(SearchGlobalAsync);
        ClearSearchCommand = new RelayCommand(ClearSearch);
        ToggleViewCommand = new RelayCommand(ToggleView);
        ToggleFavoriteCommand = new AsyncRelayCommand(ToggleFavoriteAsync);
        ShowDetailsCommand = new AsyncRelayCommand(ShowDetailsAsync);
        ShowVersionsCommand = new AsyncRelayCommand(ShowVersionsAsync);
        ShowSharingCommand = new AsyncRelayCommand(ShowSharingAsync);
        TagItemCommand = new AsyncRelayCommand(TagItemAsync);
        OpenLocalCommand = new AsyncRelayCommand(OpenLocalAsync);
        GoBackCommand = new AsyncRelayCommand(GoBackAsync);
        GoForwardCommand = new AsyncRelayCommand(GoForwardAsync);
        GoToPathCommand = new AsyncRelayCommand(GoToPathAsync);
        BatchDownloadCommand = new AsyncRelayCommand(BatchDownloadAsync);
        BatchDeleteCommand = new AsyncRelayCommand(BatchDeleteAsync);
        BatchMoveCommand = new AsyncRelayCommand(BatchMoveAsync);
        BatchCutCommand = new AsyncRelayCommand(BatchCutAsync);
        BatchCopyCommand = new AsyncRelayCommand(BatchCopyAsync);
        RestoreRecycleItemCommand = new AsyncRelayCommand<DriveItemViewModel>(RestoreRecycleItemAsync);
        DeletePermanentlyCommand = new AsyncRelayCommand<DriveItemViewModel>(DeletePermanentlyAsync);
        EmptyRecycleBinCommand = new AsyncRelayCommand(EmptyRecycleBinAsync);
        PauseAllCommand = new RelayCommand(PauseAll);
        ResumeAllCommand = new RelayCommand(ResumeAll);
        RetryFailedCommand = new AsyncRelayCommand(RetryFailedAsync);
        ClearFinishedTransfersCommand = new RelayCommand(ClearFinishedTransfers);
        AddSyncFolderCommand = new AsyncRelayCommand(AddSyncFolderAsync);
        EditSyncFolderCommand = new AsyncRelayCommand<SyncFolderItemViewModel>(EditSyncFolderAsync);
        RemoveSyncFolderCommand = new AsyncRelayCommand<SyncFolderItemViewModel>(RemoveSyncFolderAsync);
        SyncNowCommand = new AsyncRelayCommand<SyncFolderItemViewModel>(SyncNowAsync);
        SyncAllCommand = new AsyncRelayCommand(SyncAllAsync);
        CopyPathCommand = new AsyncRelayCommand(CopyPathAsync);
        ComputeFolderSizeCommand = new AsyncRelayCommand<DriveItemViewModel>(ComputeFolderSizeAsync);
        FindDuplicatesCommand = new AsyncRelayCommand(FindDuplicatesAsync);
        NewTextFileCommand = new AsyncRelayCommand(NewTextFileAsync);
        PinSelectedCommand = new AsyncRelayCommand(PinSelectedAsync);
        UnpinOfflineCommand = new AsyncRelayCommand<OfflineFileItemViewModel>(UnpinOfflineAsync);
        SyncOfflineCommand = new AsyncRelayCommand<OfflineFileItemViewModel>(SyncOfflineAsync);
        OpenOfflineCommand = new RelayCommand<OfflineFileItemViewModel>(OpenOffline);
        RemoveMissingOfflineCommand = new RelayCommand(RemoveMissingOffline);
        ShowUserDetailsCommand = new AsyncRelayCommand(ShowUserDetailsAsync);
    }

    public LoginViewModel Login { get; }
    public PhotoLibraryViewModel PhotoLibrary { get; }
    public AsyncRelayCommand LogoutCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public AsyncRelayCommand UploadCommand { get; }
    public AsyncRelayCommand NewFolderCommand { get; }
    public AsyncRelayCommand NavigatePathCommand { get; }
    public AsyncRelayCommand GoUpCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> PreviewItemCommand { get; }
    public AsyncRelayCommand OpenSettingsCommand { get; }
    public RelayCommand ManageStorageCommand { get; }
    public RelayCommand OpenStorageCommand { get; }
    public AsyncRelayCommand CutSelectedCommand { get; }
    public AsyncRelayCommand CopySelectedCommand { get; }
    public AsyncRelayCommand PasteCommand { get; }
    public AsyncRelayCommand MoveToFolderCommand { get; }
    public RelayCommand SelectDownloadTabCommand { get; }
    public RelayCommand SelectUploadTabCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> DownloadItemCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> RenameItemCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> DeleteItemCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> OpenItemCommand { get; }
    public AsyncRelayCommand<string?> SelectSectionCommand { get; }
    public AsyncRelayCommand<string?> NavigateCommand { get; }
    public RelayCommand OpenInWebCommand { get; }
    public RelayCommand ToggleThemeCommand { get; }
    public AsyncRelayCommand AboutCommand { get; }
    public RelayCommand DismissErrorCommand { get; }
    public RelayCommand ClearTransfersCommand { get; }
    public RelayCommand ClearDownloadTransfersCommand { get; }
    public RelayCommand ClearUploadTransfersCommand { get; }

    public AsyncRelayCommand UploadFolderCommand { get; }
    public AsyncRelayCommand SearchGlobalCommand { get; }
    public RelayCommand ClearSearchCommand { get; }
    public RelayCommand ToggleViewCommand { get; }
    public AsyncRelayCommand ToggleFavoriteCommand { get; }
    public AsyncRelayCommand ShowDetailsCommand { get; }
    public AsyncRelayCommand ShowVersionsCommand { get; }
    public AsyncRelayCommand ShowSharingCommand { get; }
    public AsyncRelayCommand TagItemCommand { get; }
    public AsyncRelayCommand OpenLocalCommand { get; }
    public AsyncRelayCommand GoBackCommand { get; }
    public AsyncRelayCommand GoForwardCommand { get; }
    public AsyncRelayCommand GoToPathCommand { get; }
    public AsyncRelayCommand BatchDownloadCommand { get; }
    public AsyncRelayCommand BatchDeleteCommand { get; }
    public AsyncRelayCommand BatchMoveCommand { get; }
    public AsyncRelayCommand BatchCutCommand { get; }
    public AsyncRelayCommand BatchCopyCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> RestoreRecycleItemCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> DeletePermanentlyCommand { get; }
    public AsyncRelayCommand EmptyRecycleBinCommand { get; }
    public RelayCommand PauseAllCommand { get; }
    public RelayCommand ResumeAllCommand { get; }
    public AsyncRelayCommand RetryFailedCommand { get; }
    public RelayCommand ClearFinishedTransfersCommand { get; }
    public AsyncRelayCommand AddSyncFolderCommand { get; }
    public AsyncRelayCommand<SyncFolderItemViewModel> EditSyncFolderCommand { get; }
    public AsyncRelayCommand<SyncFolderItemViewModel> RemoveSyncFolderCommand { get; }
    public AsyncRelayCommand<SyncFolderItemViewModel> SyncNowCommand { get; }
    public AsyncRelayCommand SyncAllCommand { get; }
    public AsyncRelayCommand CopyPathCommand { get; }
    public AsyncRelayCommand<DriveItemViewModel> ComputeFolderSizeCommand { get; }
    public AsyncRelayCommand FindDuplicatesCommand { get; }
    public AsyncRelayCommand NewTextFileCommand { get; }
    public AsyncRelayCommand PinSelectedCommand { get; }
    public AsyncRelayCommand<OfflineFileItemViewModel> UnpinOfflineCommand { get; }
    public AsyncRelayCommand<OfflineFileItemViewModel> SyncOfflineCommand { get; }
    public RelayCommand<OfflineFileItemViewModel> OpenOfflineCommand { get; }
    public RelayCommand RemoveMissingOfflineCommand { get; }
    public AsyncRelayCommand ShowUserDetailsCommand { get; }
    public ObservableCollection<DriveItemViewModel> Items { get; }
    public ObservableCollection<DriveItemViewModel> SelectedItems { get; }
    public ObservableCollection<SyncFolderItemViewModel> SyncFolders { get; }
    public ObservableCollection<string> RecentSearches { get; }
    public ObservableCollection<OfflineFileItemViewModel> OfflineFiles { get; }
    public ObservableCollection<StorageCategoryItemViewModel> StorageCategories { get; }
    public ObservableCollection<StoragePlanItemViewModel> StoragePlans { get; }
    public ObservableCollection<TransferItemViewModel> DownloadTransfers { get; }
    public ObservableCollection<TransferItemViewModel> UploadTransfers { get; }
    public ObservableCollection<BreadcrumbItemViewModel> Breadcrumbs { get; }
    public ObservableCollection<NavItemViewModel> NavItems { get; }

    public string AppVersion { get; } = ReadAppVersion();

    public bool CloseToTray => _settings.CloseToTray;

    public bool IsInitializing
    {
        get => _isInitializing;
        private set => SetProperty(ref _isInitializing, value);
    }

    public bool IsSignedIn
    {
        get => _isSignedIn;
        private set
        {
            if (SetProperty(ref _isSignedIn, value))
            {
                OnPropertyChanged(nameof(IsSignedOut));
                OnPropertyChanged(nameof(IsGlobalSearchVisible));
            }
        }
    }

    public bool IsSignedOut => !IsSignedIn;

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsEmpty));
            }
        }
    }

    public bool IsDarkTheme
    {
        get => _isDarkTheme;
        private set => SetProperty(ref _isDarkTheme, value);
    }

    public string? ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetProperty(ref _errorText, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value))
            {
                ApplyFilter();
            }
        }
    }

    public string CurrentSectionTitle
    {
        get => _currentSectionTitle;
        private set => SetProperty(ref _currentSectionTitle, value);
    }

    public string CurrentFolderPath
    {
        get => _currentFolderPath;
        private set
        {
            if (SetProperty(ref _currentFolderPath, value))
            {
                PathInput = CurrentFolderPath;
                OnPropertyChanged(nameof(CanGoUp));
                OnPropertyChanged(nameof(CurrentLocationText));
            }
        }
    }

    public string PathInput
    {
        get => _pathInput;
        set => SetProperty(ref _pathInput, value);
    }
    public string CurrentLocationText =>
        _currentSectionKey == FilesSection
            ? string.IsNullOrWhiteSpace(CurrentFolderPath)
                ? "我的文件"
                : "我的文件\\" + CurrentFolderPath.Replace('/', '\\')
            : CurrentSectionTitle;

    public DriveItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (SetProperty(ref _selectedItem, value))
            {
                if (value is not null && !_selectedItems.Contains(value))
                {
                    _selectedItems.Clear();
                    _selectedItems.Add(value);
                }

                NotifySelectionChanged();
            }
        }
    }

    public bool HasSelection => _selectedItems.Count > 0 || SelectedItem is not null;
    public int SelectedCount => _selectedItems.Count > 0 ? _selectedItems.Count : SelectedItem is null ? 0 : 1;
    public bool HasMultipleSelection => _selectedItems.Count > 1;
    public bool IsSingleSelection => SelectedCount == 1;
    public bool HasSelectedFiles => GetSelectedTargets().Any(item => item.IsFile);
    public bool CanModifySelected => HasSelection && _currentSectionKey == FilesSection && !_isSearchResults;
    public bool IsFileSelected => SelectedItem is { IsFile: true } || GetSelectedTargets().Any(item => item.IsFile);
    public bool CanRestoreSelected => HasSelection && _currentSectionKey == RecycleSection;
    public bool IsFavoriteSelected => SelectedItem?.IsFavorite == true;
    public string FavoriteButtonText => IsFavoriteSelected ? "取消收藏" : "收藏";
    public string SelectionSummary => SelectedCount > 1 ? $"已选择 {SelectedCount} 项" : SelectedItem?.Name ?? "未选择项目";

    public string AccountName
    {
        get => _accountName;
        private set
        {
            if (SetProperty(ref _accountName, value))
            {
                OnPropertyChanged(nameof(AccountInitial));
            }
        }
    }

    public string AccountInitial =>
        string.IsNullOrWhiteSpace(AccountName)
            ? "O"
            : AccountName.Trim()[..1].ToUpperInvariant();

    public long QuotaUsed
    {
        get => _quotaUsed;
        private set
        {
            if (SetProperty(ref _quotaUsed, value))
            {
                OnPropertyChanged(nameof(QuotaText));
                OnPropertyChanged(nameof(QuotaPercent));
            }
        }
    }

    public long QuotaTotal
    {
        get => _quotaTotal;
        private set
        {
            if (SetProperty(ref _quotaTotal, value))
            {
                OnPropertyChanged(nameof(QuotaText));
                OnPropertyChanged(nameof(QuotaPercent));
                OnPropertyChanged(nameof(HasQuota));
            }
        }
    }

    public bool HasQuota => QuotaTotal > 0;

    public string QuotaText => HasQuota
        ? $"{FileSizeFormatter.Format(QuotaUsed)} / {FileSizeFormatter.Format(QuotaTotal)}"
        : "空间信息不可用";

    public double QuotaPercent => QuotaTotal > 0
        ? Math.Clamp(QuotaUsed * 100d / QuotaTotal, 0d, 100d)
        : 0d;

    public bool CanGoUp => _currentSectionKey == FilesSection && !string.IsNullOrWhiteSpace(CurrentFolderPath);

    public bool HasItems => Items.Count > 0;

    public bool IsEmpty => !IsBusy && Items.Count == 0;
    public bool IsFilesView => _currentSectionKey is FilesSection or RecycleSection or SearchSection;
    public bool IsPhotosView => _currentSectionKey == PhotosSection;
    public bool IsGlobalSearchVisible => IsSignedIn && !IsPhotosView;
    public bool IsMyFilesView => _currentSectionKey == FilesSection;
    public bool IsRecycleView => _currentSectionKey == RecycleSection;
    public bool IsSearchResults => _isSearchResults;
    public bool IsTransferView => _currentSectionKey == TransferSection;
    public bool IsStorageView => _currentSectionKey == StorageSection;
    public bool IsSyncView => _currentSectionKey == SyncSection;
    public bool HasOfflineFiles => OfflineFiles.Count > 0;
    public bool HasNoOfflineFiles => !HasOfflineFiles;

    public bool IsGridView
    {
        get => _isGridView;
        private set
        {
            if (SetProperty(ref _isGridView, value))
            {
                OnPropertyChanged(nameof(IsListView));
            }
        }
    }

    public bool IsListView => !IsGridView;

    public bool IsSyncRunning
    {
        get => _isSyncRunning;
        private set => SetProperty(ref _isSyncRunning, value);
    }

    public string SyncStatus
    {
        get => _syncStatus;
        private set => SetProperty(ref _syncStatus, value);
    }

    public bool CanGoBack => _backHistory.Count > 0;
    public bool CanGoForward => _forwardHistory.Count > 0;
    public bool HasSyncFolders => SyncFolders.Count > 0;
    public bool HasNoSyncFolders => !HasSyncFolders;

    public bool IsStorageScanning
    {
        get => _isStorageScanning;
        private set => SetProperty(ref _isStorageScanning, value);
    }

    public long StorageUsed
    {
        get => _storageUsed;
        private set
        {
            if (SetProperty(ref _storageUsed, value))
            {
                OnPropertyChanged(nameof(StorageUsedText));
                OnPropertyChanged(nameof(StoragePercent));
                OnPropertyChanged(nameof(StoragePercentText));
            }
        }
    }

    public long StorageTotal
    {
        get => _storageTotal;
        private set
        {
            if (SetProperty(ref _storageTotal, value))
            {
                OnPropertyChanged(nameof(StorageTotalText));
                OnPropertyChanged(nameof(StoragePercent));
                OnPropertyChanged(nameof(StoragePercentText));
            }
        }
    }

    public long StorageRemaining
    {
        get => _storageRemaining;
        private set
        {
            if (SetProperty(ref _storageRemaining, value))
            {
                OnPropertyChanged(nameof(StorageRemainingText));
            }
        }
    }

    public long StorageFileCount
    {
        get => _storageFileCount;
        private set
        {
            if (SetProperty(ref _storageFileCount, value))
            {
                OnPropertyChanged(nameof(StorageFileCountText));
            }
        }
    }

    public string StorageStatus
    {
        get => _storageStatus;
        private set => SetProperty(ref _storageStatus, value);
    }

    public string StorageUsedText => FileSizeFormatter.Format(StorageUsed);
    public string StorageTotalText => FileSizeFormatter.Format(StorageTotal);
    public string StorageRemainingText => FileSizeFormatter.Format(StorageRemaining);
    public string StorageFileCountText => $"{StorageFileCount:N0} 个文件";
    public double StoragePercent => StorageTotal > 0 ? Math.Clamp(StorageUsed * 100d / StorageTotal, 0d, 100d) : 0d;
    public string StoragePercentText => $"{StoragePercent:F1}%";
    public bool HasStorageCategories => StorageCategories.Count > 0;

    public bool HasTransfers => DownloadTransfers.Count + UploadTransfers.Count > 0;

    public bool HasNoTransfers => !HasTransfers;
    public bool HasFailedTransfers => DownloadTransfers.Concat(UploadTransfers).Any(item => item.IsFailed);
    public bool HasFinishedTransfers => DownloadTransfers.Concat(UploadTransfers).Any(item => !item.IsRunning && !item.IsFailed);
    public bool HasActiveTransfers => DownloadTransfers.Concat(UploadTransfers).Any(item => item.IsRunning);

    public bool IsDownloadTab => _isDownloadTab;
    public bool IsUploadTab => !_isDownloadTab;
    public string TotalSpeedText
    {
        get
        {
            var speed = (_isDownloadTab ? DownloadTransfers : UploadTransfers)
                .Where(item => item.IsRunning)
                .Sum(item => item.BytesPerSecond);
            return "总速度 " + FileSizeFormatter.Format((long)speed) + "/s";
        }
    }
    public bool HasDownloads => DownloadTransfers.Count > 0;

    public bool HasNoDownloads => !HasDownloads;

    public bool HasUploads => UploadTransfers.Count > 0;

    public bool HasNoUploads => !HasUploads;

    public string DownloadSummary => $"{DownloadTransfers.Count} 个任务";

    public string UploadSummary => $"{UploadTransfers.Count} 个任务";
public async Task InitializeAsync()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        try
        {
            _settings = await _settingsStore.LoadAsync();
            if (_settings.PreloadFolderCount < 24)
            {
                _settings.PreloadFolderCount = 64;
            }

            await PhotoLibrary.InitializeAsync(_settings, SaveSettingsAsync);
            IsDarkTheme = ResolveDarkTheme(_settings.Theme);
            IsGridView = string.Equals(_settings.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
            _client.BandwidthLimitKBps = Math.Max(0, _settings.BandwidthLimitKBps);
            LoadSyncFolders();
            LoadOfflineFiles();
            InitializeFeatureState();
            RecentSearches.Clear();
            foreach (var value in _settings.SearchHistory.Take(12))
            {
                RecentSearches.Add(value);
            }

            StartSyncTimer();
            ApplyTheme();
            UpdateNavigationSelection();

            if (!_auth.IsAvailable)
            {
                Login.SetUnavailable("当前系统无法使用 Microsoft 登录。");
                StatusText = "无法登录";
                return;
            }

            StatusText = "正在恢复 OneDrive 登录会话…";
            if (await _auth.TryRestoreAsync())
            {
                IsSignedIn = true;
                await LoadDriveAsync();
                // Reveal the shell as soon as the account is ready; restoring the last
                // section (storage analysis, sync folders) continues in place.
                IsInitializing = false;
                await SelectSectionAsync(
                    _settings.LastSection is TransferSection or StorageSection or RecycleSection or SyncSection or PhotosSection
                        ? _settings.LastSection
                        : FilesSection);
                await FlushStartupUploadsAsync();
            }
            else
            {
                StatusText = "请登录 Microsoft 账户";
                // Reveal the new login surface immediately; browser-account detection runs in
                // the background and updates the same panel when it finishes.
                IsInitializing = false;
                await Login.InitializeAsync();
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not initialize the native OneDrive file manager.", ex);
            await Login.ShowStartupErrorAsync(UserFacingError.From(ex));
            IsSignedIn = false;
            StatusText = "登录会话恢复失败";
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public void PrepareForShutdown()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _syncTimer?.Dispose();
        _syncTimer = null;
        _networkMonitor.Changed -= OnNetworkMonitorChanged;
        _networkGate.Dispose();
        _networkMonitor.Dispose();
        _island.Dispose();
        PhotoLibrary.Dispose();
        if (_preview is IDisposable disposablePreview)
        {
            disposablePreview.Dispose();
        }

        
        _previewCache.Dispose();
        _auth.Dispose();
    }

    public void QueueStartupUploads(IEnumerable<string> paths)
    {
        _pendingStartupUploads = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private async Task FlushStartupUploadsAsync()
    {
        if (_pendingStartupUploads.Count == 0 || !IsSignedIn)
        {
            return;
        }

        var paths = _pendingStartupUploads;
        _pendingStartupUploads = [];
        await SelectSectionAsync(FilesSection);
        await UploadPathsAsync(paths, CurrentFolderPath);
    }
    public async Task OpenItemAsync(DriveItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsFolder)
        {
            await NavigateToAsync(ResolveRemoteFolderPath(item));
            return;
        }

        await PreviewItemAsync(item);
    }

    public async Task UploadPathsAsync(IEnumerable<string> paths, string? targetFolderPath = null)
    {
        if (!IsSignedIn || _currentSectionKey != FilesSection)
        {
            return;
        }

        var candidates = paths
            .Where(path => !string.IsNullOrWhiteSpace(path) && (File.Exists(path) || Directory.Exists(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        var targetFolder = OneDriveWebPaths.Normalize(targetFolderPath ?? CurrentFolderPath);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<UploadEntry>();
        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                var folderName = Path.GetFileName(candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                var rootRemote = OneDriveWebPaths.Combine(targetFolder, folderName);
                directories.Add(rootRemote);
                CollectUploadDirectory(candidate, rootRemote, directories, entries);
            }
            else
            {
                entries.Add(new UploadEntry(
                    candidate,
                    OneDriveWebPaths.Combine(targetFolder, Path.GetFileName(candidate)),
                    Path.GetFileName(candidate)));
            }
        }

        IsBusy = true;
        try
        {
            foreach (var remoteDirectory in directories.OrderBy(path => path.Count(character => character == '/')))
            {
                await EnsureRemoteDirectoryAsync(remoteDirectory);
            }

            var gate = new SemaphoreSlim(Math.Clamp(_settings.ConcurrentTransferCount, 1, 8));
            var tasks = entries.Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    await UploadEntryAsync(entry);
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(tasks);
        }
        finally
        {
            IsBusy = false;
        }

        ClearFolderCache();
        await LoadSectionAsync();
    }

    private async Task UploadEntryAsync(UploadEntry entry)
    {
        var remotePath = await ResolveUploadConflictAsync(entry);
        if (remotePath is null)
        {
            return;
        }

        var transfer = new TransferItemViewModel(
            entry.Name,
            isUpload: true,
            source: entry.LocalPath,
            destination: remotePath)
        {
            IsRunning = true,
            Status = "准备上传"
        };
        transfer.SetRetryAction(() => ExecuteUploadTransferAsync(entry, transfer, remotePath));
        AddTransfer(transfer);
        await ExecuteUploadTransferAsync(entry, transfer, remotePath);
    }

    private async Task ExecuteUploadTransferAsync(
        UploadEntry entry,
        TransferItemViewModel transfer,
        string remotePath)
    {
        transfer.ResetForRetry();
        if (!await EnsureTransferNetworkAsync(transfer))
        {
            return;
        }

        var attempts = Math.Clamp(_settings.AutoRetryCount, 0, 5) + 1;
        Exception? lastError = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                await _client.UploadAsync(
                    entry.LocalPath,
                    remotePath,
                    new Progress<TransferProgress>(transfer.Report),
                    transfer.PauseController);
                transfer.Progress = 100;
                transfer.IsFailed = false;
                transfer.Status = "上传完成" + transfer.VerificationSuffix;
                StatusText = $"已上传 {entry.Name}";
                NotifyTransferCompleted(transfer, LocalSizeOf(entry.LocalPath));
                return;
            }
            catch (Exception ex) when (attempt < attempts - 1 && ex is not OperationCanceledException)
            {
                lastError = ex;
                transfer.Status = $"上传失败，正在重试 {attempt + 1}/{attempts - 1}";
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)));
            }
            catch (Exception ex)
            {
                lastError = ex;
                break;
            }
        }

        transfer.IsFailed = true;
        transfer.Status = "上传失败";
        RecordNotification("failure", "上传失败", entry.Name + (lastError is null ? string.Empty : " · " + lastError.Message));
        if (lastError is not null)
        {
            SetError(UserFacingError.From(lastError));
        }
    }

    private async Task<string?> ResolveUploadConflictAsync(UploadEntry entry)
    {
        var parent = OneDriveWebPaths.Parent(entry.RemotePath);
        var name = OneDriveWebPaths.LeafName(entry.RemotePath);
        var children = await _client.GetChildrenAsync(parent);
        var existing = children.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return entry.RemotePath;
        }

        var behavior = (_settings.ConflictBehavior ?? "ask").ToLowerInvariant();
        if (behavior == "ask")
        {
            var overwrite = await _dialogs.ConfirmAsync(
                "目标文件已存在",
                $"OneDrive 中已存在“{name}”。是否覆盖？",
                "覆盖");
            behavior = overwrite ? "overwrite" : "skip";
        }

        if (behavior == "skip")
        {
            StatusText = $"已跳过同名文件 {name}";
            return null;
        }

        if (behavior == "rename")
        {
            var extension = Path.GetExtension(name);
            var stem = Path.GetFileNameWithoutExtension(name);
            var index = 1;
            var uniqueName = name;
            var names = children.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            while (names.Contains(uniqueName))
            {
                uniqueName = $"{stem} ({index++}){extension}";
            }

            return OneDriveWebPaths.Combine(parent, uniqueName);
        }

        return entry.RemotePath;
    }

    private async Task EnsureRemoteDirectoryAsync(string remotePath)
    {
        var parent = OneDriveWebPaths.Parent(remotePath);
        var name = OneDriveWebPaths.LeafName(remotePath);
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            await _client.CreateFolderAsync(parent, name);
        }
        catch (Exception ex) when (ex is GraphException graph
                                   && graph.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            // Folder already exists.
        }
    }

    private static void CollectUploadDirectory(
        string localDirectory,
        string remoteDirectory,
        HashSet<string> directories,
        List<UploadEntry> entries)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var file in Directory.EnumerateFiles(localDirectory, "*", options))
        {
            var relative = Path.GetRelativePath(localDirectory, file).Replace('\\', '/');
            entries.Add(new UploadEntry(
                file,
                OneDriveWebPaths.Combine(remoteDirectory, relative),
                relative));
        }

        foreach (var directory in Directory.EnumerateDirectories(localDirectory, "*", options))
        {
            var relative = Path.GetRelativePath(localDirectory, directory).Replace('\\', '/');
            directories.Add(OneDriveWebPaths.Combine(remoteDirectory, relative));
        }
    }

    private sealed record UploadEntry(string LocalPath, string RemotePath, string Name);
    public async Task SelectSectionAsync(string? key)
    {
        var normalized = key is TransferSection or StorageSection or RecycleSection or SyncSection or PhotosSection
            ? key
            : FilesSection;
        if (!IsSignedIn)
        {
            return;
        }

        _currentSectionKey = normalized;
        _isSearchResults = false;
        CurrentFolderPath = string.Empty;
        CurrentSectionTitle = normalized switch
        {
            RecycleSection => "回收站",
            TransferSection => "传输任务",
            StorageSection => "存储空间",
            SyncSection => "同步空间",
            PhotosSection => "照片",
            _ => "我的文件"
        };
        SearchText = string.Empty;
        _selectedItems.Clear();
        SelectedItem = null;
        NotifyViewStateChanged();
        UpdateNavigationSelection();
        Breadcrumbs.Clear();
        BuildBreadcrumbs();
        _settings.LastSection = normalized;
        await SaveSettingsAsync();

        if (normalized == TransferSection)
        {
            StatusText = "传输任务";
            return;
        }

        if (normalized == StorageSection)
        {
            await LoadStorageAsync();
            return;
        }

        if (normalized == SyncSection)
        {
            StatusText = "同步空间";
            return;
        }

        if (normalized == PhotosSection)
        {
            StatusText = "照片";
            await PhotoLibrary.ActivateAsync();
            return;
        }

        if (normalized == RecycleSection)
        {
            await LoadRecycleBinAsync();
            return;
        }

        await LoadSectionAsync();
    }
    public async Task NavigateToAsync(string? path)
    {
        await NavigateToCoreAsync(path, recordHistory: true);
    }

    private async Task NavigateToCoreAsync(string? path, bool recordHistory)
    {
        if (!IsSignedIn)
        {
            return;
        }

        var normalizedPath = OneDriveWebPaths.Normalize(path);
        if (recordHistory
            && _currentSectionKey == FilesSection
            && !string.Equals(CurrentFolderPath, normalizedPath, StringComparison.OrdinalIgnoreCase))
        {
            _backHistory.Push(CurrentFolderPath);
            _forwardHistory.Clear();
        }

        _currentSectionKey = FilesSection;
        _isSearchResults = false;
        CurrentSectionTitle = "我的文件";
        CurrentFolderPath = normalizedPath;
        _selectedItems.Clear();
        SelectedItem = null;
        NotifyViewStateChanged();
        UpdateNavigationSelection();
        Breadcrumbs.Clear();
        BuildBreadcrumbs();
        _settings.LastSection = FilesSection;
        await SaveSettingsAsync();
        await LoadSectionAsync();
    }

    private async Task GoBackAsync()
    {
        if (_backHistory.Count == 0)
        {
            return;
        }

        _forwardHistory.Push(CurrentFolderPath);
        var path = _backHistory.Pop();
        await NavigateToCoreAsync(path, recordHistory: false);
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private async Task GoForwardAsync()
    {
        if (_forwardHistory.Count == 0)
        {
            return;
        }

        _backHistory.Push(CurrentFolderPath);
        var path = _forwardHistory.Pop();
        await NavigateToCoreAsync(path, recordHistory: false);
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
    }

    private async Task NavigatePathAsync()
    {
        var path = OneDriveWebPaths.Normalize(PathInput);
        PathInput = path;
        await NavigateToAsync(path);
    }
    private async Task GoToPathAsync()
    {
        var path = await _dialogs.PromptTextAsync(
            "前往路径",
            "输入“我的文件”中的相对路径，例如：文档/工作/2026。",
            CurrentFolderPath,
            "路径");
        if (path is not null)
        {
            await NavigateToAsync(path);
        }
    }
    private async void OnLoginSignedIn(object? sender, EventArgs e)
    {
        try
        {
            ResetAccountScopedUi();
            IsSignedIn = true;
            StatusText = "已登录，正在加载 OneDrive…";
            await LoadDriveAsync();
            await _auth.UpdateActiveAccountAsync(AccountName);
            RebuildAccounts();
            await SelectSectionAsync(FilesSection);
            await FlushStartupUploadsAsync();
            StatusText = "准备就绪";
        }
        catch (Exception ex)
        {
            AppLog.Error("Login succeeded but the drive could not be loaded.", ex);
            SetError(UserFacingError.From(ex));
            StatusText = "已登录，但加载文件失败";
        }
    }

    private async void OnPhotoAuthenticationRequired(object? sender, Exception exception)
    {
        if (!IsSignedIn)
        {
            return;
        }

        IsSignedIn = false;
        StatusText = "OneDrive 登录已失效";
        await Login.ShowSessionExpiredAsync(UserFacingError.From(exception));
    }

    private async Task LogoutAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "退出登录",
            "将清除本机保存的 OneDrive 网页登录会话。云端文件不会被删除。",
            "退出登录",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        string? cleanupError = null;
        try
        {
            PhotoLibrary.CancelScan();
            try
            {
                await _auth.SignOutAsync();
            }
            catch (Exception ex)
            {
                // The encrypted token is already cleared before the provider runs. Never keep
                // the shell signed in just because the browser profile cleanup failed.
                AppLog.Info("Sign-out cleanup failed: " + ex.Message);
                cleanupError = "本机登录已清除，但浏览器配置清理未完成。";
            }

            IsSignedIn = false;
            ResetAccountScopedUi();
            AccountName = "OneDrive";
            QuotaUsed = 0;
            QuotaTotal = 0;
            RebuildAccounts();
            if (_auth.IsSignedIn)
            {
                // 其他已保存账号成为当前账号：保持登录状态并直接切换过去。
                StatusText = "已退出原账号，正在切换到下一个账号…";
                IsSignedIn = true;
                await LoadDriveAsync();
                await _auth.UpdateActiveAccountAsync(AccountName);
                RebuildAccounts();
                await SelectSectionAsync(FilesSection);
                StatusText = $"已退出原账号并切换到 {AccountName}";
            }
            else
            {
                StatusText = "已退出登录";
                OnPropertyChanged(nameof(IsEmpty));
                OnPropertyChanged(nameof(HasItems));
                await Login.InitializeAsync(forceRefresh: true);
            }

            if (cleanupError is not null)
            {
                SetError(cleanupError);
            }
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshAsync()
    {
        if (!IsSignedIn || _currentSectionKey is TransferSection or SyncSection)
        {
            return;
        }

        if (_currentSectionKey == PhotosSection)
        {
            await PhotoLibrary.ScanAsync();
            return;
        }

        if (_currentSectionKey == StorageSection)
        {
            await LoadStorageAsync();
            return;
        }

        if (_currentSectionKey == RecycleSection)
        {
            await LoadRecycleBinAsync();
            return;
        }

        ClearFolderCache();
        await LoadSectionAsync();
    }
    private async Task UploadAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        if (_currentSectionKey != FilesSection)
        {
            await _dialogs.ShowMessageAsync("上传文件", "请回到“我的文件”后再上传。");
            return;
        }

        var target = await _dialogs.PickCloudFolderAsync(_client, CurrentFolderPath);
        if (target is null)
        {
            return;
        }

        var files = await _dialogs.PickUploadFilesAsync();
        await UploadPathsAsync(files, target.Path);
    }

    private async Task UploadFolderAsync()
    {
        if (!IsSignedIn || _currentSectionKey != FilesSection)
        {
            await _dialogs.ShowMessageAsync("上传文件夹", "请回到“我的文件”后再上传。");
            return;
        }

        var target = await _dialogs.PickCloudFolderAsync(_client, CurrentFolderPath);
        if (target is null)
        {
            return;
        }

        var folder = await _dialogs.PickUploadFolderAsync();
        if (folder is not null)
        {
            await UploadPathsAsync([folder], target.Path);
        }
    }

    private async Task NewFolderAsync()
    {
        if (!IsSignedIn || _currentSectionKey != FilesSection)
        {
            return;
        }

        var name = await _dialogs.PromptTextAsync(
            "新建文件夹",
            "请输入文件夹名称。",
            placeholder: "文件夹名称");
        if (!TryValidateName(name, out var error))
        {
            if (error is not null)
            {
                await _dialogs.ShowMessageAsync("文件夹名称无效", error);
            }

            return;
        }

        IsBusy = true;
        try
        {
            ClearFolderCache();
            await _client.CreateFolderAsync(CurrentFolderPath, name!.Trim());
            StatusText = $"已创建文件夹 {name.Trim()}";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task GoUpAsync()
    {
        if (!CanGoUp)
        {
            return;
        }

        await NavigateToAsync(OneDriveWebPaths.Parent(CurrentFolderPath));
    }

    private async Task LoadStorageAsync(bool forceRefresh = false)
    {
        if (!IsSignedIn || IsStorageScanning || (_storageLoaded && !forceRefresh))
        {
            return;
        }

        IsStorageScanning = true;
        StorageCategories.Clear();
        StoragePlans.Clear();
        OnPropertyChanged(nameof(HasStorageCategories));
        try
        {
            StorageStatus = "正在读取账户配额…";
            var quota = await _client.GetStorageQuotaAsync();
            StorageUsed = quota.Used;
            StorageTotal = quota.Total;
            StorageRemaining = quota.Remaining;
            StorageFileCount = quota.FileCount ?? 0;

            StorageStatus = "正在分析文件类型…";
            var scan = await _storageUsage.ScanAsync(new Progress<int>(count =>
                StorageStatus = $"正在分析文件类型… 已扫描 {count:N0} 个文件"));

            var denominator = Math.Max(quota.Used, scan.TotalBytes);
            foreach (var category in scan.Categories)
            {
                StorageCategories.Add(new StorageCategoryItemViewModel(
                    category.Key,
                    category.Label,
                    category.Bytes,
                    denominator > 0 ? category.Bytes * 100d / denominator : 0d));
            }

            var systemBytes = Math.Max(0, quota.Used - scan.TotalBytes);
            if (systemBytes > 0)
            {
                StorageCategories.Add(new StorageCategoryItemViewModel(
                    "system",
                    "系统 / 其他占用",
                    systemBytes,
                    denominator > 0 ? systemBytes * 100d / denominator : 0d));
            }

            StorageFileCount = scan.FileCount;
            StoragePlans.Add(new StoragePlanItemViewModel("账户总配额", quota.Total, "OneDrive 账户总容量"));
            var parsedPlans = ParseStoragePlans(quota.StoragePlans);
            if (parsedPlans.Count > 0)
            {
                foreach (var plan in parsedPlans)
                {
                    StoragePlans.Add(new StoragePlanItemViewModel(plan.Label, plan.Bytes, plan.Detail));
                }
            }
            else
            {
                StoragePlans.Add(new StoragePlanItemViewModel(
                    "Microsoft 365 订阅 / 额外空间包",
                    null,
                    "当前 OneDrive 网页接口未返回逐项拆分；可点击“在 OneDrive 中管理存储”查看。"));
            }

            OnPropertyChanged(nameof(HasStorageCategories));
            _storageLoaded = true;
            StorageStatus = $"分析完成 · {scan.FileCount:N0} 个文件";
        }
        catch (AuthenticationRequiredException ex)
        {
            IsSignedIn = false;
            await Login.ShowSessionExpiredAsync(UserFacingError.From(ex));
            StorageStatus = "登录已失效";
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not load storage details.", ex);
            StorageStatus = UserFacingError.From(ex);
        }
        finally
        {
            IsStorageScanning = false;
        }
    }

    private void OpenStorageManagement()
    {
        _dialogs.OpenUrl("https://onedrive.live.com/?id=root");
    }

    private static IReadOnlyList<StoragePlanUsage> ParseStoragePlans(JsonElement storagePlans)
    {
        var result = new List<StoragePlanUsage>();
        if (storagePlans.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var arrayName in new[] { "plans", "items", "subscriptions", "storagePlans" })
        {
            if (!storagePlans.TryGetProperty(arrayName, out var array)
                || array.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var plan in array.EnumerateArray())
            {
                if (plan.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var label = GetString(plan, "name")
                            ?? GetString(plan, "displayName")
                            ?? GetString(plan, "label")
                            ?? GetString(plan, "type")
                            ?? "空间计划";
                var bytes = GetLong(plan, "total")
                            ?? GetLong(plan, "quota")
                            ?? GetLong(plan, "size")
                            ?? GetLong(plan, "bytes");
                var detail = GetString(plan, "description")
                             ?? GetString(plan, "state")
                             ?? GetString(plan, "status")
                             ?? "空间计划";
                result.Add(new StoragePlanUsage(label, bytes, detail));
            }
        }

        return result;
    }

    private static string? GetString(JsonElement element, string name)
    {
        return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static long? GetLong(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
        {
            return number;
        }

        return value.ValueKind == JsonValueKind.String
               && long.TryParse(value.GetString(), out number)
            ? number
            : null;
    }
    private async Task CutSelectedAsync()
    {
        await SetClipboardAsync(cut: true);
    }

    private async Task CopySelectedAsync()
    {
        await SetClipboardAsync(cut: false);
    }

    private async Task BatchCutAsync()
    {
        await SetClipboardAsync(cut: true);
    }

    private async Task BatchCopyAsync()
    {
        await SetClipboardAsync(cut: false);
    }

    private async Task SetClipboardAsync(bool cut)
    {
        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            return;
        }

        _clipboardItems.Clear();
        _clipboardItems.AddRange(targets.Select(item => (item.Id, item.Name)));
        _clipboardCut = cut;
        StatusText = cut
            ? $"已剪切 {targets.Count} 项"
            : $"已复制 {targets.Count} 项";
        await Task.CompletedTask;
    }

    private async Task PasteAsync()
    {
        if (_clipboardItems.Count == 0 || !IsSignedIn)
        {
            return;
        }

        var targetPath = SelectedItem is { IsFolder: true }
            ? OneDriveWebPaths.Combine(CurrentFolderPath, SelectedItem.Name)
            : CurrentFolderPath;
        IsBusy = true;
        try
        {
            ClearFolderCache();
            foreach (var item in _clipboardItems)
            {
                if (_clipboardCut)
                {
                    await _client.MoveAsync(item.Id, targetPath);
                }
                else
                {
                    await _client.CopyAsync(item.Id, targetPath);
                }
            }

            if (_clipboardCut)
            {
                _clipboardItems.Clear();
            }

            StatusText = "粘贴完成";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task MoveToFolderAsync()
    {
        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            return;
        }

        var target = await _dialogs.PickCloudFolderAsync(_client, CurrentFolderPath);
        if (target is null)
        {
            return;
        }

        await MoveItemsToFolderAsync(targets, target.Path);
    }

    private async Task BatchMoveAsync()
    {
        await MoveToFolderAsync();
    }

    public async Task MoveItemToFolderAsync(string itemId, string targetPath)
    {
        var target = _allItems.Where(item => string.Equals(item.Id, itemId, StringComparison.Ordinal)).ToList();
        if (target.Count == 0)
        {
            return;
        }

        await MoveItemsToFolderAsync(target, targetPath);
    }

    public async Task MoveItemsToFolderAsync(IReadOnlyList<DriveItemViewModel> targets, string targetPath)
    {
        if (!IsSignedIn)
        {
            return;
        }

        IsBusy = true;
        try
        {
            ClearFolderCache();
            foreach (var item in targets)
            {
                await _client.MoveAsync(item.Id, targetPath);
            }

            StatusText = targets.Count == 1 ? "移动完成" : $"已移动 {targets.Count} 项";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }
    private async Task OpenSettingsAsync()
    {
        await _dialogs.ShowSettingsAsync(_previewCache, _settings, AppVersion, ApplySettingsAsync, PhotoLibrary);
    }

    private async Task ApplySettingsAsync()
    {
        IsDarkTheme = ResolveDarkTheme(_settings.Theme);
        IsGridView = string.Equals(_settings.ViewMode, "grid", StringComparison.OrdinalIgnoreCase);
        ApplyTheme();
        _client.BandwidthLimitKBps = Math.Max(0, _settings.BandwidthLimitKBps);
        OnPropertyChanged(nameof(CloseToTray));
        NotifySettingsApplied();
        ClearFolderCache();
        await SaveSettingsAsync();
        await PhotoLibrary.RefreshAfterExternalSettingsAsync();
        StatusText = "设置已自动保存并生效";
    }
    private async Task PreviewItemAsync(DriveItemViewModel? item)
    {
        if (item is null || item.IsFolder || _isPreviewing)
        {
            return;
        }

        if (!_preview.IsAvailable)
        {
            await _dialogs.ShowMessageAsync("文件预览", "当前平台尚未实现文件预览。");
            return;
        }

        _isPreviewing = true;
        try
        {
            StatusText = $"正在打开预览 {item.Name}…";
            var sequence = _allItems
                .Where(candidate => candidate.IsFile)
                .Select(candidate => new FilePreviewRequest(
                    candidate.Id,
                    candidate.Name,
                    candidate.Effective.Size,
                    candidate.Effective.MimeType,
                    candidate.WebUrl))
                .ToList();
            var index = sequence.FindIndex(candidate => candidate.ItemId == item.Id);
            await _preview.ShowAsync(
                new FilePreviewRequest(
                    item.Id,
                    item.Name,
                    item.Effective.Size,
                    item.Effective.MimeType,
                    item.WebUrl),
                sequence,
                index < 0 ? 0 : index);
            StatusText = "预览已关闭";
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            _isPreviewing = false;
        }
    }
    private async Task DownloadFolderAsync(DriveItemViewModel item)
    {
        if (_currentSectionKey != FilesSection)
        {
            await _dialogs.ShowMessageAsync("下载文件夹", "文件夹下载请在“我的文件”中使用。");
            return;
        }

        var parent = await _dialogs.PickDownloadFolderAsync(item.Name);
        if (string.IsNullOrWhiteSpace(parent))
        {
            return;
        }

        await DownloadFolderToAsync(item, parent);
    }

    private async Task DownloadFolderToAsync(DriveItemViewModel item, string parent)
    {
        var destination = Path.Combine(parent, SafeLocalName(item.Name));
        var remoteFolderPath = ResolveRemoteFolderPath(item);
        var transfer = new TransferItemViewModel(
            item.Name,
            isUpload: false,
            isFolder: true,
            source: item.ParentDisplayPath,
            destination: destination)
        {
            IsRunning = true,
            Status = "正在统计文件夹…"
        };
        transfer.SetRetryAction(() => ExecuteFolderDownloadAsync(item, remoteFolderPath, destination, transfer));
        AddTransfer(transfer);
        await ExecuteFolderDownloadAsync(item, remoteFolderPath, destination, transfer);
    }

    private async Task ExecuteFolderDownloadAsync(
        DriveItemViewModel item,
        string remoteFolderPath,
        string destination,
        TransferItemViewModel transfer)
    {
        transfer.ResetForRetry();
        if (!await EnsureTransferNetworkAsync(transfer))
        {
            return;
        }

        var attempts = Math.Clamp(_settings.AutoRetryCount, 0, 5) + 1;
        Exception? lastError = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                StatusText = $"正在下载文件夹 {item.Name}…";
                var result = await _folderDownloader.DownloadAsync(
                    remoteFolderPath,
                    destination,
                    new Progress<FolderDownloadProgress>(transfer.ReportFolder),
                    transfer.PauseController);
                transfer.Progress = 100;
                transfer.IsFailed = false;
                transfer.Status = result.FileCount == 0
                    ? "文件夹为空"
                    : $"下载完成 · {result.FileCount} 个文件";
                StatusText = $"已下载文件夹 {item.Name}";
                NotifyTransferCompleted(
                    transfer,
                    result.TotalBytes,
                    result.FileCount == 0
                        ? "文件夹为空"
                        : $"{result.FileCount} 个文件 · {FileSizeFormatter.Format(result.TotalBytes)}",
                    result.FileCount);
                return;
            }
            catch (Exception ex) when (attempt < attempts - 1 && ex is not OperationCanceledException)
            {
                lastError = ex;
                transfer.Status = $"文件夹下载失败，正在重试 {attempt + 1}/{attempts - 1}";
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)));
            }
            catch (Exception ex)
            {
                lastError = ex;
                break;
            }
        }

        transfer.IsFailed = true;
        transfer.Status = "文件夹下载失败";
        RecordNotification("failure", "文件夹下载失败", item.Name + (lastError is null ? string.Empty : " · " + lastError.Message));
        if (lastError is not null)
        {
            SetError(UserFacingError.From(lastError));
        }
    }

    private async Task DownloadItemAsync(DriveItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsFolder)
        {
            await DownloadFolderAsync(item);
            return;
        }

        var extension = Path.GetExtension(item.Name);
        var destination = await _dialogs.PickDownloadPathAsync(item.Name, extension);
        if (string.IsNullOrWhiteSpace(destination))
        {
            return;
        }

        var transfer = new TransferItemViewModel(
            item.Name,
            isUpload: false,
            source: item.ParentDisplayPath,
            destination: destination)
        {
            IsRunning = true,
            Status = "准备下载"
        };
        transfer.SetRetryAction(() => ExecuteFileDownloadAsync(item, destination, transfer));
        AddTransfer(transfer);
        await ExecuteFileDownloadAsync(item, destination, transfer);
    }

    private async Task ExecuteFileDownloadAsync(
        DriveItemViewModel item,
        string destination,
        TransferItemViewModel transfer)
    {
        transfer.ResetForRetry();
        if (!await EnsureTransferNetworkAsync(transfer))
        {
            return;
        }

        var attempts = Math.Clamp(_settings.AutoRetryCount, 0, 5) + 1;
        Exception? lastError = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                await _client.DownloadAsync(
                    item.Id,
                    destination,
                    new Progress<TransferProgress>(transfer.Report),
                    transfer.PauseController);
                transfer.Progress = 100;
                transfer.IsFailed = false;
                transfer.Status = "下载完成" + transfer.VerificationSuffix;
                StatusText = $"已下载 {item.Name}";
                NotifyTransferCompleted(transfer, item.Effective.Size);
                return;
            }
            catch (Exception ex) when (attempt < attempts - 1 && ex is not OperationCanceledException)
            {
                lastError = ex;
                transfer.Status = $"下载失败，正在重试 {attempt + 1}/{attempts - 1}";
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)));
            }
            catch (Exception ex)
            {
                lastError = ex;
                break;
            }
        }

        transfer.IsFailed = true;
        transfer.Status = "下载失败";
        RecordNotification("failure", "下载失败", item.Name + (lastError is null ? string.Empty : " · " + lastError.Message));
        if (lastError is not null)
        {
            SetError(UserFacingError.From(lastError));
        }
    }

    private async Task BatchDownloadAsync()
    {
        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            return;
        }

        var parent = await _dialogs.PickDownloadFolderAsync(targets.Count == 1 ? targets[0].Name : $"{targets.Count} 个项目");
        if (string.IsNullOrWhiteSpace(parent))
        {
            return;
        }

        var gate = new SemaphoreSlim(Math.Clamp(_settings.ConcurrentTransferCount, 1, 8));
        var tasks = targets.Select(async item =>
        {
            await gate.WaitAsync();
            try
            {
                if (item.IsFolder)
                {
                    if (_currentSectionKey == FilesSection)
                    {
                        await DownloadFolderToAsync(item, parent);
                    }
                }
                else
                {
                    var destination = ResolveLocalConflictPath(Path.Combine(parent, SafeLocalName(item.Name)));
                    var transfer = new TransferItemViewModel(
                        item.Name,
                        isUpload: false,
                        source: item.ParentDisplayPath,
                        destination: destination)
                    {
                        IsRunning = true,
                        Status = "准备下载"
                    };
                    transfer.SetRetryAction(() => ExecuteFileDownloadAsync(item, destination, transfer));
                    AddTransfer(transfer);
                    await ExecuteFileDownloadAsync(item, destination, transfer);
                }
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
        gate.Dispose();
    }
    private async Task RenameItemAsync(DriveItemViewModel? item)
    {
        if (item is null || !CanModifySelected)
        {
            return;
        }

        var name = await _dialogs.PromptTextAsync(
            "重命名",
            "请输入新的名称。",
            item.Name,
            "新名称");
        if (!TryValidateName(name, out var error))
        {
            if (error is not null)
            {
                await _dialogs.ShowMessageAsync("名称无效", error);
            }

            return;
        }

        var newName = name!.Trim();
        if (string.Equals(item.Name, newName, StringComparison.Ordinal))
        {
            return;
        }

        IsBusy = true;
        try
        {
            ClearFolderCache();
            await _client.RenameAsync(item.Id, newName);
            StatusText = $"已重命名为 {newName}";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeleteItemAsync(DriveItemViewModel? item)
    {
        if (item is null || !CanModifySelected)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "删除项目",
            $"确定要删除“{item.Name}”吗？\n\n{(item.IsFolder ? "文件夹中的内容也会被删除。" : string.Empty)}",
            "删除",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            ClearFolderCache();
            await _client.DeleteAsync(item.Id);
            SelectedItem = null;
            StatusText = $"已删除 {item.Name}";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task BatchDeleteAsync()
    {
        var targets = GetSelectedTargets().ToList();
        if (targets.Count == 0 || !CanModifySelected)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "批量删除",
            $"确定要删除选中的 {targets.Count} 个项目吗？\n\n文件夹中的内容也会被删除。",
            "删除",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            ClearFolderCache();
            foreach (var item in targets)
            {
                await _client.DeleteAsync(item.Id);
            }

            _selectedItems.Clear();
            SelectedItem = null;
            StatusText = $"已删除 {targets.Count} 项";
            await LoadSectionAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RestoreRecycleItemAsync(DriveItemViewModel? item)
    {
        if (item is null || _currentSectionKey != RecycleSection)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _client.RestoreFromRecycleBinAsync(item.Id);
            StatusText = $"已还原 {item.Name}";
            await LoadRecycleBinAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task DeletePermanentlyAsync(DriveItemViewModel? item)
    {
        if (item is null || _currentSectionKey != RecycleSection)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "永久删除",
            $"“{item.Name}”将被永久删除，无法恢复。",
            "永久删除",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _client.DeletePermanentlyAsync(item.Id);
            SelectedItem = null;
            StatusText = $"已永久删除 {item.Name}";
            await LoadRecycleBinAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task EmptyRecycleBinAsync()
    {
        if (_currentSectionKey != RecycleSection)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "清空回收站",
            "回收站中的所有项目将被永久删除，无法恢复。",
            "清空回收站",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await _client.EmptyRecycleBinAsync();
            StatusText = "回收站已清空";
            await LoadRecycleBinAsync();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task ToggleFavoriteAsync()
    {
        var item = SelectedItem;
        if (item is null)
        {
            return;
        }

        var favorites = _settings.FavoriteIds;
        if (favorites.Contains(item.Id, StringComparer.OrdinalIgnoreCase))
        {
            favorites.RemoveAll(id => string.Equals(id, item.Id, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            favorites.Add(item.Id);
        }

        ApplyLocalMetadata();
        OnPropertyChanged(nameof(IsFavoriteSelected));
        OnPropertyChanged(nameof(FavoriteButtonText));
        await SaveSettingsAsync();
        StatusText = item.IsFavorite ? "已加入收藏" : "已取消收藏";
    }

    private async Task TagItemAsync()
    {
        var item = SelectedItem;
        if (item is null)
        {
            return;
        }

        var tag = await _dialogs.PromptTextAsync(
            "文件标签",
            "输入标签名称，例如“工作”“重要”“待整理”。留空可删除标签。",
            item.Tag,
            "标签");
        if (tag is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(tag))
        {
            _settings.Tags.Remove(item.Id);
        }
        else
        {
            _settings.Tags[item.Id] = tag.Trim();
        }

        ApplyLocalMetadata();
        await SaveSettingsAsync();
        StatusText = "标签已保存";
    }

    private async Task ShowDetailsAsync()
    {
        if (SelectedItem is not { } item || SelectedCount != 1)
        {
            return;
        }

        await _dialogs.ShowFileDetailsAsync(new FileDetailsInfo(
            item.Name,
            item.TypeLabel,
            item.DetailLine,
            item.SizeLongText,
            item.ModifiedText,
            item.CreatedText,
            item.ParentDisplayPath,
            item.WebUrl,
            item.IsFolder,
            item.Thumbnail,
            item.Icon,
            item.IconBrush));
    }

    private async Task ShowVersionsAsync()
    {
        if (SelectedItem is { IsFile: true } item)
        {
            await _dialogs.ShowVersionHistoryAsync(_client, item.Id, item.Name);
        }
    }

    private async Task ShowSharingAsync()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        await _dialogs.ShowSharingAsync(_client, item.Id, item.Name, link => RecordShareLink(item, link));
    }

    private async Task OpenLocalAsync()
    {
        if (SelectedItem is not { IsFile: true } item)
        {
            return;
        }

        var directory = string.IsNullOrWhiteSpace(_settings.OfflineDirectory)
            ? Path.Combine(Path.GetTempPath(), "BetterOneDrive-Open")
            : _settings.OfflineDirectory;
        Directory.CreateDirectory(directory);
        var destination = Path.Combine(directory, SafeLocalName(item.Name));
        StatusText = $"正在准备 {item.Name}…";
        await _client.DownloadAsync(item.Id, destination, pause: null);
        _dialogs.OpenPath(destination);
        StatusText = $"已用本地应用打开 {item.Name}";
    }

    private async Task CopyPathAsync()
    {
        if (SelectedItem is { } item)
        {
            var path = _currentSectionKey == FilesSection
                ? OneDriveWebPaths.Combine(CurrentFolderPath, item.Name)
                : item.Name;
            await _dialogs.SetClipboardTextAsync(path);
            StatusText = "路径已复制";
        }
    }

    private async Task ComputeFolderSizeAsync(DriveItemViewModel? item)
    {
        if (item is not { IsFolder: true })
        {
            return;
        }

        IsBusy = true;
        try
        {
            StatusText = $"正在统计 {item.Name}…";
            var folderPath = ResolveRemoteFolderPath(item);
            var (files, bytes) = await ComputeRemoteFolderAsync(folderPath, 0);
            await _dialogs.ShowMessageAsync(
                "文件夹大小",
                $"{item.Name}\n\n文件数量：{files:N0}\n占用空间：{FileSizeFormatter.Format(bytes)}");
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<(long Files, long Bytes)> ComputeRemoteFolderAsync(string path, int depth)
    {
        if (depth > 100)
        {
            return (0, 0);
        }

        long files = 0;
        long bytes = 0;
        var children = await _client.GetChildrenAsync(path);
        foreach (var child in children)
        {
            if (child.IsFolder)
            {
                var nested = await ComputeRemoteFolderAsync(OneDriveWebPaths.Combine(path, child.Name), depth + 1);
                files += nested.Files;
                bytes += nested.Bytes;
            }
            else
            {
                files++;
                bytes += child.Size;
            }
        }

        return (files, bytes);
    }

    private async Task FindDuplicatesAsync()
    {
        if (_currentSectionKey != FilesSection)
        {
            return;
        }

        IsBusy = true;
        try
        {
            StatusText = "正在查找重复文件…";
            var files = new List<DriveItem>();
            await CollectFilesAsync(CurrentFolderPath, files, 0);
            var groups = files
                .Where(file => file.Size > 0)
                .GroupBy(file => file.Size)
                .Where(group => group.Count() > 1)
                .OrderByDescending(group => group.Sum(file => file.Size))
                .Take(20)
                .ToList();
            if (groups.Count == 0)
            {
                await _dialogs.ShowMessageAsync("重复文件", "当前目录中没有发现大小相同的重复候选文件。");
                return;
            }

            var lines = groups.Select(group =>
                $"{FileSizeFormatter.Format(group.Key)} × {group.Count()}：\n  "
                + string.Join("\n  ", group.Take(5).Select(file => file.Name)));
            await _dialogs.ShowMessageAsync(
                "重复文件候选",
                "以下文件大小相同，可能需要进一步核对：\n\n" + string.Join("\n\n", lines));
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task CollectFilesAsync(string path, List<DriveItem> files, int depth)
    {
        if (depth > 100)
        {
            return;
        }

        var children = await _client.GetChildrenAsync(path);
        foreach (var child in children)
        {
            if (child.IsFolder)
            {
                await CollectFilesAsync(OneDriveWebPaths.Combine(path, child.Name), files, depth + 1);
            }
            else
            {
                files.Add(child);
            }
        }
    }

    private async Task NewTextFileAsync()
    {
        if (!CanModifySelected)
        {
            return;
        }

        var name = await _dialogs.PromptTextAsync(
            "新建文本文件",
            "输入文件名，可创建 .txt、.md、.json、.csv、.html。",
            "未命名.txt",
            "文件名");
        if (!TryValidateName(name, out var error))
        {
            if (error is not null)
            {
                await _dialogs.ShowMessageAsync("名称无效", error);
            }

            return;
        }

        var fileName = name!.Trim();
        if (string.IsNullOrWhiteSpace(Path.GetExtension(fileName)))
        {
            fileName += ".txt";
        }

        var temp = Path.Combine(Path.GetTempPath(), "BetterOneDrive-" + Guid.NewGuid().ToString("N") + Path.GetExtension(fileName));
        try
        {
            await File.WriteAllTextAsync(temp, string.Empty);
            await _client.UploadAsync(temp, OneDriveWebPaths.Combine(CurrentFolderPath, fileName));
            ClearFolderCache();
            await LoadSectionAsync();
            StatusText = $"已创建 {fileName}";
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }
    private async Task ShowUserDetailsAsync()
    {
        var shouldLogout = await _dialogs.ShowUserDetailsAsync(AccountName, QuotaText, AppVersion);
        if (shouldLogout)
        {
            await LogoutAsync();
        }
    }
    private string OfflineRootDirectory =>
        string.IsNullOrWhiteSpace(_settings.OfflineDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BetterOneDrive", "Offline")
            : _settings.OfflineDirectory;

    private void LoadOfflineFiles()
    {
        OfflineFiles.Clear();
        foreach (var entry in _settings.OfflineFiles.OrderBy(value => value.Name, StringComparer.OrdinalIgnoreCase))
        {
            OfflineFiles.Add(new OfflineFileItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasOfflineFiles));
        OnPropertyChanged(nameof(HasNoOfflineFiles));
    }

    private async Task PinSelectedAsync()
    {
        var files = GetSelectedTargets().Where(item => item.IsFile).ToList();
        if (files.Count == 0)
        {
            return;
        }

        Directory.CreateDirectory(OfflineRootDirectory);
        foreach (var item in files)
        {
            var localPath = Path.Combine(OfflineRootDirectory, SafeLocalName(item.Name));
            var transfer = new TransferItemViewModel(
                item.Name,
                isUpload: false,
                source: item.ParentDisplayPath,
                destination: localPath)
            {
                IsRunning = true,
                Status = "正在下载离线副本"
            };
            transfer.SetRetryAction(() => SyncOfflineFileAsync(item.Id, item.Name, localPath, transfer));
            AddTransfer(transfer);
            await SyncOfflineFileAsync(item.Id, item.Name, localPath, transfer);

            var remotePath = _currentSectionKey == FilesSection
                ? OneDriveWebPaths.Combine(CurrentFolderPath, item.Name)
                : item.Name;
            _settings.OfflineFiles.RemoveAll(value => string.Equals(value.Id, item.Id, StringComparison.OrdinalIgnoreCase));
            _settings.OfflineFiles.Add(new OfflineFileEntry
            {
                Id = item.Id,
                Name = item.Name,
                RemotePath = remotePath,
                LocalPath = localPath,
                Size = item.Effective.Size,
                LastSync = DateTimeOffset.Now
            });
        }

        await SaveSettingsAsync();
        LoadOfflineFiles();
        StatusText = $"已固定 {files.Count} 个离线文件";
    }

    private async Task SyncOfflineFileAsync(
        string itemId,
        string name,
        string localPath,
        TransferItemViewModel transfer)
    {
        transfer.ResetForRetry();
        if (!await EnsureTransferNetworkAsync(transfer))
        {
            return;
        }

        var attempts = Math.Clamp(_settings.AutoRetryCount, 0, 5) + 1;
        Exception? lastError = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                await _client.DownloadAsync(
                    itemId,
                    localPath,
                    new Progress<TransferProgress>(transfer.Report),
                    transfer.PauseController);
                transfer.Progress = 100;
                transfer.IsFailed = false;
                transfer.Status = "离线副本已更新" + transfer.VerificationSuffix;
                NotifyTransferCompleted(transfer, LocalSizeOf(localPath));
                return;
            }
            catch (Exception ex) when (attempt < attempts - 1)
            {
                lastError = ex;
                transfer.Status = $"离线下载失败，正在重试 {attempt + 1}/{attempts - 1}";
                await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)));
            }
            catch (Exception ex)
            {
                lastError = ex;
                break;
            }
        }

        transfer.IsFailed = true;
        transfer.Status = "离线下载失败";
        RecordNotification("failure", "离线文件下载失败", name + (lastError is null ? string.Empty : " · " + lastError.Message));
        if (lastError is not null)
        {
            SetError(UserFacingError.From(lastError));
        }
    }

    private async Task UnpinOfflineAsync(OfflineFileItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var removeLocal = await _dialogs.ConfirmAsync(
            "取消离线固定",
            $"是否同时删除本地副本？\n\n{item.LocalPath}",
            "删除本地副本",
            destructive: true);
        _settings.OfflineFiles.RemoveAll(value => string.Equals(value.Id, item.Id, StringComparison.OrdinalIgnoreCase));
        if (removeLocal)
        {
            try
            {
                if (File.Exists(item.LocalPath))
                {
                    File.Delete(item.LocalPath);
                }
            }
            catch (Exception ex)
            {
                SetError("无法删除本地副本：" + ex.Message);
            }
        }

        await SaveSettingsAsync();
        LoadOfflineFiles();
    }

    private async Task SyncOfflineAsync(OfflineFileItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var transfer = new TransferItemViewModel(
            item.Name,
            isUpload: false,
            source: item.RemotePath,
            destination: item.LocalPath)
        {
            IsRunning = true,
            Status = "正在更新离线副本"
        };
        transfer.SetRetryAction(() => SyncOfflineFileAsync(item.Id, item.Name, item.LocalPath, transfer));
        AddTransfer(transfer);
        await SyncOfflineFileAsync(item.Id, item.Name, item.LocalPath, transfer);
        item.Model.LastSync = DateTimeOffset.Now;
        item.Update(item.Model);
        await SaveSettingsAsync();
    }

    private void OpenOffline(OfflineFileItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (!File.Exists(item.LocalPath))
        {
            SetError("离线副本不存在，请点击“更新”重新下载。");
            return;
        }

        _dialogs.OpenPath(item.LocalPath);
    }

    private void RemoveMissingOffline()
    {
        _settings.OfflineFiles.RemoveAll(entry => !File.Exists(entry.LocalPath));
        LoadOfflineFiles();
        _ = SaveSettingsAsync();
    }
    private void LoadSyncFolders()
    {
        SyncFolders.Clear();
        foreach (var setting in _settings.SyncFolders)
        {
            SyncFolders.Add(new SyncFolderItemViewModel(setting));
        }

        OnPropertyChanged(nameof(HasSyncFolders));
        OnPropertyChanged(nameof(HasNoSyncFolders));
        SyncStatus = SyncFolders.Count == 0
            ? "尚未配置同步文件夹"
            : $"{SyncFolders.Count} 个同步文件夹";
    }

    private void StartSyncTimer()
    {
        _syncTimer?.Dispose();
        _syncTimer = new System.Threading.Timer(
            _ => Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunBackgroundMaintenanceAsync()),
            null,
            TimeSpan.FromSeconds(20),
            TimeSpan.FromSeconds(30));
    }

    private async Task RunBackgroundMaintenanceAsync()
    {
        if (_disposed || !IsSignedIn)
        {
            return;
        }

        await SyncDueFoldersAsync();
    }

    private async Task SyncDueFoldersAsync()
    {
        if (_disposed || !IsSignedIn || IsSyncRunning)
        {
            return;
        }

        var due = SyncFolders
            .Where(item => item.Model.Enabled)
            .Where(item => item.Model.LastSync is null
                           || DateTimeOffset.Now - item.Model.LastSync >= TimeSpan.FromMinutes(Math.Max(1, item.Model.IntervalMinutes)))
            .ToList();
        if (due.Count == 0)
        {
            return;
        }

        if (!CanSyncByNetwork(out var networkReason))
        {
            SyncStatus = networkReason;
            return;
        }

        await SyncManyAsync(due);
    }

    private async Task AddSyncFolderAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        var created = await _dialogs.EditSyncFolderAsync(_client);
        if (created is null)
        {
            return;
        }

        _settings.SyncFolders.Add(created);
        LoadSyncFolders();
        await SaveSettingsAsync();
        SyncStatus = "同步文件夹已添加";
    }

    private async Task EditSyncFolderAsync(SyncFolderItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var updated = await _dialogs.EditSyncFolderAsync(_client, item.Model);
        if (updated is null)
        {
            return;
        }

        var index = _settings.SyncFolders.FindIndex(value => value.Id == item.Id);
        if (index >= 0)
        {
            _settings.SyncFolders[index] = updated;
        }

        LoadSyncFolders();
        await SaveSettingsAsync();
        SyncStatus = "同步设置已更新";
    }

    private async Task RemoveSyncFolderAsync(SyncFolderItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync(
            "移除同步文件夹",
            $"将停止同步“{item.LocalPath}”与“{item.RemotePath}”。不会删除任何本地或云端文件。",
            "移除",
            destructive: true);
        if (!confirmed)
        {
            return;
        }

        _settings.SyncFolders.RemoveAll(value => value.Id == item.Id);
        LoadSyncFolders();
        await SaveSettingsAsync();
    }

    private async Task SyncNowAsync(SyncFolderItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        await SyncManyAsync([item]);
    }

    private async Task SyncAllAsync()
    {
        await SyncManyAsync(SyncFolders.Where(item => item.Model.Enabled).ToList());
    }

    private async Task SyncManyAsync(IReadOnlyList<SyncFolderItemViewModel> folders)
    {
        if (IsSyncRunning || folders.Count == 0)
        {
            return;
        }

        if (!CanSyncByNetwork(out var networkReason))
        {
            SyncStatus = networkReason;
            StatusText = networkReason;
            return;
        }

        IsSyncRunning = true;
        var uploaded = 0;
        var downloaded = 0;
        var skipped = 0;
        var conflicts = 0;
        try
        {
            foreach (var folder in folders)
            {
                folder.Model.LastStatus = "正在同步…";
                SyncStatus = $"正在同步 {folder.LocalPath}";
                var progress = new Progress<SyncProgress>(value =>
                {
                    folder.Model.LastStatus = value.CurrentPath is null
                        ? value.Status
                        : $"{value.Status} · {value.CurrentPath}";
                    SyncStatus = folder.Model.LastStatus;
                    OnPropertyChanged(nameof(SyncStatus));
                });
                var result = await _folderSync.SyncAsync(folder.Model, progress);
                uploaded += result.Uploaded;
                downloaded += result.Downloaded;
                skipped += result.Skipped;
                conflicts += result.Conflicts;
                folder.Model.LastSync = result.CompletedAt;
                folder.Model.LastStatus = $"完成 · 上传 {result.Uploaded}，下载 {result.Downloaded}，跳过 {result.Skipped}，冲突 {result.Conflicts}";
                folder.Update(folder.Model);
                if (result.Conflicts > 0)
                {
                    RecordNotification("conflict", "同步发现冲突副本", $"{folder.Model.LocalPath} · {result.Conflicts} 个文件保留了两份");
                }

                await SaveSettingsAsync();
            }

            SyncStatus = $"同步完成 · {DateTime.Now:HH:mm}";
            PruneSyncHistory();
            RecordNotification("completed", "同步完成", $"上传 {uploaded} · 下载 {downloaded} · 跳过 {skipped} · 冲突 {conflicts}");
            if (!_island.TryReport(new IslandNotice(
                    IslandNoticeKind.Sync,
                    SyncSubject(folders),
                    $"上传 {uploaded} · 下载 {downloaded} · 跳过 {skipped}"))
                && _settings.ShowTransferNotifications)
            {
                _dialogs.Notify("BetterOneDrive 同步完成", SyncStatus);
            }
        }
        catch (Exception ex)
        {
            SyncStatus = UserFacingError.From(ex);
            SetError(SyncStatus);
        }
        finally
        {
            IsSyncRunning = false;
        }
    }
    private void OpenInWeb()
    {
        var url = SelectedItem?.WebUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            url = "https://onedrive.live.com/my";
        }

        _dialogs.OpenUrl(url);
    }

    private async Task LoadDriveAsync()
    {
        try
        {
            var drive = await _client.GetDriveAsync();
            AccountName = drive.Owner?.User?.DisplayName
                          ?? drive.Owner?.User?.Id
                          ?? "OneDrive";
            QuotaUsed = drive.Quota?.Used ?? 0;
            QuotaTotal = drive.Quota?.Total ?? 0;
            await PhotoLibrary.SetDriveIdAsync(drive.Id);
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
    }

    private async Task LoadSectionAsync(bool forceRefresh = false)
    {
        if (!IsSignedIn)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            StatusText = _currentSectionKey switch
            {
                RecentSection => "正在加载最近使用…",
                SharedSection => "正在加载共享项目…",
                _ => string.IsNullOrWhiteSpace(CurrentFolderPath)
                    ? "正在加载我的文件…"
                    : $"正在加载 {OneDriveWebPaths.LeafName(CurrentFolderPath)}…"
            };

            var cacheKey = _currentSectionKey switch
            {
                RecentSection => "recent",
                SharedSection => "shared",
                _ => "files:" + CurrentFolderPath
            };
            if (!_folderCache.TryGetValue(cacheKey, out var items))
            {
                items = await GetOrLoadFolderAsync(cacheKey, () => _currentSectionKey switch
                {
                    RecentSection => _client.GetRecentAsync(),
                    SharedSection => _client.GetSharedWithMeAsync(),
                    _ => _client.GetChildrenAsync(CurrentFolderPath)
                });
            }

            _allItems.Clear();
            _allItems.AddRange(items.Select(item => new DriveItemViewModel(item)));
            ApplyLocalMetadata();
            ApplyFilter();
            _ = LoadThumbnailsAsync(_allItems);
            StatusText = _allItems.Count == 0
                ? "此位置为空"
                : $"{_allItems.Count} 个项目";

            if (_currentSectionKey == FilesSection)
            {
                QueueDirectoryPrefetch(items, CurrentFolderPath);
            }
        }
        catch (AuthenticationRequiredException ex)
        {
            IsSignedIn = false;
            await Login.ShowSessionExpiredAsync(UserFacingError.From(ex));
            _allItems.Clear();
            ApplyFilter();
            StatusText = "登录已失效";
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not load the OneDrive file list.", ex);
            SetError(UserFacingError.From(ex));
            StatusText = "加载失败";
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(HasItems));
        }
    }

    private async Task LoadRecycleBinAsync()
    {
        IsBusy = true;
        ErrorText = null;
        try
        {
            StatusText = "正在加载回收站…";
            var items = await _client.GetRecycleBinAsync();
            _allItems.Clear();
            _allItems.AddRange(items.Select(item => new DriveItemViewModel(item, "回收站")));
            ApplyLocalMetadata();
            ApplyFilter();
            _ = LoadThumbnailsAsync(_allItems);
            StatusText = _allItems.Count == 0 ? "回收站为空" : $"回收站中有 {_allItems.Count} 个项目";
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
            _allItems.Clear();
            ApplyFilter();
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private void LoadFavorites()
    {
        var favorites = _settings.FavoriteIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (favorites.Count == 0)
        {
            _allItems.Clear();
            ApplyFilter();
            StatusText = "暂无收藏项目";
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(IsEmpty));
            return;
        }

        _ = LoadFavoritesFromServiceAsync(favorites);
    }
    private async Task LoadFavoritesFromServiceAsync(HashSet<string> favorites)
    {
        IsBusy = true;
        try
        {
            var results = new List<DriveItemViewModel>();
            foreach (var id in favorites)
            {
                try
                {
                    var item = await _client.GetItemAsync(id);
                    results.Add(new DriveItemViewModel(item, "收藏"));
                }
                catch (Exception ex)
                {
                    AppLog.Info($"Favorite item '{id}' could not be loaded: {ex.GetType().Name}");
                }
            }

            _allItems.Clear();
            _allItems.AddRange(results);
            ApplyLocalMetadata();
            ApplyFilter();
            _ = LoadThumbnailsAsync(_allItems);
            StatusText = _allItems.Count == 0 ? "暂无收藏项目" : $"{_allItems.Count} 个收藏项目";
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }
    private void QueueDirectoryPrefetch(IReadOnlyList<DriveItem> items, string parentPath)
    {
        if (!_settings.DirectoryPreloadEnabled)
        {
            return;
        }

        var count = Math.Clamp(_settings.PreloadFolderCount, 0, 128);
        if (count == 0)
        {
            return;
        }

        var folders = items
            .Where(item => item.IsFolder)
            .Take(count)
            .Select(item => OneDriveWebPaths.Combine(parentPath, item.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (folders.Count == 0)
        {
            return;
        }

        CancellationToken token;
        lock (_prefetchSync)
        {
            _prefetchCts?.Cancel();
            _prefetchCts = new CancellationTokenSource();
            token = _prefetchCts.Token;
        }

        // Let the visible list settle before spending requests on folders the user may not open.
        _ = Task.Run(() => PrefetchDirectoriesAsync(folders, count, token), CancellationToken.None);
    }

    /// <summary>
    /// Preloads the visible folders in the background: the first level in the order shown, then a
    /// limited second level. Navigating elsewhere cancels the previous batch so it cannot race the
    /// list the user is looking at.
    /// </summary>
    private async Task PrefetchDirectoriesAsync(
        IReadOnlyList<string> folders,
        int count,
        CancellationToken token)
    {
        try
        {
            await Task.Delay(350, token).ConfigureAwait(false);
            if (!IsSignedIn || token.IsCancellationRequested)
            {
                return;
            }

            var options = new ParallelOptions
            {
                MaxDegreeOfParallelism = 8,
                CancellationToken = token
            };
            await Parallel.ForEachAsync(folders, options, async (folder, ct) =>
            {
                await PrefetchFolderAsync(folder, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);

            if (!IsSignedIn || token.IsCancellationRequested)
            {
                return;
            }

            // Second level: only what the already cached first level points at, capped so a huge
            // folder cannot turn preloading into a request storm.
            var budget = Math.Clamp(count, 12, 48);
            var secondLevel = new List<string>(budget);
            foreach (var folder in folders)
            {
                if (!_folderCache.TryGetValue("files:" + folder, out var children))
                {
                    continue;
                }

                foreach (var child in children.Where(item => item.IsFolder))
                {
                    secondLevel.Add(OneDriveWebPaths.Combine(folder, child.Name));
                    if (secondLevel.Count >= budget)
                    {
                        break;
                    }
                }

                if (secondLevel.Count >= budget)
                {
                    break;
                }
            }

            var secondLevelDistinct = secondLevel
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(budget)
                .ToList();
            await Parallel.ForEachAsync(secondLevelDistinct, options, async (folder, ct) =>
            {
                await PrefetchFolderAsync(folder, ct).ConfigureAwait(false);
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLog.Info("Directory prefetch stopped: " + ex.GetType().Name);
        }
    }

    private async Task PrefetchFolderAsync(string folderPath, CancellationToken token)
    {
        if (token.IsCancellationRequested || !IsSignedIn)
        {
            return;
        }

        try
        {
            await GetOrLoadFolderAsync(
                "files:" + folderPath,
                () => _client.GetChildrenAsync(folderPath)).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLog.Info($"Prefetch failed for '{folderPath}': {ex.GetType().Name}");
        }
    }

    /// <summary>
    /// One request per folder, shared by the foreground list and the preloader. A click on a folder
    /// that is already being prefetched therefore joins that request instead of starting a second.
    /// </summary>
    private async Task<IReadOnlyList<DriveItem>> GetOrLoadFolderAsync(
        string cacheKey,
        Func<Task<IReadOnlyList<DriveItem>>> load)
    {
        if (_folderCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var lazy = new Lazy<Task<IReadOnlyList<DriveItem>>>(async () =>
        {
            var epoch = Volatile.Read(ref _folderCacheEpoch);
            var loaded = await load().ConfigureAwait(false);
            if (epoch == Volatile.Read(ref _folderCacheEpoch))
            {
                RememberFolder(cacheKey, loaded);
            }

            return loaded;
        }, LazyThreadSafetyMode.ExecutionAndPublication);

        var actual = _folderLoads.GetOrAdd(cacheKey, lazy);
        try
        {
            return await actual.Value.ConfigureAwait(false);
        }
        finally
        {
            if (ReferenceEquals(actual, lazy))
            {
                _folderLoads.TryRemove(cacheKey, out _);
            }
        }
    }

    private void RememberFolder(string key, IReadOnlyList<DriveItem> items)
    {
        _folderCache[key] = items;
        _folderCacheOrder.Enqueue(key);
        while (_folderCache.Count > MaxFolderCacheEntries && _folderCacheOrder.TryDequeue(out var oldest))
        {
            _folderCache.TryRemove(oldest, out _);
        }
    }

    private void ClearFolderCache()
    {
        Interlocked.Increment(ref _folderCacheEpoch);
        _folderCache.Clear();
        _folderLoads.Clear();
        while (_folderCacheOrder.TryDequeue(out _))
        {
        }

        lock (_prefetchSync)
        {
            _prefetchCts?.Cancel();
            _prefetchCts = null;
        }
    }
    private async Task SearchGlobalAsync()
    {
        var query = SearchText.Trim();
        if (query.Length == 0)
        {
            await LoadSectionAsync();
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            StatusText = $"正在搜索“{query}”…";
            var results = await _client.SearchAsync(query);
            _currentSectionKey = SearchSection;
            _isSearchResults = true;
            CurrentSectionTitle = $"搜索：{query}";
            CurrentFolderPath = string.Empty;
            _allItems.Clear();
            _allItems.AddRange(results.Select(item => new DriveItemViewModel(item)));
            ApplyLocalMetadata();
            ApplyFilter();
            _ = LoadThumbnailsAsync(_allItems);
            SelectedItem = null;
            Breadcrumbs.Clear();
            NotifyViewStateChanged();
            UpdateNavigationSelection();

            _settings.SearchHistory.RemoveAll(value => string.Equals(value, query, StringComparison.OrdinalIgnoreCase));
            _settings.SearchHistory.Insert(0, query);
            if (_settings.SearchHistory.Count > 12)
            {
                _settings.SearchHistory.RemoveRange(12, _settings.SearchHistory.Count - 12);
            }

            RecentSearches.Clear();
            foreach (var value in _settings.SearchHistory)
            {
                RecentSearches.Add(value);
            }

            await SaveSettingsAsync();
            StatusText = results.Count == 0 ? "未找到匹配项目" : $"找到 {results.Count} 个项目";
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            IsBusy = false;
            OnPropertyChanged(nameof(HasItems));
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    private void ClearSearch()
    {
        SearchText = string.Empty;
        _isSearchResults = false;
        if (_currentSectionKey == SearchSection)
        {
            _ = NavigateToAsync(CurrentFolderPath);
        }
        else
        {
            ApplyFilter();
        }
    }

    private void ToggleView()
    {
        IsGridView = !IsGridView;
        _settings.ViewMode = IsGridView ? "grid" : "list";
        _ = SaveSettingsAsync();
    }

    private void ApplyLocalMetadata()
    {
        var favorites = _settings.FavoriteIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _allItems)
        {
            _settings.Tags.TryGetValue(item.Id, out var tag);
            item.ApplyLocalMetadata(favorites.Contains(item.Id), tag);
        }
    }

    private async Task LoadThumbnailsAsync(IReadOnlyList<DriveItemViewModel> items)
    {
        var candidates = items.Where(item => item.SupportsThumbnail).Take(80).ToList();
        if (candidates.Count == 0)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4, 4);
        var tasks = candidates.Select(async item =>
        {
            await gate.WaitAsync();
            try
            {
                var bytes = await _client.GetThumbnailAsync(item.Id, "medium");
                if (bytes is null || bytes.Length == 0)
                {
                    return;
                }

                await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
                {
                    using var stream = new MemoryStream(bytes);
                    item.SetThumbnail(new Avalonia.Media.Imaging.Bitmap(stream));
                });
            }
            catch (Exception ex)
            {
                AppLog.Info($"Thumbnail failed for '{item.Name}': {ex.GetType().Name}");
            }
            finally
            {
                gate.Release();
            }
        });

        try
        {
            await Task.WhenAll(tasks);
        }
        catch
        {
            // Thumbnails are optional; keep the native file icons on failure.
        }
    }
    private void ApplyFilter()
    {
        var query = SearchText.Trim();
        IEnumerable<DriveItemViewModel> filtered = string.IsNullOrEmpty(query)
            ? _allItems
            : _allItems
                .Where(item => item.Name.Contains(query, StringComparison.OrdinalIgnoreCase));

        if (_isSearchResults)
        {
            var advanced = CurrentSearchFilter;
            if (!advanced.IsDefault)
            {
                var now = DateTimeOffset.Now;
                filtered = filtered.Where(item => advanced.Matches(item.Effective, now));
            }
        }

        var visible = filtered.ToList();

        Items.Clear();
        foreach (var item in visible)
        {
            Items.Add(item);
        }

        if (SelectedItem is not null && !visible.Contains(SelectedItem))
        {
            SelectedItem = null;
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void BuildBreadcrumbs()
    {
        Breadcrumbs.Clear();
        if (_currentSectionKey != FilesSection)
        {
            return;
        }

        Breadcrumbs.Add(new BreadcrumbItemViewModel("我的文件", string.Empty, string.IsNullOrWhiteSpace(CurrentFolderPath)));
        var segments = CurrentFolderPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var path = string.Empty;
        for (var index = 0; index < segments.Length; index++)
        {
            path = string.IsNullOrEmpty(path) ? segments[index] : path + "/" + segments[index];
            Breadcrumbs.Add(new BreadcrumbItemViewModel(
                segments[index],
                path,
                index == segments.Length - 1));
        }
    }

    private void UpdateNavigationSelection()
    {
        foreach (var item in NavItems)
        {
            item.IsSelected = string.Equals(item.Key, _currentSectionKey, StringComparison.Ordinal);
        }
    }

    private string ResolveRemoteFolderPath(DriveItemViewModel item)
    {
        if (_currentSectionKey == FilesSection)
        {
            return OneDriveWebPaths.Combine(CurrentFolderPath, item.Name);
        }

        var parent = item.ParentDisplayPath;
        if (string.Equals(parent, "我的文件", StringComparison.OrdinalIgnoreCase))
        {
            return item.Name;
        }

        const string prefix = "我的文件\\";
        if (parent.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return OneDriveWebPaths.Combine(parent[prefix.Length..].Replace('\\', '/'), item.Name);
        }

        return item.Name;
    }
    public void SetSelection(IEnumerable<DriveItemViewModel> selected)
    {
        var values = selected.Distinct().ToList();
        _selectedItems.Clear();
        _selectedItems.AddRange(values);
        var primary = values.FirstOrDefault();
        if (!ReferenceEquals(_selectedItem, primary))
        {
            _selectedItem = primary;
            OnPropertyChanged(nameof(SelectedItem));
            QueuePreviewPrefetch(primary);
        }

        NotifySelectionChanged();
    }

    /// <summary>
    /// 选中一张图片就把它（以及前后各一张）的完整数据分块抓到本地缓存。
    /// 双击/回车打开预览时，查看器的 Range 请求直接命中磁盘；连续用方向键换选项时，
    /// 上一次预取会被取消，不会堆积请求。
    /// </summary>
    private void QueuePreviewPrefetch(DriveItemViewModel? item)
    {
        if (item is null || item.IsFolder || !_preview.IsAvailable)
        {
            return;
        }

        var files = _allItems.Where(candidate => candidate.IsFile).ToList();
        var index = files.FindIndex(candidate => candidate.Id == item.Id);
        if (index < 0)
        {
            return;
        }

        var targets = new List<FilePreviewRequest>(3);
        void Add(DriveItemViewModel candidate) => targets.Add(new FilePreviewRequest(
            candidate.Id,
            candidate.Name,
            candidate.Effective.Size,
            candidate.Effective.MimeType,
            candidate.WebUrl));

        Add(files[index]);
        if (index + 1 < files.Count) Add(files[index + 1]);
        if (index > 0) Add(files[index - 1]);

        CancellationTokenSource cts;
        lock (_previewPrefetchSync)
        {
            _previewPrefetchCts?.Cancel();
            _previewPrefetchCts?.Dispose();
            cts = new CancellationTokenSource();
            _previewPrefetchCts = cts;
        }

        var token = cts.Token;
        _ = Task.Run(async () =>
        {
            try
            {
                // 方向键连续换选中时，稍等一下只预取最后停下的那一项。
                await Task.Delay(160, token).ConfigureAwait(false);
                await _preview.PrefetchAsync(targets, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                AppLog.Info("Preview prefetch skipped: " + ex.GetType().Name);
            }
        }, CancellationToken.None);
    }

    public IReadOnlyList<DriveItemViewModel> GetSelectedTargets()
    {
        if (_selectedItems.Count > 0)
        {
            return _selectedItems.ToList();
        }

        return SelectedItem is null ? [] : [SelectedItem];
    }

    private void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasMultipleSelection));
        OnPropertyChanged(nameof(IsSingleSelection));
        OnPropertyChanged(nameof(HasSelectedFiles));
        OnPropertyChanged(nameof(CanModifySelected));
        OnPropertyChanged(nameof(IsFileSelected));
        OnPropertyChanged(nameof(CanRestoreSelected));
        OnPropertyChanged(nameof(IsFavoriteSelected));
        OnPropertyChanged(nameof(FavoriteButtonText));
        OnPropertyChanged(nameof(SelectionSummary));
    }

    private void NotifyViewStateChanged()
    {
        SyncActiveTabState();
        OnPropertyChanged(nameof(IsFilesView));
        OnPropertyChanged(nameof(IsPhotosView));
        OnPropertyChanged(nameof(IsGlobalSearchVisible));
        OnPropertyChanged(nameof(IsMyFilesView));
        OnPropertyChanged(nameof(IsRecycleView));
        OnPropertyChanged(nameof(IsSearchResults));
        OnPropertyChanged(nameof(IsTransferView));
        OnPropertyChanged(nameof(IsStorageView));
        OnPropertyChanged(nameof(IsSyncView));
        OnPropertyChanged(nameof(CanGoUp));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        OnPropertyChanged(nameof(CurrentLocationText));
    }

    private string ResolveLocalConflictPath(string destination)
    {
        if (!File.Exists(destination))
        {
            return destination;
        }

        var extension = Path.GetExtension(destination);
        var stem = Path.GetFileNameWithoutExtension(destination);
        var directory = Path.GetDirectoryName(destination) ?? string.Empty;
        var index = 1;
        string candidate;
        do
        {
            candidate = Path.Combine(directory, $"{stem} ({index++}){extension}");
        } while (File.Exists(candidate));

        return candidate;
    }
    private async Task SaveSettingsAsync()
    {
        try
        {
            _settings.LastSection = _currentSectionKey;
            await _settingsStore.SaveAsync(_settings);
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not save BetterOneDrive settings.", ex);
        }
    }

    private void ToggleTheme()
    {
        _settings.Theme = IsDarkTheme ? "Light" : "Dark";
        IsDarkTheme = !IsDarkTheme;
        ApplyTheme();
        _ = SaveSettingsAsync();
    }

    private void ApplyTheme()
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        app.RequestedThemeVariant = _settings.Theme?.ToLowerInvariant() switch
        {
            "light" => ThemeVariant.Light,
            "dark" => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
        IsDarkTheme = app.ActualThemeVariant == ThemeVariant.Dark;
    }

    // "System" follows the OS appearance; explicit Light / Dark stay as chosen.
    private static bool ResolveDarkTheme(string? preference)
    {
        if (string.Equals(preference, "Light", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (string.Equals(preference, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
    }

    private void PauseAll()
    {
        foreach (var transfer in DownloadTransfers.Concat(UploadTransfers))
        {
            transfer.Pause();
        }

        StatusText = "所有传输已暂停";
    }

    private void ResumeAll()
    {
        foreach (var transfer in DownloadTransfers.Concat(UploadTransfers))
        {
            transfer.Resume();
        }

        StatusText = "所有传输已继续";
    }

    private async Task RetryFailedAsync()
    {
        var failed = DownloadTransfers.Concat(UploadTransfers).Where(item => item.IsFailed && item.CanRetry).ToList();
        foreach (var transfer in failed)
        {
            await transfer.RetryCommand.ExecuteAsync(null);
        }
    }

    private void ClearFinishedTransfers()
    {
        for (var index = DownloadTransfers.Count - 1; index >= 0; index--)
        {
            if (!DownloadTransfers[index].IsRunning && !DownloadTransfers[index].IsFailed)
            {
                DownloadTransfers.RemoveAt(index);
            }
        }

        for (var index = UploadTransfers.Count - 1; index >= 0; index--)
        {
            if (!UploadTransfers[index].IsRunning && !UploadTransfers[index].IsFailed)
            {
                UploadTransfers.RemoveAt(index);
            }
        }

        NotifyTransferState();
    }

    /// <summary>
    /// Reports one finished transfer. The WinIslands card (when enabled) replaces the in-app toast;
    /// if no island is listening, <see cref="OnIslandDeliveryFailed"/> shows the toast instead.
    /// </summary>
    private void NotifyTransferCompleted(
        TransferItemViewModel transfer,
        long bytes = 0,
        string? detail = null,
        int fileCount = 1)
    {
        var isUpload = transfer.IsUpload;
        RecordNotification(
            "completed",
            $"{transfer.DirectionText}完成",
            transfer.FileName + (string.IsNullOrWhiteSpace(detail) ? string.Empty : " · " + detail));
        // For a folder download Destination is the new folder itself; for a file it is the file.
        var downloadParent = isUpload ? null : LocalFolderOf(transfer.Destination);
        var openFolder = isUpload
            ? null
            : transfer.IsFolder ? transfer.Destination : downloadParent;
        var notice = new IslandNotice(
            isUpload ? IslandNoticeKind.Upload : IslandNoticeKind.Download,
            transfer.FileName,
            string.IsNullOrWhiteSpace(detail)
                ? bytes > 0 ? FileSizeFormatter.Format(bytes) : null
                : detail,
            isUpload ? OneDriveWebPaths.Parent(transfer.Destination) : downloadParent,
            openFolder,
            transfer.IsFolder,
            fileCount);

        if (_island.TryReport(notice))
        {
            return;
        }

        if (_settings.ShowTransferNotifications)
        {
            _dialogs.Notify(
                "BetterOneDrive 传输完成",
                $"{transfer.DirectionText}完成：{transfer.FileName}");
        }
    }

    /// <summary>
    /// WinIslands is not running (or rejected the card): fall back to the normal toast so a finished
    /// transfer is never silent. Called from a background thread, hence the dispatcher hop.
    /// </summary>
    private void OnIslandDeliveryFailed(string summary, string reason)
    {
        AppLog.Info("WinIslands card unavailable (" + reason + "); using the in-app notification.");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !_settings.ShowTransferNotifications)
            {
                return;
            }

            _dialogs.Notify("BetterOneDrive 传输完成", summary);
        });
    }

    private static string? LocalFolderOf(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var folder = Path.GetDirectoryName(path);
            return string.IsNullOrWhiteSpace(folder) ? null : folder;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static long LocalSizeOf(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return info.Exists ? info.Length : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            return 0;
        }
    }

    private static string SyncSubject(IReadOnlyList<SyncFolderItemViewModel> folders)
    {
        if (folders.Count != 1)
        {
            return $"{folders.Count} 个同步文件夹";
        }

        var local = folders[0].LocalPath.TrimEnd('\\', '/');
        var name = Path.GetFileName(local);
        return string.IsNullOrWhiteSpace(name) ? local : name;
    }

    private void SetTransferTab(bool download)
    {
        _isDownloadTab = download;
        OnPropertyChanged(nameof(IsDownloadTab));
        OnPropertyChanged(nameof(IsUploadTab));
        OnPropertyChanged(nameof(TotalSpeedText));
    }
    private void AddTransfer(TransferItemViewModel transfer)
    {
        if (transfer.IsUpload)
        {
            UploadTransfers.Insert(0, transfer);
        }
        else
        {
            DownloadTransfers.Insert(0, transfer);
        }

        transfer.PropertyChanged += (_, _) => NotifyTransferState();
        NotifyTransferState();
    }
    private void ClearTransfers()
    {
        DownloadTransfers.Clear();
        UploadTransfers.Clear();
        NotifyTransferState();
    }

    private void ClearDownloadTransfers()
    {
        DownloadTransfers.Clear();
        NotifyTransferState();
    }

    private void ClearUploadTransfers()
    {
        UploadTransfers.Clear();
        NotifyTransferState();
    }

    private void NotifyTransferState()
    {
        RaiseTransferProgressProperties();
        OnPropertyChanged(nameof(HasTransfers));
        OnPropertyChanged(nameof(HasNoTransfers));
        OnPropertyChanged(nameof(HasDownloads));
        OnPropertyChanged(nameof(HasNoDownloads));
        OnPropertyChanged(nameof(HasUploads));
        OnPropertyChanged(nameof(HasNoUploads));
        OnPropertyChanged(nameof(DownloadSummary));
        OnPropertyChanged(nameof(UploadSummary));
        OnPropertyChanged(nameof(HasFailedTransfers));
        OnPropertyChanged(nameof(HasFinishedTransfers));
        OnPropertyChanged(nameof(HasActiveTransfers));
        OnPropertyChanged(nameof(TotalSpeedText));
    }
    private void SetError(string message)
    {
        ErrorText = message;
        StatusText = "操作失败";
    }

    private async Task ShowAboutAsync()
    {
        await _dialogs.ShowMessageAsync(
            "关于 BetterOneDrive",
            $"BetterOneDrive {AppVersion}\n\n"
            + "登录方式：Microsoft Edge WebView2 浏览器登录\n"
            + "文件管理：原生界面，使用 OneDrive 官方网页同源文件接口\n"
            + "文件预览：文本/代码、图片原生预览；PDF、音频、视频独立预览窗口\n"
            + "本地安全：网页令牌使用 Windows DPAPI（当前用户作用域）加密\n"
            + "不需要应用程序 ID、租户或 Entra 应用注册\n\n"
            + "BetterOneDrive 是第三方客户端，不隶属于 Microsoft，也未获得 Microsoft 背书。"
            + "OneDrive 和 Microsoft 是 Microsoft Corporation 的商标。");
    }

    private static string SafeLocalName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var sanitized = new string(name
            .Select(character => invalid.Contains(character) ? '_' : character)
            .ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "item" : sanitized;
    }
    private static bool TryValidateName(string? name, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var trimmed = name.Trim();
        if (trimmed is "." or "..")
        {
            error = "名称不能是“.”或“..”。";
            return false;
        }

        if (trimmed.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
        {
            error = "名称不能包含 / \\ : * ? \" < > | 等字符。";
            return false;
        }

        return true;
    }

    private static string ReadAppVersion()
    {
        var raw = typeof(MainWindowViewModel).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return "1.0.0";
        }

        var buildMetadata = raw.IndexOf('+');
        if (buildMetadata >= 0)
        {
            raw = raw[..buildMetadata];
        }

        return raw.Replace("-", string.Empty, StringComparison.Ordinal);
    }
}
