using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.Declarations.Internal;

/// <summary>
/// What of SQL written by hand is a comment, a literal and a delimited name, which the scan for a
/// <c>{Path}</c> has to know: an apostrophe opens a literal in none of the other two, and read as
/// one it turned the scan round for the rest of the text, so a literal's braces became a column and
/// a path stayed text (#547, #558).
/// </summary>
/// <remarks>
/// <para>
/// By the kernel's one grammar for every provider: a comment is <c>--</c> to the end of the line
/// and <c>/* … */</c>, a literal stands in single quotes, a name in double quotes. Two things a
/// database decides, and the text says which it is, since read the other way it does not end:
/// whether a block comment holds another (PostgreSQL and SQL Server: yes, SQLite: no), and whether
/// brackets and backticks delimit a name (SQL Server and SQLite) or are a subscript and an
/// operator's character (PostgreSQL). Where both readings end and tell another place for a
/// literal, the text is not read (<see cref="IsAmbiguous" />).
/// </para>
/// <para>
/// The analyzer compiles this file too, for <c>netstandard2.0</c>: what it reports of such SQL is
/// what the translator refuses. So does the PostgreSQL package, for the statements of 5.x it
/// replays, which no rule of the kernel's reaches.
/// </para>
/// </remarks>
internal static class SqlComments
{
    /// <summary>One reading of a text.</summary>
    private sealed class Reading
    {
        /// <summary>Where each comment starts and ends, in their order.</summary>
        public List<(int Start, int End)> Comments { get; } = [];

        /// <summary>Where a brace is no placeholder: a literal, and what stands between two quotes within one comment.</summary>
        public List<(int Start, int End)> Literals { get; } = [];

        /// <summary>Whether every comment, literal and name ends.</summary>
        public bool Ends { get; set; } = true;

        /// <summary>Whether an apostrophe that is not one of a pair stands in brackets or backticks read as a name.</summary>
        public bool HasAnOddQuoteInAName { get; set; }
    }

    /// <summary>Where each comment starts and ends, in their order.</summary>
    public static IReadOnlyList<(int Start, int End)> Of(string sql) => Read(sql).Comments;

    /// <summary>Where a brace is text and no placeholder, in their order.</summary>
    public static IReadOnlyList<(int Start, int End)> Literals(string sql) => Read(sql).Literals;

    /// <summary>
    /// Whether brackets or backticks in the text can be read in two ways that tell another place
    /// for a literal: <c>[it's] &lt;&gt; '{Code}' OR [it's] IS NULL</c> is two names or two literals.
    /// </summary>
    public static bool IsAmbiguous(string sql)
        => HoldsBracketsOrBackticks(sql)
           && Read(sql, names: false) is { Ends: true } plain && Read(sql, names: true) is { Ends: true, HasAnOddQuoteInAName: true } named
           && !Placeholders(sql, plain).SequenceEqual(Placeholders(sql, named));

    private static bool HoldsBracketsOrBackticks(string sql) => sql.IndexOfAny(['[', '`']) >= 0;

    private static IEnumerable<int> Placeholders(string sql, Reading reading)
        => Enumerable.Range(0, sql.Length).Where(at => sql[at] == '{' && !reading.Literals.Any(literal => literal.Start <= at && at < literal.End));

    // A subscript, unless it does not end so and a name does. With no apostrophe that is not one of
    // a pair in a bracket the two differ in nothing the scan asks.
    private static Reading Read(string sql)
    {
        var plain = Read(sql, names: false);
        return !plain.Ends && HoldsBracketsOrBackticks(sql) && Read(sql, names: true) is { Ends: true } named ? named : plain;
    }

    private static Reading Read(string sql, bool names)
        => Read(sql, names, nested: true) is { Ends: true } nested ? nested : Read(sql, names, nested: false);

    private static Reading Read(string sql, bool names, bool nested)
    {
        Reading reading = new();
        for (var i = 0; i < sql.Length;)
        {
            var end = sql[i] switch
            {
                '\''                                                   => EndOfQuote(sql, i, '\''),
                '"'                                                    => EndOfQuote(sql, i, '"'),
                '[' when names                                         => EndOfQuote(sql, i, ']'),
                '`' when names                                         => EndOfQuote(sql, i, '`'),
                '-' when string.CompareOrdinal(sql, i, "--", 0, 2) == 0 => sql.IndexOfAny(['\n', '\r'], i) is >= 0 and var line ? line : sql.Length,
                '/' when string.CompareOrdinal(sql, i, "/*", 0, 2) == 0 => EndOfBlock(sql, i, nested),
                _                                                      => i + 1,
            };

            // Not closed: it takes in the rest.
            if (end < 0) (end, reading.Ends) = (sql.Length, false);

            if (sql[i] == '\'') reading.Literals.Add((i, end));
            else if (sql[i] is '[' or '`' && end > i + 1) reading.HasAnOddQuoteInAName |= sql.Substring(i, end - i).Count(ch => ch == '\'') % 2 == 1;
            else if (sql[i] is '-' or '/' && end > i + 1)
            {
                reading.Comments.Add((i, end));

                // Within a comment a path is found as it always was, by the comment's own quotes:
                // nothing of a text that was read right is stored otherwise.
                for (var at = sql.IndexOf('\'', i, end - i); at >= 0; at = at + 1 < end ? sql.IndexOf('\'', at + 1, end - at - 1) : -1)
                {
                    var closing = at + 1 < end ? sql.IndexOf('\'', at + 1, end - at - 1) : -1;
                    reading.Literals.Add((at, closing < 0 ? end : closing + 1));
                    if (closing < 0) break;
                    at = closing;
                }
            }

            i = end;
        }

        return reading;
    }

    // Behind the quote that closes the one at the start, or -1. A doubled one closes nothing.
    private static int EndOfQuote(string sql, int start, char closing)
    {
        for (var i = start + 1; i < sql.Length; i++)
        {
            if (sql[i] != closing) continue;
            if (i + 1 >= sql.Length || sql[i + 1] != closing) return i + 1;
            i++;
        }

        return -1;
    }

    private static int EndOfBlock(string sql, int start, bool nested)
    {
        var depth = 1;
        for (var i = start + 2; i < sql.Length - 1; i++)
        {
            if (nested && sql[i] == '/' && sql[i + 1] == '*') depth++;
            else if (sql[i] == '*' && sql[i + 1] == '/') depth--;
            else continue;

            i++;
            if (depth == 0) return i + 1;
        }

        return -1;
    }

    /// <summary>The text with a blank in place of each comment.</summary>
    public static string Without(string sql)
    {
        StringBuilder text = new(sql.Length);
        var from = 0;
        foreach (var (start, end) in Of(sql))
        {
            text.Append(sql, from, start - from).Append(' ');
            from = end;
        }

        return text.Append(sql, from, sql.Length - from).ToString();
    }

    /// <summary>
    /// What to take out of SQL written by hand so that no statement terminator is at its end: each
    /// one behind which only blanks, comments and further ones stand, and the blanks behind the last.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One ahead of a comment is at the end as well. Left there, the terminator the statement gets
    /// is a second one, which an idempotent script of PostgreSQL's does not take, and whatever
    /// else is written behind the SQL is a statement of its own.
    /// </para>
    /// <para>
    /// What stands between them stays, a line break that ends a comment too. A comment is looked
    /// for only where the literals are read for certain: behind a dollar quote or a backslash
    /// before a quote, what looks like a terminator and a comment may be a value, which would
    /// lose a character without a word. Nothing is taken out of SQL that is nothing else.
    /// </para>
    /// </remarks>
    /// <param name="sql">The SQL, with any character that is no blank in the place of a column.</param>
    /// <param name="terminator">The provider's statement terminator.</param>
    public static IReadOnlyList<(int Start, int End)> Terminators(string sql, string terminator)
    {
        List<(int Start, int End)> cut = [];

        // At the very end no comment has to be known of: in one that ends the text it goes too.
        var end = sql.Length;
        while (EndsWith(sql, end, terminator) is { } at) end = at;
        if (end < sql.Length) cut.Add((end, sql.Length));

        if (!HasALiteralNotRead(sql) && !IsReadInTwoWays(sql))
        {
            var comments = Of(sql);
            for (var last = comments.Count - 1; last >= 0 && IsBlank(sql, comments[last].End, end); last--)
            {
                end = comments[last].Start;
                while (EndsWith(sql, end, terminator) is { } at)
                {
                    cut.Insert(0, (at, at + terminator.Length));
                    end = at;
                }
            }
        }

        return cut.Count > 0 && HoldsSql(sql, cut) ? cut : [];
    }

    /// <summary>The text without the ranges.</summary>
    public static string Cut(string sql, IReadOnlyList<(int Start, int End)> ranges)
    {
        StringBuilder text = new(sql.Length);
        var from = 0;
        foreach (var (start, end) in ranges)
        {
            text.Append(sql, from, start - from);
            from = end;
        }

        return text.Append(sql, from, sql.Length - from).ToString();
    }

    /// <summary>
    /// Whether the text holds, outside its comments, a literal the reading of quotes does not
    /// know: one with a backslash before a quote, which in an escape string does not end it, or a
    /// dollar quote, which is no quote at all.
    /// </summary>
    public static bool HasALiteralNotRead(string sql)
    {
        var read = Without(sql);
        return read.Contains(@"\'") || DollarQuote.IsMatch(read);
    }

    private static readonly Regex DollarQuote = new(@"\$([A-Za-z_][A-Za-z0-9_]*)?\$", RegexOptions.CultureInvariant);

    // Where the terminator starts that the text up to here ends with, past blanks.
    private static int? EndsWith(string sql, int end, string terminator)
    {
        while (end > 0 && char.IsWhiteSpace(sql[end - 1])) end--;
        var at = end - terminator.Length;
        return at >= 0 && string.CompareOrdinal(sql, at, terminator, 0, terminator.Length) == 0 ? at : null;
    }

    // Whether what is a comment depends on what brackets and backticks are: [a; --b] is a name.
    private static bool IsReadInTwoWays(string sql)
        => HoldsBracketsOrBackticks(sql) && Read(sql, names: false) is var plain && Read(sql, names: true) is var named
           && !plain.Comments.SequenceEqual(named.Comments) && plain.Ends == named.Ends;

    private static bool IsBlank(string sql, int start, int end) => start >= end || sql.Substring(start, end - start).Trim().Length == 0;

    private static bool HoldsSql(string sql, IReadOnlyList<(int Start, int End)> cut) => Without(Cut(sql, cut)).Trim().Length > 0;
}
