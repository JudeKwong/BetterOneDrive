using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class OfflineFileItemViewModel : ObservableObject
{
    private OfflineFileEntry _model;

    public OfflineFileItemViewModel(OfflineFileEntry model)
    {
        _model = model;
    }

    public OfflineFileEntry Model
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
    public string Name => Model.Name;
    public string RemotePath => Model.RemotePath;
    public string LocalPath => Model.LocalPath;
    public string SizeText => FileSizeFormatter.Format(Model.Size);
    public string LastSyncText => Model.LastSync is { } value ? value.ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "尚未同步";
    public bool ExistsLocally => !string.IsNullOrWhiteSpace(Model.LocalPath) && File.Exists(Model.LocalPath);

    public void Update(OfflineFileEntry model) => Model = model;

    private void NotifyAll()
    {
        OnPropertyChanged(nameof(Id));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(RemotePath));
        OnPropertyChanged(nameof(LocalPath));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(LastSyncText));
        OnPropertyChanged(nameof(ExistsLocally));
    }
}