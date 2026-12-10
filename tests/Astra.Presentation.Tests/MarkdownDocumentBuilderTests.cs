using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using Astra.Presentation.Markdown;
using Xunit;

namespace Astra.Presentation.Tests;

/// <summary>
/// Verhalten und Sicherheitsregeln des Markdown-Renderers (ADR-014).
/// WPF-Dokumente brauchen einen STA-Thread, deshalb läuft jeder Test über <see cref="OnSta"/>.
/// </summary>
public sealed class MarkdownDocumentBuilderTests
{
    [Fact]
    public void HeadingBecomesBoldLargerParagraph() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("# Titel\n\nText");

        var heading = Assert.IsType<Paragraph>(document.Blocks.FirstBlock);
        Assert.Equal("Titel", TextOf(heading));
        Assert.Equal(FontWeights.Bold, heading.FontWeight);
        Assert.True(heading.FontSize > document.FontSize);
        Assert.Equal("Text", TextOf(document.Blocks.LastBlock));
    });

    [Fact]
    public void EmphasisBecomesBoldItalicAndStrikethrough() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("**fett**, *kursiv* und ~~weg~~");

        var inlines = Descendants(document).ToList();
        Assert.Contains(inlines, i => i is Bold && TextOf(i) == "fett");
        Assert.Contains(inlines, i => i is Italic && TextOf(i) == "kursiv");
        Assert.Contains(inlines, i => i is Span span && span.TextDecorations == TextDecorations.Strikethrough && TextOf(i) == "weg");
        Assert.Equal("fett, kursiv und weg", TextOf(document).Trim());
    });

    [Fact]
    public void BulletAndOrderedListsKeepTheirItems() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("- eins\n- zwei\n\n3. drei\n4. vier");

        var lists = document.Blocks.OfType<List>().ToList();
        Assert.Equal(2, lists.Count);
        Assert.Equal(TextMarkerStyle.Disc, lists[0].MarkerStyle);
        Assert.Equal(["eins", "zwei"], lists[0].ListItems.Select(RunText));
        Assert.Equal(TextMarkerStyle.Decimal, lists[1].MarkerStyle);
        Assert.Equal(3, lists[1].StartIndex);
    });

    [Fact]
    public void CodeIsMonospacedAndKeepsLineBreaks() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("Nutze `dotnet test`.\n\n```csharp\nvar x = 1;\nvar y = 2;\n```");

        var inlineCode = Descendants(document).OfType<Run>().Single(r => r.Text == "dotnet test");
        Assert.Equal(MarkdownDocumentBuilder.MonospaceFont, inlineCode.FontFamily);

        var codeBlock = document.Blocks.OfType<Paragraph>().Last();
        Assert.Equal(MarkdownDocumentBuilder.MonospaceFont, codeBlock.FontFamily);
        Assert.Equal("var x = 1;\nvar y = 2;", TextOf(codeBlock).Replace("\r\n", "\n", StringComparison.Ordinal));
    });

    [Fact]
    public void TableBecomesWpfTableWithHeaderRow() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("| Planet | Monde |\n|---|---|\n| Mars | 2 |\n| Saturn | 146 |");

        var table = Assert.Single(document.Blocks.OfType<Table>());
        var rows = table.RowGroups.SelectMany(g => g.Rows).ToList();
        Assert.Equal(3, rows.Count);
        Assert.Equal(["Planet", "Monde"], rows[0].Cells.Select(TextOf));
        Assert.Equal(FontWeights.Bold, rows[0].FontWeight);
        Assert.Equal(["Saturn", "146"], rows[2].Cells.Select(TextOf));
    });

    [Fact]
    public void QuoteAndThematicBreakAreRendered() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("> Zitat\n\n---\n\nDanach");

        var quote = Assert.IsType<Section>(document.Blocks.FirstBlock);
        Assert.Equal("Zitat", TextOf(quote));
        Assert.True(quote.BorderThickness.Left > 0);
        Assert.Contains(document.Blocks, b => b is BlockUIContainer);
    });

    [Fact]
    public void LinksAreShownButNotNavigable() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("Siehe [Doku](https://example.com/doku) und <https://example.org>.");

        Assert.DoesNotContain(Descendants(document), i => i is Hyperlink);
        var link = Descendants(document).OfType<Span>().Single(s => TextOf(s) == "Doku");
        Assert.Equal(TextDecorations.Underline, link.TextDecorations);
        Assert.Equal("https://example.com/doku", link.ToolTip);
        Assert.Contains("https://example.org", TextOf(document), StringComparison.Ordinal);
    });

    [Fact]
    public void ImagesAreNeverLoadedOnlyTheirAltTextIsShown() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("![Logo](https://tracker.example/pixel.png)");

        Assert.DoesNotContain(document.Blocks, b => b is BlockUIContainer);
        Assert.DoesNotContain(Descendants(document), i => i is InlineUIContainer);
        Assert.Contains("[Bild: Logo]", TextOf(document), StringComparison.Ordinal);
        Assert.DoesNotContain("tracker.example", TextOf(document), StringComparison.Ordinal);
    });

    [Fact]
    public void HtmlIsShownAsTextNotInterpreted() => OnSta(() =>
    {
        var document = MarkdownDocumentBuilder.Build("<script>alert(1)</script>\n\nText mit <b>Tag</b>");

        var text = TextOf(document);
        Assert.Contains("<script>alert(1)</script>", text, StringComparison.Ordinal);
        Assert.Contains("<b>Tag</b>", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Descendants(document), i => i is Bold);
    });

    [Fact]
    public void EmptyTextGivesEmptyDocument() => OnSta(() =>
        Assert.Empty(MarkdownDocumentBuilder.Build(string.Empty).Blocks));

    [Theory]
    [InlineData("**unvollständig", "unvollständig")]
    [InlineData("```\ncode ohne Ende", "code ohne Ende")]
    [InlineData("| a | b |\n|---", "a")]
    public void PartialMarkdownWhileStreamingStillShowsTheText(string markdown, string expectedText) => OnSta(() =>
        Assert.Contains(expectedText, TextOf(MarkdownDocumentBuilder.Build(markdown)), StringComparison.Ordinal));

    private static string TextOf(TextElement element) => new TextRange(element.ContentStart, element.ContentEnd).Text.TrimEnd('\r', '\n');

    /// <summary>Nur die Textstücke eines Elements, ohne von WPF erzeugte Listenzeichen.</summary>
    private static string RunText(DependencyObject element) =>
        string.Concat(LogicalTreeHelperDescendants(element).OfType<Run>().Select(run => run.Text));

    private static string TextOf(FlowDocument document) => new TextRange(document.ContentStart, document.ContentEnd).Text;

    private static IEnumerable<Inline> Descendants(FlowDocument document) =>
        LogicalTreeHelperDescendants(document).OfType<Inline>();

    private static IEnumerable<DependencyObject> LogicalTreeHelperDescendants(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalTreeHelperDescendants(child))
            {
                yield return descendant;
            }
        }
    }

    private static void OnSta(Action test)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
