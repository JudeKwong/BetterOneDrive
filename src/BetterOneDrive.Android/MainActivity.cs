using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using BetterOneDrive.Core.Auth;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Storage;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.Core.Web;
using AndroidUri = global::Android.Net.Uri;
using Bitmap = Android.Graphics.Bitmap;
using BitmapFactory = Android.Graphics.BitmapFactory;
using AuthenticationRequiredException = BetterOneDrive.Core.Models.AuthenticationRequiredException;

namespace BetterOneDrive.Mobile;

/// <summary>
/// Mobile OneDrive browser: sign in through Microsoft's page in a WebView, browse folders,
/// upload through the system document picker, download to app-specific storage, create folders
/// and move files to the recycle bin. Uses the shared BetterOneDrive.Core data client.
/// </summary>
[Activity(
    Name = "BetterOneDrive.Mobile.MainActivity",
    Exported = true,
    MainLauncher = true,
    Label = "BetterOneDrive",
    Theme = "@android:style/Theme.Material.Light.NoActionBar",
    ConfigurationChanges = global::Android.Content.PM.ConfigChanges.Orientation | global::Android.Content.PM.ConfigChanges.ScreenSize | global::Android.Content.PM.ConfigChanges.KeyboardHidden)]
public sealed class MainActivity : Activity
{
    private const int RequestLogin = 100;
    private const int RequestPickUpload = 101;

    private readonly List<string> _labels = [];
    private AndroidSessionProvider? _provider;
    private OneDriveWebClient? _client;
    private ArrayAdapter<string>? _adapter;
    private ListView? _list;
    private ListView? _photoList;
    private PhotoAdapter? _photoAdapter;
    private readonly List<PhotoRow> _photoRows = [];
    private TextView? _status;
    private TextView? _pathText;
    private List<DriveItem> _items = [];
    private string _currentPath = string.Empty;
    private bool _busy;
    private bool _recycleMode;
    private bool _wifiOnly;
    private const string PreferencesFile = "bod_preferences";

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        BuildUi();

        _provider = new AndroidSessionProvider(FilesDir!.AbsolutePath);
        _client = new OneDriveWebClient(_provider);
        _wifiOnly = GetSharedPreferences(PreferencesFile, FileCreationMode.Private)?.GetBoolean("wifi_only", false) ?? false;
        _ = InitializeAsync();
    }

    private Button MakeButton(string text, string accessibility, Action onClick)
    {
        var button = new Button(this) { Text = text, ContentDescription = accessibility };
        button.SetTextSize(Android.Util.ComplexUnitType.Sp, 12f);
        button.SetPadding(24, 12, 24, 12);
        button.Click += (_, _) => onClick();
        return button;
    }

    private void BuildUi()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var toolbarScroll = new HorizontalScrollView(this);
        var toolbar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        toolbar.AddView(MakeButton("← 上级", "上一级", () => _ = GoUpAsync()));
        toolbar.AddView(MakeButton("刷新", "刷新", () => _ = LoadFolderAsync()));
        toolbar.AddView(MakeButton("照片", "照片图库", () => _ = ScanPhotosAsync()));
        toolbar.AddView(MakeButton("文件", "文件列表", () => _ = ShowFilesAsync()));
        toolbar.AddView(MakeButton("上传", "上传文件", () => PickUpload()));
        toolbar.AddView(MakeButton("新建", "新建文件夹", () => PromptNewFolder()));
        toolbar.AddView(MakeButton("分析", "存储空间分析", () => _ = AnalyzeStorageAsync()));
        toolbar.AddView(MakeButton("回收站", "查看 OneDrive 回收站", () => _ = ShowRecycleBinAsync()));
        toolbar.AddView(MakeButton("账号", "账号列表与切换", ShowAccountsDialog));
        toolbar.AddView(MakeButton("网络", "网络状态与仅 Wi-Fi 传输开关", ToggleWifiOnly));
        toolbar.AddView(MakeButton("登录", "登录 Microsoft 账户", () => StartLogin()));
        toolbar.AddView(MakeButton("退出", "退出登录", () => _ = LogoutAsync()));
        toolbarScroll.AddView(toolbar);
        root.AddView(toolbarScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _pathText = new TextView(this) { Text = "OneDrive（我的文件）" };
        _pathText.SetPadding(32, 12, 32, 4);
        _pathText.SetTextSize(Android.Util.ComplexUnitType.Sp, 15f);
        root.AddView(_pathText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _status = new TextView(this) { Text = "正在准备…" };
        _status.SetPadding(32, 4, 32, 8);
        root.AddView(_status, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _list = new ListView(this);
        _adapter = new ArrayAdapter<string>(this, Android.Resource.Layout.SimpleListItem1, _labels);
        _list.Adapter = _adapter;
        _list.ItemClick += (_, e) => _ = OnItemClickAsync(e.Position);
        _list.ItemLongClick += (_, e) =>
        {
            e.Handled = true;
            PromptDelete(e.Position);
        };
        root.AddView(_list, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _photoList = new ListView(this) { Visibility = ViewStates.Gone };
        _photoAdapter = new PhotoAdapter(this, _photoRows, LoadThumbnailAsync);
        _photoList.Adapter = _photoAdapter;
        _photoList.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < _photoRows.Count)
            {
                var row = _photoRows[e.Position];
                _ = DownloadAsync(new DriveItem { Id = row.File.Id, Name = row.File.Name, Size = row.File.Size });
            }
        };
        root.AddView(_photoList, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));
        SetContentView(root);
    }

    private async Task InitializeAsync()
    {
        if (_provider is null)
        {
            return;
        }

        try
        {
            if (await _provider.TryRestoreAsync().ConfigureAwait(true))
            {
                await UpdateAccountNameAsync().ConfigureAwait(true);
                await LoadFolderAsync().ConfigureAwait(true);
            }
            else
            {
                StartLogin();
            }
        }
        catch (Exception ex)
        {
            SetStatus("初始化失败：" + ex.Message);
        }
    }

    private void StartLogin(bool addAccount = false)
    {
        try
        {
            var intent = new Intent(this, typeof(LoginActivity));
            if (addAccount)
            {
                intent.PutExtra("addAccount", true);
            }

            StartActivityForResult(intent, RequestLogin);
        }
        catch (Exception ex)
        {
            SetStatus("无法打开登录页面：" + ex.Message);
        }
    }

    private async Task UpdateAccountNameAsync()
    {
        if (_client is null || _provider?.ActiveAccount is not { } account || !string.Equals(account.DisplayName, "Microsoft 账号", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            var drive = await Task.Run(async () => await _client.GetDriveAsync()).ConfigureAwait(true);
            var name = drive.Owner?.User?.DisplayName;
            if (!string.IsNullOrWhiteSpace(name))
            {
                await _provider.SetActiveDisplayNameAsync(name!).ConfigureAwait(true);
            }
        }
        catch (Exception)
        {
            // The account keeps its generic name when the drive summary is unavailable.
        }
    }

    private void ShowAccountsDialog()
    {
        if (_provider is null)
        {
            return;
        }

        var accounts = _provider.Accounts;
        if (accounts.Count == 0)
        {
            StartLogin(addAccount: true);
            return;
        }

        var labels = accounts
            .Select(account => (account.Id == _provider.ActiveAccountId ? "● " : "○ ") + account.DisplayName
                               + (string.IsNullOrWhiteSpace(account.Email) ? string.Empty : " · " + account.Email))
            .ToArray();
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("账号（点击切换）");
        builder.SetItems(labels, (_, e) =>
        {
            if (e.Which >= 0 && e.Which < accounts.Count)
            {
                _ = SwitchAccountAsync(accounts[e.Which].Id);
            }
        });
        builder.SetNeutralButton("添加账号", (_, _) => StartLogin(addAccount: true));
        builder.SetNegativeButton("取消", (_, _) => { });
        builder.Show();
    }

    private async Task SwitchAccountAsync(string accountId)
    {
        if (_provider is null || accountId == _provider.ActiveAccountId)
        {
            return;
        }

        try
        {
            SetStatus("正在切换账号…");
            if (await _provider.SwitchAccountAsync(accountId).ConfigureAwait(true))
            {
                _currentPath = string.Empty;
                ShowFileListView();
                await UpdateAccountNameAsync().ConfigureAwait(true);
                await LoadFolderAsync().ConfigureAwait(true);
            }
            else
            {
                SetStatus("该账号的登录已失效，请在弹出的登录页重新登录。");
                StartLogin();
            }
        }
        catch (Exception ex)
        {
            SetStatus("切换账号失败：" + ex.Message);
        }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == RequestLogin)
        {
            if (resultCode == Result.Ok)
            {
                _ = InitializeAsync();
            }
            else
            {
                SetStatus("尚未登录。点击“登录”使用 Microsoft 账户登录。");
            }

            return;
        }

        if (requestCode == RequestPickUpload && resultCode == Result.Ok && data?.Data is { } uri)
        {
            _ = UploadPickedAsync(uri);
        }
    }

    private void SetStatus(string text)
    {
        _status?.Post(() =>
        {
            if (_status is not null)
            {
                _status.Text = text;
            }
        });
    }

    private void UpdatePath()
    {
        var display = string.IsNullOrEmpty(_currentPath)
            ? "OneDrive（我的文件）"
            : "OneDrive / " + _currentPath.Replace("/", " / ");
        _pathText?.Post(() =>
        {
            if (_pathText is not null)
            {
                _pathText.Text = display;
            }
        });
    }

    private async Task LoadFolderAsync()
    {
        if (_client is null || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            SetStatus("正在加载…");
            var items = await Task.Run(async () => await _client.GetChildrenAsync(_currentPath)).ConfigureAwait(true);
            _recycleMode = false;
            _items = items
                .Where(item => item.RemoteItem is null)
                .OrderByDescending(item => item.IsFolder)
                .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            _labels.Clear();
            foreach (var item in _items)
            {
                _labels.Add(item.IsFolder
                    ? "📁  " + item.Name
                    : "📄  " + item.Name + "   · " + FileSizeFormatter.Format(item.Size));
            }

            _adapter?.NotifyDataSetChanged();
            ShowFileListView();
            UpdatePath();
            SetStatus(_items.Count == 0
                ? "此文件夹为空。点击“上传”选择文件。"
                : $"共 {_items.Count} 个项目 · 点击文件夹进入，点击文件下载，长按文件移入回收站 · 网络：{DescribeNetwork()}");
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("加载失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task GoUpAsync()
    {
        if (string.IsNullOrEmpty(_currentPath))
        {
            SetStatus("已在根目录。");
            return;
        }

        _currentPath = OneDriveWebPaths.Parent(_currentPath);
        await LoadFolderAsync().ConfigureAwait(true);
    }

    private string DescribeNetwork()
    {
        var snapshot = AndroidNetworkInfo.Get(this);
        if (!snapshot.Online)
        {
            return "离线";
        }

        return (snapshot.Wifi ? "Wi-Fi" : "其他网络") + (snapshot.Metered ? "（按流量计费）" : string.Empty);
    }

    private void ToggleWifiOnly()
    {
        _wifiOnly = !_wifiOnly;
        var editor = GetSharedPreferences(PreferencesFile, FileCreationMode.Private)?.Edit();
        editor?.PutBoolean("wifi_only", _wifiOnly);
        editor?.Apply();
        SetStatus($"仅 Wi-Fi 传输：{(_wifiOnly ? "已开启" : "已关闭")} · 当前网络：{DescribeNetwork()}");
    }

    private bool EnsureTransferAllowed()
    {
        var snapshot = AndroidNetworkInfo.Get(this);
        if (!snapshot.Online)
        {
            SetStatus("当前离线，无法传输。恢复网络后再试。");
            return false;
        }

        if (_wifiOnly && !snapshot.Wifi)
        {
            SetStatus("已开启“仅 Wi-Fi 传输”，当前不是 Wi-Fi 网络，已取消本次传输。可在“网络”按钮中关闭。");
            return false;
        }

        return true;
    }

    private void ShowFileListView()
    {
        _photoList?.Post(() =>
        {
            if (_photoList is not null)
            {
                _photoList.Visibility = ViewStates.Gone;
            }

            if (_list is not null)
            {
                _list.Visibility = ViewStates.Visible;
            }
        });
    }

    private async Task ShowFilesAsync()
    {
        _recycleMode = false;
        ShowFileListView();
        await LoadFolderAsync().ConfigureAwait(true);
    }

    private async Task ShowRecycleBinAsync()
    {
        if (_client is null || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            SetStatus("正在加载回收站…");
            var items = await Task.Run(async () => await _client.GetRecycleBinAsync()).ConfigureAwait(true);
            _recycleMode = true;
            _items = items.Where(item => item.RemoteItem is null).OrderByDescending(item => item.LastModifiedDateTime ?? DateTimeOffset.MinValue).ToList();
            _labels.Clear();
            foreach (var item in _items)
            {
                _labels.Add("🗑  " + item.Name + "   ·   " + FileSizeFormatter.Format(item.Size));
            }

            _adapter?.NotifyDataSetChanged();
            ShowFileListView();
            RunOnUiThread(() => _pathText!.Text = "OneDrive 回收站");
            SetStatus(_items.Count == 0
                ? "回收站为空。"
                : $"回收站共 {_items.Count} 个项目 · 点击项目还原，长按项目永久删除，点击“文件”返回文件夹");
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("加载回收站失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task RestoreFromRecycleBinAsync(DriveItem item)
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            SetStatus("正在还原：" + item.Name);
            await Task.Run(async () => await _client.RestoreFromRecycleBinAsync(item.Id)).ConfigureAwait(true);
            SetStatus("已还原：" + item.Name);
            await ShowRecycleBinAsync().ConfigureAwait(true);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("还原失败：" + ex.Message);
        }
    }

    private async Task DeletePermanentlyAsync(DriveItem item)
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            SetStatus("正在永久删除：" + item.Name);
            await Task.Run(async () => await _client.DeletePermanentlyAsync(item.Id)).ConfigureAwait(true);
            SetStatus("已永久删除：" + item.Name);
            await ShowRecycleBinAsync().ConfigureAwait(true);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("永久删除失败：" + ex.Message);
        }
    }

    private async Task<Bitmap?> LoadThumbnailAsync(PhotoRow row)
    {
        if (_client is null)
        {
            return null;
        }

        try
        {
            var bytes = await _client.GetThumbnailAsync(row.File.Id, "small").ConfigureAwait(false);
            return bytes is { Length: > 0 } ? BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task ScanPhotosAsync()
    {
        if (_client is null || _busy)
        {
            return;
        }

        _busy = true;
        try
        {
            SetStatus("正在扫描整个 OneDrive 以查找照片…");
            var snapshot = await Task.Run(async () => await new StorageAnalysisService(_client).ScanAsync(string.Empty)).ConfigureAwait(true);
            _photoRows.Clear();
            foreach (var file in snapshot.Files
                         .Where(file => file.Category == FileCategory.Image)
                         .OrderByDescending(file => file.Modified ?? DateTimeOffset.MinValue)
                         .Take(300))
            {
                _photoRows.Add(new PhotoRow(file, file.Path + "\n" + FileSizeFormatter.Format(file.Size)));
            }

            RunOnUiThread(() =>
            {
                _pathText!.Text = "照片 · 最近修改的 " + _photoRows.Count + " 张";
                _list!.Visibility = ViewStates.Gone;
                _photoList!.Visibility = ViewStates.Visible;
                _photoAdapter?.NotifyDataSetChanged();
                SetStatus(_photoRows.Count == 0
                    ? "没有找到受支持的图片。"
                    : "照片列表 · 点击照片下载到应用 Downloads 目录（仅显示前 300 张）");
            });
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("扫描照片失败：" + ex.Message);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task OnItemClickAsync(int position)
    {
        if (position < 0 || position >= _items.Count)
        {
            return;
        }

        var item = _items[position];
        if (_recycleMode)
        {
            await RestoreFromRecycleBinAsync(item).ConfigureAwait(true);
        }
        else if (item.IsFolder)
        {
            _currentPath = OneDriveWebPaths.Combine(_currentPath, item.Name);
            await LoadFolderAsync().ConfigureAwait(true);
        }
        else
        {
            await DownloadAsync(item).ConfigureAwait(true);
        }
    }

    private void PickUpload()
    {
        try
        {
            var intent = new Intent(Intent.ActionOpenDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("*/*");
            StartActivityForResult(intent, RequestPickUpload);
        }
        catch (Exception ex)
        {
            SetStatus("无法打开文件选择器：" + ex.Message);
        }
    }

    private string ResolveDisplayName(AndroidUri uri, string fallback)
    {
        try
        {
            var columns = new[] { Android.Provider.IOpenableColumns.DisplayName! };
            using var cursor = ContentResolver?.Query(uri, columns, null, null, null);
            if (cursor is not null && cursor.MoveToFirst())
            {
                var index = cursor.GetColumnIndex(Android.Provider.IOpenableColumns.DisplayName!);
                if (index >= 0)
                {
                    var value = cursor.GetString(index);
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        return value!;
                    }
                }
            }
        }
        catch (Exception)
        {
            // Fall back to the URI's last segment.
        }

        return fallback;
    }

    private async Task UploadPickedAsync(AndroidUri uri)
    {
        if (_client is null)
        {
            return;
        }

        if (!EnsureTransferAllowed())
        {
            return;
        }

        var fallback = uri.LastPathSegment ?? "upload.bin";
        var name = Path.GetFileName(ResolveDisplayName(uri, fallback));
        if (string.IsNullOrWhiteSpace(name))
        {
            name = "upload.bin";
        }

        var localPath = Path.Combine(CacheDir!.AbsolutePath, "upload-" + Guid.NewGuid().ToString("N") + "-" + name);
        try
        {
            SetStatus("正在读取所选文件…");
            using (var input = ContentResolver?.OpenInputStream(uri))
            {
                if (input is null)
                {
                    SetStatus("无法读取所选文件。");
                    return;
                }

                await using var output = new FileStream(localPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                await input.CopyToAsync(output).ConfigureAwait(true);
            }

            var remotePath = OneDriveWebPaths.Combine(_currentPath, name);
            var progress = new Progress<TransferProgress>(value => SetStatus(FormatProgress("上传", value)));
            await Task.Run(async () => await _client.UploadAsync(localPath, remotePath, progress)).ConfigureAwait(true);
            SetStatus("上传完成：" + name);
            await LoadFolderAsync().ConfigureAwait(true);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("上传失败：" + ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(localPath))
                {
                    File.Delete(localPath);
                }
            }
            catch (Exception)
            {
                // Best effort cleanup in app cache.
            }
        }
    }

    private async Task DownloadAsync(DriveItem item)
    {
        if (_client is null)
        {
            return;
        }

        if (!EnsureTransferAllowed())
        {
            return;
        }

        try
        {
            var directory = GetExternalFilesDir(Android.OS.Environment.DirectoryDownloads)?.AbsolutePath
                            ?? Path.Combine(CacheDir!.AbsolutePath, "Downloads");
            Directory.CreateDirectory(directory);
            var name = Path.GetFileName(item.Name);
            var target = Path.Combine(directory, name);
            var index = 2;
            while (File.Exists(target))
            {
                target = Path.Combine(directory, Path.GetFileNameWithoutExtension(name) + " (" + index++ + ")" + Path.GetExtension(name));
            }

            SetStatus("准备下载：" + item.Name);
            var progress = new Progress<TransferProgress>(value => SetStatus(FormatProgress("下载", value)));
            await Task.Run(async () => await _client.DownloadAsync(item.Id, target, progress)).ConfigureAwait(true);
            SetStatus("下载完成：" + target);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("下载失败：" + ex.Message);
        }
    }

    private static string FormatProgress(string action, TransferProgress value)
    {
        return value.Phase switch
        {
            TransferPhase.Verifying => action + "：正在校验哈希…",
            TransferPhase.Completed => action + "完成" + (value.Verified == true ? " · 哈希校验通过" : string.Empty),
            _ => $"{action}中 {value.Percentage:F0}% · {FileSizeFormatter.Format(value.Transferred)} / {(value.Total is > 0 ? FileSizeFormatter.Format(value.Total.Value) : "未知大小")}"
        };
    }

    private void PromptNewFolder()
    {
        var input = new EditText(this) { Hint = "文件夹名称" };
        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("新建文件夹");
        builder.SetView(input);
        builder.SetPositiveButton("创建", (_, _) =>
        {
            var name = input.Text?.Trim() ?? string.Empty;
            _ = CreateFolderAsync(name);
        });
        builder.SetNegativeButton("取消", (_, _) => { });
        builder.Show();
    }

    private async Task CreateFolderAsync(string name)
    {
        if (_client is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0)
        {
            SetStatus("文件夹名称无效。");
            return;
        }

        try
        {
            SetStatus("正在新建文件夹…");
            await Task.Run(async () => await _client.CreateFolderAsync(_currentPath, name)).ConfigureAwait(true);
            SetStatus("已创建文件夹：" + name);
            await LoadFolderAsync().ConfigureAwait(true);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("新建文件夹失败：" + ex.Message);
        }
    }

    private void PromptDelete(int position)
    {
        if (position < 0 || position >= _items.Count || _client is null)
        {
            return;
        }

        var item = _items[position];
        if (_recycleMode)
        {
            var permanent = new AlertDialog.Builder(this);
            permanent.SetTitle("永久删除");
            permanent.SetMessage($"永久删除“{item.Name}”？此操作无法撤销。");
            permanent.SetPositiveButton("永久删除", (_, _) => _ = DeletePermanentlyAsync(item));
            permanent.SetNegativeButton("取消", (_, _) => { });
            permanent.Show();
            return;
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("移入回收站");
        builder.SetMessage($"将“{item.Name}”移入 OneDrive 回收站？之后可以在 OneDrive 网页的回收站中还原。");
        builder.SetPositiveButton("移入回收站", (_, _) => _ = DeleteAsync(item));
        builder.SetNegativeButton("取消", (_, _) => { });
        builder.Show();
    }

    private async Task DeleteAsync(DriveItem item)
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            SetStatus("正在移入回收站：" + item.Name);
            await Task.Run(async () => await _client.DeleteAsync(item.Id)).ConfigureAwait(true);
            SetStatus("已移入回收站：" + item.Name);
            await LoadFolderAsync().ConfigureAwait(true);
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("删除失败：" + ex.Message);
        }
    }

    private async Task AnalyzeStorageAsync()
    {
        if (_client is null || _busy)
        {
            return;
        }

        try
        {
            SetStatus("正在扫描整个 OneDrive 目录树…");
            var snapshot = await Task.Run(async () => await new StorageAnalysisService(_client).ScanAsync(string.Empty)).ConfigureAwait(true);
            var report = StorageAnalysisService.Analyze(snapshot, DateTimeOffset.Now);
            var topFolders = string.Join("\n", report.Folders.Take(5).Select(folder =>
                "· " + folder.Path + " — " + FileSizeFormatter.Format(folder.TotalBytes)));
            var message = $"共 {report.FileCount} 个文件，{report.FolderCount} 个文件夹，合计 {FileSizeFormatter.Format(report.TotalBytes)}。\n\n占用最大的文件夹：\n{(topFolders.Length == 0 ? "（无子文件夹）" : topFolders)}\n\n最大的文件：\n"
                          + string.Join("\n", report.LargeFiles.Take(5).Select(file => "· " + file.Name + " — " + FileSizeFormatter.Format(file.Size)));
            RunOnUiThread(() =>
            {
                var builder = new AlertDialog.Builder(this);
                builder.SetTitle("存储空间分析");
                builder.SetMessage(message);
                builder.SetPositiveButton("确定", (_, _) => { });
                builder.Show();
                SetStatus("分析完成。");
            });
        }
        catch (AuthenticationRequiredException)
        {
            SetStatus("登录已失效，请重新登录。");
            StartLogin();
        }
        catch (Exception ex)
        {
            SetStatus("分析失败：" + ex.Message);
        }
    }

    private async Task LogoutAsync()
    {
        if (_provider is null)
        {
            return;
        }

        try
        {
            await _provider.SignOutActiveAsync().ConfigureAwait(true);
            CookieManager.Instance?.RemoveAllCookies(null);
            CookieManager.Instance?.Flush();
            WebStorage.Instance?.DeleteAllData();
            _items = [];
            _labels.Clear();
            _adapter?.NotifyDataSetChanged();
            _currentPath = string.Empty;
            if (_provider.IsSignedIn)
            {
                SetStatus("已退出当前账号并切换到下一个账号。");
                await UpdateAccountNameAsync().ConfigureAwait(true);
                await LoadFolderAsync().ConfigureAwait(true);
            }
            else
            {
                SetStatus("已退出登录，本机保存的会话已清除。");
                StartLogin();
            }
        }
        catch (Exception ex)
        {
            SetStatus("退出登录失败：" + ex.Message);
        }
    }
}

internal sealed class PhotoRow
{
    public PhotoRow(RemoteFileEntry file, string label)
    {
        File = file;
        Label = label;
    }

    public RemoteFileEntry File { get; }

    public string Label { get; }
}

internal sealed class PhotoAdapter : BaseAdapter<PhotoRow>
{
    private readonly Activity _activity;
    private readonly List<PhotoRow> _rows;
    private readonly Func<PhotoRow, Task<Bitmap?>> _loader;

    public PhotoAdapter(Activity activity, List<PhotoRow> rows, Func<PhotoRow, Task<Bitmap?>> loader)
    {
        _activity = activity;
        _rows = rows;
        _loader = loader;
    }

    public override int Count => _rows.Count;

    public override PhotoRow this[int position] => _rows[position];

    public override long GetItemId(int position) => position;

    public override View GetView(int position, View? convertView, ViewGroup? parent)
    {
        var row = _rows[position];
        LinearLayout layout;
        if (convertView is LinearLayout existing && existing.ChildCount == 2)
        {
            layout = existing;
        }
        else
        {
            layout = new LinearLayout(_activity) { Orientation = Orientation.Horizontal };
            layout.SetPadding(24, 18, 24, 18);
            var image = new ImageView(_activity);
            image.LayoutParameters = new LinearLayout.LayoutParams(150, 150);
            image.SetScaleType(ImageView.ScaleType.CenterCrop);
            var label = new TextView(_activity);
            label.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            label.SetTextSize(Android.Util.ComplexUnitType.Sp, 12.5f);
            label.SetPadding(26, 0, 0, 0);
            layout.AddView(image);
            layout.AddView(label);
        }

        var imageView = (ImageView)layout.GetChildAt(0)!;
        var textView = (TextView)layout.GetChildAt(1)!;
        imageView.SetImageBitmap(null);
        imageView.Tag = row.File.Id;
        textView.Text = row.Label;
        _ = LoadAsync(row, imageView);
        return layout;
    }

    private async Task LoadAsync(PhotoRow row, ImageView imageView)
    {
        try
        {
            var bitmap = await _loader(row).ConfigureAwait(true);
            if (bitmap is not null && string.Equals(imageView.Tag?.ToString(), row.File.Id, StringComparison.Ordinal))
            {
                imageView.SetImageBitmap(bitmap);
            }
        }
        catch (Exception)
        {
            // A missing thumbnail leaves the placeholder empty.
        }
    }
}
