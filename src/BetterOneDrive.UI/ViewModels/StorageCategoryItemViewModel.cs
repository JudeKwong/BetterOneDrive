using Avalonia.Media;
using BetterOneDrive.Core.Utilities;

namespace BetterOneDrive.UI.ViewModels;

public sealed class StorageCategoryItemViewModel
{
    public StorageCategoryItemViewModel(string key, string label, long bytes, double percent)
    {
        Key = key;
        Label = label;
        Bytes = bytes;
        Percent = percent;
        SizeText = FileSizeFormatter.Format(bytes);
        PercentText = $"{percent:F1}%";
        Brush = new SolidColorBrush(Color.Parse(key switch
        {
            "images" => "#8B5CF6",
            "videos" => "#EF4444",
            "audio" => "#10B981",
            "documents" => "#4A7DFF",
            "archives" => "#B7791F",
            _ => "#64748B"
        }));
    }

    public string Key { get; }
    public string Label { get; }
    public long Bytes { get; }
    public double Percent { get; }
    public string SizeText { get; }
    public string PercentText { get; }
    public IBrush Brush { get; }
}

public sealed class StoragePlanItemViewModel
{
    public StoragePlanItemViewModel(string label, long? bytes, string detail)
    {
        Label = label;
        SizeText = bytes is > 0 ? FileSizeFormatter.Format(bytes.Value) : "—";
        Detail = detail;
    }

    public string Label { get; }
    public string SizeText { get; }
    public string Detail { get; }
}