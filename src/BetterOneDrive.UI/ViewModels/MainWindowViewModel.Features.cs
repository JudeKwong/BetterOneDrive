using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BetterOneDrive.Core.Archives;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Network;
using BetterOneDrive.Core.Search;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.Input;

namespace BetterOneDrive.UI.ViewModels;

public sealed partial class MainWindowViewModel
{
    private static readonly string[] FilterKindKeys = ["all", "document", "image", "video", "audio", "archive", "code", "other"];
    private static readonly string[] FilterTimeKeys = ["any", "7d", "30d", "90d", "1y"];

    private INetworkMonitor _networkMonitor = null!;
    private IIdleStateProvider _idleProvider = null!;
    private NetworkTransferGate _networkGate = null!;
    private StorageAnalysisService _storageAnalysis = null!;
    private ArchiveService _archiveService = null!;
    private SyncHistoryStore? _syncHistory;
    private SyncBackupStore? _syncBackups;
    private NetworkSnapshot _networkSnapshot = new(true, NetworkKind.Other, false);
    private readonly HashSet<TransferItemViewModel> _networkPausedTransfers = [];
    private string _networkStatusText = "网络";
    private bool _isNetworkMetered;
    private double _transferProgressPercent;
    private int _taskbarProgressState;
    private string _trayTooltipText = "BetterOneDrive";
    private int _filterKindIndex;
    private int _filterTimeIndex;
    private string _filterMinSizeMB = string.Empty;
    private string _filterMaxSizeMB = string.Empty;
    private WorkspaceTabViewModel? _activeTab;
    private bool _isDualPane;
    private string _secondaryPath = string.Empty;
    private bool _isLoadingSecondary;
    private bool _isUploadingQuietImage;

    public ObservableCollection<AccountItemViewModel> Accounts { get; } = [];

    public ObservableCollection<PinnedItemViewModel> PinnedItems { get; } = [];

    public ObservableCollection<SavedSearchItemViewModel> SavedSearches { get; } = [];

    public ObservableCollection<NotificationItemViewModel> Notifications { get; } = [];

    public ObservableCollection<WorkspaceTabViewModel> Tabs { get; } = [];

    public ObservableCollection<DriveItemViewModel> SecondaryItems { get; } = [];

    public bool CanManageAccounts => _auth.SupportsMultipleAccounts;

    public bool HasMultipleAccounts => Accounts.Count > 1;

    public IReadOnlyList<string> FilterKindOptions { get; } = ["全部类型", "文档", "图片", "视频", "音频", "压缩包", "代码", "其他"];

    public IReadOnlyList<string> FilterTimeOptions { get; } = ["任何时间", "最近 7 天", "最近 30 天", "最近 90 天", "最近一年"];

    public bool GlobalHotkeysEnabled => _settings.GlobalHotkeysEnabled;

    public string ScreenshotHotkey => _settings.ScreenshotHotkey;

    public string ClipboardUploadHotkey => _settings.ClipboardUploadHotkey;

    public bool TaskbarProgressEnabled => _settings.TaskbarProgressEnabled;

    public bool TrayProgressEnabled => _settings.TrayProgressEnabled;

    /// <summary>Raised from ApplySettingsAsync after settings are saved.</summary>
    private void NotifySettingsApplied()
    {
        OnPropertyChanged(nameof(GlobalHotkeysEnabled));
        OnPropertyChanged(nameof(ScreenshotHotkey));
        OnPropertyChanged(nameof(ClipboardUploadHotkey));
        OnPropertyChanged(nameof(TaskbarProgressEnabled));
        OnPropertyChanged(nameof(TrayProgressEnabled));
        RaiseTransferProgressProperties();
        ApplyNetworkChange(_networkMonitor.Current);
    }

    public bool HasPinnedItems => PinnedItems.Count > 0;

    public bool HasNoPinnedItems => PinnedItems.Count == 0;

    public bool HasSavedSearches => SavedSearches.Count > 0;

    public bool HasNotifications => Notifications.Count > 0;

    public int UnreadNotificationCount => Notifications.Count(item => !item.IsRead);

    public bool HasUnreadNotifications => UnreadNotificationCount > 0;

    public string UnreadNotificationText => UnreadNotificationCount > 99 ? "99+" : UnreadNotificationCount.ToString(CultureInfo.InvariantCulture);

    public string NetworkStatusText
    {
        get => _networkStatusText;
        private set => SetProperty(ref _networkStatusText, value);
    }

    public bool IsNetworkMetered
    {
        get => _isNetworkMetered;
        private set => SetProperty(ref _isNetworkMetered, value);
    }

    /// <summary>Aggregate completion (0–100) of the transfers that are currently running.</summary>
    public double TransferProgressPercent
    {
        get => _transferProgressPercent;
        private set => SetProperty(ref _transferProgressPercent, value);
    }

    /// <summary>0 = no active transfer, 1 = normal, 2 = all active transfers paused.</summary>
    public int TaskbarProgressState
    {
        get => _taskbarProgressState;
        private set => SetProperty(ref _taskbarProgressState, value);
    }

    public string TrayTooltipText
    {
        get => _trayTooltipText;
        private set => SetProperty(ref _trayTooltipText, value);
    }

    public bool IsDualPane
    {
        get => _isDualPane;
        private set => SetProperty(ref _isDualPane, value);
    }

    public string SecondaryPath
    {
        get => _secondaryPath;
        private set
        {
            if (SetProperty(ref _secondaryPath, value))
            {
                OnPropertyChanged(nameof(SecondaryDisplayPath));
                OnPropertyChanged(nameof(CanSecondaryGoUp));
            }
        }
    }

    public string SecondaryDisplayPath => string.IsNullOrEmpty(SecondaryPath) ? "OneDrive" : "OneDrive / " + SecondaryPath.Replace("/", " / ");

    public bool CanSecondaryGoUp => !string.IsNullOrEmpty(SecondaryPath);

    public bool IsSecondaryEmpty => SecondaryItems.Count == 0 && !_isLoadingSecondary;

    public string SecondaryStatusText => _isLoadingSecondary
        ? "正在加载…"
        : SecondaryItems.Count == 0 ? "此文件夹为空" : $"{SecondaryItems.Count} 个项目";

    public int FilterKindIndex
    {
        get => _filterKindIndex;
        set
        {
            if (SetProperty(ref _filterKindIndex, Math.Clamp(value, 0, FilterKindKeys.Length - 1)))
            {
                RaiseFilterSummary();
            }
        }
    }

    public int FilterTimeIndex
    {
        get => _filterTimeIndex;
        set
        {
            if (SetProperty(ref _filterTimeIndex, Math.Clamp(value, 0, FilterTimeKeys.Length - 1)))
            {
                RaiseFilterSummary();
            }
        }
    }

    public string FilterMinSizeMB
    {
        get => _filterMinSizeMB;
        set
        {
            if (SetProperty(ref _filterMinSizeMB, value ?? string.Empty))
            {
                RaiseFilterSummary();
            }
        }
    }

    public string FilterMaxSizeMB
    {
        get => _filterMaxSizeMB;
        set
        {
            if (SetProperty(ref _filterMaxSizeMB, value ?? string.Empty))
            {
                RaiseFilterSummary();
            }
        }
    }

    public SearchFilter CurrentSearchFilter => new()
    {
        Kind = FilterKindKeys[Math.Clamp(FilterKindIndex, 0, FilterKindKeys.Length - 1)],
        TimeRange = FilterTimeKeys[Math.Clamp(FilterTimeIndex, 0, FilterTimeKeys.Length - 1)],
        MinSizeBytes = ParseMegabytes(FilterMinSizeMB),
        MaxSizeBytes = ParseMegabytes(FilterMaxSizeMB)
    };

    public bool HasActiveSearchFilter => !CurrentSearchFilter.IsDefault;

    public string SearchFilterSummary
    {
        get
        {
            var filter = CurrentSearchFilter;
            if (filter.IsDefault)
            {
                return "未启用高级筛选";
            }

            var parts = new List<string>();
            if (!string.Equals(filter.Kind, "all", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add("类型：" + FileCategories.DisplayName(FileCategories.FromFilterKey(filter.Kind) ?? FileCategory.Other));
            }

            if (!string.Equals(filter.TimeRange, "any", StringComparison.OrdinalIgnoreCase))
            {
                parts.Add(FilterTimeLabel(FilterTimeIndex));
            }

            if (filter.MinSizeBytes > 0)
            {
                parts.Add("≥ " + FileSizeFormatter.Format(filter.MinSizeBytes));
            }

            if (filter.MaxSizeBytes > 0)
            {
                parts.Add("≤ " + FileSizeFormatter.Format(filter.MaxSizeBytes));
            }

            return "筛选：" + string.Join(" · ", parts);
        }
    }

    private string _commandPaletteHint = string.Empty;

    public string CommandPaletteHint => _commandPaletteHint;

    public AsyncRelayCommand<AccountItemViewModel> SwitchAccountCommand { get; private set; } = null!;
    public AsyncRelayCommand AddAccountCommand { get; private set; } = null!;
    public AsyncRelayCommand<PinnedItemViewModel> OpenPinnedCommand { get; private set; } = null!;
    public RelayCommand<PinnedItemViewModel> RemovePinnedCommand { get; private set; } = null!;
    public AsyncRelayCommand AddToQuickAccessCommand { get; private set; } = null!;
    public AsyncRelayCommand ApplyAdvancedFilterCommand { get; private set; } = null!;
    public AsyncRelayCommand ClearAdvancedFilterCommand { get; private set; } = null!;
    public AsyncRelayCommand SaveCurrentSearchCommand { get; private set; } = null!;
    public AsyncRelayCommand<SavedSearchItemViewModel> RunSavedSearchCommand { get; private set; } = null!;
    public AsyncRelayCommand<SavedSearchItemViewModel> DeleteSavedSearchCommand { get; private set; } = null!;
    public AsyncRelayCommand NewTabCommand { get; private set; } = null!;
    public AsyncRelayCommand<WorkspaceTabViewModel> CloseTabCommand { get; private set; } = null!;
    public AsyncRelayCommand<WorkspaceTabViewModel> SwitchTabCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleDualPaneCommand { get; private set; } = null!;
    public AsyncRelayCommand SecondaryGoUpCommand { get; private set; } = null!;
    public AsyncRelayCommand SecondaryRefreshCommand { get; private set; } = null!;
    public AsyncRelayCommand CopyFromSecondaryCommand { get; private set; } = null!;
    public AsyncRelayCommand MoveFromSecondaryCommand { get; private set; } = null!;
    public AsyncRelayCommand CopyToSecondaryCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenStorageAnalysisCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenDuplicateCleanupCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenSyncHistoryCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenShareOverviewCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenNotificationCenterCommand { get; private set; } = null!;
    public AsyncRelayCommand BatchRenameCommand { get; private set; } = null!;
    public AsyncRelayCommand ExtractArchiveCommand { get; private set; } = null!;
    public AsyncRelayCommand OpenCommandPaletteCommand { get; private set; } = null!;
    public AsyncRelayCommand UploadScreenshotCommand { get; private set; } = null!;
    public AsyncRelayCommand UploadClipboardImageCommand { get; private set; } = null!;
    public AsyncRelayCommand ToggleUploadWidgetCommand { get; private set; } = null!;
    public RelayCommand RefreshNetworkStatusCommand { get; private set; } = null!;

    /// <summary>Called from the main constructor right after the core services are created.</summary>
    private void InitializeFeatureServices(
        IOneDriveClient client,
        INetworkMonitor? networkMonitor,
        IIdleStateProvider? idleProvider,
        SyncHistoryStore? syncHistory,
        SyncBackupStore? syncBackups,
        ArchiveService? archiveService)
    {
        _networkMonitor = networkMonitor ?? new SystemNetworkMonitor();
        _idleProvider = idleProvider ?? new AlwaysIdleProvider();
        _networkGate = new NetworkTransferGate(_networkMonitor, () => _settings.NetworkPolicy);
        _networkMonitor.Changed += OnNetworkMonitorChanged;
        _syncHistory = syncHistory;
        _syncBackups = syncBackups;
        _archiveService = archiveService ?? new ArchiveService();
        _storageAnalysis = new StorageAnalysisService(client);
        _auth.AccountsChanged += OnAuthAccountsChanged;
        _auth.ActiveAccountChanged += OnAuthAccountsChanged;

        SwitchAccountCommand = new AsyncRelayCommand<AccountItemViewModel>(SwitchAccountAsync);
        AddAccountCommand = new AsyncRelayCommand(AddAccountAsync);
        OpenPinnedCommand = new AsyncRelayCommand<PinnedItemViewModel>(OpenPinnedAsync);
        RemovePinnedCommand = new RelayCommand<PinnedItemViewModel>(RemovePinned);
        AddToQuickAccessCommand = new AsyncRelayCommand(AddToQuickAccessAsync);
        ApplyAdvancedFilterCommand = new AsyncRelayCommand(ApplyAdvancedFilterAsync);
        ClearAdvancedFilterCommand = new AsyncRelayCommand(ClearAdvancedFilterAsync);
        SaveCurrentSearchCommand = new AsyncRelayCommand(SaveCurrentSearchAsync);
        RunSavedSearchCommand = new AsyncRelayCommand<SavedSearchItemViewModel>(RunSavedSearchAsync);
        DeleteSavedSearchCommand = new AsyncRelayCommand<SavedSearchItemViewModel>(DeleteSavedSearchAsync);
        NewTabCommand = new AsyncRelayCommand(NewTabAsync);
        CloseTabCommand = new AsyncRelayCommand<WorkspaceTabViewModel>(CloseTabAsync);
        SwitchTabCommand = new AsyncRelayCommand<WorkspaceTabViewModel>(SwitchTabAsync);
        ToggleDualPaneCommand = new AsyncRelayCommand(ToggleDualPaneAsync);
        SecondaryGoUpCommand = new AsyncRelayCommand(SecondaryGoUpAsync);
        SecondaryRefreshCommand = new AsyncRelayCommand(LoadSecondaryAsync);
        CopyFromSecondaryCommand = new AsyncRelayCommand(CopyFromSecondaryToActiveAsync);
        MoveFromSecondaryCommand = new AsyncRelayCommand(MoveFromSecondaryToActiveAsync);
        CopyToSecondaryCommand = new AsyncRelayCommand(CopyFromActiveToSecondaryAsync);
        OpenStorageAnalysisCommand = new AsyncRelayCommand(OpenStorageAnalysisAsync);
        OpenDuplicateCleanupCommand = new AsyncRelayCommand(OpenDuplicateCleanupAsync);
        OpenSyncHistoryCommand = new AsyncRelayCommand(OpenSyncHistoryAsync);
        OpenShareOverviewCommand = new AsyncRelayCommand(OpenShareOverviewAsync);
        OpenNotificationCenterCommand = new AsyncRelayCommand(OpenNotificationCenterAsync);
        BatchRenameCommand = new AsyncRelayCommand(BatchRenameAsync);
        ExtractArchiveCommand = new AsyncRelayCommand(ExtractSelectedArchiveAsync);
        OpenCommandPaletteCommand = new AsyncRelayCommand(OpenCommandPaletteAsync);
        UploadScreenshotCommand = new AsyncRelayCommand(UploadScreenshotAsync);
        UploadClipboardImageCommand = new AsyncRelayCommand(UploadClipboardImageAsync);
        ToggleUploadWidgetCommand = new AsyncRelayCommand(ToggleUploadWidgetAsync);
        RefreshNetworkStatusCommand = new RelayCommand(() => _networkMonitor.Refresh());
    }

    /// <summary>Called from InitializeAsync after settings have been loaded.</summary>
    private void InitializeFeatureState()
    {
        LoadPinnedItems();
        LoadSavedSearches();
        LoadNotifications();
        RebuildAccounts();
        ApplyNetworkPresentation(_networkMonitor.Current);
        EnsureInitialTab();
        RaiseTransferProgressProperties();
    }

    // ── 网络条件感知 ────────────────────────────────────────────────────────────

    private void OnNetworkMonitorChanged(object? sender, NetworkSnapshot snapshot)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyNetworkChange(snapshot);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplyNetworkChange(snapshot));
        }
    }

    private void ApplyNetworkPresentation(NetworkSnapshot snapshot)
    {
        _networkSnapshot = snapshot;
        NetworkStatusText = snapshot.IsOnline ? snapshot.DisplayText : "离线";
        IsNetworkMetered = snapshot.IsOnline && (snapshot.IsMetered || snapshot.OverDataLimit || snapshot.IsRoaming);
    }

    private void ApplyNetworkChange(NetworkSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        ApplyNetworkPresentation(snapshot);
        var policy = _settings.NetworkPolicy;
        if (!policy.CanTransfer(snapshot))
        {
            foreach (var transfer in AllTransfers())
            {
                if (transfer.IsRunning && !transfer.IsFailed && !transfer.IsPaused)
                {
                    transfer.Pause();
                    _networkPausedTransfers.Add(transfer);
                }
            }

            if (IsSignedIn)
            {
                StatusText = policy.DescribeTransferBlock(snapshot);
            }
        }
        else
        {
            foreach (var transfer in _networkPausedTransfers.ToList())
            {
                _networkPausedTransfers.Remove(transfer);
                if (transfer.IsRunning && transfer.IsPaused)
                {
                    transfer.Resume();
                }
            }
        }
    }

    /// <summary>Waits until the network policy allows transfers; running transfer shows the reason.</summary>
    private async Task<bool> EnsureTransferNetworkAsync(TransferItemViewModel transfer)
    {
        if (_networkGate.IsAllowed)
        {
            return true;
        }

        var policy = _settings.NetworkPolicy;
        transfer.Status = "等待网络 · " + policy.DescribeTransferBlock(_networkMonitor.Current);
        StatusText = transfer.Status;
        await _networkGate.WaitUntilAllowedAsync().ConfigureAwait(true);
        transfer.Status = transfer.IsUpload ? "继续上传" : "继续下载";
        return true;
    }

    private bool CanSyncByNetwork(out string reason)
    {
        var snapshot = _networkMonitor.Current;
        var policy = _settings.NetworkPolicy;
        var isIdle = _idleProvider.IsIdle(TimeSpan.FromMinutes(3));
        if (policy.CanSync(snapshot, isIdle))
        {
            reason = string.Empty;
            return true;
        }

        reason = policy.DescribeSyncBlock(snapshot, isIdle);
        return false;
    }

    /// <summary>Applies the retention settings to the local sync journal and rollback backups.</summary>
    private void PruneSyncHistory()
    {
        try
        {
            _syncHistory?.PruneRuns(_settings.SyncHistoryKeepRuns);
            if (_syncBackups is not null)
            {
                var remainingRuns = _syncHistory?.ListRuns(null, 500).Select(run => run.Id).ToList() ?? [];
                var maxBytes = Math.Max(1, _settings.SyncBackupMaxMB) * 1024L * 1024L;
                _syncBackups.Prune(remainingRuns, _settings.SyncBackupKeepRuns, maxBytes);
            }
        }
        catch (Exception ex)
        {
            AppLog.Info("Sync history pruning failed: " + ex.GetType().Name);
        }
    }

    private IEnumerable<TransferItemViewModel> AllTransfers() => DownloadTransfers.Concat(UploadTransfers);

    private void RaiseTransferProgressProperties()
    {
        var active = AllTransfers().Where(transfer => transfer.IsRunning && !transfer.IsFailed).ToList();
        var overall = active.Count == 0 ? 0d : active.Average(transfer => transfer.Progress);
        var state = active.Count == 0 ? 0 : active.All(transfer => transfer.IsPaused) ? 2 : 1;
        if (Math.Abs(overall - _transferProgressPercent) > 0.005 || state != _taskbarProgressState)
        {
            _transferProgressPercent = overall;
            _taskbarProgressState = state;
            OnPropertyChanged(nameof(TransferProgressPercent));
            OnPropertyChanged(nameof(TaskbarProgressState));
        }

        var tooltip = _settings.TrayProgressEnabled && active.Count > 0
            ? $"BetterOneDrive — 正在传输 {overall:0}% · {active.Count} 个任务"
            : "BetterOneDrive";
        if (!string.Equals(tooltip, _trayTooltipText, StringComparison.Ordinal))
        {
            _trayTooltipText = tooltip;
            OnPropertyChanged(nameof(TrayTooltipText));
        }
    }

    // ── 多账号 ─────────────────────────────────────────────────────────────────

    private void OnAuthAccountsChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            RebuildAccounts();
        });
    }

    private void RebuildAccounts()
    {
        Accounts.Clear();
        foreach (var account in _auth.Accounts.OrderByDescending(account => account.LastUsedAt))
        {
            var item = new AccountItemViewModel(account, account.Id == _auth.ActiveAccountId);
            item.SwitchCommand = new AsyncRelayCommand(() => SwitchAccountAsync(item));
            Accounts.Add(item);
        }

        OnPropertyChanged(nameof(HasMultipleAccounts));
        OnPropertyChanged(nameof(CanManageAccounts));
    }

    private async Task SwitchAccountAsync(AccountItemViewModel? account)
    {
        if (account is null || IsBusy || account.Id == _auth.ActiveAccountId)
        {
            return;
        }

        IsBusy = true;
        try
        {
            StatusText = $"正在切换到 {account.DisplayName}…";
            if (!await _auth.SwitchAccountAsync(account.Id))
            {
                return;
            }

            ResetAccountScopedUi();
            RebuildAccounts();
            if (_auth.IsSignedIn)
            {
                IsSignedIn = true;
                await LoadDriveAsync();
                await SelectSectionAsync(FilesSection);
                StatusText = $"已切换到 {AccountName}";
            }
            else
            {
                IsSignedIn = false;
                StatusText = "该账号的登录已失效，请重新登录";
                await Login.InitializeAsync(forceRefresh: true);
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

    private async Task AddAccountAsync()
    {
        if (!_auth.SupportsMultipleAccounts)
        {
            await _dialogs.ShowMessageAsync("多账号", "当前平台暂不支持同时保存多个账号。");
            return;
        }

        if (_auth.BeginAddAccount() is null)
        {
            return;
        }

        IsSignedIn = false;
        StatusText = "请登录要添加的 Microsoft 账户";
        await Login.InitializeAsync(forceRefresh: true);
    }

    private void ResetAccountScopedUi()
    {
        ClearFolderCache();
        _allItems.Clear();
        Items.Clear();
        Breadcrumbs.Clear();
        SelectedItem = null;
        _isSearchResults = false;
        _currentSectionKey = FilesSection;
        CurrentSectionTitle = "我的文件";
        CurrentFolderPath = string.Empty;
        PathInput = string.Empty;
        _backHistory.Clear();
        _forwardHistory.Clear();
        SecondaryItems.Clear();
        SecondaryPath = string.Empty;
        SecondarySelectedItems.Clear();
        IsDualPane = false;
        _ = PhotoLibrary.RefreshAfterExternalSettingsAsync();
    }

    // ── 快速访问（固定文件夹 / 文件） ───────────────────────────────────────────

    private void LoadPinnedItems()
    {
        PinnedItems.Clear();
        foreach (var entry in _settings.PinnedItems.OrderBy(entry => entry.AddedAt))
        {
            PinnedItems.Add(new PinnedItemViewModel(entry));
        }

        OnPropertyChanged(nameof(HasPinnedItems));
        OnPropertyChanged(nameof(HasNoPinnedItems));
    }

    private async Task AddToQuickAccessAsync()
    {
        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            StatusText = "请先选择要固定的文件夹或文件";
            return;
        }

        var added = 0;
        foreach (var item in targets)
        {
            var remotePath = ResolveRemoteFolderPath(item);
            if (_settings.PinnedItems.Any(entry => string.Equals(entry.Id, item.Id, StringComparison.OrdinalIgnoreCase)
                                                    && string.Equals(entry.Path, remotePath, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            _settings.PinnedItems.Add(new PinnedEntry
            {
                Id = item.Id,
                Name = item.Name,
                Path = remotePath,
                IsFolder = item.IsFolder,
                AddedAt = DateTimeOffset.Now
            });
            added++;
        }

        if (added > 0)
        {
            LoadPinnedItems();
            await SaveSettingsAsync();
            StatusText = $"已固定 {added} 个项目到快速访问";
        }
        else
        {
            StatusText = "所选项目已在快速访问中";
        }
    }

    private void RemovePinned(PinnedItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        _settings.PinnedItems.RemoveAll(entry => string.Equals(entry.Id, item.Model.Id, StringComparison.OrdinalIgnoreCase)
                                                  && string.Equals(entry.Path, item.Model.Path, StringComparison.OrdinalIgnoreCase));
        LoadPinnedItems();
        _ = SaveSettingsAsync();
    }

    private async Task OpenPinnedAsync(PinnedItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        try
        {
            await SelectSectionAsync(FilesSection);
            if (item.IsFolder)
            {
                await NavigateToAsync(item.Path);
                return;
            }

            await NavigateToAsync(OneDriveWebPaths.Parent(item.Path));
            var match = Items.FirstOrDefault(candidate => string.Equals(candidate.Id, item.Model.Id, StringComparison.OrdinalIgnoreCase))
                        ?? Items.FirstOrDefault(candidate => string.Equals(candidate.Name, item.Name, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                await OpenItemAsync(match);
            }
            else
            {
                StatusText = "快速访问中的文件已不在原位置";
            }
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
    }

    // ── 保存的搜索与高级筛选 ────────────────────────────────────────────────────

    private void LoadSavedSearches()
    {
        SavedSearches.Clear();
        foreach (var model in _settings.SavedSearches)
        {
            var item = new SavedSearchItemViewModel(model);
            item.RunCommand = new AsyncRelayCommand(() => RunSavedSearchAsync(item));
            item.DeleteCommand = new AsyncRelayCommand(() => DeleteSavedSearchAsync(item));
            SavedSearches.Add(item);
        }

        OnPropertyChanged(nameof(HasSavedSearches));
    }

    private void RaiseFilterSummary()
    {
        OnPropertyChanged(nameof(HasActiveSearchFilter));
        OnPropertyChanged(nameof(SearchFilterSummary));
    }

    private static string FilterTimeLabel(int index) => index switch
    {
        1 => "最近 7 天",
        2 => "最近 30 天",
        3 => "最近 90 天",
        4 => "最近一年",
        _ => "任何时间"
    };

    private static long ParseMegabytes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var normalized = text.Trim().Replace(',', '.');
        return double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var megabytes) && megabytes > 0
            ? (long)Math.Round(megabytes * 1024d * 1024d)
            : 0;
    }

    private async Task ApplyAdvancedFilterAsync()
    {
        if (_isSearchResults)
        {
            ApplyFilter();
            StatusText = $"筛选后 {Items.Count} 个项目";
            return;
        }

        if (!string.IsNullOrWhiteSpace(SearchText))
        {
            await SearchGlobalAsync();
            return;
        }

        StatusText = "请先输入搜索关键词，或从“保存的搜索”中运行一个搜索";
    }

    private async Task ClearAdvancedFilterAsync()
    {
        FilterKindIndex = 0;
        FilterTimeIndex = 0;
        FilterMinSizeMB = string.Empty;
        FilterMaxSizeMB = string.Empty;
        if (_isSearchResults)
        {
            ApplyFilter();
            StatusText = $"已清除筛选 · {Items.Count} 个项目";
        }

        await Task.CompletedTask;
    }

    private async Task SaveCurrentSearchAsync()
    {
        var query = SearchText.Trim();
        if (query.Length == 0)
        {
            await _dialogs.ShowMessageAsync("保存搜索", "保存的搜索需要一个关键词。请先在搜索框输入关键词，再按 Enter 搜索。");
            return;
        }

        var suggested = query.Length > 24 ? query[..24] : query;
        var name = await _dialogs.PromptTextAsync("保存当前搜索", "输入名称，之后可以在“保存的搜索”中一键运行。", suggested, "搜索名称");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var filter = CurrentSearchFilter;
        _settings.SavedSearches.RemoveAll(value => string.Equals(value.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        _settings.SavedSearches.Insert(0, new SavedSearchSetting
        {
            Name = name.Trim(),
            Query = query,
            Kind = filter.Kind,
            TimeRange = filter.TimeRange,
            MinSizeBytes = filter.MinSizeBytes,
            MaxSizeBytes = filter.MaxSizeBytes
        });
        LoadSavedSearches();
        await SaveSettingsAsync();
        StatusText = $"已保存搜索“{name.Trim()}”";
    }

    private async Task RunSavedSearchAsync(SavedSearchItemViewModel? item)
    {
        if (item is null || IsBusy)
        {
            return;
        }

        var model = item.Model;
        SearchText = model.Query;
        FilterKindIndex = Math.Max(0, Array.IndexOf(FilterKindKeys, string.IsNullOrWhiteSpace(model.Kind) ? "all" : model.Kind));
        FilterTimeIndex = Math.Max(0, Array.IndexOf(FilterTimeKeys, string.IsNullOrWhiteSpace(model.TimeRange) ? "any" : model.TimeRange));
        FilterMinSizeMB = model.MinSizeBytes > 0 ? (model.MinSizeBytes / 1048576d).ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        FilterMaxSizeMB = model.MaxSizeBytes > 0 ? (model.MaxSizeBytes / 1048576d).ToString("0.###", CultureInfo.InvariantCulture) : string.Empty;
        await SearchGlobalAsync();
    }

    private async Task DeleteSavedSearchAsync(SavedSearchItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        var confirmed = await _dialogs.ConfirmAsync("删除保存的搜索", $"删除“{item.Name}”？", "删除", destructive: true);
        if (!confirmed)
        {
            return;
        }

        _settings.SavedSearches.RemoveAll(value => ReferenceEquals(value, item.Model) || value.Id == item.Model.Id);
        LoadSavedSearches();
        await SaveSettingsAsync();
    }

    // ── 多标签页与双窗格 ───────────────────────────────────────────────────────

    private void EnsureInitialTab()
    {
        if (Tabs.Count == 0)
        {
            var tab = new WorkspaceTabViewModel { IsActive = true, Title = CurrentSectionTitle };
            Tabs.Add(tab);
            _activeTab = tab;
        }
    }

    /// <summary>Refreshes the active tab label and saved location after navigation.</summary>
    private void SyncActiveTabState()
    {
        if (_activeTab is null)
        {
            return;
        }

        _activeTab.SectionKey = _currentSectionKey;
        _activeTab.FolderPath = CurrentFolderPath;
        _activeTab.Search = SearchText;
        _activeTab.Title = _currentSectionKey switch
        {
            FilesSection => string.IsNullOrEmpty(CurrentFolderPath)
                ? "我的文件"
                : OneDriveWebPaths.LeafName(CurrentFolderPath),
            SearchSection => "搜索：" + SearchText.Trim(),
            _ => CurrentSectionTitle
        };
    }

    private async Task NewTabAsync()
    {
        if (IsBusy)
        {
            return;
        }

        SyncActiveTabState();
        var tab = new WorkspaceTabViewModel
        {
            SectionKey = FilesSection,
            FolderPath = string.Empty,
            Title = "我的文件"
        };
        Tabs.Add(tab);
        await SwitchTabAsync(tab);
    }

    private async Task SwitchTabAsync(WorkspaceTabViewModel? tab)
    {
        if (tab is null || IsBusy || ReferenceEquals(tab, _activeTab))
        {
            return;
        }

        SyncActiveTabState();
        foreach (var candidate in Tabs)
        {
            candidate.IsActive = ReferenceEquals(candidate, tab);
        }

        _activeTab = tab;
        await RestoreTabAsync(tab);
    }

    private async Task CloseTabAsync(WorkspaceTabViewModel? tab)
    {
        if (tab is null || Tabs.Count <= 1)
        {
            return;
        }

        var index = Tabs.IndexOf(tab);
        Tabs.Remove(tab);
        if (!ReferenceEquals(tab, _activeTab))
        {
            return;
        }

        var next = Tabs[Math.Clamp(index - 1, 0, Tabs.Count - 1)];
        foreach (var candidate in Tabs)
        {
            candidate.IsActive = ReferenceEquals(candidate, next);
        }

        _activeTab = next;
        await RestoreTabAsync(next);
    }

    private async Task RestoreTabAsync(WorkspaceTabViewModel tab)
    {
        try
        {
            SearchText = tab.Search;
            if (string.Equals(tab.SectionKey, FilesSection, StringComparison.Ordinal) || string.IsNullOrEmpty(tab.SectionKey))
            {
                await SelectSectionAsync(FilesSection);
                await NavigateToAsync(tab.FolderPath);
            }
            else if (string.Equals(tab.SectionKey, SearchSection, StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(tab.Search))
            {
                await SearchGlobalAsync();
            }
            else
            {
                await SelectSectionAsync(tab.SectionKey);
            }
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
    }

    private async Task ToggleDualPaneAsync()
    {
        if (!IsDualPane)
        {
            if (string.IsNullOrEmpty(SecondaryPath))
            {
                SecondaryPath = CurrentFolderPath;
            }

            IsDualPane = true;
            await LoadSecondaryAsync();
        }
        else
        {
            IsDualPane = false;
            SecondaryItems.Clear();
            OnPropertyChanged(nameof(IsSecondaryEmpty));
            OnPropertyChanged(nameof(SecondaryStatusText));
        }
    }

    public async Task LoadSecondaryAsync()
    {
        if (!IsSignedIn || !IsDualPane)
        {
            return;
        }

        _isLoadingSecondary = true;
        OnPropertyChanged(nameof(IsSecondaryEmpty));
        OnPropertyChanged(nameof(SecondaryStatusText));
        try
        {
            var items = await _client.GetChildrenAsync(SecondaryPath);
            SecondaryItems.Clear();
            foreach (var item in items.OrderBy(item => item.IsFile).ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
            {
                var vm = new DriveItemViewModel(item, string.IsNullOrEmpty(SecondaryPath) ? "我的文件" : "我的文件\\" + SecondaryPath.Replace("/", "\\"));
                ApplyLocalMetadataTo(vm);
                SecondaryItems.Add(vm);
            }

            SecondarySelectedItems.Clear();
        }
        catch (Exception ex)
        {
            SetError(UserFacingError.From(ex));
        }
        finally
        {
            _isLoadingSecondary = false;
            OnPropertyChanged(nameof(IsSecondaryEmpty));
            OnPropertyChanged(nameof(SecondaryStatusText));
        }
    }

    private void ApplyLocalMetadataTo(DriveItemViewModel item)
    {
        var favorites = _settings.FavoriteIds.ToHashSet(StringComparer.OrdinalIgnoreCase);
        _settings.Tags.TryGetValue(item.Id, out var tag);
        item.ApplyLocalMetadata(favorites.Contains(item.Id), tag);
    }

    public async Task OpenSecondaryItemAsync(DriveItemViewModel? item)
    {
        if (item is null)
        {
            return;
        }

        if (item.IsFolder)
        {
            SecondaryPath = OneDriveWebPaths.Combine(SecondaryPath, item.Name);
            await LoadSecondaryAsync();
        }
        else
        {
            StatusText = "右侧窗格用于浏览和复制；文件预览请在左侧主窗格打开";
        }
    }

    private async Task SecondaryGoUpAsync()
    {
        if (string.IsNullOrEmpty(SecondaryPath))
        {
            return;
        }

        SecondaryPath = OneDriveWebPaths.Parent(SecondaryPath);
        await LoadSecondaryAsync();
    }

    private readonly List<DriveItemViewModel> SecondarySelectedItems = [];

    public void SetSecondarySelection(IEnumerable<DriveItemViewModel> selected)
    {
        SecondarySelectedItems.Clear();
        SecondarySelectedItems.AddRange(selected);
        CopyFromSecondaryCommand.NotifyCanExecuteChanged();
    }

    private async Task CopyFromSecondaryToActiveAsync()
    {
        if (!IsSignedIn || _currentSectionKey != FilesSection || SecondarySelectedItems.Count == 0)
        {
            return;
        }

        await TransferBetweenPanesAsync(SecondarySelectedItems.ToList(), CurrentFolderPath, move: false);
        await LoadSecondaryAsync();
    }

    private async Task MoveFromSecondaryToActiveAsync()
    {
        if (!IsSignedIn || _currentSectionKey != FilesSection || SecondarySelectedItems.Count == 0)
        {
            return;
        }

        await TransferBetweenPanesAsync(SecondarySelectedItems.ToList(), CurrentFolderPath, move: true);
        await LoadSecondaryAsync();
    }

    private async Task CopyFromActiveToSecondaryAsync()
    {
        if (!IsSignedIn || !IsDualPane)
        {
            return;
        }

        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            return;
        }

        await TransferBetweenPanesAsync(targets, SecondaryPath, move: false);
        await LoadSecondaryAsync();
    }

    private async Task TransferBetweenPanesAsync(IReadOnlyList<DriveItemViewModel> items, string targetFolder, bool move)
    {
        IsBusy = true;
        var succeeded = 0;
        try
        {
            foreach (var item in items)
            {
                try
                {
                    if (move)
                    {
                        await _client.MoveAsync(item.Id, targetFolder);
                    }
                    else
                    {
                        await _client.CopyAsync(item.Id, targetFolder);
                    }

                    succeeded++;
                }
                catch (Exception ex)
                {
                    SetError(UserFacingError.From(ex));
                }
            }
        }
        finally
        {
            IsBusy = false;
        }

        if (succeeded > 0)
        {
            ClearFolderCache();
            StatusText = move
                ? $"已移动 {succeeded} 个项目到“{targetFolder}”"
                : $"已复制 {succeeded} 个项目到“{targetFolder}”";
            if (move && _currentSectionKey == FilesSection)
            {
                await LoadSectionAsync();
            }
        }
    }

    // ── 扩展窗口命令 ───────────────────────────────────────────────────────────

    private async Task OpenStorageAnalysisAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        await _dialogs.ShowStorageAnalysisAsync(_storageAnalysis, string.Empty);
    }

    private async Task OpenDuplicateCleanupAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        await _dialogs.ShowDuplicateCleanupAsync(_storageAnalysis, _client, string.Empty);
        ClearFolderCache();
    }

    private async Task OpenSyncHistoryAsync()
    {
        if (_syncHistory is null || _syncBackups is null)
        {
            await _dialogs.ShowMessageAsync("同步历史", "当前运行环境没有启用同步历史记录。");
            return;
        }

        await _dialogs.ShowSyncHistoryAsync(_syncHistory, _syncBackups, _client, () =>
        {
            StatusText = "同步回滚完成，正在刷新同步文件夹";
            _ = SaveSettingsAsync();
        });
        ApplySettingsAfterExternalChange();
    }

    private void ApplySettingsAfterExternalChange()
    {
        LoadSyncFolders();
    }

    private async Task OpenShareOverviewAsync()
    {
        await _dialogs.ShowShareOverviewAsync(_client, _settings, SaveSettingsAsync);
    }

    private async Task OpenNotificationCenterAsync()
    {
        foreach (var notification in _settings.Notifications)
        {
            notification.IsRead = true;
        }

        await _dialogs.ShowNotificationCenterAsync(_settings, SaveSettingsAsync);
        LoadNotifications();
    }

    private void RecordShareLink(DriveItemViewModel item, ShareLink link)
    {
        if (link.Link is null)
        {
            return;
        }

        _settings.ShareLinks.RemoveAll(record => string.Equals(record.Id, link.Id, StringComparison.OrdinalIgnoreCase));
        _settings.ShareLinks.Insert(0, new ShareLinkRecord
        {
            Id = link.Id,
            ItemId = item.Id,
            ItemName = item.Name,
            Url = link.Link.WebUrl ?? string.Empty,
            Type = link.Link.Type ?? "view",
            Scope = link.Link.Scope ?? "anonymous",
            CreatedAt = DateTimeOffset.Now
        });
        if (_settings.ShareLinks.Count > 500)
        {
            _settings.ShareLinks.RemoveRange(500, _settings.ShareLinks.Count - 500);
        }

        _ = SaveSettingsAsync();
    }

    private async Task BatchRenameAsync()
    {
        if (!IsSignedIn || IsBusy)
        {
            return;
        }

        var targets = GetSelectedTargets();
        if (targets.Count == 0)
        {
            StatusText = "请先选择要重命名的文件";
            return;
        }

        var items = targets.Select(item => new BatchRenameItem(item.Id, item.Name)).ToList();
        var renamed = await _dialogs.ShowBatchRenameAsync(_client, items);
        if (renamed > 0)
        {
            ClearFolderCache();
            await LoadSectionAsync();
            StatusText = $"已重命名 {renamed} 个文件";
        }
    }

    private async Task ExtractSelectedArchiveAsync()
    {
        if (!IsSignedIn || IsBusy)
        {
            return;
        }

        var targets = GetSelectedTargets();
        var item = targets.Count == 1 ? targets[0] : SelectedItem;
        if (item is null || item.IsFolder)
        {
            await _dialogs.ShowMessageAsync("解压到 OneDrive", "请选择一个压缩包文件（ZIP / RAR / 7Z / TAR 等）。");
            return;
        }

        if (!ArchiveService.IsSupported(item.Name))
        {
            await _dialogs.ShowMessageAsync("解压到 OneDrive", $"“{item.Name}”不是受支持的压缩包格式。支持 ZIP、RAR、7Z、TAR、TGZ、GZ、BZ2、XZ。");
            return;
        }

        var destinationFolder = _currentSectionKey == FilesSection ? CurrentFolderPath : string.Empty;
        var folderName = Path.GetFileNameWithoutExtension(item.Name);
        var remoteFolder = OneDriveWebPaths.Combine(destinationFolder, SafeLocalName(folderName));
        var confirmed = await _dialogs.ConfirmAsync(
            "解压到 OneDrive",
            $"将把“{item.Name}”解压到 OneDrive 的“{remoteFolder}”文件夹。\n\n会先下载压缩包到本机临时目录，解压后逐个上传，完成后自动清理临时文件。",
            "解压并上传");
        if (!confirmed)
        {
            return;
        }

        var tempRoot = Path.Combine(Path.GetTempPath(), "BetterOneDrive", "extract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        IsBusy = true;
        try
        {
            StatusText = $"正在下载压缩包 {item.Name}…";
            var archivePath = Path.Combine(tempRoot, "archive" + Path.GetExtension(item.Name));
            await _client.DownloadAsync(item.Id, archivePath);
            StatusText = $"正在解压 {item.Name}…";
            var extractedDir = Path.Combine(tempRoot, "content");
            var result = await _archiveService.ExtractToDirectoryAsync(archivePath, extractedDir);
            if (result.FileCount == 0)
            {
                await _dialogs.ShowMessageAsync("解压到 OneDrive", "压缩包内没有可解压的文件。");
                return;
            }

            await EnsureRemoteDirectoryAsync(remoteFolder);
            var entries = new List<UploadEntry>();
            var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in result.Files)
            {
                var relative = file.Replace('\\', '/');
                var localPath = Path.Combine(extractedDir, relative.Replace('/', Path.DirectorySeparatorChar));
                entries.Add(new UploadEntry(localPath, OneDriveWebPaths.Combine(remoteFolder, relative), relative));
            }

            foreach (var directory in Directory.GetDirectories(extractedDir, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(extractedDir, directory).Replace('\\', '/');
                directories.Add(OneDriveWebPaths.Combine(remoteFolder, relative));
            }

            foreach (var directory in directories.OrderBy(path => path.Count(character => character == '/')))
            {
                await EnsureRemoteDirectoryAsync(directory);
            }

            StatusText = $"正在上传解压出的 {entries.Count} 个文件…";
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
            gate.Dispose();
            ClearFolderCache();
            await LoadSectionAsync();
            StatusText = $"已解压 {result.FileCount} 个文件到 OneDrive 的“{remoteFolder}”";
            RecordNotification("completed", "解压到 OneDrive 完成", $"{item.Name} → {remoteFolder} · {result.FileCount} 个文件");
        }
        catch (Exception ex)
        {
            SetError("解压到 OneDrive 失败：" + UserFacingError.From(ex));
            RecordNotification("failure", "解压到 OneDrive 失败", item.Name + " · " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            try
            {
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info("Could not clean up the archive extraction directory: " + ex.GetType().Name);
            }
        }
    }

    private async Task OpenCommandPaletteAsync()
    {
        if (!IsSignedIn)
        {
            return;
        }

        await _dialogs.ShowCommandPaletteAsync(BuildPaletteCommands());
    }

    private IReadOnlyList<PaletteCommand> BuildPaletteCommands()
    {
        var commands = new List<PaletteCommand>();
        void Add(string title, string category, string? shortcut, Action action) =>
            commands.Add(new PaletteCommand(title, category, shortcut, action));

        Add("刷新当前视图", "导航", "F5", () => RefreshCommand.Execute(null));
        Add("新建标签页", "导航", "Ctrl+T", () => NewTabCommand.Execute(null));
        Add("打开设置", "导航", "Ctrl+,", () => OpenSettingsCommand.Execute(null));
        Add("上传文件", "传输", "Ctrl+U", () => UploadCommand.Execute(null));
        Add("上传文件夹", "传输", "Ctrl+Shift+U", () => UploadFolderCommand.Execute(null));
        Add("新建文件夹", "文件", "Ctrl+Shift+N", () => NewFolderCommand.Execute(null));
        Add("新建文本文件", "文件", null, () => NewTextFileCommand.Execute(null));
        Add("截图并上传", "快捷入口", "热键", () => UploadScreenshotCommand.Execute(null));
        Add("上传剪贴板图片", "快捷入口", "热键", () => UploadClipboardImageCommand.Execute(null));
        Add("显示 / 隐藏上传投放窗", "快捷入口", null, () => ToggleUploadWidgetCommand.Execute(null));
        Add("固定所选项目到快速访问", "文件", null, () => AddToQuickAccessCommand.Execute(null));
        Add("批量重命名所选文件", "文件", null, () => BatchRenameCommand.Execute(null));
        Add("解压所选压缩包到 OneDrive", "文件", null, () => ExtractArchiveCommand.Execute(null));
        Add("切换双窗格", "导航", null, () => ToggleDualPaneCommand.Execute(null));
        Add("保存当前搜索", "搜索", null, () => SaveCurrentSearchCommand.Execute(null));
        Add("存储空间分析", "清理", null, () => OpenStorageAnalysisCommand.Execute(null));
        Add("重复文件清理", "清理", null, () => OpenDuplicateCleanupCommand.Execute(null));
        Add("同步历史与回滚", "同步", null, () => OpenSyncHistoryCommand.Execute(null));
        Add("我的分享链接", "分享", null, () => OpenShareOverviewCommand.Execute(null));
        Add("通知中心", "通知", null, () => OpenNotificationCenterCommand.Execute(null));
        Add("切换主题", "外观", null, () => ToggleThemeCommand.Execute(null));
        Add("退出登录", "账户", null, () => LogoutCommand.Execute(null));
        return commands;
    }

    // ── 截图 / 剪贴板即传 ───────────────────────────────────────────────────────

    private async Task UploadScreenshotAsync()
    {
        if (!IsSignedIn || _isUploadingQuietImage)
        {
            return;
        }

        try
        {
            var path = await _dialogs.CaptureRegionScreenshotAsync();
            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            await UploadQuickImageAsync(path, "截图");
        }
        catch (Exception ex)
        {
            SetError("截图上传失败：" + UserFacingError.From(ex));
        }
    }

    private async Task UploadClipboardImageAsync()
    {
        if (!IsSignedIn || _isUploadingQuietImage)
        {
            return;
        }

        try
        {
            var path = await _dialogs.TryReadClipboardImageAsync();
            if (string.IsNullOrWhiteSpace(path))
            {
                StatusText = "剪贴板中没有可用的图片";
                return;
            }

            await UploadQuickImageAsync(path, "剪贴板");
        }
        catch (Exception ex)
        {
            SetError("剪贴板图片上传失败：" + UserFacingError.From(ex));
        }
    }

    private async Task UploadQuickImageAsync(string localPath, string prefix)
    {
        _isUploadingQuietImage = true;
        try
        {
            var folder = OneDriveWebPaths.Normalize(string.IsNullOrWhiteSpace(_settings.ScreenshotUploadFolder) ? "截图" : _settings.ScreenshotUploadFolder);
            await EnsureRemoteDirectoryAsync(folder);
            var extension = Path.GetExtension(localPath);
            if (string.IsNullOrWhiteSpace(extension))
            {
                extension = ".png";
            }

            var stem = $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss}";
            var name = stem + extension;
            var existing = await _client.GetChildrenAsync(folder);
            var names = existing.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var index = 2;
            while (names.Contains(name))
            {
                name = $"{stem} ({index++}){extension}";
            }

            var remotePath = OneDriveWebPaths.Combine(folder, name);
            var entry = new UploadEntry(localPath, remotePath, name);
            var transfer = new TransferItemViewModel(name, isUpload: true, source: localPath, destination: remotePath)
            {
                IsRunning = true,
                Status = "准备上传"
            };
            transfer.SetRetryAction(() => ExecuteUploadTransferAsync(entry, transfer, remotePath));
            AddTransfer(transfer);
            await EnsureTransferNetworkAsync(transfer);
            await ExecuteUploadTransferAsync(entry, transfer, remotePath);
            if (transfer.IsFailed)
            {
                return;
            }

            string? shareUrl = null;
            if (_settings.ScreenshotCopyShareLink)
            {
                try
                {
                    var children = await _client.GetChildrenAsync(folder);
                    var uploaded = children.FirstOrDefault(child => string.Equals(child.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (uploaded is not null)
                    {
                        var scope = string.Equals(_settings.ScreenshotShareScope, "organization", StringComparison.OrdinalIgnoreCase)
                            ? "organization"
                            : "anonymous";
                        var link = await _client.CreateShareLinkAsync(uploaded.Id, "view", scope);
                        shareUrl = link.Link?.WebUrl;
                        if (!string.IsNullOrWhiteSpace(shareUrl))
                        {
                            await _dialogs.SetClipboardTextAsync(shareUrl);
                            _settings.ShareLinks.RemoveAll(record => string.Equals(record.Id, link.Id, StringComparison.OrdinalIgnoreCase));
                            _settings.ShareLinks.Insert(0, new ShareLinkRecord
                            {
                                Id = link.Id,
                                ItemId = uploaded.Id,
                                ItemName = uploaded.Name,
                                Url = shareUrl,
                                Type = link.Link?.Type ?? "view",
                                Scope = scope,
                                CreatedAt = DateTimeOffset.Now
                            });
                            await SaveSettingsAsync();
                        }
                    }
                }
                catch (Exception ex)
                {
                    StatusText = "图片已上传，但创建分享链接失败";
                    SetError("图片已上传到 OneDrive，但创建分享链接失败：" + UserFacingError.From(ex));
                }
            }

            StatusText = shareUrl is not null
                ? $"已上传 {name} 并复制分享链接"
                : $"已上传 {name} 到 OneDrive / {folder}";
            RecordNotification("completed", "图片已上传", name + (shareUrl is not null ? " · 已复制分享链接" : string.Empty));
            ClearFolderCache();
            if (_currentSectionKey == FilesSection && string.Equals(OneDriveWebPaths.Parent(remotePath), CurrentFolderPath, StringComparison.OrdinalIgnoreCase))
            {
                await LoadSectionAsync();
            }
        }
        finally
        {
            _isUploadingQuietImage = false;
            try
            {
                if (File.Exists(localPath))
                {
                    File.Delete(localPath);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Info("Could not delete the temporary image: " + ex.GetType().Name);
            }
        }
    }

    private async Task ToggleUploadWidgetAsync()
    {
        await _dialogs.ToggleUploadDropWindowAsync(async paths =>
        {
            if (!IsSignedIn || paths.Count == 0)
            {
                return;
            }

            await UploadPathsAsync(paths);
        });
    }

    // ── 通知中心 ───────────────────────────────────────────────────────────────

    private void LoadNotifications()
    {
        Notifications.Clear();
        foreach (var record in _settings.Notifications.OrderByDescending(record => record.CreatedAt))
        {
            Notifications.Add(new NotificationItemViewModel(record));
        }

        OnPropertyChanged(nameof(HasNotifications));
        OnPropertyChanged(nameof(UnreadNotificationCount));
        OnPropertyChanged(nameof(HasUnreadNotifications));
        OnPropertyChanged(nameof(UnreadNotificationText));
    }

    private void RecordNotification(string kind, string title, string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => RecordNotification(kind, title, message));
            return;
        }

        _settings.Notifications.Insert(0, new NotificationRecord
        {
            Kind = kind,
            Title = title,
            Message = message,
            CreatedAt = DateTimeOffset.Now
        });
        if (_settings.Notifications.Count > 100)
        {
            _settings.Notifications.RemoveRange(100, _settings.Notifications.Count - 100);
        }

        LoadNotifications();
        _ = SaveSettingsAsync();
    }
}
