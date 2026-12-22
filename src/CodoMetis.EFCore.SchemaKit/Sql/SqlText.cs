using System.Text;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// SQL as it is composed, part by part, by the one rule every composer in the kernel follows:
/// SQL written by hand never shares its last line with what is written behind it when that line
/// holds <c>--</c> (#546).
/// </summary>
/// <remarks>
/// <para>
/// What stood behind such SQL was in its comment: an index's options, without an error, a
/// closing parenthesis, a statement's terminator. So a blank and a line break are written before
/// the next part, and before nothing else: SQL written by hand keeps its own text, since
/// descriptors compare by it, and a statement without such a line is the statement it was.
/// </para>
/// <para>
/// Nothing reads the SQL. A <c>--</c> inside a literal or a name is taken for a comment too, and
/// there a line break is blank space, since the literal is closed; one that is not closed is the
/// server's to refuse, with the break or without it. The blank ahead of the break is for a
/// text that ends with a backslash, which SQL Server takes out of a constant together with the
/// line break behind it.
/// </para>
/// </remarks>
internal sealed class SqlText
{
    /// <summary>What ends a line comment ahead of the next part.</summary>
    private const string Break = " \n";

    private readonly StringBuilder _text;

    // Whether the last line holds "--" of SQL written by hand.
    private bool _open;

    public SqlText(int capacity = 16) => _text = new StringBuilder(capacity);

    /// <summary>
    /// Where the last <c>--</c> of SQL written by hand stands in the text, negative for none. A
    /// place and no answer: the end of the text can still be taken off, a line break with it.
    /// </summary>
    public int Comment { get; private set; } = -1;

    /// <summary>Text of a contributor's, a package's or the dialect's.</summary>
    public SqlText Append(string part)
    {
        if (part.Length == 0) return this;
        Close();
        _text.Append(part);
        return this;
    }

    /// <summary>A composed piece, which knows what it holds of SQL written by hand.</summary>
    public SqlText Append(SqlFragment fragment)
    {
        if (fragment.Text.Length == 0) return this;
        Close();
        if (fragment.Comment >= 0) Comment = _text.Length + fragment.Comment;
        _open = EndsInAComment(fragment.Text, fragment.Comment);
        _text.Append(fragment.Text);
        return this;
    }

    /// <summary>
    /// A piece of SQL written by hand. Nothing is written ahead of it: what stands there is
    /// closed already, or is the same SQL, before a column it names by a path.
    /// </summary>
    public SqlText AppendByHand(string sql)
    {
        var comment = sql.LastIndexOf("--", StringComparison.Ordinal);
        if (comment >= 0)
        {
            Comment = _text.Length + comment;
            _open = EndsInAComment(sql, comment);
        }
        else if (sql.Contains('\n'))
        {
            _open = false;
        }

        _text.Append(sql);
        return this;
    }

    /// <summary>A column that SQL written by hand names by a path: a part of that SQL, within a comment of it too.</summary>
    public SqlText AppendWithin(string column)
    {
        _text.Append(column);
        return this;
    }

    /// <summary>The text with its end closed, for a terminator behind it.</summary>
    /// <param name="text">The text, whose end may have been trimmed since it was composed.</param>
    /// <param name="comment">Where its last <c>--</c> of SQL written by hand stands; negative for none.</param>
    public static string Closed(string text, int comment) => EndsInAComment(text, comment) ? text + Break : text;

    public override string ToString() => _text.ToString();

    private void Close()
    {
        if (_open) _text.Append(Break);
        _open = false;
    }

    // Only a line feed is taken for a line's end: where a database ends a line at less, the break
    // is one blank line more, and where it does not, the comment goes on.
    private static bool EndsInAComment(string text, int comment) => comment >= 0 && text.IndexOf('\n', comment) < 0;
}
