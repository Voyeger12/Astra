using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Astra.Application.Links;
using Markdig;
using Markdig.Extensions.Mathematics;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using WpfMath.Parsers;
using WpfMath.Rendering;
using XamlMath;
using XamlMath.Exceptions;
using WpfBlock = System.Windows.Documents.Block;
using WpfInline = System.Windows.Documents.Inline;
using WpfPath = System.Windows.Shapes.Path;
using WpfTable = System.Windows.Documents.Table;
using WpfTableCell = System.Windows.Documents.TableCell;
using WpfTableRow = System.Windows.Documents.TableRow;

namespace Astra.Presentation.Markdown;

/// <summary>Farben der Syntaxhervorhebung. Eingefroren, damit sie threadübergreifend nutzbar sind.</summary>
public static class CodeColors
{
    public static readonly Brush Keyword = Frozen(Color.FromRgb(0x1C, 0x4E, 0xD8));
    public static readonly Brush StringLiteral = Frozen(Color.FromRgb(0xA3, 0x15, 0x15));
    public static readonly Brush Comment = Frozen(Color.FromRgb(0x2F, 0x7D, 0x32));
    public static readonly Brush Number = Frozen(Color.FromRgb(0x09, 0x86, 0x58));

    internal static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Übersetzt Markdown aus Modellantworten in ein WPF-<see cref="FlowDocument"/> (ADR-014).
/// </summary>
/// <remarks>
/// Modellantworten sind nicht vertrauenswürdig. Deshalb gilt: Bilder werden nie geladen, HTML erscheint als Text,
/// und Links sind nur über einen ausdrücklich übergebenen Befehl anklickbar und nur, wenn
/// <see cref="ExternalLinkPolicy"/> sie erlaubt. Formeln werden lokal als Vektorgrafik gesetzt.
/// </remarks>
public static class MarkdownDocumentBuilder
{
    public static readonly FontFamily MonospaceFont = new("Consolas");

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseMathematics()
        .UsePreciseSourceLocation()
        .DisableHtml()
        .Build();

    /// <param name="markdown">Der darzustellende Text.</param>
    /// <param name="openLink">
    /// Befehl, der beim Klick auf einen erlaubten Link mit dessen <see cref="Uri"/> ausgeführt wird.
    /// Ohne Befehl sind Links nicht anklickbar.
    /// </param>
    public static FlowDocument Build(string markdown, ICommand? openLink = null)
    {
        ArgumentNullException.ThrowIfNull(markdown);

        // Schriftart und -größe erbt das Dokument vom anzeigenden Steuerelement; Überschriften skalieren relativ dazu.
        var document = new FlowDocument { PagePadding = new Thickness(0) };
        var renderer = new Renderer(markdown, document.FontSize, openLink);
        foreach (var block in Markdig.Markdown.Parse(markdown, Pipeline))
        {
            if (renderer.Convert(block) is { } converted)
            {
                document.Blocks.Add(converted);
            }
        }

        return document;
    }

    private sealed class Renderer(string markdown, double baseSize, ICommand? openLink)
    {
        private static readonly Brush CodeBackground = CodeColors.Frozen(Color.FromRgb(0xE9, 0xEC, 0xEF));
        private static readonly Brush QuoteBorder = CodeColors.Frozen(Color.FromRgb(0xAD, 0xB5, 0xBD));
        private static readonly Brush MutedText = CodeColors.Frozen(Color.FromRgb(0x49, 0x50, 0x57));
        private static readonly Brush TableBorder = CodeColors.Frozen(Color.FromRgb(0xCE, 0xD4, 0xDA));
        private static readonly Brush FormulaBrush = CodeColors.Frozen(Colors.Black);

        public WpfBlock? Convert(Markdig.Syntax.Block block) => block switch
        {
            HeadingBlock heading => Heading(heading),
            ParagraphBlock paragraph => WithInlines(new Paragraph { Margin = new Thickness(0, 0, 0, 8) }, paragraph.Inline),
            ListBlock list => List(list),
            QuoteBlock quote => Quote(quote),
            MathBlock math => DisplayFormula(math),
            FencedCodeBlock fenced => CodeParagraph(fenced, fenced.Info),
            CodeBlock code => CodeParagraph(code, language: null),
            ThematicBreakBlock => new BlockUIContainer(new Separator()) { Margin = new Thickness(0, 4, 0, 8) },
            Markdig.Extensions.Tables.Table table => Table(table),
            HtmlBlock html => new Paragraph(new Run(html.Lines.ToString())),
            LeafBlock leaf => WithInlines(new Paragraph(), leaf.Inline),
            _ => null
        };

        private Paragraph Heading(HeadingBlock heading)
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

        private List List(ListBlock list)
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
                AddChildren(listItem.Blocks, item, compact: true);
                result.ListItems.Add(listItem);
            }

            return result;
        }

        private Section Quote(QuoteBlock quote)
        {
            var section = new Section
            {
                BorderBrush = QuoteBorder,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Padding = new Thickness(8, 0, 0, 0),
                Margin = new Thickness(0, 0, 0, 8),
                Foreground = MutedText
            };
            AddChildren(section.Blocks, quote, compact: false);
            return section;
        }

        private static Paragraph CodeParagraph(LeafBlock code, string? language)
        {
            var text = code.Lines.ToString().Replace("\r\n", "\n", StringComparison.Ordinal);
            var paragraph = new Paragraph
            {
                FontFamily = MonospaceFont,
                Background = CodeBackground,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 8)
            };

            foreach (var token in CodeHighlighter.Tokenize(text, language))
            {
                var lines = token.Text.Split('\n');
                for (var index = 0; index < lines.Length; index++)
                {
                    if (index > 0)
                    {
                        paragraph.Inlines.Add(new LineBreak());
                    }

                    if (lines[index].Length > 0)
                    {
                        paragraph.Inlines.Add(ColoredRun(lines[index], token.Kind));
                    }
                }
            }

            return paragraph;
        }

        private static Run ColoredRun(string text, CodeTokenKind kind)
        {
            var run = new Run(text);
            var brush = kind switch
            {
                CodeTokenKind.Keyword => CodeColors.Keyword,
                CodeTokenKind.StringLiteral => CodeColors.StringLiteral,
                CodeTokenKind.Comment => CodeColors.Comment,
                CodeTokenKind.Number => CodeColors.Number,
                _ => null
            };

            if (brush is not null)
            {
                run.Foreground = brush;
            }

            return run;
        }

        private WpfBlock DisplayFormula(MathBlock math)
        {
            var source = math.Lines.ToString().Trim();
            return TryTypeset(source, TexStyle.Display, baseSize * 1.6) is { } formula
                ? new BlockUIContainer(formula) { Margin = new Thickness(0, 4, 0, 8) }
                : CodeParagraph(math, language: null);
        }

        private WpfInline InlineFormula(MathInline math)
        {
            var source = math.Content.ToString();
            var delimiters = new string('$', math.DelimiterCount);

            // Regel wie bei Pandoc: Direkt hinter dem öffnenden und vor dem schließenden $ steht kein Leerraum.
            // Sonst ist es normaler Text, etwa Preise wie "5 $ und 10 $". Markdig kürzt den Inhalt bereits,
            // deshalb wird der Originaltext an der exakten Fundstelle geprüft.
            if (IsPaddedWithWhitespace(math))
            {
                return new Run(markdown.Substring(math.Span.Start, math.Span.Length));
            }

            return TryTypeset(source, TexStyle.Text, baseSize * 1.25) is { } formula
                ? new InlineUIContainer(formula) { BaselineAlignment = BaselineAlignment.Center }
                : new Run(delimiters + source + delimiters) { FontFamily = MonospaceFont };
        }

        private bool IsPaddedWithWhitespace(MathInline math)
        {
            var afterOpening = math.Span.Start + math.DelimiterCount;
            var beforeClosing = math.Span.End - math.DelimiterCount;
            return math.Span.Start < 0
                || math.Span.End >= markdown.Length
                || afterOpening > beforeClosing
                || char.IsWhiteSpace(markdown[afterOpening])
                || char.IsWhiteSpace(markdown[beforeClosing]);
        }

        /// <summary>
        /// Setzt eine Formel lokal als Vektorgrafik. Ungültige oder nicht unterstützte Formeln liefern
        /// <see langword="null"/>; dann zeigt der Aufrufer den Quelltext.
        /// </summary>
        private static WpfPath? TryTypeset(string latex, TexStyle style, double scale)
        {
            if (string.IsNullOrWhiteSpace(latex))
            {
                return null;
            }

            try
            {
                var formula = WpfTeXFormulaParser.Instance.Parse(latex);
                var environment = WpfTeXEnvironment.Create(style, scale);
                var geometry = formula.RenderToGeometry(environment, scale, 0, 0);
                if (geometry.Bounds.IsEmpty)
                {
                    return null;
                }

                var path = new WpfPath { Data = geometry, Fill = FormulaBrush, ToolTip = latex };
                AutomationProperties.SetName(path, latex);
                return path;
            }
            catch (TexException)
            {
                return null;
            }
        }

        private WpfTable Table(Markdig.Extensions.Tables.Table table)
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
                    AddChildren(wpfCell.Blocks, cell, compact: true);
                    wpfRow.Cells.Add(wpfCell);
                }

                group.Rows.Add(wpfRow);
            }

            return result;
        }

        private void AddChildren(BlockCollection target, ContainerBlock source, bool compact)
        {
            foreach (var child in source)
            {
                if (Convert(child) is { } converted)
                {
                    if (compact && converted is Paragraph paragraph)
                    {
                        paragraph.Margin = new Thickness(0);
                    }

                    target.Add(converted);
                }
            }
        }

        private Paragraph WithInlines(Paragraph paragraph, ContainerInline? inlines)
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

        private WpfInline? Convert(Markdig.Syntax.Inlines.Inline inline) => inline switch
        {
            LiteralInline literal => new Run(literal.Content.ToString()),
            EmphasisInline emphasis => Emphasis(emphasis),
            CodeInline code => new Run(code.Content) { FontFamily = MonospaceFont, Background = CodeBackground },
            MathInline math => InlineFormula(math),
            LineBreakInline { IsHard: true } => new LineBreak(),
            LineBreakInline => new Run(" "),
            LinkInline { IsImage: true } image => new Run($"[Bild: {PlainText(image)}]") { FontStyle = FontStyles.Italic },
            LinkInline link => Link(link.Url, Children(new Span(), link)),
            AutolinkInline autolink => Link(autolink.Url, new Span(new Run(autolink.Url))),
            HtmlEntityInline entity => new Run(entity.Transcoded.ToString()),
            HtmlInline html => new Run(html.Tag),
            ContainerInline container => Children(new Span(), container),
            _ => null
        };

        private Span Emphasis(EmphasisInline emphasis)
        {
            Span span = emphasis.DelimiterChar switch
            {
                '~' => new Span { TextDecorations = TextDecorations.Strikethrough },
                _ when emphasis.DelimiterCount >= 2 => new Bold(),
                _ => new Italic()
            };

            return Children(span, emphasis);
        }

        /// <summary>
        /// Erlaubte Links werden zu einem <see cref="Hyperlink"/> ohne <see cref="Hyperlink.NavigateUri"/>:
        /// WPF navigiert also nie selbst, nur der übergebene Befehl entscheidet (mit Rückfrage).
        /// Alle anderen Links bleiben unterstrichener Text mit Ziel im Tooltip.
        /// </summary>
        private WpfInline Link(string? url, Span content)
        {
            if (openLink is not null && ExternalLinkPolicy.TryCreate(url, out var uri))
            {
                var hyperlink = new Hyperlink { Command = openLink, CommandParameter = uri, ToolTip = uri.AbsoluteUri };
                hyperlink.Inlines.AddRange(content.Inlines.ToList());
                return hyperlink;
            }

            content.TextDecorations = TextDecorations.Underline;
            content.ToolTip = url;
            return content;
        }

        private T Children<T>(T span, ContainerInline container)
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
    }
}
