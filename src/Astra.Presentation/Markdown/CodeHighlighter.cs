using System.Collections.Frozen;

namespace Astra.Presentation.Markdown;

public enum CodeTokenKind
{
    Plain,
    Keyword,
    StringLiteral,
    Comment,
    Number
}

public readonly record struct CodeToken(CodeTokenKind Kind, string Text);

/// <summary>
/// Einfache Syntaxhervorhebung für Codeblöcke in Antworten (ADR-014): Schlüsselwörter, Zeichenketten,
/// Kommentare und Zahlen. Kein vollständiger Parser; bei unbekannter Sprache wird nichts geraten.
/// </summary>
/// <remarks>
/// Die Zerlegung ist verlustfrei: Die Texte aller Token ergeben zusammen wieder genau den Eingabetext.
/// </remarks>
public static class CodeHighlighter
{
    private static readonly FrozenDictionary<string, Language> Languages = CreateLanguages();

    public static IReadOnlyList<CodeToken> Tokenize(string code, string? language)
    {
        ArgumentNullException.ThrowIfNull(code);

        if (code.Length == 0)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(language) || !Languages.TryGetValue(language.Trim(), out var definition))
        {
            return [new CodeToken(CodeTokenKind.Plain, code)];
        }

        var tokens = new List<CodeToken>();
        var index = 0;
        while (index < code.Length)
        {
            var (kind, length) = Next(code, index, definition);
            Add(tokens, kind, code.Substring(index, length));
            index += length;
        }

        return tokens;
    }

    private static (CodeTokenKind Kind, int Length) Next(string code, int index, Language language)
    {
        var current = code[index];

        if (language.BlockComment is { } block && Matches(code, index, block.Start))
        {
            var end = code.IndexOf(block.End, index + block.Start.Length, StringComparison.Ordinal);
            return (CodeTokenKind.Comment, (end < 0 ? code.Length : end + block.End.Length) - index);
        }

        if (language.LineComment is { } line && Matches(code, index, line))
        {
            var end = code.IndexOf('\n', index);
            return (CodeTokenKind.Comment, (end < 0 ? code.Length : end) - index);
        }

        if (language.Quotes.Contains(current))
        {
            return (CodeTokenKind.StringLiteral, StringLength(code, index, language.Escape));
        }

        if (char.IsAsciiDigit(current) && (index == 0 || !IsIdentifierPart(code[index - 1])))
        {
            var end = index + 1;
            while (end < code.Length && (char.IsAsciiLetterOrDigit(code[end]) || code[end] is '.' or '_'))
            {
                end++;
            }

            return (CodeTokenKind.Number, end - index);
        }

        if (char.IsAsciiLetter(current) || current == '_')
        {
            var end = index + 1;
            while (end < code.Length && IsIdentifierPart(code[end]))
            {
                end++;
            }

            var word = code[index..end];
            return (language.Keywords.Contains(word) ? CodeTokenKind.Keyword : CodeTokenKind.Plain, end - index);
        }

        return (CodeTokenKind.Plain, 1);
    }

    /// <summary>Länge einer Zeichenkette inklusive Anführungszeichen; endet spätestens am Zeilenende.</summary>
    private static int StringLength(string code, int start, char? escape)
    {
        var quote = code[start];
        var index = start + 1;
        while (index < code.Length)
        {
            var character = code[index];
            if (escape is { } escapeCharacter && character == escapeCharacter && index + 1 < code.Length)
            {
                index += 2;
                continue;
            }

            if (character == quote)
            {
                return index + 1 - start;
            }

            if (character == '\n' && quote != '`')
            {
                return index - start;
            }

            index++;
        }

        return code.Length - start;
    }

    private static bool Matches(string code, int index, string text) =>
        string.CompareOrdinal(code, index, text, 0, text.Length) == 0;

    private static bool IsIdentifierPart(char character) => char.IsAsciiLetterOrDigit(character) || character == '_';

    private static void Add(List<CodeToken> tokens, CodeTokenKind kind, string text)
    {
        if (kind == CodeTokenKind.Plain && tokens.Count > 0 && tokens[^1].Kind == CodeTokenKind.Plain)
        {
            tokens[^1] = new CodeToken(CodeTokenKind.Plain, tokens[^1].Text + text);
            return;
        }

        tokens.Add(new CodeToken(kind, text));
    }

    private static FrozenDictionary<string, Language> CreateLanguages()
    {
        var csharp = new Language(
            Keywords(StringComparer.Ordinal, "abstract as async await base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach get goto if implicit in init int interface internal is lock long namespace new null object operator out override params partial private protected public readonly record ref required return sealed set short static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using var virtual void volatile when where while yield"),
            "//", ("/*", "*/"), ['"', '\''], '\\');
        var javascript = new Language(
            Keywords(StringComparer.Ordinal, "async await break case catch class const continue debugger default delete do else export extends false finally for function if import in instanceof interface let new null of return static super switch this throw true try type typeof undefined var void while yield"),
            "//", ("/*", "*/"), ['"', '\'', '`'], '\\');
        var python = new Language(
            Keywords(StringComparer.Ordinal, "and as assert async await break class continue def del elif else except False finally for from global if import in is lambda None nonlocal not or pass raise return True try while with yield"),
            "#", null, ['"', '\''], '\\');
        var powershell = new Language(
            Keywords(StringComparer.OrdinalIgnoreCase, "begin break catch class continue do else elseif end exit filter finally for foreach function if in param process return switch throw trap try until while"),
            "#", ("<#", "#>"), ['"', '\''], '`');
        var json = new Language(Keywords(StringComparer.Ordinal, "true false null"), null, null, ['"'], '\\');
        var shell = new Language(
            Keywords(StringComparer.Ordinal, "case do done elif else esac export fi for function if in local return then until while"),
            "#", null, ['"', '\''], '\\');
        var sql = new Language(
            Keywords(StringComparer.OrdinalIgnoreCase, "and as asc by create delete desc distinct drop from group having inner insert into is join left limit not null on or order outer right select set table update values where"),
            "--", ("/*", "*/"), ['\''], null);

        return new Dictionary<string, Language>(StringComparer.OrdinalIgnoreCase)
        {
            ["csharp"] = csharp,
            ["cs"] = csharp,
            ["c#"] = csharp,
            ["javascript"] = javascript,
            ["js"] = javascript,
            ["typescript"] = javascript,
            ["ts"] = javascript,
            ["python"] = python,
            ["py"] = python,
            ["powershell"] = powershell,
            ["pwsh"] = powershell,
            ["ps1"] = powershell,
            ["json"] = json,
            ["bash"] = shell,
            ["sh"] = shell,
            ["shell"] = shell,
            ["sql"] = sql
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenSet<string> Keywords(StringComparer comparer, string words) =>
        words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToFrozenSet(comparer);

    private sealed record Language(
        FrozenSet<string> Keywords,
        string? LineComment,
        (string Start, string End)? BlockComment,
        char[] Quotes,
        char? Escape);
}
