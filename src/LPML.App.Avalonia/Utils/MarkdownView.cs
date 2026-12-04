using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;

namespace LPML.App.Avalonia.Utils;

/// <summary>
/// 极简 Markdown → Avalonia 控件渲染器，与 WPF 版 MarkdownRenderer 同一套语法：
/// 标题、段落、多级列表、围栏代码块、表格、引用（带左边框）、分隔线，
/// 以及行内的 代码 / 粗体 / 斜体 / 链接。
///
/// Avalonia 没有 FlowDocument，这里直接生成 StackPanel + TextBlock，
/// 文字用 SelectableTextBlock 以便复制。
/// </summary>
public static class MarkdownView
{
    private static readonly FontFamily MonoFont =
        new("Cascadia Mono, Consolas, Courier New, monospace");

    public static Control Render(string? markdown, double fontSize = 14)
    {
        var root = new StackPanel { Spacing = 0 };
        if (string.IsNullOrWhiteSpace(markdown)) return root;

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var index = 0;

        while (index < lines.Length)
        {
            var line = lines[index];

            if (string.IsNullOrWhiteSpace(line)) { index++; continue; }

            // 分隔线 --- / *** / ___
            if (Regex.IsMatch(line, @"^\s*(-{3,}|\*{3,}|_{3,})\s*$"))
            {
                root.Children.Add(new Border
                {
                    Height = 1,
                    Margin = new Thickness(0, 14, 0, 14),
                    Background = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128))
                });
                index++;
                continue;
            }

            // 围栏代码块
            var fence = Regex.Match(line, @"^\s*(`{3,}|~{3,})\s*(?<lang>[\w+#.-]*)\s*$");
            if (fence.Success)
            {
                var marker = fence.Groups[1].Value[0];
                var minCount = fence.Groups[1].Value.Length;
                index++;
                var code = new List<string>();
                while (index < lines.Length)
                {
                    var candidate = lines[index];
                    var closing = Regex.Match(candidate, @"^\s*(`{3,}|~{3,})\s*$");
                    if (closing.Success && closing.Groups[1].Value[0] == marker
                        && closing.Groups[1].Value.Length >= minCount)
                    {
                        index++;
                        break;
                    }
                    code.Add(candidate);
                    index++;
                }
                root.Children.Add(BuildCodeBlock(string.Join("\n", code)));
                continue;
            }

            // 标题
            var heading = Regex.Match(line, @"^(?<hashes>#{1,6})\s+(?<text>.*)$");
            if (heading.Success)
            {
                var level = heading.Groups["hashes"].Value.Length;
                root.Children.Add(BuildHeading(heading.Groups["text"].Value, level, fontSize));
                index++;
                continue;
            }

            // 表格：连续的 | ... | 行
            if (Regex.IsMatch(line, @"^\s*\|.*\|\s*$"))
            {
                var rows = new List<string>();
                while (index < lines.Length && Regex.IsMatch(lines[index], @"^\s*\|.*\|\s*$"))
                {
                    rows.Add(lines[index]);
                    index++;
                }
                root.Children.Add(BuildTable(rows, fontSize));
                continue;
            }

            // 引用：连续的 > 行
            if (Regex.IsMatch(line, @"^\s*>\s?"))
            {
                var quote = new List<string>();
                while (index < lines.Length && Regex.IsMatch(lines[index], @"^\s*>\s?"))
                {
                    quote.Add(Regex.Replace(lines[index], @"^\s*>\s?", ""));
                    index++;
                }
                root.Children.Add(BuildQuote(quote, fontSize));
                continue;
            }

            // 列表：连续的 - / * / + / 数字.
            if (Regex.IsMatch(line, @"^\s*([-*+]|\d+\.)\s+"))
            {
                var items = new List<(int Indent, string Marker, string Text)>();
                while (index < lines.Length && Regex.IsMatch(lines[index], @"^\s*([-*+]|\d+\.)\s+"))
                {
                    var match = Regex.Match(lines[index], @"^(?<indent>\s*)(?<marker>[-*+]|\d+\.)\s+(?<text>.*)$");
                    items.Add((match.Groups["indent"].Value.Replace("\t", "    ").Length,
                        match.Groups["marker"].Value, match.Groups["text"].Value));
                    index++;
                }
                root.Children.Add(BuildList(items, fontSize));
                continue;
            }

            // 段落：连续非空、且不是块级语法的行
            var paragraph = new List<string> { line };
            index++;
            while (index < lines.Length && !string.IsNullOrWhiteSpace(lines[index])
                   && !IsBlockStart(lines[index]))
            {
                paragraph.Add(lines[index]);
                index++;
            }
            root.Children.Add(BuildParagraph(string.Join("\n", paragraph), fontSize));
        }

        return root;
    }

    private static bool IsBlockStart(string line)
        => Regex.IsMatch(line, @"^\s*(#{1,6}\s|[-*+]\s|\d+\.\s|>\s?|\|)|\s*(`{3,}|~{3,})")
           || Regex.IsMatch(line, @"^\s*(-{3,}|\*{3,}|_{3,})\s*$");

    // ── 块级元素 ───────────────────────────────────────────
    private static Control BuildHeading(string text, int level, double fontSize)
    {
        var size = level switch
        {
            1 => fontSize + 8,
            2 => fontSize + 5,
            3 => fontSize + 3,
            4 => fontSize + 1,
            _ => fontSize
        };
        var block = new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            FontWeight = FontWeight.SemiBold,
            Margin = new Thickness(0, level <= 2 ? 20 : 14, 0, 8)
        };
        AddInlines(block.Inlines, text, null, fontSize);
        return block;
    }

    private static Control BuildParagraph(string text, double fontSize)
    {
        var block = new SelectableTextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = fontSize,
            LineHeight = fontSize * 1.65,
            Margin = new Thickness(0, 0, 0, 10)
        };
        AddInlines(block.Inlines, text, null, fontSize);
        return block;
    }

    private static Control BuildList(List<(int Indent, string Marker, string Text)> items, double fontSize)
    {
        var panel = new StackPanel { Spacing = 4, Margin = new Thickness(0, 2, 0, 10) };
        foreach (var item in items)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Margin = new Thickness(item.Indent * 8, 0, 0, 0)
            };
            var bullet = new TextBlock
            {
                Text = Regex.IsMatch(item.Marker, @"^\d") ? item.Marker : "•",
                FontSize = fontSize,
                Margin = new Thickness(6, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            var content = new SelectableTextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = fontSize,
                LineHeight = fontSize * 1.6
            };
            AddInlines(content.Inlines, item.Text, null, fontSize);
            Grid.SetColumn(bullet, 0);
            Grid.SetColumn(content, 1);
            row.Children.Add(bullet);
            row.Children.Add(content);
            panel.Children.Add(row);
        }
        return panel;
    }

    private static Control BuildCodeBlock(string code)
    {
        var text = new SelectableTextBlock
        {
            Text = code,
            FontFamily = MonoFont,
            FontSize = 12.5,
            TextWrapping = TextWrapping.NoWrap
        };
        return new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(28, 128, 128, 128)),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 4, 0, 12),
            Child = new ScrollViewer
            {
                HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
                Content = text
            }
        };
    }

    private static Control BuildQuote(List<string> lines, double fontSize)
    {
        var content = new StackPanel { Spacing = 4 };
        foreach (var line in lines)
        {
            var block = new SelectableTextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                FontSize = fontSize,
                LineHeight = fontSize * 1.6
            };
            AddInlines(block.Inlines, line, null, fontSize);
            content.Children.Add(block);
        }

        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("3,*"),
            Margin = new Thickness(0, 4, 0, 12),
            Children =
            {
                new Border
                {
                    Background = new SolidColorBrush(Color.FromArgb(120, 128, 128, 128)),
                    CornerRadius = new CornerRadius(2)
                },
                new Border
                {
                    [Grid.ColumnProperty] = 1,
                    Padding = new Thickness(12, 4, 0, 4),
                    Child = content
                }
            }
        };
    }

    private static Control BuildTable(List<string> rows, double fontSize)
    {
        // 第二行是 |---|---| 分隔行，解析时跳过
        var cells = rows
            .Select(r => r.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToList())
            .Where(r => !r.All(c => Regex.IsMatch(c, @"^:?-{2,}:?$")))
            .ToList();

        var columns = cells.Count == 0 ? 1 : cells.Max(r => r.Count);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", columns)))
        };
        for (var r = 0; r < cells.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var cell = new SelectableTextBlock
                {
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = fontSize - 1,
                    FontWeight = r == 0 ? FontWeight.SemiBold : FontWeight.Normal,
                    Margin = new Thickness(8, 5, 8, 5)
                };
                AddInlines(cell.Inlines, c < cells[r].Count ? cells[r][c] : "", null, fontSize - 1);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return new Border
        {
            BorderBrush = new SolidColorBrush(Color.FromArgb(60, 128, 128, 128)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Margin = new Thickness(0, 4, 0, 12),
            Child = grid
        };
    }

    // ── 行内元素 ───────────────────────────────────────────
    /// <summary>
    /// 手写扫描器而不是大正则：正则表达不了嵌套（**粗体里有 *斜体***），
    /// 也会把 a*b*c 这种乘法误判成斜体。
    /// </summary>
    private static void AddInlines(InlineCollection target, string text, IBrush? foreground, double fontSize)
    {
        var buffer = new System.Text.StringBuilder();

        void Flush()
        {
            if (buffer.Length == 0) return;
            var run = new Run(buffer.ToString());
            if (foreground is not null) run.Foreground = foreground;
            target.Add(run);
            buffer.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var ch = text[i];

            // 行内代码 `code`
            if (ch == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i + 1)
                {
                    Flush();
                    var code = new Run(text.Substring(i + 1, end - i - 1))
                    {
                        FontFamily = MonoFont,
                        FontSize = fontSize - 0.5,
                        Foreground = new SolidColorBrush(Color.FromArgb(230, 200, 120, 90))
                    };
                    target.Add(code);
                    i = end + 1;
                    continue;
                }
            }

            // 粗体 **text**
            if (ch == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                var end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i + 2)
                {
                    Flush();
                    var bold = new Bold();
                    AddInlines(bold.Inlines, text.Substring(i + 2, end - i - 2), foreground, fontSize);
                    target.Add(bold);
                    i = end + 2;
                    continue;
                }
            }

            // 斜体 *text* 或 _text_
            if (ch == '*' || ch == '_')
            {
                var end = text.IndexOf(ch, i + 1);
                if (end > i + 1 && !char.IsWhiteSpace(text[i + 1]))
                {
                    Flush();
                    var italic = new Italic();
                    AddInlines(italic.Inlines, text.Substring(i + 1, end - i - 1), foreground, fontSize);
                    target.Add(italic);
                    i = end + 1;
                    continue;
                }
            }

            // 链接 [text](url)：Avalonia 内联链接点击行为不一致，这里渲染成带下划线的高亮文字，
            // 同时补上 URL，方便用户复制——文档里本来就允许选中文本。
            if (ch == '[')
            {
                var close = text.IndexOf(']', i + 1);
                if (close > i && close + 1 < text.Length && text[close + 1] == '(')
                {
                    var paren = text.IndexOf(')', close + 2);
                    if (paren > close + 1)
                    {
                        Flush();
                        var label = text.Substring(i + 1, close - i - 1);
                        var url = text.Substring(close + 2, paren - close - 2);
                        var link = new Run(label)
                        {
                            Foreground = new SolidColorBrush(Color.FromArgb(255, 90, 160, 240)),
                            TextDecorations = TextDecorations.Underline
                        };
                        target.Add(link);
                        if (!string.Equals(label, url, StringComparison.Ordinal))
                            target.Add(new Run(" (" + url + ")"));
                        i = paren + 1;
                        continue;
                    }
                }
            }

            buffer.Append(ch);
            i++;
        }

        Flush();
    }
}
