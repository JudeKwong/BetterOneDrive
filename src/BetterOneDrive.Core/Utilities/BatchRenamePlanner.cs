using System.Globalization;
using System.Text.RegularExpressions;

namespace BetterOneDrive.Core.Utilities;

/// <summary>Rule used by the batch rename dialog.</summary>
public sealed class BatchRenameRule
{
    public string Prefix { get; set; } = string.Empty;

    public string Suffix { get; set; } = string.Empty;

    /// <summary>Literal text to find; a regular expression when <see cref="UseRegex"/> is set.</summary>
    public string? Find { get; set; }

    public string Replacement { get; set; } = string.Empty;

    public bool UseRegex { get; set; }

    /// <summary>
    /// Optional pattern for the whole stem. Placeholders: {name} (stem after find/replace),
    /// {n} (formatted sequence number, requires NumberStart), {ext} (extension without dot).
    /// When empty the prefix / suffix / numbering fields are used instead.
    /// </summary>
    public string? Pattern { get; set; }

    public int? NumberStart { get; set; }

    public int NumberPadding { get; set; } = 3;

    public string NumberSeparator { get; set; } = "_";

    /// <summary>Null or whitespace keeps the original extension; "." removes it; otherwise the new extension.</summary>
    public string? NewExtension { get; set; }
}

public sealed record RenamePlanItem(int Index, string OldName, string NewName, bool Changed, string? Error)
{
    public bool HasError => Error is not null;
}

public sealed class BatchRenamePlan
{
    public IReadOnlyList<RenamePlanItem> Items { get; init; } = [];

    public bool HasErrors => Items.Any(item => item.HasError);

    public int ChangedCount => Items.Count(item => item.Changed && !item.HasError);
}

/// <summary>Computes and validates new file names before any remote rename is issued.</summary>
public static class BatchRenamePlanner
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static BatchRenamePlan Plan(IReadOnlyList<string> names, BatchRenameRule rule)
    {
        var regex = BuildRegex(rule);
        if (regex.Error is not null)
        {
            return new BatchRenamePlan
            {
                Items = names.Select((name, index) => new RenamePlanItem(index, name, name, false, regex.Error)).ToList()
            };
        }

        var invalidChars = Path.GetInvalidFileNameChars();
        var items = new List<RenamePlanItem>(names.Count);
        var pattern = rule.Pattern ?? string.Empty;
        for (var index = 0; index < names.Count; index++)
        {
            var oldName = names[index];
            var extension = Path.GetExtension(oldName);
            var stem = oldName[..^extension.Length];

            if (regex.Value is not null)
            {
                stem = regex.Value.Replace(stem, rule.Replacement ?? string.Empty);
            }
            else if (!string.IsNullOrEmpty(rule.Find))
            {
                stem = stem.Replace(rule.Find, rule.Replacement ?? string.Empty, StringComparison.Ordinal);
            }

            var sequence = rule.NumberStart is { } start
                ? (start + index).ToString(CultureInfo.InvariantCulture).PadLeft(Math.Clamp(rule.NumberPadding, 1, 12), '0')
                : string.Empty;

            string finalStem;
            if (!string.IsNullOrWhiteSpace(pattern))
            {
                finalStem = pattern
                    .Replace("{name}", stem, StringComparison.Ordinal)
                    .Replace("{n}", sequence, StringComparison.Ordinal)
                    .Replace("{ext}", extension.TrimStart('.'), StringComparison.Ordinal);
            }
            else
            {
                finalStem = (sequence.Length > 0 ? stem + rule.NumberSeparator + sequence : stem);
                finalStem = (rule.Prefix ?? string.Empty) + finalStem + (rule.Suffix ?? string.Empty);
            }

            string finalExtension;
            if (string.IsNullOrWhiteSpace(rule.NewExtension))
            {
                finalExtension = extension;
            }
            else
            {
                var trimmed = rule.NewExtension.Trim();
                finalExtension = trimmed == "." ? string.Empty : "." + trimmed.TrimStart('.');
            }

            var newName = finalStem + finalExtension;
            var error = Validate(newName, invalidChars);
            items.Add(new RenamePlanItem(index, oldName, newName, !string.Equals(newName, oldName, StringComparison.Ordinal), error));
        }

        // Final names must stay unique (case-insensitive), including names that are left unchanged.
        foreach (var group in items.GroupBy(item => item.NewName, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1))
        {
            for (var index = 0; index < items.Count; index++)
            {
                if (items[index].HasError || !string.Equals(items[index].NewName, group.Key, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items[index] = items[index] with { Error = "新名称与本批其他文件重复", Changed = false };
            }
        }

        return new BatchRenamePlan { Items = items };
    }

    private static (Regex? Value, string? Error) BuildRegex(BatchRenameRule rule)
    {
        if (!rule.UseRegex || string.IsNullOrEmpty(rule.Find))
        {
            return (null, null);
        }

        try
        {
            return (new Regex(rule.Find, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200)), null);
        }
        catch (ArgumentException)
        {
            return (null, "正则表达式无效");
        }
    }

    private static string? Validate(string name, char[] invalidChars)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "名称不能为空";
        }

        if (name.IndexOfAny(invalidChars) >= 0)
        {
            return "名称包含无效字符";
        }

        if (name.EndsWith(' ') || name.EndsWith('.'))
        {
            return "名称不能以空格或句点结尾";
        }

        var stem = Path.GetFileNameWithoutExtension(name);
        if (ReservedNames.Contains(stem))
        {
            return "名称是系统保留名";
        }

        return null;
    }
}
