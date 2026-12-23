using System.Text;

namespace CodoMetis.EFCore.SchemaKit.Tests.Declarations;

/// <summary>
/// What is read of SQL written by hand, against texts made of pieces whose kind is known: every
/// one, two and three of a database's pieces in a row, and longer ones at random. Two things may
/// never happen, since nothing says a word of either: a terminator taken out of a value or a name,
/// and a brace of a value read as a column, or a column's as text (#546, #547, #558).
/// </summary>
[TestClass]
public sealed class SqlCommentsTests
{
    private enum Kind
    {
        Plain,
        Path,
        Terminator,
        Quoted,
        Comment,
    }

    private sealed record Piece(string Text, Kind Kind)
    {
        public override string ToString() => Text;
    }

    private static Piece[] Of(Kind kind, params string[] texts) => [.. texts.Select(text => new Piece(text, kind))];

    // Each text holds what another kind begins or ends with, or a terminator ahead of a comment.
    private static readonly Piece[] Everywhere =
    [
        .. Of(Kind.Plain, "a > 1"), .. Of(Kind.Path, "{P}"), .. Of(Kind.Terminator, ";"),
        .. Of(Kind.Quoted, "'x'", "'{Q}'", "'a; -- b'", "'a -- {Q}'", "'a; /* b'", "'it''s; -- {Q}'", "'5\" [ {Q}'", "'a\n-- {Q}'"),
        .. Of(Kind.Path, "\"{P}\""), .. Of(Kind.Quoted, "'5$–6$'", "\"n{Q}m\"", "\"{Q}m\"", "\"{Q}{Q}\""), .. Of(Kind.Quoted, "\"n\"", "\"it's\"", "\"n; --m\"", "\"n /* m\"", "\"n\"\"m; --o\"", "\"n[m\""),
        .. Of(Kind.Comment, "-- c\n", "-- don't\n", "-- \" [ /* \n", "-- it's\r\n", "/* c */", "/* it's; */", "/* it's\n -- */"),
    ];

    private static readonly Piece[] Nested = Of(Kind.Comment, "/* a /* it's */ b */", "/* /* */ it's */");

    // A name with a brace in brackets or backticks has ahead of it what an expression begins behind:
    // right behind a word, a name or a path, brackets are a subscript.
    private static readonly Dictionary<string, Piece[]> Pieces = new(StringComparer.Ordinal)
    {
        ["PostgreSQL"] =
        [
            .. Everywhere, .. Nested,
            .. Of(Kind.Plain, "x[1]", "x[y[1]]", "x[1 /* it's */]", "d['a]']", "ARRAY['a]', 'b[']", "$1", "d ->> 'a''b'", "a$b$", "2*/* it's */3"),
            .. Of(Kind.Path, "{P}OR b", "x[{P}]", "ARRAY [NOT{P}]", "ARRAY[[true],[NOT{P}],[true]]", "x -- AND\n [abs{P}]"), .. Of(Kind.Quoted, "ARRAY['; -- c']", "$$a; -- it's$$", "$t$a; -- it's {Q}$t$", "$ä$a; -- b$ä$", "$ä$it's {Q}$ä$", "E'it\\'s; -- {Q}'", "E'a\\\\'", "'c:\\'"),
        ],
        ["SQL Server"] = [.. Everywhere, .. Nested, .. Of(Kind.Quoted, "= [n{Q}m]", "AND /* c */ [{Q}m]", "or\n[n{Q}]", ",[n{Q}m]", "N'5$–6$'", "[n; --m]", "[n]]m; --o]", "[n]]m /* o]", "[n\"m]", "[n]]\"m]", "[it's]", "N'a; -- {Q}'", "'c:\\'")],
        ["SQLite"] = [.. Everywhere, .. Of(Kind.Comment, "/* a /* it's */"), .. Of(Kind.Quoted, "= `n{Q}m`", "AND `{Q}m`", "not [{Q}m]", "`n; --m`", "`it's`", "[n; --m]", "'*/ {Q}'", "'*/'")],
    };

    [TestMethod]
    [DataRow("PostgreSQL")]
    [DataRow("SQL Server")]
    [DataRow("SQLite")]
    public void Nothing_is_taken_out_of_a_quote_and_every_brace_is_what_it_is(string database)
    {
        var pieces = Pieces[database];
        List<string> wrong = [];
        var refused = 0;

        void Read(Piece[] row)
        {
            StringBuilder text = new();
            List<(int Start, int End, Piece Piece)> at = [];
            foreach (var piece in row)
            {
                at.Add((text.Length, text.Length + piece.Text.Length, piece));
                text.Append(piece.Text).Append(' ');
            }

            var sql = text.ToString().TrimEnd(' ');
            foreach (var (start, end) in Kernel.Terminators(sql, ";"))
                if (at.Exists(piece => piece.Piece.Kind == Kind.Quoted && start < piece.End && end > piece.Start && sql[Math.Max(start, piece.Start)..Math.Min(end, piece.End)].Contains(';')))
                    wrong.Add($"cut: {Kernel.Cut(sql, [(start, end)])}   of   {sql}");

            // Refused where it is written, and by the analyzer.
            if (!sql.Contains('{')) return;
            if (Kernel.HasALiteralNotRead(sql) || Kernel.IsAmbiguous(sql))
            {
                refused++;
                return;
            }

            var literals = Kernel.Literals(sql);
            foreach (var (start, _, piece) in at)
            {
                var brace = piece.Text.IndexOf('{');
                if (brace < 0 || piece.Kind == Kind.Comment) continue;
                if (literals.Any(literal => literal.Start <= start + brace && start + brace < literal.End) != (piece.Kind == Kind.Quoted))
                    wrong.Add($"brace: {piece}   in   {sql}");
            }
        }

        foreach (var first in pieces)
        {
            Read([first]);
            foreach (var second in pieces)
            {
                Read([first, second]);
                foreach (var third in pieces) Read([first, second, third]);
            }
        }

        Random random = new(546);
        for (var i = 0; i < 20_000; i++) Read([.. Enumerable.Range(0, random.Next(4, 7)).Select(_ => pieces[random.Next(pieces.Length)])]);

        Assert.IsEmpty(wrong.OrderBy(line => line.Length).Take(15), $"{wrong.Count} texts:\n{string.Join("\n", wrong.OrderBy(line => line.Length).Take(15)).Replace("\r", "\\r", StringComparison.Ordinal)}");
        Assert.IsGreaterThan(0, refused);
    }

    /// <summary>A dialect may have no terminator: there is none to take off.</summary>
    [TestMethod, Timeout(10_000, CooperativeCancellation = false)]
    public void Without_a_terminator_there_is_none_to_take_off()
        => Assert.IsEmpty(Kernel.Terminators("a > 1; -- c", ""));

    /// <summary>
    /// The end of a name is looked for no further than a name with a brace can go on: some hundred
    /// thousand brackets or backticks that never close, or that close far away, are read in
    /// milliseconds, where each looked through the rest of the text and all of them took a minute (#612).
    /// </summary>
    [TestMethod, Timeout(10_000, CooperativeCancellation = false)]
    [DataRow("= [", "")]
    [DataRow("= [", " ]")]
    [DataRow("= [x ", " ]")]
    [DataRow("=[x", "]")]
    [DataRow("= []]", "")]
    [DataRow("= ``", "")]
    [DataRow("`", "")]
    public void Brackets_that_never_close_are_walked_once(string piece, string end)
    {
        var sql = string.Concat(Enumerable.Repeat(piece, 300_000)) + end;

        Assert.IsNotNull(Kernel.Literals(sql));
        Assert.IsFalse(Kernel.IsAmbiguous(sql));
        Assert.IsEmpty(Kernel.Terminators(sql, ";"));
    }

    // The kernel's own, by reflection: the analyzer compiles the same file and grants this
    // assembly its internals as well, so the name alone is two types.
    private static class Kernel
    {
        private static readonly Type s_type = typeof(SqlTemplate).Assembly.GetType("CodoMetis.EFCore.SchemaKit.Declarations.Internal.SqlComments", throwOnError: true)!;

        private static T Method<T>(string name) where T : Delegate => s_type.GetMethod(name)!.CreateDelegate<T>();

        public static readonly Func<string, string, IReadOnlyList<(int Start, int End)>> Terminators = Method<Func<string, string, IReadOnlyList<(int Start, int End)>>>(nameof(Terminators));

        public static readonly Func<string, IReadOnlyList<(int Start, int End)>, string> Cut = Method<Func<string, IReadOnlyList<(int Start, int End)>, string>>(nameof(Cut));

        public static readonly Func<string, IReadOnlyList<(int Start, int End)>> Literals = Method<Func<string, IReadOnlyList<(int Start, int End)>>>(nameof(Literals));

        public static readonly Func<string, bool> HasALiteralNotRead = Method<Func<string, bool>>(nameof(HasALiteralNotRead));

        public static readonly Func<string, bool> IsAmbiguous = Method<Func<string, bool>>(nameof(IsAmbiguous));
    }
}
