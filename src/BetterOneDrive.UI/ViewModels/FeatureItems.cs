using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Media;
using BetterOneDrive.Core.Models;
using BetterOneDrive.Core.Search;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BetterOneDrive.UI.ViewModels;

public sealed class AccountItemViewModel
{
    public AccountItemViewModel(SavedAccountInfo account, bool isActive)
    {
        Id = account.Id;
        DisplayName = string.IsNullOrWhiteSpace(account.DisplayName) ? "Microsoft 账户" : account.DisplayName;
        Email = account.Email;
        IsActive = isActive;
        LastUsedAt = account.LastUsedAt;
    }

    public string Id { get; }

    public string DisplayName { get; }

    public string? Email { get; }

    public bool IsActive { get; }

    public DateTimeOffset LastUsedAt { get; }

    public string Initial => string.IsNullOrWhiteSpace(DisplayName) ? "M" : DisplayName.Trim()[..1].ToUpperInvariant();

    public string Detail => (string.IsNullOrWhiteSpace(Email) ? string.Empty : Email + " · ") + (IsActive ? "当前使用中" : "点击切换");

    public System.Windows.Input.ICommand? SwitchCommand { get; set; }
}

public sealed class PinnedItemViewModel
{
    public PinnedItemViewModel(PinnedEntry entry)
    {
        Model = entry;
        Icon = entry.IsFolder ? IconoirIcons.FolderOpen : IconoirIcons.Eye;
    }

    public PinnedEntry Model { get; }

    public string Name => Model.Name;

    public string Path => Model.Path;

    public bool IsFolder => Model.IsFolder;

    public Geometry Icon { get; }
}

public static class SavedSearchSummary
{
    private static readonly string[] KindLabels = ["全部类型", "文档", "图片", "视频", "音频", "压缩包", "代码", "其他"];

    public static string Build(SavedSearchSetting model)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(model.Query))
        {
            parts.Add("“" + model.Query + "”");
        }

        var kindIndex = Array.IndexOf(["all", "document", "image", "video", "audio", "archive", "code", "other"], model.Kind ?? "all");
        if (kindIndex > 0)
        {
            parts.Add(KindLabels[kindIndex]);
        }

        var timeLabel = model.TimeRange switch
        {
            "7d" => "最近 7 天",
            "30d" => "最近 30 天",
            "90d" => "最近 90 天",
            "1y" => "最近一年",
            _ => null
        };
        if (timeLabel is not null)
        {
            parts.Add(timeLabel);
        }

        if (model.MinSizeBytes > 0)
        {
            parts.Add("≥ " + FileSizeFormatter.Format(model.MinSizeBytes));
        }

        if (model.MaxSizeBytes > 0)
        {
            parts.Add("≤ " + FileSizeFormatter.Format(model.MaxSizeBytes));
        }

        return parts.Count == 0 ? "全部文件" : string.Join(" · ", parts);
    }
}

public sealed class SavedSearchItemViewModel
{
    public SavedSearchItemViewModel(SavedSearchSetting model)
    {
        Model = model;
        Summary = SavedSearchSummary.Build(model);
    }

    public SavedSearchSetting Model { get; }

    public string Name => string.IsNullOrWhiteSpace(Model.Name) ? Model.Query : Model.Name;

    public string Summary { get; }

    public Geometry Glyph => IconoirIcons.Search;

    public System.Windows.Input.ICommand? RunCommand { get; set; }

    public System.Windows.Input.ICommand? DeleteCommand { get; set; }
}

public sealed class NotificationItemViewModel
{
    public NotificationItemViewModel(NotificationRecord model)
    {
        Model = model;
        KindLabel = model.Kind switch
        {
            "failure" => "失败",
            "conflict" => "冲突",
            _ => "完成"
        };
        AccentBrush = model.Kind switch
        {
            "failure" => new SolidColorBrush(Color.Parse("#D93A52")),
            "conflict" => new SolidColorBrush(Color.Parse("#C96A00")),
            _ => new SolidColorBrush(Color.Parse("#1F9254"))
        };
        TimeText = model.CreatedAt.ToLocalTime().ToString("MM-dd HH:mm");
    }

    public NotificationRecord Model { get; }

    public string Title => Model.Title;

    public string Message => Model.Message;

    public string KindLabel { get; }

    public string TimeText { get; }

    public bool IsRead => Model.IsRead;

    public IBrush AccentBrush { get; }
}

public sealed class WorkspaceTabViewModel : ObservableObject
{
    private string _title = "我的文件";
    private bool _isActive;

    public string Id { get; } = Guid.NewGuid().ToString("N");

    public string SectionKey { get; set; } = "files";

    public string FolderPath { get; set; } = string.Empty;

    public string Search { get; set; } = string.Empty;

    public string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetProperty(ref _isActive, value);
    }
}
