using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BetterOneDrive.Core.Documents;
using BetterOneDrive.Core.Services;
using BetterOneDrive.Core.Utilities;
using BetterOneDrive.UI.Services;

namespace BetterOneDrive.Desktop.Services;

/// <summary>
/// Native document preview: editable plain text, highlighted code, rendered Markdown and
/// offline Office text (docx / xlsx / pptx). No WebView2 is created.
/// </summary>
internal sealed class TextDocumentWindow : Window, INavigationPreviewWindow
{
    private readonly FilePreviewRequest _request;
    private readonly string _kind;
    private readonly string _language;
    private readonly bool _editable;
    private readonly Func<string, Task>? _save;
    private readonly TextBox _editor;
    private readonly SelectableTextBlock _codeView;
    private readonly StackPanel _markdownView;
    private readonly ScrollViewer _viewer;
    private readonly Button? _toggleButton;
    private readonly Button? _saveButton;
    private readonly TextBlock _status;
    private bool _showRendered;
    private bool _busy;

    public TextDocumentWindow(
        FilePreviewRequest request,
        string text,
        string kind,
        string language,
        bool editable,
        Func<string, Task>? save,
        Action? openWeb,
        bool hasPrevious,
        bool hasNext)
    {
        _request = request;
        _kind = kind;
        _language = language;
        _editable = editable && save is not null;
        _save = save;
        Title = "BetterOneDrive — 文件预览";
        Width = 1000;
        Height = 760;
        MinWidth = 640;
        MinHeight = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = UiTheme.Background;
        GlassWindows.Enable(this, 8);

        var navigation = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        if (hasPrevious)
        {
            var previous = UiTheme.IconButton(IconoirIcons.Back, "上一项");
            previous.Click += (_, _) =>
            {
                NavigationResult = PreviewNavigationDirection.Previous;
                Close();
            };
            navigation.Children.Add(previous);
        }

        if (hasNext)
        {
            var next = UiTheme.IconButton(IconoirIcons.Forward, "下一项");
            next.Click += (_, _) =>
            {
                NavigationResult = PreviewNavigationDirection.Next;
                Close();
            };
            navigation.Children.Add(next);
        }

        if (openWeb is not null)
        {
            var open = new Button { Content = "在 OneDrive 中打开", Padding = new Thickness(12, 5), Classes = { "secondary" } };
            open.Click += (_, _) => openWeb();
            navigation.Children.Add(open);
        }

        var kindLabel = kind switch
        {
            "markdown" => "Markdown 预览" + (_editable ? " · 可编辑" : string.Empty),
            "code" => "代码高亮" + (_editable ? " · 可编辑" : string.Empty),
            "office" => "本地解析 · 只读",
            _ => _editable ? "文本预览 · 可编辑并保存回 OneDrive" : "文本预览 · 只读"
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        header.Children.Add(new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = request.FileName, FontSize = 15, FontWeight = FontWeight.SemiBold, Foreground = UiTheme.Text, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = $"{FormatSize(request.Size)} · {kindLabel}", FontSize = 11.5, Foreground = UiTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        });
        Grid.SetColumn(navigation, 1);
        header.Children.Add(navigation);
        var headerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(18, 12), Child = header };

        var mono = new FontFamily("Cascadia Mono, Consolas, monospace");
        _editor = new TextBox
        {
            Text = text,
            IsReadOnly = !_editable,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = mono,
            FontSize = 12.5,
            Background = UiTheme.Surface,
            Foreground = UiTheme.Text,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(18, 14),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalContentAlignment = VerticalAlignment.Top
        };
        _editor.TextChanged += (_, _) =>
        {
            if (_showRendered && (_kind == "markdown" || _kind == "code"))
            {
                RenderCurrent();
            }
        };

        _codeView = new SelectableTextBlock
        {
            FontFamily = mono,
            FontSize = 12.5,
            Foreground = UiTheme.Text,
            Padding = new Thickness(18, 14),
            TextWrapping = TextWrapping.NoWrap,
            Background = UiTheme.Surface
        };
        _markdownView = new StackPanel { Spacing = 8, Margin = new Thickness(26, 18, 26, 26), MaxWidth = 860, HorizontalAlignment = HorizontalAlignment.Left };
        _showRendered = kind is "markdown" or "code";

        var body = new Grid();
        body.Children.Add(_editor);
        var codeScroll = new ScrollViewer { Content = _codeView, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Background = UiTheme.Surface, IsVisible = false };
        var mdScroll = new ScrollViewer { Content = _markdownView, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, Background = UiTheme.Surface, IsVisible = false };
        body.Children.Add(codeScroll);
        body.Children.Add(mdScroll);
        _viewer = _kind == "code" ? codeScroll : mdScroll;

        _status = new TextBlock { Text = string.Empty, FontSize = 11.5, Foreground = UiTheme.Muted, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        var footerButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        if (kind is "markdown" or "code")
        {
            _toggleButton = new Button { Content = "编辑源码", Padding = new Thickness(12, 5), Classes = { "secondary" } };
            _toggleButton.Click += (_, _) => ToggleRendered();
            footerButtons.Children.Add(_toggleButton);
        }

        if (_editable)
        {
            _saveButton = new Button { Content = "保存到 OneDrive", Padding = new Thickness(14, 5), Classes = { "primary" } };
            _saveButton.Click += async (_, _) => await SaveAsync();
            footerButtons.Children.Add(_saveButton);
        }

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(16, 8, 12, 8) };
        footer.Children.Add(_status);
        Grid.SetColumn(footerButtons, 1);
        footer.Children.Add(footerButtons);
        var footerBorder = new Border { Background = UiTheme.Surface, BorderBrush = UiTheme.Border, BorderThickness = new Thickness(0, 1, 0, 0), Child = footer };

        var root = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        root.Children.Add(headerBorder);
        Grid.SetRow(body, 1);
        root.Children.Add(body);
        Grid.SetRow(footerBorder, 2);
        root.Children.Add(footerBorder);
        Content = root;

        Opened += (_, _) =>
        {
            if (_kind == "code" || _kind == "markdown")
            {
                RenderCurrent();
            }

            _editor.IsVisible = !_showRendered;
            if (_editor.IsVisible)
            {
                _editor.Focus();
            }
        };
    }

    public PreviewNavigationDirection? NavigationResult { get; private set; }

    private void ToggleRendered()
    {
        if (_showRendered)
        {
            _showRendered = false;
            _editor.IsVisible = true;
            if (_viewer is not null)
            {
                _viewer.IsVisible = false;
            }

            if (_toggleButton is not null)
            {
                _toggleButton.Content = _kind == "code" ? "查看高亮" : "预览渲染";
            }

            _editor.Focus();
        }
        else
        {
            _showRendered = true;
            RenderCurrent();
            _editor.IsVisible = false;
            if (_viewer is not null)
            {
                _viewer.IsVisible = true;
            }

            if (_toggleButton is not null)
            {
                _toggleButton.Content = "编辑源码";
            }
        }
    }

    private void RenderCurrent()
    {
        var text = _editor.Text ?? string.Empty;
        if (_kind == "code")
        {
            RenderCode(text);
        }
        else if (_kind == "markdown")
        {
            RenderMarkdown(text);
        }
    }

    private void RenderCode(string text)
    {
        _codeView.Inlines?.Clear();
        var lines = CodeHighlighter.Highlight(text, _language);
        var inlines = new Avalonia.Controls.Documents.InlineCollection();
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            foreach (var token in lines[lineIndex])
            {
                if (token.Text.Length == 0)
                {
                    continue;
                }

                var run = new Avalonia.Controls.Documents.Run(token.Text)
                {
                    Foreground = token.Kind switch
                    {
                        CodeTokenKind.Keyword => new SolidColorBrush(Color.Parse("#569CD6")),
                        CodeTokenKind.String => new SolidColorBrush(Color.Parse("#CE9178")),
                        CodeTokenKind.Comment => new SolidColorBrush(Color.Parse("#6A9955")),
                        CodeTokenKind.Number => new SolidColorBrush(Color.Parse("#B5CEA8")),
                        CodeTokenKind.Type => new SolidColorBrush(Color.Parse("#4EC9B0")),
                        _ => UiTheme.Text
                    }
                };
                inlines.Add(run);
            }

            if (lineIndex < lines.Count - 1)
            {
                inlines.Add(new Avalonia.Controls.Documents.Run("\n"));
            }
        }

        _codeView.Inlines = inlines;
    }

    private void RenderMarkdown(string text)
    {
        _markdownView.Children.Clear();
        foreach (var block in MarkdownParser.Parse(text))
        {
            switch (block.Kind)
            {
                case MarkdownBlockKind.Heading:
                {
                    var heading = BuildInlineText(block.Inlines, 24 - (Math.Clamp(block.Level, 1, 6) - 1) * 3, FontWeight.SemiBold);
                    heading.Margin = new Thickness(0, block.Level <= 2 ? 10 : 4, 0, 2);
                    _markdownView.Children.Add(heading);
                    break;
                }
                case MarkdownBlockKind.Bullet:
                case MarkdownBlockKind.Numbered:
                {
                    var prefix = block.Kind == MarkdownBlockKind.Bullet ? "•  " : "     ";
                    var textBlock = BuildInlineText([new MarkdownInline(MarkdownInlineKind.Text, prefix), .. block.Inlines], 13.5, FontWeight.Normal);
                    textBlock.Margin = new Thickness(12, 0, 0, 0);
                    _markdownView.Children.Add(textBlock);
                    break;
                }
                case MarkdownBlockKind.Code:
                {
                    var code = new SelectableTextBlock
                    {
                        Text = block.CodeText ?? string.Empty,
                        FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
                        FontSize = 12,
                        Foreground = UiTheme.Text,
                        TextWrapping = TextWrapping.Wrap
                    };
                    _markdownView.Children.Add(new Border
                    {
                        Background = UiTheme.SurfaceAlt,
                        CornerRadius = new CornerRadius(8),
                        Padding = new Thickness(12, 9),
                        Child = code
                    });
                    break;
                }
                case MarkdownBlockKind.Quote:
                {
                    var quote = BuildInlineText(block.Inlines, 13, FontWeight.Normal);
                    quote.Foreground = UiTheme.SecondaryText;
                    _markdownView.Children.Add(new Border
                    {
                        BorderBrush = UiTheme.Accent,
                        BorderThickness = new Thickness(3, 0, 0, 0),
                        Padding = new Thickness(10, 2, 0, 2),
                        Child = quote
                    });
                    break;
                }
                case MarkdownBlockKind.Divider:
                    _markdownView.Children.Add(new Border { Height = 1, Background = UiTheme.Border, Margin = new Thickness(0, 6) });
                    break;
                default:
                    _markdownView.Children.Add(BuildInlineText(block.Inlines, 13.5, FontWeight.Normal));
                    break;
            }
        }
    }

    private static TextBlock BuildInlineText(IReadOnlyList<MarkdownInline> inlines, double fontSize, FontWeight weight)
    {
        var textBlock = new TextBlock
        {
            FontSize = fontSize,
            FontWeight = weight,
            Foreground = UiTheme.Text,
            TextWrapping = TextWrapping.Wrap
        };
        var collection = new Avalonia.Controls.Documents.InlineCollection();
        foreach (var inline in inlines)
        {
            var run = new Avalonia.Controls.Documents.Run(inline.Text);
            switch (inline.Kind)
            {
                case MarkdownInlineKind.Bold:
                    run.FontWeight = FontWeight.SemiBold;
                    break;
                case MarkdownInlineKind.Italic:
                    run.FontStyle = FontStyle.Italic;
                    break;
                case MarkdownInlineKind.Strikethrough:
                    run.TextDecorations = TextDecorations.Strikethrough;
                    break;
                case MarkdownInlineKind.Code:
                    run.FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace");
                    run.Foreground = UiTheme.AccentText;
                    break;
                case MarkdownInlineKind.Link:
                    run.Foreground = UiTheme.AccentText;
                    run.TextDecorations = TextDecorations.Underline;
                    break;
            }

            collection.Add(run);
        }

        textBlock.Inlines = collection;
        return textBlock;
    }

    private async Task SaveAsync()
    {
        if (_save is null || _busy)
        {
            return;
        }

        var text = _editor.Text ?? string.Empty;
        if (text.Length > 2_000_000)
        {
            _status.Text = "文本超过 200 万字符，无法保存。";
            return;
        }

        _busy = true;
        if (_saveButton is not null)
        {
            _saveButton.IsEnabled = false;
        }

        _status.Text = "正在保存到 OneDrive…";
        try
        {
            await _save(text);
            _status.Text = "已保存到 OneDrive（旧版本仍可在版本历史中找到）。";
        }
        catch (Exception ex)
        {
            _status.Text = "保存失败：" + UserFacingError.From(ex);
        }
        finally
        {
            _busy = false;
            if (_saveButton is not null)
            {
                _saveButton.IsEnabled = true;
            }
        }
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        return unit == 0 ? $"{bytes} B" : $"{value:F1} {units[unit]}";
    }
}
