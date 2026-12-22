using System.Collections.Generic;
using System.Text;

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
/// <c>netstandard2.0</c>: what it reports of such SQL is what the translator refuses.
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
