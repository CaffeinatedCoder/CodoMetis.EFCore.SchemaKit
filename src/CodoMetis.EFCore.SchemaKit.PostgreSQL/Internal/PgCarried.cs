using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// Writes a statement so that every way of applying a migration carries it. Three things inside a
/// quote reach the database changed, or not at all: a line break, since EF Core's idempotent
/// script indents every line and PostgreSQL keeps a quoted text as it was sent (#514); U+0085,
/// U+2028 and U+2029, which EF Core leaves in the migration's code, where they end a line of C#
/// (#541); and the text <c>$EF$</c>, between which Npgsql writes an idempotent script's block. Each
/// is written as its code: a literal as an escape string, a name with its code points. It is the
/// same object to the server. And a literal with a backslash is an escape string whatever else it
/// holds, since what a backslash is in a plain one is a setting of the session's (#737).
/// </summary>
/// <remarks>
/// <para>
/// One pass reads the SQL as PostgreSQL's lexer does (scan.l): <c>'…'</c> with a doubled quote,
/// <c>E'…'</c> with a backslash that escapes, a literal continued behind a line break, a dollar
/// quote with its tag, <c>"…"</c>, <c>U&amp;</c> ahead of either, a comment to the end of its line
/// and a nested block comment. A line break outside a quote is only blank space to the server
/// and stays, and in a comment the other two are written as a blank.
/// </para>
/// <para>
/// And one thing is taken out: a terminator with nothing but blank space and comments between it and
/// the next one, or the parenthesis it stands in. It ends no statement of its own, and an
/// idempotent script's block takes the statement between the two for none (42601). The kernel cuts
/// such a <c>;</c> of SQL written by hand where every database would read it as one; where one
/// might not, a backslash or a dollar quote ahead of it, it stays for this reading, which is
/// PostgreSQL's own (#657).
/// </para>
/// <para>
/// Two things stay as they are: a quote that is never closed, and a literal behind <c>N</c>,
/// <c>B</c> or <c>X</c>, or one of code points that states an escape character of its own. With a
/// line break in it each is a finding of the context's own model.
/// </para>
/// <para>
/// A backslash in a plain literal is read as a backslash, as <c>standard_conforming_strings</c> has
/// it by default and as every literal Npgsql writes assumes. In a session where that is off the
/// server read <c>'c:\temp'</c> as <c>c:</c>, a tab and <c>emp</c>, and a guard kept another row
/// than its lambda says. Written as <c>E'c:\\temp'</c> it is one text in every session. So is one
/// behind <c>N</c>, which is <c>nchar</c> and a plain literal to the lexer. A dollar quote, a name
/// and a comment have no escapes under either setting. What stands behind <c>B</c> or <c>X</c> takes
/// no backslash, and a literal of code points is refused where the setting is off, whatever it holds.
/// </para>
/// </remarks>
internal static partial class PgCarried
{
    // Where a line ends for EF Core's script, and for C#.
    private static readonly char[] LineEnds = ['\r', '\n', '\u0085', '\u2028', '\u2029'];

    private const string ScriptsTag = "$EF$";

    /// <summary>The statement as every way carries it. One that needs nothing is handed back as it is.</summary>
    public static string Statement(string sql) => Holds(sql) || HoldsATerminatorWithin(sql) || sql.Contains('\\') ? Read(sql, []) : sql;

    /// <summary>The quoted texts of the SQL that hold a line break and cannot be written otherwise, in order.</summary>
    public static IReadOnlyList<string> NotCarried(string sql)
    {
        List<string> left = [];
        if (Holds(sql)) Read(sql, left);
        return left;
    }

    /// <summary>The findings for one object, one for each quote that is not carried.</summary>
    /// <remarks>
    /// Asked of SQL written by hand alone, piece by piece as it was written. What a package or a
    /// lambda wrote is always carried, and the line breaks the kernel writes behind a comment are
    /// not the consumer's to take out.
    /// </remarks>
    /// <param name="table">The table the object landed on.</param>
    /// <param name="description">What a finding calls the object.</param>
    /// <param name="parts">The SQL of the declaration, each piece under the word a finding calls it by.</param>
    public static IEnumerable<SchemaDiagnostic> Findings(ITable table, string description, IEnumerable<(string Name, SqlTemplate? Sql)> parts)
        => from part in parts
           where part.Sql is not null
           from quote in ByHand(part.Sql!).SelectMany(NotCarried).Distinct(StringComparer.Ordinal)
           let isLineBreak = quote.AsSpan().ContainsAny('\r', '\n')
           select new LineBreakInQuotes(
               OnOneLine(table.Schema is { } schema ? $"{schema}.{table.Name}" : table.Name),
               OnOneLine(description),
               part.Name,
               OnOneLine(quote),
               isLineBreak ? PgStrings.LineBreakInAQuote : PgStrings.CharacterInAQuote)
           {
               IsLineBreak = isLineBreak,
           };

    // SQL written by hand is one text with the columns it names by a path.
    private static IEnumerable<string> ByHand(SqlTemplate template)
    {
        StringBuilder text = new();
        foreach (var segment in template.Segments)
        {
            if (segment is not SqlSegment.Text)
            {
                text.Append(segment is SqlSegment.Raw raw ? raw.Sql : "\"c\"");
                continue;
            }

            if (text.Length > 0) yield return text.ToString();
            text.Clear();
        }

        if (text.Length > 0) yield return text.ToString();
    }

    /// <summary>The SQL of a key or an element that is an expression; null for one that is a property.</summary>
    public static SqlTemplate? Of(KeyTarget target) => (target as KeyTarget.Template)?.Sql;

    /// <summary>A text on one line, for a message: each line break as C# writes it.</summary>
    internal static string OnOneLine(string text) => text.IndexOfAny(LineEnds) < 0 ? text : string.Concat(text.Select(c => Escaped(c) ?? c.ToString()));

    private static bool Holds(string text) => text.IndexOfAny(LineEnds) >= 0 || text.Contains(ScriptsTag, StringComparison.Ordinal);

    // One that is not at the end, in a quote or a comment or as itself: only then is there one to take out.
    private static bool HoldsATerminatorWithin(string sql) => sql.AsSpan().TrimEnd().TrimEnd(';').Contains(';');

    private static string Read(string sql, List<string> left)
    {
        StringBuilder text = new(sql.Length + 16);

        // Where a terminator was written that only blank space and comments stand behind; -1 for none.
        var terminator = -1;

        // What is not written otherwise stays as it was sent, and is told of where a line ends in it.
        void Leave(int start, int end)
        {
            if (sql.IndexOfAny(LineEnds, start, end - start) >= 0) left.Add(sql[start..end]);
            text.Append(sql, start, end - start);
        }

        // Ahead of a prefix a word would take it in: LIKE'…' is LIKE E'…'.
        void Write(string prefixed)
        {
            if (text.Length > 0 && IsWord(text[^1])) text.Append(' ');
            text.Append(prefixed);
        }

        for (var i = 0; i < sql.Length;)
        {
            var c = sql[i];
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            var start = i;

            // A terminator that ended nothing, and whether this is one that may not.
            if (terminator >= 0 && c is ';' or ')') text.Remove(terminator, 1);
            if (c == ';') terminator = text.Length;
            else if (!char.IsWhiteSpace(c) && (c, next) is not (('-', '-') or ('/', '*'))) terminator = -1;

            if ((c, next) is ('-', '-') or ('/', '*'))
            {
                // Inside one a quote is no quote. A block that never ends is the server's to refuse.
                i = c == '/' ? EndOfBlockComment(sql, i) : sql.IndexOfAny(['\r', '\n'], i) is var end and >= 0 ? end : sql.Length;
                text.Append(AsBlankSpace(sql[start..i]));
            }
            else if (c == '"')
            {
                i = EndOfQuote(sql, i, escapes: false);
                if (i < 0) { Leave(start, sql.Length); break; }

                if (Holds(sql[start..i])) Write("U&" + OfCodePoints(sql[start..i].Replace(@"\", @"\\", StringComparison.Ordinal)));
                else text.Append(sql, start, i - start);
            }
            else if (c == '\'' || (c is 'E' or 'e' && next == '\''))
            {
                var escapes = c != '\'';
                var literal = LiteralAt(sql, escapes ? i + 1 : i, escapes);
                if (literal.End < 0) { Leave(start, sql.Length); break; }

                i = literal.End;
                if (escapes && literal.Holds) Write(OfAnEscapeString(literal.Content));
                else if (!escapes && (literal.Holds || literal.Content.Contains('\\'))) Write(AsEscapeString(OfAPlainLiteral(literal)));
                else text.Append(sql, start, i - start);
            }
            else if (IsWordStart(c))
            {
                // A word to its end, dollar signs included: a$b$ opens no dollar quote.
                while (i < sql.Length && IsWord(sql[i])) i++;
                var word = sql.AsSpan(start, i - start);
                var behind = i < sql.Length ? sql[i] : '\0';

                if (behind == '&' && word is "U" or "u" && i + 1 < sql.Length && sql[i + 1] is '\'' or '"')
                {
                    var quote = i + 1;
                    var literal = sql[quote] == '"' ? NameAt(sql, quote) : LiteralAt(sql, quote, escapes: false);
                    if (literal.End < 0) { Leave(start, sql.Length); break; }

                    i = literal.End;
                    if (!literal.Holds) text.Append(sql, start, i - start);
                    else if (StatesItsEscape(sql, i)) Leave(start, i);
                    else text.Append(sql, start, 2).Append(OfCodePoints(sql[quote] + literal.Content + sql[quote]));
                }
                else if (behind == '\'' && word is "N" or "n" or "B" or "b" or "X" or "x")
                {
                    var literal = LiteralAt(sql, i, escapes: false);
                    if (literal.End < 0) { Leave(start, sql.Length); break; }

                    i = literal.End;
                    // One with a line end in it is a finding with a backslash as without.
                    if (word is "N" or "n" && literal.Content.Contains('\\') && literal.Content.IndexOfAny(LineEnds) < 0) text.Append("nchar ").Append(AsEscapeString(OfAPlainLiteral(literal)));
                    else Leave(start, i);
                }
                else
                {
                    text.Append(word);
                }
            }
            else if (c == '$' && DollarQuote().Match(sql, i) is { Success: true, Value: var tag })
            {
                var close = sql.IndexOf(tag, i + tag.Length, StringComparison.Ordinal);
                if (close < 0) { Leave(start, sql.Length); break; }

                // Behind a dollar quote no literal goes on, and behind an escape string one would.
                i = close + tag.Length;
                if (Continuation().IsMatch(sql, i)) Leave(start, i);
                else if (Holds(sql[start..i])) Write(AsEscapeString(sql[(start + tag.Length)..close]));
                else text.Append(sql, start, i - start);
            }
            else
            {
                text.Append(c);
                i++;
            }
        }

        return text.ToString();
    }

    /// <summary>A quoted text as the server joins it.</summary>
    /// <param name="End">The place behind it, or -1 where it is never closed.</param>
    /// <param name="Content">What stands between its quotes, all parts of a literal that goes on behind a line break as one.</param>
    /// <param name="Holds">Whether something in it, or in a comment between two parts, is not carried as it is.</param>
    private readonly record struct Quoted(int End, string Content, bool Holds);

    private static Quoted NameAt(string sql, int start)
        => EndOfQuote(sql, start, escapes: false) is var end and >= 0 ? new Quoted(end, sql[(start + 1)..(end - 1)], Holds(sql[start..end])) : new Quoted(-1, "", false);

    // A literal goes on in the next one behind a line break, by the rules of the first:
    // 'a' ⏎ 'b' is 'ab', and the break between the two is in neither.
    private static Quoted LiteralAt(string sql, int start, bool escapes)
    {
        StringBuilder content = new();
        var holds = false;
        for (var quote = start; ;)
        {
            var end = EndOfQuote(sql, quote, escapes);
            if (end < 0) return new Quoted(-1, "", false);

            var part = sql[(quote + 1)..(end - 1)];
            content.Append(escapes ? WithItsLastEscapeInFull(part) : part);
            holds |= Holds(part);
            if (Continuation().Match(sql, end) is not { Success: true, Value: var between })
                return new Quoted(end, content.ToString(), holds);

            holds |= AsBlankSpace(between) != between;
            quote = end + between.Length - 1;
        }
    }

    // An escape ends with its part: E'\x4' ⏎ '1' is \x04 and a 1, where \x41 is an A (#580), and
    // one without a digit is the letter.
    private static string WithItsLastEscapeInFull(string part)
        => ShortEscapeAtTheEnd().Replace(part, escape => escape.Groups["hex"] is { Success: true } hex ? hex.Length == 0 ? "x" : $@"\x0{hex.Value}" : $@"\{escape.Groups["octal"].Value.PadLeft(3, '0')}");

    private static string OfAPlainLiteral(Quoted literal) => literal.Content.Replace("''", "'", StringComparison.Ordinal);

    private static string AsEscapeString(string text)
        => "E'" + WithoutTheTag(string.Concat(text.Select(c => c switch { '\'' => "''", '\\' => @"\\", _ => Escaped(c) ?? c.ToString() })), @"\x24") + "'";

    // What is an escape string already keeps its escapes, but for a backslash ahead of what is
    // written as a code here: ahead of any character without a meaning of its own it is passed over.
    private static string OfAnEscapeString(string content)
    {
        StringBuilder written = new();
        for (var i = 0; i < content.Length; i++)
        {
            var escapes = content[i] == '\\' && ++i < content.Length;
            written.Append(Escaped(content[i]) ?? (escapes && content[i] != '$' ? $@"\{content[i]}" : content[i].ToString()));
        }

        return "E'" + WithoutTheTag(written.ToString(), @"\x24") + "'";
    }

    // "a⏎b" as "a\000Ab", behind U&.
    private static string OfCodePoints(string quoted)
        => WithoutTheTag(string.Concat(quoted.Select(c => LineEnds.Contains(c) ? $@"\{(int)c:X4}" : c.ToString())), @"\0024");

    // Of $EF$EF$ each dollar sign that begins the tag.
    private static string WithoutTheTag(string text, string dollar) => TagsDollar().Replace(text, dollar);

    private static string? Escaped(char c)
        => c switch
        {
            '\r'                                  => @"\r",
            '\n'                                  => @"\n",
            '\u0085' or '\u2028' or '\u2029' => $@"\u{(int)c:x4}",
            _                                     => null,
        };

    // A comment is blank space whatever it says. Its line breaks stay: one ends it, or it holds others.
    private static string AsBlankSpace(string comment)
        => WithoutTheTag(comment.Replace('\u0085', ' ').Replace('\u2028', ' ').Replace('\u2029', ' '), " ");

    // Whether UESCAPE stands behind a text of code points, past what the server takes for blank
    // space, a comment too.
    private static bool StatesItsEscape(string sql, int i)
    {
        while (i < sql.Length)
        {
            if (char.IsWhiteSpace(sql[i])) i++;
            else if (string.CompareOrdinal(sql, i, "--", 0, 2) == 0) i = sql.IndexOfAny(['\r', '\n'], i) is var end and >= 0 ? end : sql.Length;
            else if (string.CompareOrdinal(sql, i, "/*", 0, 2) == 0) i = EndOfBlockComment(sql, i);
            else return Uescape().IsMatch(sql, i);
        }

        return false;
    }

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

    [GeneratedRegex(@"\GUESCAPE\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Uescape();

    [GeneratedRegex(@"\G\$(?:[A-Za-z_\u0080-\uffff][A-Za-z0-9_\u0080-\uffff]*)?\$", RegexOptions.CultureInvariant)]
    private static partial Regex DollarQuote();

    [GeneratedRegex(@"\$(?=EF\$)", RegexOptions.CultureInvariant)]
    private static partial Regex TagsDollar();

    [GeneratedRegex(@"(?<=(?<!\\)(?:\\\\)*)\\(?:x(?<hex>[0-9A-Fa-f]?)|(?<octal>[0-7]{1,2}))\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShortEscapeAtTheEnd();

    // Blank space with a line break in it, comments to the end of their line included, and the
    // quote the literal goes on with. Atomic: a row of hyphens can be read as comments in a number
    // of ways that doubles with every few of them.
    [GeneratedRegex(@"\G(?>(?:[ \t\f\v]|--[^\r\n]*)*)[\r\n](?:[ \t\f\v\r\n]|--[^\r\n]*[\r\n])*'", RegexOptions.CultureInvariant)]
    private static partial Regex Continuation();
}
