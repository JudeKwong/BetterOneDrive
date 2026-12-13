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
            "videos" => "#E5484D",
            "audio" => "#D6409F",
            "documents" => "#2563EB",
            "archives" => "#B45309",
            _ => "#8A8A8F"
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
