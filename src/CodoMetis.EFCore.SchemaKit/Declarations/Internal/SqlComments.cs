using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.Declarations.Internal;

/// <summary>
/// The comments of SQL written by hand, which the scan for a <c>{Path}</c> has to know of: an
/// apostrophe in one opens no literal, and read as one it turned the scan round for the rest of
/// the text, so a literal's braces became a column and a path stayed text (#547).
/// </summary>
/// <remarks>
/// A comment is told by the kernel's one grammar for every provider: <c>--</c> to the end of the
/// line and <c>/* … */</c>, outside a literal in single quotes, and outside a name in double quotes
/// or brackets, where neither is a comment. In brackets on PostgreSQL, a subscript, a comment is
/// passed over and read as it was before. The analyzer compiles this file too, for
/// <c>netstandard2.0</c>: what it reports of such SQL is what the translator refuses. So does the
/// PostgreSQL package, for the statements of 5.x it replays, which no rule of the kernel's reaches.
/// </remarks>
internal static class SqlComments
{
    /// <summary>Where each comment starts and ends, in their order.</summary>
    /// <remarks>
    /// PostgreSQL and SQL Server read a comment inside a comment, SQLite does not. Read with the
    /// inner ones, a text whose block comment never ends is no SQL to the first two, and is what
    /// every text with an inner <c>/*</c> looks like that SQLite takes, since a further
    /// <c>*/</c> is a syntax error there. So the text itself says which of the two it is.
    /// </remarks>
    public static IReadOnlyList<(int Start, int End)> Of(string sql) => Read(sql, nested: true) ?? Read(sql, nested: false)!;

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

        if (!HasALiteralNotRead(sql))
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

    private static bool IsBlank(string sql, int start, int end) => start >= end || sql.Substring(start, end - start).Trim().Length == 0;

    private static bool HoldsSql(string sql, IReadOnlyList<(int Start, int End)> cut) => Without(Cut(sql, cut)).Trim().Length > 0;

    // Null where the comments nest and one is not closed.
    private static List<(int Start, int End)>? Read(string sql, bool nested)
    {
        List<(int, int)> comments = [];
        var inLiteral = false;
        char? name = null;

        for (var i = 0; i < sql.Length; i++)
        {
            var ch = sql[i];

            // As the scan reads a literal, in a name too: the two have to agree on where one is.
            if (ch == '\'') inLiteral = !inLiteral;
            else if (name is { } closing) name = ch == closing ? null : name;
            else if (inLiteral) continue;
            else if (ch is '"' or '[') name = ch == '[' ? ']' : ch;
            else if (string.CompareOrdinal(sql, i, "--", 0, 2) == 0)
            {
                var end = sql.IndexOfAny(['\n', '\r'], i) is >= 0 and var line ? line : sql.Length;
                comments.Add((i, end));
                i = end - 1;
            }
            else if (string.CompareOrdinal(sql, i, "/*", 0, 2) == 0)
            {
                if (EndOfBlock(sql, i, nested) is not { } end) return null;
                comments.Add((i, end));
                i = end - 1;
            }
        }

        return comments;
    }

    private static int? EndOfBlock(string sql, int start, bool nested)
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

        return nested ? null : sql.Length;
    }
}
