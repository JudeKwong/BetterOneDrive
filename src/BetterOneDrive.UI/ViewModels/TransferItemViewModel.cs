using System;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Utilities;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterOneDrive.UI.ViewModels;

public sealed class TransferItemViewModel : ObservableObject
{
    private double _progress;
    private string _status = "等待中";
    private string _speedText = "—";
    private bool _isRunning;
    private bool _isFailed;
    private DateTimeOffset _lastSampleUtc = DateTimeOffset.MinValue;
    private long _lastTransferred;
    private double _bytesPerSecond;
    private bool _isPaused;
    private Func<Task>? _retryAction;

    public TransferItemViewModel(
        string fileName,
        bool isUpload,
        bool isFolder = false,
        string source = "",
        string destination = "")
    {
        FileName = fileName;
        IsUpload = isUpload;
        IsFolder = isFolder;
        Source = source;
        Destination = destination;
        CreatedAt = DateTimeOffset.Now;
        DirectionText = isFolder
            ? isUpload ? "上传文件夹" : "下载文件夹"
            : isUpload ? "上传" : "下载";
        TogglePauseCommand = new RelayCommand(TogglePause);
        RetryCommand = new AsyncRelayCommand(RetryAsync, () => _retryAction is not null);
    }

    public string FileName { get; }

    public bool IsUpload { get; }

    public bool IsFolder { get; }

    public string DirectionText { get; }

    public string Source { get; }

    public string Destination { get; }

    public DateTimeOffset CreatedAt { get; }

    public double Progress
    {
        get => _progress;
        set => SetProperty(ref _progress, value);
    }

    public string Status
    {
        get => _status;
        set => SetProperty(ref _status, value);
    }

    public string SpeedText
    {
        get => _speedText;
        private set => SetProperty(ref _speedText, value);
    }

    public bool IsRunning
    {
        get => _isRunning;
        set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanPause));
                OnPropertyChanged(nameof(CanRetry));
            }
        }
    }

    public bool CanPause => IsRunning;

    public double BytesPerSecond
    {
        get => _bytesPerSecond;
        private set => SetProperty(ref _bytesPerSecond, value);
    }

    public bool IsPaused
    {
        get => _isPaused;
        private set
        {
            if (SetProperty(ref _isPaused, value))
            {
                OnPropertyChanged(nameof(PauseButtonText));
            }
        }
    }

    public string PauseButtonText => IsPaused ? "继续" : "暂停";

    public PauseController PauseController { get; } = new();

    public RelayCommand TogglePauseCommand { get; }

    public AsyncRelayCommand RetryCommand { get; }

    public bool IsFailed
    {
        get => _isFailed;
        set
        {
            if (SetProperty(ref _isFailed, value))
            {
                OnPropertyChanged(nameof(CanRetry));
            }
        }
    }

    public bool CanRetry => IsFailed && _retryAction is not null;

    public void SetRetryAction(Func<Task>? retryAction)
    {
        _retryAction = retryAction;
        RetryCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanRetry));
    }

    public void Pause()
    {
        if (!IsRunning || IsPaused)
        {
            return;
        }

        IsPaused = true;
        PauseController.Pause();
        Status = "已暂停";
        BytesPerSecond = 0;
        SpeedText = "0 B/s";
    }

    public void Resume()
    {
        if (!IsPaused)
        {
            return;
        }

        IsPaused = false;
        PauseController.Resume();
        Status = "继续传输";
    }

    public void ResetForRetry()
    {
        _verificationSuffix = string.Empty;
        IsFailed = false;
        IsRunning = true;
        IsPaused = false;
        Progress = 0;
        Status = "正在重试";
        PauseController.Resume();
        _lastSampleUtc = DateTimeOffset.MinValue;
        _lastTransferred = 0;
        BytesPerSecond = 0;
        SpeedText = "—";
    }

    public void Report(TransferProgress progress)
    {
        Progress = progress.Percentage;
        if (progress.Phase == TransferPhase.Verifying)
        {
            Status = "正在校验哈希…";
            return;
        }

        if (progress.Phase == TransferPhase.Completed)
        {
            _verificationSuffix = progress.Verified == true
                ? " · 哈希校验通过"
                : progress.Verified == false ? " · 哈希校验失败" : string.Empty;
            if (!string.IsNullOrWhiteSpace(progress.Message))
            {
                Status = $"{DirectionText}完成 · {progress.Message}";
            }

            UpdateSpeed(progress.Transferred);
            return;
        }

        Status = progress.Total is > 0
            ? (string.IsNullOrWhiteSpace(progress.Message)
                ? $"{DirectionText}中 {progress.Percentage:F0}% · {FileSizeFormatter.Format(progress.Transferred)} / {FileSizeFormatter.Format(progress.Total.Value)}"
                : $"{progress.Message} · {progress.Percentage:F0}%")
            : $"{DirectionText}中 · {FileSizeFormatter.Format(progress.Transferred)}";
        UpdateSpeed(progress.Transferred);
    }

    private string _verificationSuffix = string.Empty;

    /// <summary>Appended to the final transfer status, e.g. " · 哈希校验通过".</summary>
    public string VerificationSuffix => _verificationSuffix;

    public void ReportFolder(FolderDownloadProgress progress)
    {
        Progress = progress.Percentage;
        if (progress.TotalFiles == 0)
        {
            Status = "正在统计文件夹…";
        }
        else if (progress.TotalBytes > 0)
        {
            Status = $"下载中 {progress.Percentage:F0}% · {progress.CompletedFiles}/{progress.TotalFiles} 个文件 · "
                     + $"{FileSizeFormatter.Format(progress.TransferredBytes)} / {FileSizeFormatter.Format(progress.TotalBytes)}";
        }
        else
        {
            Status = $"下载中 · {progress.CompletedFiles}/{progress.TotalFiles} 个文件";
        }

        UpdateSpeed(progress.TransferredBytes);
    }

    private async Task RetryAsync()
    {
        if (_retryAction is not null)
        {
            await _retryAction();
        }
    }

    private void TogglePause()
    {
        if (IsPaused)
        {
            Resume();
        }
        else
        {
            Pause();
        }
    }

    private void UpdateSpeed(long transferred)
    {
        var now = DateTimeOffset.UtcNow;
        if (_lastSampleUtc == DateTimeOffset.MinValue || transferred < _lastTransferred)
        {
            _lastSampleUtc = now;
            _lastTransferred = transferred;
            return;
        }

        var elapsed = (now - _lastSampleUtc).TotalSeconds;
        if (elapsed < 0.5)
        {
            return;
        }

        var bytesPerSecond = Math.Max(0, (transferred - _lastTransferred) / elapsed);
        SpeedText = FileSizeFormatter.Format((long)bytesPerSecond) + "/s";
        _lastSampleUtc = now;
        _lastTransferred = transferred;
    }
}
