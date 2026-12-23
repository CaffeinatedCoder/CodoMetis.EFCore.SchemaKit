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
/// operator's character (PostgreSQL). Where both readings end and a brace is in a literal by one
/// of them alone, the text is not read (<see cref="IsAmbiguous" />).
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

        /// <summary>Where a brace is no placeholder: a literal, a delimited name that is more than one, and what stands between two quotes within one comment.</summary>
        public List<(int Start, int End)> Literals { get; } = [];

        /// <summary>What stands in brackets or backticks, where they are read as a name's and may be a subscript's.</summary>
        public List<(int Start, int End)> Names { get; } = [];

        /// <summary>Whether every comment, literal and name ends.</summary>
        public bool Ends { get; set; } = true;
    }

    /// <summary>Where each comment starts and ends, in their order.</summary>
    public static IReadOnlyList<(int Start, int End)> Of(string sql) => Read(sql).Comments;

    /// <summary>Where a brace is text and no placeholder, in their order.</summary>
    public static IReadOnlyList<(int Start, int End)> Literals(string sql) => Read(sql).Literals;

    /// <summary>
    /// Whether a brace of the text is a placeholder in one reading and in a literal in another,
    /// and both end: <c>[it's] &lt;&gt; '{Code}' OR [it's] IS NULL</c> is two names or two literals.
    /// One within the brackets tells nothing: <c>ARRAY['a', '{Code}']</c> as a name holds no path.
    /// </summary>
    public static bool IsAmbiguous(string sql)
    {
        var readings = Scans(sql).Where(reading => reading.Ends).ToList();
        for (var at = sql.IndexOf('{'); at >= 0 && readings.Count > 1; at = sql.IndexOf('{', at + 1))
            if (readings.Where(reading => !Holds(reading.Names, at)).Select(reading => Holds(reading.Literals, at)).Distinct().Count() > 1) return true;

        return false;
    }

    private static bool HoldsBracketsOrBackticks(string sql) => sql.IndexOfAny(['[', '`']) >= 0;

    private static bool Holds(List<(int Start, int End)> ranges, int at) => ranges.Exists(range => range.Start <= at && at < range.End);

    // The first reading that ends, brackets as a subscript ahead of brackets as a name and a
    // comment in another ahead of none; where none ends, the first. Where two end that tell
    // something else of a brace, the text is refused (IsAmbiguous).
    private static Reading Read(string sql)
    {
        Reading? first = null;
        foreach (var reading in Scans(sql))
        {
            if (reading.Ends) return reading;
            first ??= reading;
        }

        return first!;
    }

    private static IEnumerable<Reading> Scans(string sql)
        => from names in HoldsBracketsOrBackticks(sql) ? s_either : s_no
           from nested in s_nestedFirst
           select Read(sql, names, nested);

    /// <summary>In which literals a backslash escapes what is behind it.</summary>
    private enum Escapes
    {
        InNone,

        /// <summary>PostgreSQL's <c>E'…'</c>.</summary>
        BehindE,

        /// <summary>PostgreSQL's with <c>standard_conforming_strings</c> off.</summary>
        InAll,
    }

    private static readonly Escapes[] s_noEscapes = [Escapes.InNone], s_everyEscape = [Escapes.InNone, Escapes.BehindE, Escapes.InAll];

    private static readonly bool[] s_no = [false], s_either = [false, true], s_nestedFirst = [true, false];

    // A dollar quote, and a backslash that escapes in single quotes, are PostgreSQL's. The scan for a
    // path knows neither and refuses such text beside braces; Terminators asks each way.
    private static Reading Read(string sql, bool names, bool nested, bool dollars = false, Escapes escapes = Escapes.InNone)
    {
        Reading reading = new();

        // Where the last character stands that is no blank and in no comment, whether the word it is
        // of stands behind a dot, and how many brackets are open.
        var (behind, afterADot, open) = (-1, false, 0);
        for (var i = 0; i < sql.Length;)
        {
            // The end of a comment that ended before: this reading is not the one. In 2*/* c */3 the
            // sign is ahead of a comment, which is how PostgreSQL's lexer takes an operator apart.
            if (string.CompareOrdinal(sql, i, "*/", 0, 2) == 0 && string.CompareOrdinal(sql, i + 1, "/*", 0, 2) != 0) (i, reading.Ends) = (i + 1, false);

            var isAName = sql[i] is '[' or '`' && !CanBeASubscript(sql, behind, afterADot, open) && IsANameWithABrace(sql, i, sql[i] == '[' ? ']' : '`');
            var end = sql[i] switch
            {
                '\''                                                   => EndOfQuote(sql, i, '\'', escapes == Escapes.InAll || escapes == Escapes.BehindE && IsBehindE(sql, i)),
                '$' when dollars                                       => EndOfDollarQuote(sql, i),
                '"'                                                    => EndOfQuote(sql, i, '"'),
                '[' when names || isAName                              => EndOfQuote(sql, i, ']'),
                '`' when names || isAName                              => EndOfQuote(sql, i, '`'),
                '-' when string.CompareOrdinal(sql, i, "--", 0, 2) == 0 => sql.IndexOfAny(['\n', '\r'], i) is >= 0 and var line ? line : sql.Length,
                '/' when string.CompareOrdinal(sql, i, "/*", 0, 2) == 0 => EndOfBlock(sql, i, nested),
                _                                                      => i + 1,
            };

            // Not closed: it takes in the rest.
            if (end < 0) (end, reading.Ends) = (sql.Length, false);

            if (sql[i] == '\'') reading.Literals.Add((i, end));
            else if (sql[i] == '"')
            {
                if (!IsAPathAlone(sql, i, end)) reading.Literals.Add((i, end));
            }
            else if (sql[i] is '[' or '`' && end > i + 1)
            {
                // A name in either reading tells something of its brace; one that may be a subscript does not.
                if (!isAName) reading.Names.Add((i, end));
                if (!IsAPathAlone(sql, i, end)) reading.Literals.Add((i, end));
            }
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

                i = end;
                continue;
            }

            // Counted within brackets too, so that the count is one in each reading.
            if (sql[i] is '[' or ']')
                for (var at = i; at < end; at++)
                    if (sql[at] == '[') open++;
                    else if (sql[at] == ']' && open > 0) open--;

            if (!char.IsWhiteSpace(sql[i]))
            {
                if (!IsWithinAWord(sql, i)) afterADot = behind >= 0 && sql[behind] == '.';
                behind = end - 1;
            }

            i = end;
        }

        return reading;
    }

    // Behind the quote that closes the one at the start, or -1. A doubled one closes nothing.
    private static int EndOfQuote(string sql, int start, char closing, bool escapes = false)
    {
        for (var i = start + 1; i < sql.Length; i++)
        {
            if (escapes && sql[i] == '\\') i++;
            else if (sql[i] != closing) continue;
            else if (i + 1 >= sql.Length || sql[i + 1] != closing) return i + 1;
            else i++;
        }

        return -1;
    }

    // Behind the dollar quote that opens here, or -1. A dollar sign that opens none, one within a
    // word among them, is a character.
    private static int EndOfDollarQuote(string sql, int start)
    {
        if (IsWithinAWord(sql, start) || DollarQuote.Match(sql, start) is not { Success: true } tag || tag.Index != start) return start + 1;

        var close = sql.IndexOf(tag.Value, start + tag.Length, System.StringComparison.Ordinal);
        return close < 0 ? -1 : close + tag.Length;
    }

    // "{Note}": the path is the column it was before a delimited name was read (#558). Of a column
    // the database writes bare it is that column's name, note, delimited by hand.
    private static bool IsAPathAlone(string sql, int start, int end) => end - start > 4 && sql[start + 1] == '{' && sql.IndexOf('}', start, end - start) == end - 2;

    // [a{Q}b]: a path stands beside no letter, so this is no subscript with a path in it, which
    // ARRAY[{P}, 1] is. NOT{P} is one that does, so where a subscript or an array can stand the path
    // is a column, as it was, and with a blank, a bracket or a quote in it.
    // Its end is looked for up to the first character such a name does not hold, where the next one
    // can begin, so that a text is walked once however many of its brackets never close (#612).
    private static bool IsANameWithABrace(string sql, int start, char closing)
    {
        var end = start + 1;
        while (end < sql.Length && sql[end] is not ('\'' or '[' or ']' or '`') && !char.IsWhiteSpace(sql[end])) end++;

        return end < sql.Length && sql[end] == closing && (end + 1 == sql.Length || sql[end + 1] != closing)
               && BraceBesideALetter.IsMatch(sql.Substring(start + 1, end - start - 1));
    }

    // By what stands ahead of it, blanks and comments passed over: a word, a name, a path or another
    // bracket, a[b[1]] = {P}OR c[2] and ARRAY [NOT{P}], and a comma in an array of arrays. Behind
    // anything else, AND and its like among the words, PostgreSQL takes no bracket.
    private static bool CanBeASubscript(string sql, int behind, bool afterADot, int open)
        => behind >= 0
           && (sql[behind] is ']' or ')' or '[' or '}' or '"' || sql[behind] == ',' && open > 0
               || IsWithinAWord(sql, behind + 1) && (afterADot || !s_operators.Contains(WordThatEndsAt(sql, behind))));

    private static string WordThatEndsAt(string sql, int end)
    {
        var start = end;
        while (IsWithinAWord(sql, start)) start--;
        return sql.Substring(start, end + 1 - start);
    }

    // Words PostgreSQL reserves, so that none is a column but behind a dot, and behind which an expression begins.
    private static readonly HashSet<string> s_operators = new(System.StringComparer.OrdinalIgnoreCase) { "AND", "OR", "NOT", "LIKE", "CASE", "WHEN", "THEN", "ELSE" };

    private static readonly Regex BraceBesideALetter = new(@"\w\{|\}\w", RegexOptions.CultureInvariant);

    private static bool IsWithinAWord(string sql, int at)
        => at > 0 && (char.IsLetterOrDigit(sql[at - 1]) || sql[at - 1] is '_' or '$' or >= '\u0080');

    private static bool IsBehindE(string sql, int quote) => quote > 0 && sql[quote - 1] is 'E' or 'e' && !IsWithinAWord(sql, quote - 1);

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
    public static string Without(string sql) => Without(sql, Read(sql).Comments);

    private static string Without(string sql, IReadOnlyList<(int Start, int End)> ranges)
    {
        StringBuilder text = new(sql.Length);
        var from = 0;
        foreach (var (start, end) in ranges)
        {
            // What stands between two quotes of a comment is a range of its own within it.
            if (start < from) continue;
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
    /// What stands between them stays, a line break that ends a comment too. One ahead of a
    /// comment is taken out only where every reading of the text says that it is one, whatever a
    /// database makes of brackets, a dollar quote, a backslash or a comment in another:
    /// what looks like a terminator and a comment may be a value or a name, which would lose a
    /// character without a word. A reading in which something does not end is none. Nothing is taken
    /// out of SQL that is nothing else.
    /// </para>
    /// </remarks>
    /// <param name="sql">The SQL, with any character that is no blank in the place of a column.</param>
    /// <param name="terminator">The provider's statement terminator.</param>
    public static IReadOnlyList<(int Start, int End)> Terminators(string sql, string terminator)
    {
        List<(int Start, int End)> cut = [];
        if (terminator.Length == 0) return cut;

        // At the very end no comment has to be known of: in one that ends the text it goes too.
        var end = sql.Length;
        while (EndsWith(sql, end, terminator) is { } at) end = at;
        if (end < sql.Length) cut.Add((end, sql.Length));

        var ahead = Readings(sql).Where(reading => reading.Ends).Select(reading => AheadOfComments(sql, end, reading.Comments, terminator)).ToList();
        if (ahead.Count > 0 && ahead.TrueForAll(reading => reading.SequenceEqual(ahead[0]))) cut.InsertRange(0, ahead[0]);

        return cut.Count > 0 && HoldsSql(sql, cut) ? cut : [];
    }

    // Every terminator with nothing but comments and blanks between it and the end.
    private static List<(int Start, int End)> AheadOfComments(string sql, int end, List<(int Start, int End)> comments, string terminator)
    {
        List<(int Start, int End)> cut = [];
        for (var last = comments.Count - 1; last >= 0 && IsBlank(sql, comments[last].End, end); last--)
        {
            end = comments[last].Start;
            while (EndsWith(sql, end, terminator) is { } at)
            {
                cut.Insert(0, (at, at + terminator.Length));
                end = at;
            }
        }

        return cut;
    }

    // Each way a database may read the text, of those that can differ on it.
    private static IEnumerable<Reading> Readings(string sql)
        => from names in HoldsBracketsOrBackticks(sql) ? s_either : s_no
           from nested in s_nestedFirst
           from dollars in sql.IndexOf('$') >= 0 ? s_either : s_no
           from escapes in sql.IndexOf('\\') >= 0 ? s_everyEscape : s_noEscapes
           select Read(sql, names, nested, dollars, escapes);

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
    /// dollar quote, which is no quote at all. Two dollar signs within a literal it does know, a
    /// price as <c>'5$–6$'</c>, open none (#580). Outside the comments in any reading: an apostrophe in such a
    /// literal can turn round what is a comment.
    /// </summary>
    public static bool HasALiteralNotRead(string sql)
        => (sql.Contains(@"\'") || DollarQuote.IsMatch(sql))
           && Scans(sql).Any(reading => Without(sql, reading.Comments).Contains(@"\'") || DollarQuote.IsMatch(Without(sql, [.. reading.Comments.Concat(reading.Literals).OrderBy(range => range.Start)])));

    private static readonly Regex DollarQuote = new(@"\$(?:[A-Za-z_\u0080-\uffff][A-Za-z0-9_\u0080-\uffff]*)?\$", RegexOptions.CultureInvariant);

    // Where the terminator starts that the text up to here ends with, past blanks.
    private static int? EndsWith(string sql, int end, string terminator)
    {
        while (end > 0 && char.IsWhiteSpace(sql[end - 1])) end--;
        var at = end - terminator.Length;
        return at >= 0 && string.CompareOrdinal(sql, at, terminator, 0, terminator.Length) == 0 ? at : null;
    }

    private static bool IsBlank(string sql, int start, int end) => start >= end || sql.Substring(start, end - start).Trim().Length == 0;

    private static bool HoldsSql(string sql, IReadOnlyList<(int Start, int End)> cut) => Without(Cut(sql, cut)).Trim().Length > 0;
}
