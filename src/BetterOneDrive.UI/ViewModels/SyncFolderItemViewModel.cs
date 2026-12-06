using BetterOneDrive.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class SyncFolderItemViewModel : ObservableObject
{
    private SyncFolderSetting _model;

    public SyncFolderItemViewModel(SyncFolderSetting model)
    {
        _model = model;
    }

    public SyncFolderSetting Model
    {
        get => _model;
        set
        {
            if (SetProperty(ref _model, value))
            {
                NotifyAll();
            }
        }
    }

    public string Id => Model.Id;

    public string LocalPath => Model.LocalPath;

    public string RemotePath => string.IsNullOrWhiteSpace(Model.RemotePath) ? "我的文件" : Model.RemotePath;

    public string DirectionText => Model.Direction switch
    {
        "upload" => "本地 → OneDrive",
        "download" => "OneDrive → 本地",
        _ => "双向同步"
    };

    public string IntervalText => $"{Math.Max(1, Model.IntervalMinutes)} 分钟";

    public string LastSyncText => Model.LastSync is { } value
        ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
        : "尚未同步";

    public string Status => Model.LastStatus;

    public bool IsEnabled => Model.Enabled;

    public void Update(SyncFolderSetting model)
    {
        Model = model;
    }

    private void NotifyAll()
    {
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(LocalPath));
        OnPropertyChanged(nameof(RemotePath));
        OnPropertyChanged(nameof(DirectionText));
        OnPropertyChanged(nameof(IntervalText));
        OnPropertyChanged(nameof(LastSyncText));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(IsEnabled));
    }
}