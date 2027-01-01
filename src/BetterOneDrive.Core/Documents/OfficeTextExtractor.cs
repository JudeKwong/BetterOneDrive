using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace BetterOneDrive.Core.Documents;

public sealed record OfficeTextResult(bool Supported, string Text, string FormatName, string? Message = null);

/// <summary>
/// Extracts readable text from OOXML documents (docx / xlsx / pptx) completely offline,
/// without WebView2 or Office. Legacy binary formats are left to the online preview.
/// </summary>
public static class OfficeTextExtractor
{
    private const int MaxCharacters = 2_000_000;
    private static readonly XNamespace Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";

    public static bool CanExtract(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return extension.Equals(".docx", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
               || extension.Equals(".pptx", StringComparison.OrdinalIgnoreCase);
    }

    public static string FormatName(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".docx" => "Word 文档",
        ".xlsx" => "Excel 表格",
        ".pptx" => "PowerPoint 演示文稿",
        _ => "Office 文档"
    };

    public static OfficeTextResult Extract(string localPath, string fileName)
    {
        var format = FormatName(fileName);
        try
        {
            if (!File.Exists(localPath))
            {
                return new OfficeTextResult(true, string.Empty, format, "本地文件不存在。");
            }

            var extension = Path.GetExtension(fileName).ToLowerInvariant();
            var (text, message) = extension switch
            {
                ".docx" => ExtractDocx(localPath),
                ".xlsx" => ExtractXlsx(localPath),
                ".pptx" => ExtractPptx(localPath),
                _ => (string.Empty, "不支持的格式。")
            };
            var truncated = text.Length > MaxCharacters;
            if (truncated)
            {
                text = text[..MaxCharacters] + "\n\n… 文档较大，仅显示前 200 万字符。";
            }

            return new OfficeTextResult(true, text, format, message);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException or UnauthorizedAccessException)
        {
            return new OfficeTextResult(true, string.Empty, format, "无法在本地读取该文档，可在 OneDrive 网页中打开预览。");
        }
    }

    private static (string Text, string? Message) ExtractDocx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var entry = archive.GetEntry("word/document.xml");
        if (entry is null)
        {
            return (string.Empty, "文档缺少正文内容。");
        }

        using var stream = entry.Open();
        var document = XDocument.Load(stream);
        var builder = new StringBuilder();
        foreach (var paragraph in document.Descendants(Word + "p"))
        {
            foreach (var node in paragraph.Descendants())
            {
                if (node.Name == Word + "t")
                {
                    builder.Append(node.Value);
                }
                else if (node.Name == Word + "tab")
                {
                    builder.Append('\t');
                }
                else if (node.Name == Word + "br" || node.Name == Word + "cr")
                {
                    builder.Append('\n');
                }
            }

            builder.Append('\n');
            if (builder.Length > MaxCharacters + 1024)
            {
                break;
            }
        }

        var text = builder.ToString().TrimEnd();
        return (text, text.Length == 0 ? "文档中没有可提取的文本。" : null);
    }

    private static (string Text, string? Message) ExtractXlsx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var shared = new List<string>();
        if (archive.GetEntry("xl/sharedStrings.xml") is { } sharedEntry)
        {
            using var sharedStream = sharedEntry.Open();
            var sharedDocument = XDocument.Load(sharedStream);
            foreach (var item in sharedDocument.Descendants(Sheet + "si"))
            {
                shared.Add(ConcatText(item.Descendants(Sheet + "t")));
            }
        }

        var workbookEntry = archive.GetEntry("xl/workbook.xml");
        if (workbookEntry is null)
        {
            return (string.Empty, "表格缺少工作簿内容。");
        }

        var relations = new Dictionary<string, string>(StringComparer.Ordinal);
        if (archive.GetEntry("xl/_rels/workbook.xml.rels") is { } relsEntry)
        {
            using var relsStream = relsEntry.Open();
            var relsDocument = XDocument.Load(relsStream);
            foreach (var relation in relsDocument.Descendants(PackageRel + "Relationship"))
            {
                var id = relation.Attribute("Id")?.Value;
                var target = relation.Attribute("Target")?.Value;
                if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                {
                    relations[id] = target!;
                }
            }
        }

        var builder = new StringBuilder();
        XDocument workbook;
        using (var workbookStream = workbookEntry.Open())
        {
            workbook = XDocument.Load(workbookStream);
        }

        foreach (var sheet in workbook.Descendants(Sheet + "sheet"))
        {
            var name = sheet.Attribute("name")?.Value ?? "工作表";
            var relationId = sheet.Attribute(Rel + "id")?.Value;
            if (relationId is null || !relations.TryGetValue(relationId, out var target))
            {
                continue;
            }

            var targetPath = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target.TrimStart('/');
            var sheetEntry = archive.GetEntry(targetPath.Replace('\\', '/'));
            if (sheetEntry is null)
            {
                continue;
            }

            builder.Append("=== ").Append(name).Append(" ===\n");
            using var sheetStream = sheetEntry.Open();
            var sheetDocument = XDocument.Load(sheetStream);
            foreach (var row in sheetDocument.Descendants(Sheet + "row"))
            {
                var cells = new SortedDictionary<int, string>();
                foreach (var cell in row.Elements(Sheet + "c"))
                {
                    var reference = cell.Attribute("r")?.Value ?? string.Empty;
                    var column = ColumnIndex(reference);
                    var type = cell.Attribute("t")?.Value;
                    var value = type switch
                    {
                        "s" => int.TryParse(cell.Element(Sheet + "v")?.Value, out var index) && index >= 0 && index < shared.Count ? shared[index] : string.Empty,
                        "inlineStr" => ConcatText(cell.Descendants(Sheet + "t")),
                        "b" => cell.Element(Sheet + "v")?.Value == "1" ? "TRUE" : "FALSE",
                        _ => cell.Element(Sheet + "v")?.Value ?? cell.Element(Sheet + "is")?.Value ?? string.Empty
                    };
                    if (!string.IsNullOrEmpty(value))
                    {
                        cells[column] = value.Replace('\n', ' ').Replace('\t', ' ');
                    }
                }

                if (cells.Count > 0)
                {
                    var maximum = cells.Keys.Max();
                    var line = new string[maximum + 1];
                    Array.Fill(line, string.Empty);
                    foreach (var (column, value) in cells)
                    {
                        line[column] = value;
                    }

                    builder.Append(string.Join('\t', line)).Append('\n');
                }

                if (builder.Length > MaxCharacters + 4096)
                {
                    break;
                }
            }

            builder.Append('\n');
            if (builder.Length > MaxCharacters + 4096)
            {
                break;
            }
        }

        var text = builder.ToString().TrimEnd();
        return (text, text.Length == 0 ? "工作表中没有可提取的文本。" : null);
    }

    private static (string Text, string? Message) ExtractPptx(string path)
    {
        using var archive = ZipFile.OpenRead(path);
        var slides = archive.Entries
            .Where(entry => entry.FullName.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase)
                             && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .Select(entry => (Entry: entry, Number: ParseNumber(entry.FullName)))
            .OrderBy(item => item.Number)
            .ToList();
        if (slides.Count == 0)
        {
            return (string.Empty, "演示文稿中没有可提取的幻灯片文本。");
        }

        var builder = new StringBuilder();
        foreach (var (entry, number) in slides)
        {
            builder.Append("=== 幻灯片 ").Append(number).Append(" ===\n");
            using var stream = entry.Open();
            var document = XDocument.Load(stream);
            foreach (var paragraph in document.Descendants(Drawing + "p"))
            {
                var texts = paragraph.Descendants(Drawing + "t").Select(node => node.Value);
                var line = string.Concat(texts);
                if (line.Length > 0)
                {
                    builder.Append(line).Append('\n');
                }
            }

            builder.Append('\n');
            if (builder.Length > MaxCharacters + 4096)
            {
                break;
            }
        }

        var text = builder.ToString().TrimEnd();
        return (text, text.Length == 0 ? "幻灯片中没有可提取的文本。" : null);
    }

    private static string ConcatText(IEnumerable<XElement> elements) => string.Concat(elements.Select(element => element.Value));

    private static int ColumnIndex(string reference)
    {
        var index = 0;
        foreach (var character in reference)
        {
            if (character is >= 'A' and <= 'Z')
            {
                index = index * 26 + (character - 'A' + 1);
            }
            else if (character is >= 'a' and <= 'z')
            {
                index = index * 26 + (character - 'a' + 1);
            }
            else
            {
                break;
            }
        }

        return Math.Max(0, index - 1);
    }

    private static int ParseNumber(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return int.TryParse(name["slide".Length..], out var number) ? number : int.MaxValue;
    }
}
