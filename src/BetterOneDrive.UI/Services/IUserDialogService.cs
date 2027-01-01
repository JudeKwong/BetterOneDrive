using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Web;

namespace BetterOneDrive.UI.Services;

public sealed record CloudFolderSelection(string Path, string Name);

/// <summary>One file selected for batch renaming.</summary>
public sealed record BatchRenameItem(string Id, string Name);

/// <summary>An executable entry shown in the command palette.</summary>
public sealed record PaletteCommand(string Title, string Category, string? Shortcut, Action Execute);

public sealed record FileDetailsInfo(
    string Name,
    string TypeLabel,
    string DetailLine,
    string SizeText,
    string ModifiedText,
    string CreatedText,
    string Location,
    string? WebUrl,
    bool IsFolder,
    Bitmap? Thumbnail,
    Geometry Icon,
    IBrush IconBrush);


public interface IUserDialogService
{
    Task<string?> PromptTextAsync(
        string title,
        string message,
        string initialValue = "",
        string placeholder = "");

    Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        bool destructive = false);

    Task ShowMessageAsync(string title, string message);

    Task ShowFileDetailsAsync(FileDetailsInfo details);

    Task<bool> ShowUserDetailsAsync(string accountName, string quotaText, string appVersion);

    Task ShowSettingsAsync(
        IPreviewCacheService cache,
        AppSettings settings,
        string appVersion,
        Func<Task> onChanged,
        IPhotoSettingsService? photos = null);

    Task<PhotoAlbumPickResult?> PickPhotoAlbumAsync(IReadOnlyList<PhotoAlbum> albums);

    Task<IReadOnlyList<string>> PickUploadFilesAsync();

    Task<string?> PickUploadFolderAsync();

    Task<string?> PickFolderAsync(string title);

    Task<string?> PickDownloadPathAsync(string suggestedName, string extension);

    Task<string?> PickDownloadFolderAsync(string suggestedName);

    Task<CloudFolderSelection?> PickCloudFolderAsync(IOneDriveClient client, string initialPath);

    Task ShowSharingAsync(IOneDriveClient client, string itemId, string itemName, Action<ShareLink>? onLinkCreated = null);

    Task ShowVersionHistoryAsync(IOneDriveClient client, string itemId, string itemName);

    Task<SyncFolderSetting?> EditSyncFolderAsync(
        IOneDriveClient client,
        SyncFolderSetting? existing = null);

    Task SetClipboardTextAsync(string text);

    void OpenUrl(string url);

    void OpenPath(string path);

    void Notify(string title, string message);

    // ── 扩展功能窗口（Core 服务已在界面层就绪时由桌面壳呈现）──────────────────
    Task ShowStorageAnalysisAsync(StorageAnalysisService service, string rootPath);

    Task ShowDuplicateCleanupAsync(StorageAnalysisService service, IOneDriveClient client, string rootPath);

    Task ShowSyncHistoryAsync(
        SyncHistoryStore history,
        SyncBackupStore backups,
        IOneDriveClient client,
        Action onRolledBack);

    Task ShowShareOverviewAsync(IOneDriveClient client, AppSettings settings, Func<Task> onChanged);

    Task ShowNotificationCenterAsync(AppSettings settings, Func<Task> onChanged);

    Task<int> ShowBatchRenameAsync(IOneDriveClient client, IReadOnlyList<BatchRenameItem> items);

    Task ShowCommandPaletteAsync(IReadOnlyList<PaletteCommand> commands);

    /// <summary>Opens the region-selection screenshot overlay and returns a temporary PNG path, or null.</summary>
    Task<string?> CaptureRegionScreenshotAsync();

    /// <summary>Saves the clipboard image to a temporary PNG and returns its path, or null when unavailable.</summary>
    Task<string?> TryReadClipboardImageAsync();

    /// <summary>Shows or hides the floating drop target that uploads dropped files.</summary>
    Task ToggleUploadDropWindowAsync(Func<IReadOnlyList<string>, Task> upload);
}
