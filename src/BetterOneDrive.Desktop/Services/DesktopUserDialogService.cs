using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Photos;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Sync;
using BetterOneDrive.Core.Web;
using BetterOneDrive.UI.Services;
using BetterOneDrive.UI.Views.Dialogs;
using Drawing = System.Drawing;
using DrawingImaging = System.Drawing.Imaging;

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
        Func<Task> onChanged,
        IPhotoSettingsService? photos = null)
    {
        if (Owner is null)
        {
            return;
        }

        var dialog = new SettingsWindow(cache, settings, appVersion, onChanged, photos);
        await dialog.ShowDialog(Owner);
    }

    public async Task<PhotoAlbumPickResult?> PickPhotoAlbumAsync(IReadOnlyList<PhotoAlbum> albums)
    {
        if (Owner is null)
        {
            return null;
        }

        return await PhotoAlbumPickerWindow.PickAsync(Owner, albums);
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
    public async Task ShowSharingAsync(IOneDriveClient client, string itemId, string itemName, Action<ShareLink>? onLinkCreated = null)
    {
        if (Owner is null)
        {
            return;
        }

        var window = new SharingWindow(client, itemId, itemName, onLinkCreated);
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

    private UploadDropWindow? _uploadDropWindow;

    public async Task ShowStorageAnalysisAsync(StorageAnalysisService service, string rootPath)
    {
        if (Owner is null)
        {
            return;
        }

        await new StorageAnalysisWindow(service, rootPath).ShowDialog(Owner);
    }

    public async Task ShowDuplicateCleanupAsync(StorageAnalysisService service, IOneDriveClient client, string rootPath)
    {
        if (Owner is null)
        {
            return;
        }

        await new DuplicateCleanupWindow(service, client, rootPath).ShowDialog(Owner);
    }

    public async Task ShowSyncHistoryAsync(
        SyncHistoryStore history,
        SyncBackupStore backups,
        IOneDriveClient client,
        Action onRolledBack)
    {
        if (Owner is null)
        {
            return;
        }

        await new SyncHistoryWindow(history, backups, client, onRolledBack).ShowDialog(Owner);
    }

    public async Task ShowShareOverviewAsync(IOneDriveClient client, AppSettings settings, Func<Task> onChanged)
    {
        if (Owner is null)
        {
            return;
        }

        await new ShareOverviewWindow(client, settings, onChanged).ShowDialog(Owner);
    }

    public async Task ShowNotificationCenterAsync(AppSettings settings, Func<Task> onChanged)
    {
        if (Owner is null)
        {
            return;
        }

        await new NotificationCenterWindow(settings, onChanged).ShowDialog(Owner);
    }

    public async Task<int> ShowBatchRenameAsync(IOneDriveClient client, IReadOnlyList<BatchRenameItem> items)
    {
        if (Owner is null)
        {
            return 0;
        }

        return await new BatchRenameDialog(client, items).ShowDialog<int>(Owner);
    }

    public async Task ShowCommandPaletteAsync(IReadOnlyList<PaletteCommand> commands)
    {
        if (Owner is null)
        {
            return;
        }

        await new CommandPaletteWindow(commands).ShowDialog(Owner);
    }

    public async Task<string?> CaptureRegionScreenshotAsync()
    {
        if (Owner is null || !OperatingSystem.IsWindows())
        {
            return null;
        }

        var primary = Owner.Screens.Primary;
        if (primary is null)
        {
            return null;
        }

        var bounds = primary.Bounds;
        var tempDirectory = Path.Combine(Path.GetTempPath(), "BetterOneDrive", "capture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDirectory);
        var screenPath = Path.Combine(tempDirectory, "screen.png");
        try
        {
            using (var bitmap = new Drawing.Bitmap(bounds.Width, bounds.Height, DrawingImaging.PixelFormat.Format32bppArgb))
            using (var graphics = Drawing.Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(
                    bounds.X,
                    bounds.Y,
                    0,
                    0,
                    new Drawing.Size(bounds.Width, bounds.Height),
                    Drawing.CopyPixelOperation.SourceCopy);
                bitmap.Save(screenPath, DrawingImaging.ImageFormat.Png);
            }

            var overlay = new ScreenshotOverlayWindow(screenPath);
            var selection = await overlay.ShowDialog<Rect?>(Owner);
            if (selection is not { } rect)
            {
                TryDeleteDirectory(tempDirectory);
                return null;
            }

            var scale = overlay.SelectionScale;
            using var source = new Drawing.Bitmap(screenPath);
            var pixelX = Math.Clamp((int)Math.Round(rect.X * scale), 0, source.Width - 1);
            var pixelY = Math.Clamp((int)Math.Round(rect.Y * scale), 0, source.Height - 1);
            var pixelWidth = Math.Clamp((int)Math.Round(rect.Width * scale), 1, source.Width - pixelX);
            var pixelHeight = Math.Clamp((int)Math.Round(rect.Height * scale), 1, source.Height - pixelY);
            using var crop = source.Clone(new Drawing.Rectangle(pixelX, pixelY, pixelWidth, pixelHeight), source.PixelFormat);
            var outputPath = Path.Combine(tempDirectory, "capture.png");
            crop.Save(outputPath, DrawingImaging.ImageFormat.Png);
            try
            {
                File.Delete(screenPath);
            }
            catch (IOException)
            {
                // The temporary full-screen image is cleaned up with the directory later.
            }

            return outputPath;
        }
        catch (Exception ex)
        {
            AppLog.Error("Screenshot capture failed.", ex);
            TryDeleteDirectory(tempDirectory);
            return null;
        }
    }

    public Task<string?> TryReadClipboardImageAsync()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromResult<string?>(null);
        }

        try
        {
            return Task.FromResult(WindowsClipboardImage.TrySavePng());
        }
        catch (Exception ex)
        {
            AppLog.Error("Could not read an image from the clipboard.", ex);
            return Task.FromResult<string?>(null);
        }
    }

    public Task ToggleUploadDropWindowAsync(Func<IReadOnlyList<string>, Task> upload)
    {
        if (_uploadDropWindow is null)
        {
            _uploadDropWindow = new UploadDropWindow { Upload = upload };
            _uploadDropWindow.Show();
        }
        else if (_uploadDropWindow.IsVisible)
        {
            _uploadDropWindow.Hide();
        }
        else
        {
            _uploadDropWindow.Upload = upload;
            _uploadDropWindow.Show();
            _uploadDropWindow.Activate();
        }

        return Task.CompletedTask;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Info("Could not clean up capture directory: " + ex.GetType().Name);
        }
    }
}
