using Avalonia.Media;
using Avalonia.Media.Imaging;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Web;

namespace BetterOneDrive.UI.Services;

public sealed record CloudFolderSelection(string Path, string Name);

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
