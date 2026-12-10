using Astra.Presentation.Markdown;
using Xunit;

namespace Astra.Presentation.Tests;

public sealed class CodeHighlighterTests
{
    [Fact]
    public void CSharpKeywordsStringsCommentsAndNumbersAreRecognized()
    {
        var tokens = CodeHighlighter.Tokenize("var antwort = \"Hallo\"; // Gruß\nreturn 42;", "csharp");

        Assert.Contains(new CodeToken(CodeTokenKind.Keyword, "var"), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.Keyword, "return"), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.StringLiteral, "\"Hallo\""), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.Comment, "// Gruß"), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.Number, "42"), tokens);
        Assert.DoesNotContain(tokens, t => t.Kind == CodeTokenKind.Keyword && t.Text == "antwort");
    }

    [Theory]
    [InlineData("cs")]
    [InlineData("C#")]
    [InlineData("CSharp")]
    public void LanguageAliasesAreAccepted(string language)
    {
        Assert.Contains(new CodeToken(CodeTokenKind.Keyword, "class"), CodeHighlighter.Tokenize("class A {}", language));
    }

    [Fact]
    public void EscapedQuotesStayInsideTheString()
    {
        var tokens = CodeHighlighter.Tokenize("var s = \"er sagte \\\"hi\\\"\";", "csharp");

        Assert.Contains(new CodeToken(CodeTokenKind.StringLiteral, "\"er sagte \\\"hi\\\"\""), tokens);
    }

    [Fact]
    public void BlockCommentsSpanLines()
    {
        var tokens = CodeHighlighter.Tokenize("/* zwei\nZeilen */ int x;", "csharp");

        Assert.Equal(new CodeToken(CodeTokenKind.Comment, "/* zwei\nZeilen */"), tokens[0]);
    }

    [Fact]
    public void PowerShellUsesBacktickEscapesAndCaseInsensitiveKeywords()
    {
        var tokens = CodeHighlighter.Tokenize("IF ($x) { $p = \"C:\\temp\\\" } # Kommentar", "powershell");

        Assert.Contains(new CodeToken(CodeTokenKind.Keyword, "IF"), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.StringLiteral, "\"C:\\temp\\\""), tokens);
        Assert.Contains(new CodeToken(CodeTokenKind.Comment, "# Kommentar"), tokens);
    }

    [Fact]
    public void PythonCommentsAndJsonLiteralsAreRecognized()
    {
        Assert.Contains(new CodeToken(CodeTokenKind.Comment, "# Hinweis"), CodeHighlighter.Tokenize("x = 1  # Hinweis", "python"));
        var json = CodeHighlighter.Tokenize("{\"aktiv\": true, \"anzahl\": 3}", "json");
        Assert.Contains(new CodeToken(CodeTokenKind.Keyword, "true"), json);
        Assert.Contains(new CodeToken(CodeTokenKind.StringLiteral, "\"aktiv\""), json);
        Assert.Contains(new CodeToken(CodeTokenKind.Number, "3"), json);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("brainfuck")]
    public void UnknownLanguagesAreNotGuessed(string? language)
    {
        const string code = "var x = \"y\"; // z";

        Assert.Equal([new CodeToken(CodeTokenKind.Plain, code)], CodeHighlighter.Tokenize(code, language));
    }

    [Theory]
    [InlineData("var s = \"nicht geschlossen", "csharp")]
    [InlineData("/* offen", "csharp")]
    [InlineData("x = 'offen", "python")]
    [InlineData("", "csharp")]
    [InlineData("a1b2 0x1F 3.14 _x9", "javascript")]
    public void TokenizingNeverLosesOrAddsText(string code, string language)
    {
        var tokens = CodeHighlighter.Tokenize(code, language);

        Assert.Equal(code, string.Concat(tokens.Select(t => t.Text)));
    }
}
