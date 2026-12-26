using System.Text.RegularExpressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// A statement read as SQL Server reads one: what is a string or a delimited name, and what is a
/// comment. <c>'…'</c>, <c>"…"</c> and <c>[…]</c> end at their closing character, doubled inside;
/// no backslash escapes one, and there is no dollar quote. A line comment ends with its line, and
/// a block comment holds others.
/// </summary>
internal static partial class SqlServerText
{
    private enum Kind
    {
        /// <summary>One character that is in none of the other two.</summary>
        Plain,
        Quoted,
        Comment,
    }

    /// <summary>Whether a line break stands inside a string or a delimited name, where it is part of a value or a name.</summary>
    public static bool BreaksALineInAQuote(string sql)
        => Pieces(sql).Any(piece => piece.Kind == Kind.Quoted && sql.AsSpan(piece.Start, piece.End - piece.Start).ContainsAny('\r', '\n'));

    /// <summary>
    /// The statement without each terminator that ends none: one that only blanks, comments and
    /// further ones part from a closing parenthesis or from the options of the statement,
    /// <c>WITH (…)</c>. One that needs nothing is handed back as it is.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The kernel cuts a <c>;</c> at the end of SQL written by hand where every database would read
    /// it as one. Ahead of a last comment, where one might not, it stays for this reading: in
    /// <c>N'c:\'; -- it's</c> a backslash could escape the quote, and in <c>[it's] &lt;&gt; N'a'; -- it's</c>
    /// the brackets could be a subscript. The server then refuses what stands behind it (Msg 102, #670).
    /// </para>
    /// <para>
    /// Neither a parenthesis nor <c>WITH (</c> begins a statement, so no text the server takes is
    /// changed, whoever wrote it. Any other <c>;</c> stays: two statements have one between them,
    /// and one at the end the server takes.
    /// </para>
    /// </remarks>
    public static string WithoutIdleTerminators(string sql)
    {
        if (!sql.Contains(';', StringComparison.Ordinal)) return sql;

        List<int> cut = [], open = [];
        foreach (var (kind, start, _) in Pieces(sql))
        {
            if (kind == Kind.Comment || kind == Kind.Plain && char.IsWhiteSpace(sql[start])) continue;

            if (kind == Kind.Plain && sql[start] == ';')
            {
                open.Add(start);
                continue;
            }

            if (kind == Kind.Plain && open.Count > 0 && (sql[start] == ')' || Options().IsMatch(sql, start))) cut.AddRange(open);
            open.Clear();
        }

        return cut.Count == 0 ? sql : string.Concat(sql.Where((_, at) => cut.BinarySearch(at) < 0));
    }

    // Behind a blank, as every option is written: 1;WITH without its terminator would be one word.
    [GeneratedRegex(@"\G(?<=\s)WITH\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Options();

    // What does not end takes in the rest. A line comment ends at a carriage return by itself too
    // (A_comment_ends_where_the_dialect_reads_its_end).
    private static IEnumerable<(Kind Kind, int Start, int End)> Pieces(string sql)
    {
        for (var i = 0; i < sql.Length;)
        {
            var next = i + 1 < sql.Length ? sql[i + 1] : '\0';
            var (kind, end) = (sql[i], next) switch
            {
                ('\'' or '"', _) => (Kind.Quoted, EndOfQuote(sql, i, sql[i])),
                ('[', _)         => (Kind.Quoted, EndOfQuote(sql, i, ']')),
                ('-', '-')       => (Kind.Comment, sql.IndexOfAny(['\r', '\n'], i) is var line and >= 0 ? line : sql.Length),
                ('/', '*')       => (Kind.Comment, EndOfBlock(sql, i)),
                _                => (Kind.Plain, i + 1),
            };
            yield return (kind, i, end);
            i = end;
        }
    }

    private static int EndOfQuote(string sql, int start, char closing)
    {
        for (var i = start + 1; i < sql.Length; i++)
        {
            if (sql[i] != closing) continue;
            if (i + 1 == sql.Length || sql[i + 1] != closing) return i + 1;
            i++;
        }

        return sql.Length;
    }

    // One inside another, as the server reads them: the first end is the inner one's
    // (What_a_line_break_cannot_end_is_refused_by_the_server).
    private static int EndOfBlock(string sql, int start)
    {
        var depth = 0;
        for (var i = start; i + 1 < sql.Length; i++)
        {
            if (sql[i] == '/' && sql[i + 1] == '*') (depth, i) = (depth + 1, i + 1);
            else if (sql[i] == '*' && sql[i + 1] == '/') (depth, i) = (depth - 1, i + 1);
            if (depth == 0) return i + 1;
        }

        return sql.Length;
    }
}
