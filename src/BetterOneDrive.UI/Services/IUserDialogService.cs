using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;

namespace BetterOneDrive.UI.Services;

public sealed record CloudFolderSelection(string Path, string Name);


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

    Task<bool> ShowUserDetailsAsync(string accountName, string quotaText, string appVersion);

    Task ShowSettingsAsync(
        IPreviewCacheService cache,
        AppSettings settings,
        string appVersion,
        Func<Task> onChanged);

    Task<IReadOnlyList<string>> PickUploadFilesAsync();

    Task<string?> PickUploadFolderAsync();

    Task<string?> PickFolderAsync(string title);

    Task<string?> PickDownloadPathAsync(string suggestedName, string extension);

    Task<string?> PickDownloadFolderAsync(string suggestedName);

    Task<CloudFolderSelection?> PickCloudFolderAsync(IOneDriveClient client, string initialPath);

    Task ShowSharingAsync(IOneDriveClient client, string itemId, string itemName);

    Task ShowVersionHistoryAsync(IOneDriveClient client, string itemId, string itemName);

    Task<SyncFolderSetting?> EditSyncFolderAsync(
        IOneDriveClient client,
        SyncFolderSetting? existing = null);

    Task SetClipboardTextAsync(string text);

    void OpenUrl(string url);

    void OpenPath(string path);

    void Notify(string title, string message);
}
