using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>A piece of an object's statement, under the word a finding calls it by.</summary>
/// <param name="Name">The word: <c>condition</c>, <c>key</c>.</param>
/// <param name="Text">The SQL, or the name as the model has it.</param>
/// <param name="IsName">Whether the text is a name, which the dialect writes delimited, and not SQL.</param>
internal readonly record struct PgPart(string Name, string Text, bool IsName)
{
    public static PgPart Sql(string name, SqlFragment sql) => new(name, sql.ToString(), IsName: false);

    public static PgPart Of(string name, Identifier? identifier) => new(name, identifier?.Name ?? "", IsName: true);

    public static PgPart Of(string name, SqlName? stated) => new(name, stated?.Name ?? "", IsName: true);
}

/// <summary>
/// Finds the line breaks that stand inside something a statement quotes (#514). EF Core's
/// idempotent script indents every line of a statement, and PostgreSQL keeps a quoted text as it
/// was sent: such an object is another one after that script.
/// </summary>
/// <remarks>
/// <para>
/// The scan reads the SQL as PostgreSQL's lexer does (scan.l): <c>'…'</c> with a doubled quote,
/// <c>E'…'</c> with a backslash that escapes, a literal continued after a line break, a dollar
/// quote with its tag, <c>"…"</c>, a comment to the end of its line and a nested block comment. A
/// line break outside a quote, or inside a comment, is only blank space to the server.
/// </para>
/// <para>
/// Two things it does not read and refuses where a line break follows: a quote behind a backslash
/// in a plain literal, which ends the literal or not as the server's
/// <c>standard_conforming_strings</c> says, and a quote that is never closed. The kernel refuses
/// the first beside a placeholder too (#224).
/// </para>
/// </remarks>
internal static partial class PgLineBreaks
{
    private static readonly char[] Breaks = ['\r', '\n'];

    internal enum QuoteKind
    {
        Literal,
        Name,
        NotRead,
    }

    /// <summary>A quoted text with a line break in it.</summary>
    /// <param name="Kind">What it is.</param>
    /// <param name="Text">The text with its quotes, and the <c>E</c> of an escape string.</param>
    /// <param name="AsEscapeString">The same text as an escape string on one line, where the scan can say it.</param>
    internal readonly record struct BrokenQuote(QuoteKind Kind, string Text, string? AsEscapeString)
    {
        /// <summary>Where the quote starts in the SQL.</summary>
        public int Start { get; init; }

        /// <summary>
        /// For a literal: where the whole of it starts and ends, with the parts it goes on in
        /// behind a line break, and all of it as one escape string on one line, where the scan can
        /// say it.
        /// </summary>
        public (int Start, int End, string? AsEscapeString) Whole { get; init; }
    }

    /// <summary>The findings for one object, one for each quote that holds a line break.</summary>
    /// <param name="table">The table the object landed on.</param>
    /// <param name="description">What a finding calls the object.</param>
    /// <param name="parts">What its statement is made of.</param>
    public static IEnumerable<SchemaDiagnostic> Findings(ITable table, string description, IEnumerable<PgPart> parts)
    {
        // A name once for the object, wherever its statement has it: a column that is a key and is
        // read by the condition is one thing to rename.
        HashSet<(string? Part, string Text)> seen = [];

        foreach (var part in parts)
        {
            foreach (var quote in part.IsName ? InName(part.Text) : In(part.Text))
            {
                if (!seen.Add((quote.Kind == QuoteKind.Name ? null : part.Name, quote.Text))) continue;

                yield return new LineBreakInQuotes(
                    OnOneLine(table.Schema is { } schema ? $"{schema}.{table.Name}" : table.Name),
                    OnOneLine(description),
                    part.Name,
                    OnOneLine(quote.Text),
                    quote switch
                    {
                        { Kind: QuoteKind.Name }          => PgStrings.LineBreakInAName,
                        { AsEscapeString: { } onOneLine } => PgStrings.LineBreakInALiteral(onOneLine),
                        _                                 => PgStrings.LineBreakInAQuote,
                    });
            }
        }
    }

    /// <summary>
    /// The SQL with no line break inside anything it quotes, saying what it said: a literal as an
    /// escape string, a name as one with its code points. A line break is indented by EF Core's
    /// idempotent script wherever it stands, so a value or a name with one is another after that
    /// script (#514); on one line every way carries it (#539).
    /// </summary>
    /// <remarks>
    /// For a statement of an earlier package's that is replayed: its migration exists and cannot be
    /// declared otherwise, as a finding asks of a model. A statement without such a break is handed
    /// back as it is. So is what the scan does not read: a quote behind a backslash in a plain
    /// literal, one that never closes, a literal behind <c>B</c>, <c>X</c> or <c>N</c>, and one
    /// of code points that states an escape character of its own.
    /// </remarks>
    public static string Carried(string sql)
    {
        StringBuilder text = new(sql.Length);
        var from = 0;
        foreach (var quote in In(sql))
        {
            var (start, end, onOneLine) = quote.Kind switch
            {
                QuoteKind.Literal => quote.Whole,
                QuoteKind.Name    => (quote.Start, quote.Start + quote.Text.Length, AsCodePoints(sql, quote.Start, quote.Text)),
                _                 => (0, 0, null),
            };

            // A literal in several parts is told of once for each part with a break, and written once.
            if (onOneLine is null || start < from) continue;
            text.Append(sql, from, start - from).Append(onOneLine);
            from = end;
        }

        return from == 0 ? sql : text.Append(sql, from, sql.Length - from).ToString();
    }

    // "a⏎b" as U&"a\000Ab", in which a backslash is written twice. One that is written so already
    // has its backslashes as they are, unless it states another escape character behind it.
    private static string? AsCodePoints(string sql, int start, string name)
    {
        if (!IsOfCodePoints(sql, start)) return "U&" + BreaksAsCodePoints(name.Replace(@"\", @"\\", StringComparison.Ordinal));
        return Uescape().IsMatch(sql, start + name.Length) ? null : BreaksAsCodePoints(name);
    }

    private static bool IsOfCodePoints(string sql, int start) => start > 1 && sql[start - 1] == '&' && sql[start - 2] is 'U' or 'u';

    private static string BreaksAsCodePoints(string text)
        => text.Replace("\r", @"\000D", StringComparison.Ordinal).Replace("\n", @"\000A", StringComparison.Ordinal);

    // All parts of a literal as one: what the server joins them to, by the rules of the first. A
    // backslash in a plain one is a backslash, ahead of the closing quote too, as the way out of a
    // finding has it and as every literal Npgsql writes assumes (standard_conforming_strings).
    private static (int Start, int End, string? AsEscapeString) WholeOf(string sql, int start, bool escapes)
    {
        StringBuilder content = new();
        for (var quote = escapes ? start + 1 : start; ;)
        {
            var end = EndOfQuote(sql, quote, escapes);
            if (end < 0) return (start, end, null);

            content.Append(sql, quote + 1, end - quote - 2);
            if (Continuation().Match(sql, end) is not { Success: true } continued)
            {
                var prefixed = !escapes && start > 0 && (sql[start - 1] == '&' || IsWord(sql[start - 1]));
                var whole = content.ToString();
                return (start, end,
                    !escapes && IsOfCodePoints(sql, start) ? Uescape().IsMatch(sql, end) ? null : "'" + BreaksAsCodePoints(whole) + "'"
                    : prefixed ? null
                    : escapes ? OfAnEscapeString(whole)
                    : AsEscapeString(whole.Replace("''", "'", StringComparison.Ordinal)));
            }

            quote = end + continued.Length - 1;
        }
    }

    private static IEnumerable<BrokenQuote> InName(string name)
        => name.IndexOfAny(Breaks) < 0 ? [] : [new BrokenQuote(QuoteKind.Name, "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"", null)];

    /// <summary>Every quoted text of the SQL that holds a line break, in order.</summary>
    internal static IEnumerable<BrokenQuote> In(string sql)
    {
        var i = 0;
        while (i < sql.Length && sql.IndexOfAny(Breaks, i) >= 0)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';

            if (c == '-' && next == '-')
            {
                i = sql.IndexOfAny(Breaks, i);
            }
            else if (c == '/' && next == '*')
            {
                // Inside one a quote is no quote. One that never ends is the server's to refuse.
                i = EndOfBlockComment(sql, i);
            }
            else if (c == '"')
            {
                var end = EndOfQuote(sql, i, escapes: false);
                if (end < 0)
                {
                    yield return new BrokenQuote(QuoteKind.NotRead, sql[i..], null);
                    yield break;
                }

                if (HasBreak(sql, i, end)) yield return new BrokenQuote(QuoteKind.Name, sql[i..end], null) { Start = i };
                i = end;
            }
            else if (c == '\'' || (c is 'E' or 'e' && next == '\''))
            {
                // A literal goes on in the next one behind a line break, by the rules of the
                // first: 'a' ⏎ 'b' is 'ab', and the break between the two is in neither.
                var escapes = c != '\'';
                var start = i;
                var first = i;
                var quote = escapes ? i + 1 : i;
                while (true)
                {
                    var end = EndOfQuote(sql, quote, escapes);
                    if (end < 0)
                    {
                        if (sql.IndexOfAny(Breaks, start) >= 0) yield return new BrokenQuote(QuoteKind.NotRead, sql[start..], null);
                        yield break;
                    }

                    if (HasBreak(sql, quote, end))
                    {
                        // Behind U& a backslash is a code point's, and B and X hold digits: what such
                        // a literal is as an escape string is not said.
                        var prefixed = start == quote && start > 0 && (sql[start - 1] == '&' || IsWord(sql[start - 1]));
                        yield return new BrokenQuote(
                            QuoteKind.Literal,
                            sql[start..end],
                            prefixed ? null
                            : escapes ? OfAnEscapeString(sql[(quote + 1)..(end - 1)])
                            : AsEscapeString(sql[(quote + 1)..(end - 1)].Replace("''", "'", StringComparison.Ordinal)))
                        {
                            Start = start, Whole = WholeOf(sql, first, escapes),
                        };
                    }

                    if (!escapes && EscapesAQuote(sql, quote, end))
                    {
                        if (sql.IndexOfAny(Breaks, end) >= 0) yield return new BrokenQuote(QuoteKind.NotRead, sql[start..], null);
                        yield break;
                    }

                    i = end;
                    if (Continuation().Match(sql, end) is not { Success: true } continued) break;

                    start = quote = end + continued.Length - 1;
                }
            }
            else if (IsWordStart(c))
            {
                // A word to its end, dollar signs included: a$b$ opens no dollar quote. U&, B, X and
                // N ahead of a quote are passed over with it, and the quote ends as any other's.
                while (i < sql.Length && IsWord(sql[i])) i++;
            }
            else if (c == '$' && DollarQuote().Match(sql, i) is { Success: true } tag)
            {
                var close = sql.IndexOf(tag.Value, i + tag.Length, StringComparison.Ordinal);
                if (close < 0)
                {
                    yield return new BrokenQuote(QuoteKind.NotRead, sql[i..], null);
                    yield break;
                }

                var end = close + tag.Length;
                if (HasBreak(sql, i, end))
                    yield return new BrokenQuote(QuoteKind.Literal, sql[i..end], AsEscapeString(sql[(i + tag.Length)..close]))
                    {
                        Start = i, Whole = (i, end, AsEscapeString(sql[(i + tag.Length)..close])),
                    };
                i = end;
            }
            else
            {
                i++;
            }
        }
    }

    /// <summary>A text on one line, for a message: each line break as C# writes it.</summary>
    internal static string OnOneLine(string text)
        => text.Replace("\r", @"\r", StringComparison.Ordinal).Replace("\n", @"\n", StringComparison.Ordinal);

    // A text as an escape string on one line. No backslash in it stands ahead of a quote: Sql.Raw
    // refuses that beside a {Property} (#224), and the finding says to write the two together. A
    // backslash there is written as its code, \x5C, and doubled everywhere else.
    private static string AsEscapeString(string text)
    {
        StringBuilder written = new("E'");
        for (var i = 0; i < text.Length; i++)
        {
            written.Append(text[i] switch
            {
                '\'' => "''",
                '\r' => @"\r",
                '\n' => @"\n",
                '\\' => i + 1 == text.Length || text[i + 1] == '\'' ? @"\x5C" : @"\\",
                var other => other.ToString(),
            });
        }

        return Closed(written);
    }

    // Two dollar signs that look like a dollar quote are refused beside a {Property} as well.
    private static string Closed(StringBuilder written)
    {
        var text = written.Append('\'').ToString();
        return DollarQuoteAnywhere().IsMatch(text) ? text.Replace("$", @"\x24", StringComparison.Ordinal) : text;
    }

    // What is an escape string already. Its escapes stay as they are, but for those that put a
    // backslash ahead of a quote or of a line break.
    private static string OfAnEscapeString(string content)
    {
        StringBuilder written = new("E'");
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] != '\\')
            {
                written.Append(OnOneLine(content[i].ToString()));
                continue;
            }

            var rest = content.AsSpan(++i + 1);
            written.Append(content[i] switch
            {
                '\'' => "''",
                '\r' => @"\r",
                '\n' => @"\n",
                '$'  => "$",
                '\\' => rest.IsEmpty || rest[0] == '\'' || rest.StartsWith(@"\'") ? @"\x5C" : @"\\",
                var other => $@"\{other}",
            });
        }

        return Closed(written);
    }

    private static bool HasBreak(string sql, int start, int end) => sql.AsSpan(start, end - start).IndexOfAny('\r', '\n') >= 0;

    // The place behind the quote that closes the one at `start`, or -1. A doubled one closes nothing.
    private static int EndOfQuote(string sql, int start, bool escapes)
    {
        for (var i = start + 1; i < sql.Length; i++)
        {
            if (escapes && sql[i] == '\\') i++;
            else if (sql[i] == sql[start])
            {
                if (i + 1 < sql.Length && sql[i + 1] == sql[start]) i++;
                else return i + 1;
            }
        }

        return -1;
    }

    // Whether a quote of the literal, the one that closes it among them, stands behind an odd
    // number of backslashes: with standard_conforming_strings off it is no quote.
    private static bool EscapesAQuote(string sql, int start, int end)
    {
        var backslashes = 0;
        for (var i = start + 1; i < end; i++)
        {
            if (sql[i] == '\'' && backslashes % 2 == 1) return true;
            backslashes = sql[i] == '\\' ? backslashes + 1 : 0;
        }

        return false;
    }

    // A block comment holds others: each /* needs its */.
    private static int EndOfBlockComment(string sql, int start)
    {
        var depth = 0;
        for (var i = start; i + 1 < sql.Length; i++)
        {
            if (sql[i] == '/' && sql[i + 1] == '*') (depth, i) = (depth + 1, i + 1);
            else if (sql[i] == '*' && sql[i + 1] == '/')
            {
                (depth, i) = (depth - 1, i + 1);
                if (depth == 0) return i + 1;
            }
        }

        return sql.Length;
    }

    // Every character outside ASCII is a letter to the lexer.
    private static bool IsWordStart(char c) => char.IsAsciiLetter(c) || c is '_' or >= '\u0080';

    private static bool IsWord(char c) => IsWordStart(c) || char.IsAsciiDigit(c) || c == '$';

    [GeneratedRegex(@"\G\s*UESCAPE\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Uescape();

    [GeneratedRegex(@"\G\$(?:[A-Za-z_\u0080-\uffff][A-Za-z0-9_\u0080-\uffff]*)?\$", RegexOptions.CultureInvariant)]
    private static partial Regex DollarQuote();

    [GeneratedRegex(@"\$(?:[A-Za-z_][A-Za-z0-9_]*)?\$", RegexOptions.CultureInvariant)]
    private static partial Regex DollarQuoteAnywhere();

    // Blank space with a line break in it, comments to the end of their line included, and the
    // quote the literal goes on with.
    [GeneratedRegex(@"\G(?:[ \t\f\v]|--[^\r\n]*)*[\r\n](?:[ \t\f\v\r\n]|--[^\r\n]*[\r\n])*'", RegexOptions.CultureInvariant)]
    private static partial Regex Continuation();
}
