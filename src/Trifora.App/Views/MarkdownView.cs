using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Trifora.Core;

namespace Trifora.App.Views;

/// <summary>
/// Markdown laid out as a reader sees it, in the viewer's Formatted mode:
/// headings, emphasis, lists, quotes, code, rules and tables, in the colours
/// of the theme. A link opens in the browser.
/// </summary>
/// <remarks>As Bifora's <c>MarkdownView.swift</c>.</remarks>
public static class MarkdownView
{
    private static readonly double[] HeadingScale = [1.8, 1.5, 1.3, 1.15, 1.05, 1.0];

    public static Control Render(IReadOnlyList<MarkdownBlock> blocks, double size, Action<Uri> openLink)
    {
        var text = SourceStyle.Text;
        var dimmed = SourceStyle.Dimmed;
        var body = size + 1;
        var mono = SourceStyle.Font;
        var textColor = SourceStyle.Palette.Color(Trifora.Core.ThemeRole.ViewerText);
        var codeBackground = new SolidColorBrush(Color.FromArgb(0x10, textColor.R, textColor.G, textColor.B)).ToImmutable();
        var inlineCode = new SolidColorBrush(Color.FromArgb(0x16, textColor.R, textColor.G, textColor.B)).ToImmutable();
        var link = new SolidColorBrush(SourceStyle.Palette.Accent).ToImmutable();

        var page = new StackPanel { Margin = new Thickness(24, 16), MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left };
        Grid? table = null;

        SelectableTextBlock Paragraph(MarkdownBlock block, double fontSize, FontWeight weight, IBrush color, bool code)
        {
            var block_ = new SelectableTextBlock
            {
                // Code too: the page is as wide as the viewer, and nothing is cut off.
                TextWrapping = TextWrapping.Wrap,
                FontSize = fontSize,
                FontWeight = weight,
                Foreground = color,
                FontFamily = code ? mono : FontFamily.Default,
                Inlines = [],
            };
            var links = new List<(int Start, int End, Uri Uri)>();
            var position = 0;
            foreach (var span in block.Spans)
            {
                var run = new Run(span.Text);
                if (!code && span.Code)
                {
                    run.FontFamily = mono;
                    run.Background = inlineCode;
                }
                if (span.Bold)
                {
                    run.FontWeight = FontWeight.Bold;
                }
                if (span.Italic)
                {
                    run.FontStyle = FontStyle.Italic;
                }
                var decorations = new TextDecorationCollection();
                if (span.Strikethrough)
                {
                    decorations.AddRange(TextDecorations.Strikethrough);
                }
                if (span.Link is { } uri)
                {
                    run.Foreground = link;
                    decorations.AddRange(TextDecorations.Underline);
                    links.Add((position, position + span.Text.Length, uri));
                }
                if (decorations.Count > 0)
                {
                    run.TextDecorations = decorations;
                }
                block_.Inlines!.Add(run);
                position += span.Text.Length;
            }
            if (links.Count > 0)
            {
                block_.Cursor = new Cursor(StandardCursorType.Arrow);
                block_.PointerReleased += (_, e) =>
                {
                    if (e.InitialPressMouseButton != MouseButton.Left || block_.SelectedText.Length > 0)
                    {
                        return;
                    }
                    var hit = block_.TextLayout.HitTestPoint(e.GetPosition(block_) - new Point(block_.Padding.Left, block_.Padding.Top));
                    var index = hit.TextPosition;
                    foreach (var (start, end, uri) in links)
                    {
                        if (hit.IsInside && index >= start && index < end)
                        {
                            openLink(uri);
                            return;
                        }
                    }
                };
                ToolTip.SetTip(block_, string.Join("\n", links.Select(l => l.Uri.ToString()).Distinct()));
            }
            return block_;
        }

        Control Quoted(Control content, int depth)
        {
            for (var level = 0; level < depth; level++)
            {
                content = new Border
                {
                    BorderBrush = dimmed,
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 0, 0, 0),
                    Child = content,
                };
            }
            return content;
        }

        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            var color = block.QuoteDepth > 0 ? dimmed : text;
            if (block.Kind is not MarkdownBlockKind.TableRow)
            {
                table = null;
            }
            Control element;
            switch (block.Kind)
            {
                case MarkdownBlockKind.Heading heading:
                    element = Paragraph(block, body * HeadingScale[Math.Clamp(heading.Level, 1, 6) - 1], FontWeight.Bold, color, false);
                    element.Margin = new Thickness(0, index == 0 ? 0 : body * 0.8, 0, body * 0.4);
                    break;
                case MarkdownBlockKind.ListItem item:
                    var marker = new TextBlock { Text = item.Marker, FontSize = body, Foreground = color, MinWidth = 22 };
                    var content = Paragraph(block, body, FontWeight.Normal, color, false);
                    Grid.SetColumn(content, 1);
                    element = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                        Children = { marker, content },
                        Margin = new Thickness(22 * (item.Depth - 1), 0, 0, body * 0.25),
                    };
                    break;
                case MarkdownBlockKind.Code:
                    element = new Border
                    {
                        Background = codeBackground,
                        Padding = new Thickness(12, 6),
                        Margin = new Thickness(0, 0, 0, body * 0.6),
                        Child = Paragraph(block, size, FontWeight.Normal, color, true),
                    };
                    break;
                case MarkdownBlockKind.Rule:
                    element = new Border { Height = 1, Background = dimmed, Margin = new Thickness(0, body * 0.6) };
                    break;
                case MarkdownBlockKind.TableRow row:
                    var cells = SplitCells(block);
                    if (table is null)
                    {
                        table = new Grid { Margin = new Thickness(0, 0, 0, body * 0.6), HorizontalAlignment = HorizontalAlignment.Left };
                        page.Children.Add(Quoted(table, block.QuoteDepth));
                    }
                    while (table.ColumnDefinitions.Count < cells.Count)
                    {
                        table.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
                    }
                    table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    for (var column = 0; column < cells.Count; column++)
                    {
                        var cell = Paragraph(cells[column], body, row.Header ? FontWeight.SemiBold : FontWeight.Normal, color, false);
                        cell.Margin = new Thickness(0, 2, 24, 2);
                        cell.MaxWidth = 400;
                        Grid.SetRow(cell, table.RowDefinitions.Count - 1);
                        Grid.SetColumn(cell, column);
                        table.Children.Add(cell);
                    }
                    continue;
                default:
                    element = Paragraph(block, body, FontWeight.Normal, color, false);
                    element.Margin = new Thickness(0, 0, 0, body * 0.6);
                    break;
            }
            page.Children.Add(Quoted(element, block.QuoteDepth));
        }
        return page;
    }

    /// <summary>The cells of a table row: its spans, separated by spans holding a tab.</summary>
    private static List<MarkdownBlock> SplitCells(MarkdownBlock row)
    {
        var cells = new List<MarkdownBlock>();
        var current = new List<MarkdownSpan>();
        foreach (var span in row.Spans)
        {
            if (span.Text == "\t")
            {
                cells.Add(row with { Kind = new MarkdownBlockKind.Paragraph(), Spans = current });
                current = [];
            }
            else
            {
                current.Add(span);
            }
        }
        cells.Add(row with { Kind = new MarkdownBlockKind.Paragraph(), Spans = current });
        return cells;
    }
}
