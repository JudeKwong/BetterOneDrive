using System.Text;

namespace BetterOneDrive.Core.Documents;

public enum MarkdownBlockKind
{
    Heading,
    Paragraph,
    Bullet,
    Numbered,
    Code,
    Quote,
    Divider
}

public enum MarkdownInlineKind
{
    Text,
    Bold,
    Italic,
    Code,
    Link,
    Strikethrough
}

public sealed record MarkdownInline(MarkdownInlineKind Kind, string Text, string? Url = null);

public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    IReadOnlyList<MarkdownInline> Inlines,
    int Level = 0,
    string? CodeText = null,
    string? Language = null);

/// <summary>
/// Small, dependency-free Markdown parser used by the native preview window. It supports
/// headings, paragraphs, bullet / numbered lists, quotes, fenced code and horizontal rules,
/// plus inline bold, italic, strikethrough, code spans and http(s) links.
/// </summary>
public static class MarkdownParser
{
    public static IReadOnlyList<MarkdownBlock> Parse(string markdown)
    {
        var blocks = new List<MarkdownBlock>();
        var lines = (markdown ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var code = new StringBuilder();
        var inCode = false;
        string? language = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();
            var trimmed = line.TrimStart();
            if (inCode)
            {
                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Code, [], CodeText: code.ToString().TrimEnd('\n'), Language: language));
                    code.Clear();
                    inCode = false;
                    language = null;
                }
                else
                {
                    code.Append(rawLine).Append('\n');
                }

                continue;
            }

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                inCode = true;
                language = trimmed[3..].Trim();
                continue;
            }

            if (string.IsNullOrWhiteSpace(trimmed))
            {
                continue;
            }

            if (trimmed is "---" or "***" or "___")
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Divider, []));
                continue;
            }

            if (trimmed.StartsWith('#'))
            {
                var level = 0;
                while (level < trimmed.Length && trimmed[level] == '#')
                {
                    level++;
                }

                if (level <= 6 && level < trimmed.Length && char.IsWhiteSpace(trimmed[level]))
                {
                    blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, ParseInlines(trimmed[(level + 1)..].Trim()), Math.Clamp(level, 1, 6)));
                    continue;
                }
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal) || trimmed.StartsWith("* ", StringComparison.Ordinal) || trimmed.StartsWith("+ ", StringComparison.Ordinal))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Bullet, ParseInlines(trimmed[2..].Trim())));
                continue;
            }

            if (TryParseNumbered(trimmed, out var rest))
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Numbered, ParseInlines(rest)));
                continue;
            }

            if (trimmed.StartsWith("> ", StringComparison.Ordinal) || trimmed == ">")
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Quote, ParseInlines(trimmed.Length > 1 ? trimmed[1..].Trim() : string.Empty)));
                continue;
            }

            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, ParseInlines(trimmed)));
        }

        if (inCode)
        {
            blocks.Add(new MarkdownBlock(MarkdownBlockKind.Code, [], CodeText: code.ToString().TrimEnd('\n'), Language: language));
        }

        return blocks;
    }

    public static IReadOnlyList<MarkdownInline> ParseInlines(string text)
    {
        var result = new List<MarkdownInline>();
        var plain = new StringBuilder();
        var index = 0;

        void Flush()
        {
            if (plain.Length > 0)
            {
                result.Add(new MarkdownInline(MarkdownInlineKind.Text, plain.ToString()));
                plain.Clear();
            }
        }

        while (index < text.Length)
        {
            var character = text[index];
            if (character == '`')
            {
                var end = text.IndexOf('`', index + 1);
                if (end > index + 1)
                {
                    Flush();
                    result.Add(new MarkdownInline(MarkdownInlineKind.Code, text[(index + 1)..end]));
                    index = end + 1;
                    continue;
                }
            }
            else if (character == '*')
            {
                var bold = index + 1 < text.Length && text[index + 1] == '*';
                var marker = bold ? "**" : "*";
                var end = text.IndexOf(marker, index + marker.Length, StringComparison.Ordinal);
                if (end > index + marker.Length)
                {
                    Flush();
                    result.Add(new MarkdownInline(bold ? MarkdownInlineKind.Bold : MarkdownInlineKind.Italic, text[(index + marker.Length)..end]));
                    index = end + marker.Length;
                    continue;
                }
            }
            else if (character == '~' && index + 1 < text.Length && text[index + 1] == '~')
            {
                var end = text.IndexOf("~~", index + 2, StringComparison.Ordinal);
                if (end > index + 2)
                {
                    Flush();
                    result.Add(new MarkdownInline(MarkdownInlineKind.Strikethrough, text[(index + 2)..end]));
                    index = end + 2;
                    continue;
                }
            }
            else if (character == '[')
            {
                var close = text.IndexOf(']', index + 1);
                if (close > index + 1 && close + 1 < text.Length && text[close + 1] == '(')
                {
                    var urlEnd = text.IndexOf(')', close + 2);
                    if (urlEnd > close + 2)
                    {
                        var url = text[(close + 2)..urlEnd].Trim();
                        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                            || url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
                        {
                            Flush();
                            result.Add(new MarkdownInline(MarkdownInlineKind.Link, text[(index + 1)..close], url));
                            index = urlEnd + 1;
                            continue;
                        }
                    }
                }
            }

            plain.Append(character);
            index++;
        }

        Flush();
        return result;
    }

    private static bool TryParseNumbered(string line, out string rest)
    {
        rest = string.Empty;
        var index = 0;
        while (index < line.Length && char.IsDigit(line[index]))
        {
            index++;
        }

        if (index > 0 && index + 1 < line.Length && line[index] == '.' && char.IsWhiteSpace(line[index + 1]))
        {
            rest = line[(index + 2)..].Trim();
            return true;
        }

        return false;
    }
}
