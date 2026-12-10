using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfTable = System.Windows.Documents.Table;
using WpfTableCell = System.Windows.Documents.TableCell;
using WpfTableRow = System.Windows.Documents.TableRow;

namespace Astra.Presentation.Markdown;

/// <summary>
/// Übersetzt Markdown aus Modellantworten in ein WPF-<see cref="FlowDocument"/> (ADR-014).
/// </summary>
/// <remarks>
/// Modellantworten sind nicht vertrauenswürdig. Deshalb gilt: Bilder werden nie geladen, HTML erscheint als Text,
/// Links sind nicht anklickbar. Der Renderer erzeugt keine Elemente, die selbst Netzwerk- oder Prozesszugriffe auslösen.
/// </remarks>
public static class MarkdownDocumentBuilder
{
    public static readonly FontFamily MonospaceFont = new("Consolas");

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .DisableHtml()
        .Build();

    private static readonly Brush CodeBackground = Freeze(new SolidColorBrush(Color.FromRgb(0xE9, 0xEC, 0xEF)));
    private static readonly Brush QuoteBorder = Freeze(new SolidColorBrush(Color.FromRgb(0xAD, 0xB5, 0xBD)));
    private static readonly Brush MutedText = Freeze(new SolidColorBrush(Color.FromRgb(0x49, 0x50, 0x57)));
    private static readonly Brush TableBorder = Freeze(new SolidColorBrush(Color.FromRgb(0xCE, 0xD4, 0xDA)));

    public static FlowDocument Build(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        // Schriftart und -größe erbt das Dokument vom anzeigenden Steuerelement; Überschriften skalieren relativ dazu.
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        foreach (var block in Markdig.Markdown.Parse(markdown, Pipeline))
        {
            if (Convert(block, document.FontSize) is { } converted)
            {
                document.Blocks.Add(converted);
            }
        }

        return document;
    }

    private static WpfBlock? Convert(Markdig.Syntax.Block block, double baseSize) => block switch
    {
        HeadingBlock heading => Heading(heading, baseSize),
        ParagraphBlock paragraph => WithInlines(new Paragraph { Margin = new Thickness(0, 0, 0, 8) }, paragraph.Inline),
        ListBlock list => List(list, baseSize),
        QuoteBlock quote => Quote(quote, baseSize),
        FencedCodeBlock or CodeBlock => CodeParagraph((LeafBlock)block),
        ThematicBreakBlock => new BlockUIContainer(new Separator()) { Margin = new Thickness(0, 4, 0, 8) },
        Markdig.Extensions.Tables.Table table => Table(table, baseSize),
        HtmlBlock html => new Paragraph(new Run(html.Lines.ToString())),
        LeafBlock leaf => WithInlines(new Paragraph(), leaf.Inline),
        _ => null
    };

    private static Paragraph Heading(HeadingBlock heading, double baseSize)
    {
        var scale = heading.Level switch { 1 => 1.5, 2 => 1.3, 3 => 1.15, _ => 1.0 };
        var paragraph = new Paragraph
        {
            FontWeight = FontWeights.Bold,
            FontSize = baseSize * scale,
            Margin = new Thickness(0, 6, 0, 6)
        };
        return WithInlines(paragraph, heading.Inline);
    }

    private static List List(ListBlock list, double baseSize)
    {
        var result = new List
        {
            MarkerStyle = list.IsOrdered ? TextMarkerStyle.Decimal : TextMarkerStyle.Disc,
            Margin = new Thickness(0, 0, 0, 8),
            Padding = new Thickness(20, 0, 0, 0)
        };

        if (list.IsOrdered && int.TryParse(list.OrderedStart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var start))
        {
            result.StartIndex = start;
        }

        foreach (var item in list.OfType<ListItemBlock>())
        {
            var listItem = new ListItem();
            foreach (var child in item)
            {
                if (Convert(child, baseSize) is { } converted)
                {
                    if (converted is Paragraph paragraph)
                    {
                        paragraph.Margin = new Thickness(0);
                    }

                    listItem.Blocks.Add(converted);
                }
            }

            result.ListItems.Add(listItem);
        }

        return result;
    }

    private static Section Quote(QuoteBlock quote, double baseSize)
    {
        var section = new Section
        {
            BorderBrush = QuoteBorder,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(8, 0, 0, 0),
            Margin = new Thickness(0, 0, 0, 8),
            Foreground = MutedText
        };

        foreach (var child in quote)
        {
            if (Convert(child, baseSize) is { } converted)
            {
                section.Blocks.Add(converted);
            }
        }

        return section;
    }

    private static Paragraph CodeParagraph(LeafBlock code)
    {
        var text = code.Lines.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
        var paragraph = new Paragraph
        {
            FontFamily = MonospaceFont,
            Background = CodeBackground,
            Padding = new Thickness(8),
            Margin = new Thickness(0, 0, 0, 8)
        };

        var lines = text.Split('\n');
        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
            {
                paragraph.Inlines.Add(new LineBreak());
            }

            paragraph.Inlines.Add(new Run(lines[index]));
        }

        return paragraph;
    }

    private static WpfTable Table(Markdig.Extensions.Tables.Table table, double baseSize)
    {
        var result = new WpfTable
        {
            CellSpacing = 0,
            BorderBrush = TableBorder,
            BorderThickness = new Thickness(1, 1, 0, 0),
            Margin = new Thickness(0, 0, 0, 8)
        };
        var group = new TableRowGroup();
        result.RowGroups.Add(group);

        foreach (var row in table.OfType<Markdig.Extensions.Tables.TableRow>())
        {
            var wpfRow = new WpfTableRow { FontWeight = row.IsHeader ? FontWeights.Bold : FontWeights.Normal };
            foreach (var cell in row.OfType<Markdig.Extensions.Tables.TableCell>())
            {
                var wpfCell = new WpfTableCell
                {
                    BorderBrush = TableBorder,
                    BorderThickness = new Thickness(0, 0, 1, 1),
                    Padding = new Thickness(6, 2, 6, 2)
                };

                foreach (var child in cell)
                {
                    if (Convert(child, baseSize) is { } converted)
                    {
                        if (converted is Paragraph paragraph)
                        {
                            paragraph.Margin = new Thickness(0);
                        }

                        wpfCell.Blocks.Add(converted);
                    }
                }

                wpfRow.Cells.Add(wpfCell);
            }

            group.Rows.Add(wpfRow);
        }

        return result;
    }

    private static Paragraph WithInlines(Paragraph paragraph, ContainerInline? inlines)
    {
        if (inlines is not null)
        {
            foreach (var inline in inlines)
            {
                if (Convert(inline) is { } converted)
                {
                    paragraph.Inlines.Add(converted);
                }
            }
        }

        return paragraph;
    }

    private static WpfInline? Convert(Markdig.Syntax.Inlines.Inline inline) => inline switch
    {
        LiteralInline literal => new Run(literal.Content.ToString()),
        EmphasisInline emphasis => Emphasis(emphasis),
        CodeInline code => new Run(code.Content) { FontFamily = MonospaceFont, Background = CodeBackground },
        LineBreakInline { IsHard: true } => new LineBreak(),
        LineBreakInline => new Run(" "),
        LinkInline { IsImage: true } image => new Run($"[Bild: {PlainText(image)}]") { FontStyle = FontStyles.Italic },
        LinkInline link => Link(link),
        AutolinkInline autolink => new Run(autolink.Url),
        HtmlEntityInline entity => new Run(entity.Transcoded.ToString()),
        HtmlInline html => new Run(html.Tag),
        ContainerInline container => Children(new Span(), container),
        _ => null
    };

    private static Span Emphasis(EmphasisInline emphasis)
    {
        Span span = emphasis.DelimiterChar switch
        {
            '~' => new Span { TextDecorations = TextDecorations.Strikethrough },
            _ when emphasis.DelimiterCount >= 2 => new Bold(),
            _ => new Italic()
        };

        return Children(span, emphasis);
    }

    /// <summary>Links werden sichtbar, aber nicht anklickbar dargestellt; das Ziel steht im Tooltip.</summary>
    private static Span Link(LinkInline link)
    {
        var span = Children(new Span { TextDecorations = TextDecorations.Underline }, link);
        span.ToolTip = link.Url;
        return span;
    }

    private static T Children<T>(T span, ContainerInline container)
        where T : Span
    {
        foreach (var child in container)
        {
            if (Convert(child) is { } converted)
            {
                span.Inlines.Add(converted);
            }
        }

        return span;
    }

    private static string PlainText(ContainerInline container) =>
        string.Concat(container.Select(child => child switch
        {
            LiteralInline literal => literal.Content.ToString(),
            ContainerInline nested => PlainText(nested),
            CodeInline code => code.Content,
            _ => string.Empty
        }));

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
