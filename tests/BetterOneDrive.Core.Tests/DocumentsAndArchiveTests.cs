using System.IO.Compression;
using System.Text;
using BetterOneDrive.Core.Archives;
using BetterOneDrive.Core.Documents;
using Xunit;

namespace BetterOneDrive.Core.Tests;

public sealed class DocumentsAndArchiveTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Archive_ListsAndExtractsZipEntries()
    {
        var dir = NewTempDirectory();
        try
        {
            var archivePath = Path.Combine(dir, "sample.zip");
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "folder/hello.txt", "hello");
                WriteEntry(archive, "top.txt", "top");
            }

            var service = new ArchiveService();
            var entries = service.ListEntries(archivePath);
            Assert.Equal(2, entries.Count(entry => !entry.IsDirectory));
            Assert.Contains(entries, entry => entry.Key == "folder/hello.txt" && entry.Size == 5);

            var target = Path.Combine(dir, "out");
            var result = await service.ExtractToDirectoryAsync(archivePath, target, null, Token);
            Assert.Equal(2, result.FileCount);
            Assert.Equal("hello", await File.ReadAllTextAsync(Path.Combine(target, "folder", "hello.txt"), Token));
            Assert.Equal("top", await File.ReadAllTextAsync(Path.Combine(target, "top.txt"), Token));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task Archive_RejectsPathTraversalEntries()
    {
        var dir = NewTempDirectory();
        try
        {
            var archivePath = Path.Combine(dir, "evil.zip");
            using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "../escape.txt", "bad");
            }

            var service = new ArchiveService();
            var target = Path.Combine(dir, "out");
            await Assert.ThrowsAsync<InvalidDataException>(
                () => service.ExtractToDirectoryAsync(archivePath, target, null, Token));
            Assert.False(File.Exists(Path.Combine(dir, "escape.txt")));
            Assert.False(File.Exists(Path.Combine(target, "escape.txt")));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OfficeExtractor_ReadsDocxText()
    {
        var dir = NewTempDirectory();
        try
        {
            var path = Path.Combine(dir, "report.docx");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "word/document.xml", """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:body>
                        <w:p><w:r><w:t>Hello </w:t></w:r><w:r><w:t>World</w:t></w:r></w:p>
                        <w:p><w:r><w:t>Line2</w:t></w:r></w:p>
                      </w:body>
                    </w:document>
                    """);
            }

            Assert.True(OfficeTextExtractor.CanExtract("report.docx"));
            var result = OfficeTextExtractor.Extract(path, "report.docx");
            Assert.True(result.Supported);
            Assert.Contains("Hello World", result.Text);
            Assert.Contains("Line2", result.Text);
            Assert.Null(result.Message);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OfficeExtractor_ReadsXlsxSharedStringsAndInlineValues()
    {
        var dir = NewTempDirectory();
        try
        {
            var path = Path.Combine(dir, "book.xlsx");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "xl/workbook.xml", """
                    <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                              xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
                      <sheets><sheet name="数据" sheetId="1" r:id="rId1"/></sheets>
                    </workbook>
                    """);
                WriteEntry(archive, "xl/_rels/workbook.xml.rels", """
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="worksheet" Target="worksheets/sheet1.xml"/>
                    </Relationships>
                    """);
                WriteEntry(archive, "xl/sharedStrings.xml", """
                    <sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                      <si><t>名称</t></si><si><t>数量</t></si><si><t>苹果</t></si>
                    </sst>
                    """);
                WriteEntry(archive, "xl/worksheets/sheet1.xml", """
                    <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
                      <sheetData>
                        <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
                        <row r="2"><c r="A2" t="s"><v>2</v></c><c r="B2"><v>3</v></c></row>
                      </sheetData>
                    </worksheet>
                    """);
            }

            var result = OfficeTextExtractor.Extract(path, "book.xlsx");
            Assert.Contains("=== 数据 ===", result.Text);
            Assert.Contains("名称\t数量", result.Text);
            Assert.Contains("苹果\t3", result.Text);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OfficeExtractor_ReadsPptxSlidesInNumericalOrder()
    {
        var dir = NewTempDirectory();
        try
        {
            var path = Path.Combine(dir, "deck.pptx");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                WriteEntry(archive, "ppt/slides/slide2.xml", """
                    <p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                           xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <a:p><a:r><a:t>Second slide</a:t></a:r></a:p>
                    </p:sld>
                    """);
                WriteEntry(archive, "ppt/slides/slide1.xml", """
                    <p:sld xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                           xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <a:p><a:r><a:t>First slide</a:t></a:r></a:p>
                    </p:sld>
                    """);
            }

            var result = OfficeTextExtractor.Extract(path, "deck.pptx");
            Assert.Contains("=== 幻灯片 1 ===\nFirst slide", result.Text);
            Assert.Contains("=== 幻灯片 2 ===\nSecond slide", result.Text);
            Assert.True(result.Text.IndexOf("First slide", StringComparison.Ordinal) < result.Text.IndexOf("Second slide", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void MarkdownParser_ProducesBlocksAndInlineStyles()
    {
        var markdown = "# 标题\n\n- **粗体** 和 `code` 以及 [链接](https://example.com)\n\n```csharp\nvar x = 1;\n```\n\n> 引用\n\n1. 有序\n\n---";
        var blocks = MarkdownParser.Parse(markdown);

        var heading = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Heading);
        Assert.Equal(1, heading.Level);
        Assert.Equal("标题", heading.Inlines[0].Text);

        var bullet = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Bullet);
        Assert.Contains(bullet.Inlines, inline => inline.Kind == MarkdownInlineKind.Bold && inline.Text == "粗体");
        Assert.Contains(bullet.Inlines, inline => inline.Kind == MarkdownInlineKind.Code && inline.Text == "code");
        Assert.Contains(bullet.Inlines, inline => inline.Kind == MarkdownInlineKind.Link && inline.Url == "https://example.com");

        var code = Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Code);
        Assert.Equal("csharp", code.Language);
        Assert.Equal("var x = 1;", code.CodeText);

        Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Quote);
        Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Numbered);
        Assert.Single(blocks, block => block.Kind == MarkdownBlockKind.Divider);
    }

    [Fact]
    public void MarkdownParser_RejectsUnsafeLinkSchemes()
    {
        var inlines = MarkdownParser.ParseInlines("[click](javascript:alert(1))");
        Assert.DoesNotContain(inlines, inline => inline.Kind == MarkdownInlineKind.Link);
    }

    [Fact]
    public void CodeHighlighter_ClassifiesTokensAndLanguages()
    {
        Assert.Equal("csharp", CodeHighlighter.LanguageFor("Program.cs"));
        Assert.Equal("python", CodeHighlighter.LanguageFor("tools.py"));
        Assert.Equal("plain", CodeHighlighter.LanguageFor("notes.bin"));

        var lines = CodeHighlighter.Highlight("public string Name = \"x\"; // hi\nint Count = 42;", "csharp");
        Assert.Equal(2, lines.Count);
        Assert.Contains(lines[0], token => token.Kind == CodeTokenKind.Keyword && token.Text == "public");
        Assert.Contains(lines[0], token => token.Kind == CodeTokenKind.Type && token.Text == "string");
        Assert.Contains(lines[0], token => token.Kind == CodeTokenKind.String && token.Text == "\"x\"");
        Assert.Contains(lines[0], token => token.Kind == CodeTokenKind.Comment && token.Text == "// hi");
        Assert.Contains(lines[1], token => token.Kind == CodeTokenKind.Number && token.Text == "42");

        var python = CodeHighlighter.Highlight("# comment\ndef f(): return 'ok'", "python");
        Assert.Contains(python[0], token => token.Kind == CodeTokenKind.Comment);
        Assert.Contains(python[1], token => token.Kind == CodeTokenKind.Keyword && token.Text == "def");
        Assert.Contains(python[1], token => token.Kind == CodeTokenKind.String && token.Text == "'ok'");
    }

    private static void WriteEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        var bytes = Encoding.UTF8.GetBytes(content);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string NewTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "bod-docs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }
}
