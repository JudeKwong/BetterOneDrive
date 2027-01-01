using System.Text;

namespace BetterOneDrive.Core.Documents;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    String,
    Comment,
    Number,
    Type
}

public readonly record struct CodeToken(string Text, CodeTokenKind Kind);

/// <summary>
/// Lightweight line-based syntax highlighter for the native code preview. It colours keywords,
/// strings, comments, numbers and common type names; it is not a parser and never alters code.
/// </summary>
public static class CodeHighlighter
{
    private static readonly HashSet<string> CKeywords = new(StringComparer.Ordinal)
    {
        "if", "else", "for", "foreach", "while", "do", "switch", "case", "default", "break", "continue", "return",
        "class", "struct", "interface", "enum", "record", "namespace", "using", "public", "private", "protected",
        "internal", "static", "readonly", "const", "new", "this", "base", "null", "true", "false", "void", "var",
        "async", "await", "try", "catch", "finally", "throw", "in", "out", "ref", "is", "as", "get", "set", "value",
        "virtual", "override", "abstract", "sealed", "partial", "where", "select", "from", "yield", "lock", "nameof",
        "function", "let", "export", "import", "extends", "implements", "typeof", "instanceof", "undefined", "of",
        "package", "final", "throws", "synchronized", "boolean", "byte", "char", "double", "float", "int", "long", "short"
    };

    private static readonly HashSet<string> PythonKeywords = new(StringComparer.Ordinal)
    {
        "def", "class", "return", "if", "elif", "else", "for", "while", "in", "not", "and", "or", "is", "None",
        "True", "False", "import", "from", "as", "with", "try", "except", "finally", "raise", "lambda", "yield",
        "async", "await", "pass", "break", "continue", "global", "nonlocal", "assert", "del"
    };

    private static readonly HashSet<string> GoKeywords = new(StringComparer.Ordinal)
    {
        "package", "import", "func", "var", "const", "type", "struct", "interface", "map", "chan", "go", "defer",
        "if", "else", "for", "range", "switch", "case", "default", "break", "continue", "return", "nil", "true", "false"
    };

    private static readonly HashSet<string> RustKeywords = new(StringComparer.Ordinal)
    {
        "fn", "let", "mut", "pub", "use", "mod", "struct", "enum", "trait", "impl", "for", "while", "loop", "if",
        "else", "match", "return", "self", "Self", "const", "static", "async", "await", "move", "ref", "type", "where",
        "true", "false", "Some", "None", "Ok", "Err"
    };

    private static readonly HashSet<string> SqlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select", "from", "where", "insert", "into", "values", "update", "set", "delete", "create", "table", "drop",
        "alter", "index", "join", "left", "right", "inner", "outer", "on", "group", "by", "order", "having", "limit",
        "as", "and", "or", "not", "null", "is", "distinct", "union", "all", "case", "when", "then", "else", "end", "primary", "key"
    };

    private static readonly HashSet<string> ShellKeywords = new(StringComparer.Ordinal)
    {
        "if", "then", "else", "elif", "fi", "for", "while", "do", "done", "case", "esac", "function", "in", "export",
        "local", "return", "echo", "param", "foreach", "begin", "process", "end", "try", "catch", "throw", "filter", "where"
    };

    private static readonly HashSet<string> TypeNames = new(StringComparer.Ordinal)
    {
        "string", "int", "long", "bool", "double", "float", "decimal", "byte", "object", "Task", "List", "Dictionary",
        "String", "Integer", "Boolean", "Array", "Promise", "Map", "Set", "void", "Number", "any", "unknown", "never",
        "str", "dict", "tuple", "set", "list", "Vec", "Option", "Result", "error", "rune", "uint", "uint64", "int64"
    };

    public static string LanguageFor(string fileName)
    {
        return Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".cs" or ".csx" => "csharp",
            ".js" or ".mjs" or ".cjs" or ".jsx" => "javascript",
            ".ts" or ".tsx" => "typescript",
            ".py" => "python",
            ".json" => "json",
            ".go" => "go",
            ".rs" => "rust",
            ".java" or ".kt" or ".kts" => "java",
            ".c" or ".h" or ".cpp" or ".hpp" or ".cc" or ".cxx" => "cpp",
            ".sql" => "sql",
            ".sh" or ".bash" or ".zsh" or ".ps1" or ".psm1" or ".bat" or ".cmd" => "shell",
            ".xml" or ".xaml" or ".csproj" or ".props" or ".targets" or ".svg" => "xml",
            ".html" or ".htm" or ".vue" or ".svelte" => "html",
            ".css" or ".scss" or ".less" => "css",
            ".yml" or ".yaml" or ".toml" or ".ini" or ".cfg" or ".conf" or ".properties" => "yaml",
            _ => "plain"
        };
    }

    public static IReadOnlyList<IReadOnlyList<CodeToken>> Highlight(string code, string? language)
    {
        var lang = (language ?? "plain").ToLowerInvariant();
        var lines = (code ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new List<IReadOnlyList<CodeToken>>(lines.Length);
        var inBlockComment = false;
        foreach (var line in lines)
        {
            var tokens = HighlightLine(line, lang, ref inBlockComment);
            result.Add(tokens);
        }

        return result;
    }

    private static List<CodeToken> HighlightLine(string line, string language, ref bool inBlockComment)
    {
        var tokens = new List<CodeToken>();
        if (line.Length == 0)
        {
            tokens.Add(new CodeToken(string.Empty, CodeTokenKind.Plain));
            return tokens;
        }

        var keywords = KeywordsFor(language);
        var lineComment = LineCommentFor(language);
        var supportsBlockComment = language is "csharp" or "javascript" or "typescript" or "java" or "cpp" or "go" or "rust" or "css" or "sql";
        var plain = new StringBuilder();

        void Flush()
        {
            if (plain.Length > 0)
            {
                tokens.Add(new CodeToken(plain.ToString(), CodeTokenKind.Plain));
                plain.Clear();
            }
        }

        var index = 0;
        while (index < line.Length)
        {
            if (inBlockComment)
            {
                var end = line.IndexOf("*/", index, StringComparison.Ordinal);
                if (end < 0)
                {
                    tokens.Add(new CodeToken(line[index..], CodeTokenKind.Comment));
                    index = line.Length;
                    break;
                }

                tokens.Add(new CodeToken(line[index..(end + 2)], CodeTokenKind.Comment));
                index = end + 2;
                inBlockComment = false;
                continue;
            }

            if (lineComment is not null && string.CompareOrdinal(line, index, lineComment, 0, lineComment.Length) == 0)
            {
                Flush();
                tokens.Add(new CodeToken(line[index..], CodeTokenKind.Comment));
                break;
            }

            if (supportsBlockComment && index + 1 < line.Length && line[index] == '/' && line[index + 1] == '*')
            {
                Flush();
                var end = line.IndexOf("*/", index + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    tokens.Add(new CodeToken(line[index..], CodeTokenKind.Comment));
                    inBlockComment = true;
                    break;
                }

                tokens.Add(new CodeToken(line[index..(end + 2)], CodeTokenKind.Comment));
                index = end + 2;
                continue;
            }

            var character = line[index];
            if (character is '"' or '\'' or '`')
            {
                var quote = character;
                var end = index + 1;
                while (end < line.Length)
                {
                    if (line[end] == '\\' && quote != '`')
                    {
                        end += 2;
                        continue;
                    }

                    if (line[end] == quote)
                    {
                        end++;
                        break;
                    }

                    end++;
                }

                end = Math.Min(end, line.Length);
                Flush();
                tokens.Add(new CodeToken(line[index..end], CodeTokenKind.String));
                index = end;
                continue;
            }

            if (char.IsDigit(character) && (index == 0 || !char.IsLetterOrDigit(line[index - 1]) && line[index - 1] != '_'))
            {
                var end = index + 1;
                while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] is '.' or '_'))
                {
                    end++;
                }

                Flush();
                tokens.Add(new CodeToken(line[index..end], CodeTokenKind.Number));
                index = end;
                continue;
            }

            if (char.IsLetter(character) || character == '_')
            {
                var end = index + 1;
                while (end < line.Length && (char.IsLetterOrDigit(line[end]) || line[end] == '_'))
                {
                    end++;
                }

                var word = line[index..end];
                if (keywords.Contains(word))
                {
                    Flush();
                    tokens.Add(new CodeToken(word, CodeTokenKind.Keyword));
                }
                else if (TypeNames.Contains(word))
                {
                    Flush();
                    tokens.Add(new CodeToken(word, CodeTokenKind.Type));
                }
                else
                {
                    plain.Append(word);
                }

                index = end;
                continue;
            }

            plain.Append(character);
            index++;
        }

        Flush();
        if (tokens.Count == 0)
        {
            tokens.Add(new CodeToken(string.Empty, CodeTokenKind.Plain));
        }

        return tokens;
    }

    private static HashSet<string> KeywordsFor(string language) => language switch
    {
        "python" => PythonKeywords,
        "go" => GoKeywords,
        "rust" => RustKeywords,
        "sql" => SqlKeywords,
        "shell" => ShellKeywords,
        "plain" or "xml" or "html" or "json" or "yaml" or "css" or "markdown" => [],
        _ => CKeywords
    };

    private static string? LineCommentFor(string language) => language switch
    {
        "csharp" or "javascript" or "typescript" or "java" or "cpp" or "go" or "rust" => "//",
        "python" or "shell" => "#",
        "sql" => "--",
        "yaml" => "#",
        _ => null
    };
}
