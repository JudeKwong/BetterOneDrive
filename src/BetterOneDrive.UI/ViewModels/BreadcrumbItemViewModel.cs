namespace BetterOneDrive.UI.ViewModels;

/// <summary>A breadcrumb entry for the native file browser.</summary>
public sealed record BreadcrumbItemViewModel(
    string Name,
    string Path,
    bool IsLast);