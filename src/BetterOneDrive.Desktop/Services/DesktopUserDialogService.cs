using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;

namespace BetterOneDrive.Desktop.Services;

public sealed class DesktopUserDialogService : IUserDialogService
{
    private readonly IBrowserLauncher _browser = new SystemBrowserLauncher();

    /// <summary>The main window used as the parent for dialogs and pickers.</summary>
    public Window? Owner { get; set; }

    public async Task<string?> PromptTextAsync(
        string title,
        string message,
        string initialValue = "",
        string placeholder = "")
    {
        if (Owner is null)
        {
            return null;
        }

        var dialog = new TextPromptDialog(title, message, initialValue, placeholder);
        return await dialog.ShowDialog<string?>(Owner);
    }

    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string confirmText,
        bool destructive = false)
    {
        if (Owner is null)
        {
            return false;
        }

        var dialog = new ConfirmDialog(title, message, confirmText, destructive);
        return await dialog.ShowDialog<bool>(Owner);
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        if (Owner is null)
        {
            return;
        }

        var dialog = new MessageDialog(title, message);
        await dialog.ShowDialog(Owner);
    }

    public async Task ShowFileDetailsAsync(FileDetailsInfo details)
    {
        if (Owner is null)
        {
            return;
        }

        var window = new FileDetailsWindow(details);
        await window.ShowDialog(Owner);
    }

    public async Task<bool> ShowUserDetailsAsync(string accountName, string quotaText, string appVersion)
    {
        if (Owner is null)
        {
            return false;
        }

        var window = new UserDetailsWindow(accountName, quotaText, appVersion);
        return await window.ShowDialog<bool>(Owner);
    }
    public async Task ShowSettingsAsync(
        IPreviewCacheService cache,
        AppSettings settings,
        string appVersion,
        Func<Task> onChanged)
    {
        if (Owner is null)
        {
            return;
        }

        var dialog = new SettingsWindow(cache, settings, appVersion, onChanged);
        await dialog.ShowDialog(Owner);
    }
    public async Task<string?> PickUploadFolderAsync()
    {
        return await PickFolderAsync("选择要上传的文件夹");
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        if (Owner is null)
        {
            return null;
        }

        var folders = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false
        });

        return folders.Count == 0 ? null : folders[0].TryGetLocalPath();
    }
    public async Task<IReadOnlyList<string>> PickUploadFilesAsync()
    {
        if (Owner is null)
        {
            return Array.Empty<string>();
        }

        var files = await Owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "选择要上传的文件",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("所有文件") { Patterns = ["*.*"] }
            ]
        });

        return files
            .Select(item => item.TryGetLocalPath())
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .ToList();
    }

    public async Task<string?> PickDownloadPathAsync(string suggestedName, string extension)
    {
        if (Owner is null)
        {
            return null;
        }

        var normalized = extension.TrimStart('.');
        IReadOnlyList<FilePickerFileType>? choices = string.IsNullOrWhiteSpace(normalized)
            ? null
            : [new FilePickerFileType($"{normalized.ToUpperInvariant()} 文件") { Patterns = [$"*.{normalized}"] }];

        var file = await Owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "保存下载文件",
            SuggestedFileName = suggestedName,
            DefaultExtension = string.IsNullOrWhiteSpace(normalized) ? null : normalized,
            ShowOverwritePrompt = true,
            FileTypeChoices = choices
        });

        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickDownloadFolderAsync(string suggestedName)
    {
        if (Owner is null)
        {
            return null;
        }

        var folders = await Owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = $"选择“{suggestedName}”的下载位置",
            AllowMultiple = false
        });

        return folders.Count == 0
            ? null
            : folders[0].TryGetLocalPath();
    }
    public async Task<CloudFolderSelection?> PickCloudFolderAsync(IOneDriveClient client, string initialPath)
    {
        if (Owner is null)
        {
            return null;
        }

        var dialog = new CloudFolderPickerWindow(client, initialPath);
        return await dialog.ShowDialog<CloudFolderSelection?>(Owner);
    }
    public async Task ShowSharingAsync(IOneDriveClient client, string itemId, string itemName)
    {
        if (Owner is null)
        {
            return;
        }

        var window = new SharingWindow(client, itemId, itemName);
        await window.ShowDialog(Owner);
    }

    public async Task ShowVersionHistoryAsync(IOneDriveClient client, string itemId, string itemName)
    {
        if (Owner is null)
        {
            return;
        }

        var window = new VersionHistoryWindow(client, itemId, itemName);
        await window.ShowDialog(Owner);
    }

    public async Task<SyncFolderSetting?> EditSyncFolderAsync(
        IOneDriveClient client,
        SyncFolderSetting? existing = null)
    {
        if (Owner is null)
        {
            return null;
        }

        var window = new SyncFolderEditorWindow(client, existing);
        return await window.ShowDialog<SyncFolderSetting?>(Owner);
    }
    public void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Error($"Could not open local path '{path}'.", ex);
        }
    }

    public void Notify(string title, string message)
    {
        try
        {
            var window = new DesktopNotificationWindow(title, message);
            window.Show();
        }
        catch (Exception ex)
        {
            AppLog.Info("Notification display failed: " + ex.GetType().Name);
        }
    }
    public async Task SetClipboardTextAsync(string text)
    {
        if (Owner?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    public void OpenUrl(string url)
    {
        try
        {
            _browser.Open(url);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Could not open URL '{url}'.", ex);
        }
    }
}
