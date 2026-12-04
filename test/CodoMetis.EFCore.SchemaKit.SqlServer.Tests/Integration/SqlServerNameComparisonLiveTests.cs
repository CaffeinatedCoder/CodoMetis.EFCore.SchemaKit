using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// How SQL Server compares two names: by the collation of the database, which a model states
/// only when it calls <c>UseCollation</c>. What the server takes for one name under five
/// collations, beside what the package's dialect answers for the same pair without a database
/// (#396), and beside the two comparisons the contract had before it.
/// </summary>
/// <remarks>
/// The rows are the oracle for the dialect's answer: one name where the server says so under
/// every collation asked, two names where it says so under every one, and not decided where the
/// collations disagree. No row the server takes for one name is answered "two". That is a claim
/// about these 35 rows, of five collations among the thousands the server has. A row that
/// changes is a server whose collation tables changed, or a dialect whose rule did.
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerNameComparisonLiveTests
{
    /// <summary>The collations asked: the server's own (null), and four that differ from it in one sensitivity each or in their language.</summary>
    private static readonly string?[] Collations =
    [
        null,
        "Latin1_General_100_CI_AI",
        "Latin1_General_100_CS_AS",
        "Latin1_General_100_BIN2",
        "Turkish_100_CI_AS",
    ];

    private static readonly (string What, string First, string Second)[] Pairs =
    [
        ("case", "IX_orders", "IX_ORDERS"),
        ("sharp s", "IX_Straße", "IX_Strasse"),
        ("accent", "IX_cafe", "IX_café"),
        ("dotted and dotless i", "IX_i", "IX_I"),
        ("width", "IX_a", "IX_ａ"),
        ("a trailing blank", "IX_a", "IX_a "),
        ("nothing in common", "IX_a", "IX_b"),
    ];

    private static bool Ordinal(string first, string second) => string.Equals(first, second, StringComparison.Ordinal);

    /// <summary>
    /// Case passed over and nothing else: the comparison the contract had for a declaration
    /// that said its names ignore case, until #395 took it out.
    /// </summary>
    private static bool IgnoreCase(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static List<string> Measured()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        List<string> rows = [];
        foreach (var collation in Collations)
        {
            using var database = new LiveDatabase(collation);
            var name = collation ?? database.Column("SELECT CAST(SERVERPROPERTY('Collation') AS nvarchar(128))").Single() + " (the server's own)";

            var number = 0;
            foreach (var (what, first, second) in Pairs)
            {
                number++;
                database.Execute($"CREATE TABLE T{number} (Id int NOT NULL)");
                database.Execute($"CREATE INDEX [{first}] ON T{number} (Id)");
                var refused = database.Refused($"CREATE INDEX [{second}] ON T{number} (Id)");
                Assert.IsTrue(refused is null or 1913, $"{name}, {what}: Msg {refused}");

                var answered = dialect.Compare(dialect.Identifier(first), dialect.Identifier(second)) switch
                {
                    NameComparison.OneName  => "one",
                    NameComparison.TwoNames => "two",
                    _                       => "not decided",
                };

                string Says(bool one) => one ? "one" : "two";
                rows.Add($"{name} | {what} | server {Says(refused is 1913)} | ordinal {Says(Ordinal(first, second))} | ignoring case {Says(IgnoreCase(first, second))} | dialect {answered}");
            }
        }

        return rows;
    }

    /// <summary>
    /// The table. Neither comparison the contract had is the server's: ignoring case misses the
    /// names a collation takes for one otherwise (a sharp s, an accent, a width, a trailing
    /// blank) and takes two names for one where the collation tells cases apart. The dialect
    /// says "one" and "two" only where every collation asked agrees with it, and does not
    /// decide the rest.
    /// </summary>
    [TestMethod]
    public void What_the_server_takes_for_one_name_under_each_collation_and_what_the_dialect_answers()
    {
        var rows = Measured();

        CollectionAssert.AreEqual(Expected, rows, string.Join("\n", rows));

        static bool Server(string row) => row.Contains("| server one |", StringComparison.Ordinal);
        static bool Said(string row, string comparison) => row.Contains($"| {comparison} one", StringComparison.Ordinal);
        static bool Dialect(string row, string answer) => row.EndsWith($"| dialect {answer}", StringComparison.Ordinal);

        // A collision a comparison misses is a migration that scaffolds and fails at the server;
        // one it invents is a model refused that the database would take.
        int Missed(string comparison) => rows.Count(row => Server(row) && !Said(row, comparison));
        int Invented(string comparison) => rows.Count(row => !Server(row) && Said(row, comparison));

        Assert.AreEqual(19, rows.Count(Server), "Of the 35 rows the server takes another number for one name.");
        Assert.AreEqual((19, 0), (Missed("ordinal"), Invented("ordinal")));
        Assert.AreEqual((14, 5), (Missed("ignoring case"), Invented("ignoring case")));

        // The dialect: no row the server takes for one name is answered "two", and none it keeps
        // as two is answered "one". What it does not decide is refused at the diff as two names
        // that may be one: the 14 rows that would have failed at the server, and the 11 the
        // server would have taken, which is the price of not knowing the collation.
        Assert.AreEqual(0, rows.Count(row => Server(row) && Dialect(row, "two")), "A row the server takes for one name is answered two.");
        Assert.AreEqual(0, rows.Count(row => !Server(row) && Dialect(row, "one")), "A row the server keeps as two names is answered one.");
        Assert.AreEqual((5, 5, 25), (rows.Count(row => Dialect(row, "one")), rows.Count(row => Dialect(row, "two")), rows.Count(row => Dialect(row, "not decided"))));
        Assert.AreEqual((14, 11), (rows.Count(row => Server(row) && Dialect(row, "not decided")), rows.Count(row => !Server(row) && Dialect(row, "not decided"))));
    }

    /// <summary>Measured on SQL Server 2022 (16.0.4305.5), whose own collation is the installation's default.</summary>
    private static readonly string[] Expected =
    [
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | case | server one | ordinal two | ignoring case one | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | sharp s | server one | ordinal two | ignoring case two | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | accent | server two | ordinal two | ignoring case two | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | dotted and dotless i | server one | ordinal two | ignoring case one | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | width | server one | ordinal two | ignoring case two | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | a trailing blank | server one | ordinal two | ignoring case two | dialect one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | nothing in common | server two | ordinal two | ignoring case two | dialect two",
        "Latin1_General_100_CI_AI | case | server one | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_CI_AI | sharp s | server one | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CI_AI | accent | server one | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CI_AI | dotted and dotless i | server one | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_CI_AI | width | server one | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CI_AI | a trailing blank | server one | ordinal two | ignoring case two | dialect one",
        "Latin1_General_100_CI_AI | nothing in common | server two | ordinal two | ignoring case two | dialect two",
        "Latin1_General_100_CS_AS | case | server two | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_CS_AS | sharp s | server one | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CS_AS | accent | server two | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CS_AS | dotted and dotless i | server two | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_CS_AS | width | server one | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_CS_AS | a trailing blank | server one | ordinal two | ignoring case two | dialect one",
        "Latin1_General_100_CS_AS | nothing in common | server two | ordinal two | ignoring case two | dialect two",
        "Latin1_General_100_BIN2 | case | server two | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_BIN2 | sharp s | server two | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_BIN2 | accent | server two | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_BIN2 | dotted and dotless i | server two | ordinal two | ignoring case one | dialect not decided",
        "Latin1_General_100_BIN2 | width | server two | ordinal two | ignoring case two | dialect not decided",
        "Latin1_General_100_BIN2 | a trailing blank | server one | ordinal two | ignoring case two | dialect one",
        "Latin1_General_100_BIN2 | nothing in common | server two | ordinal two | ignoring case two | dialect two",
        "Turkish_100_CI_AS | case | server one | ordinal two | ignoring case one | dialect not decided",
        "Turkish_100_CI_AS | sharp s | server one | ordinal two | ignoring case two | dialect not decided",
        "Turkish_100_CI_AS | accent | server two | ordinal two | ignoring case two | dialect not decided",
        "Turkish_100_CI_AS | dotted and dotless i | server two | ordinal two | ignoring case one | dialect not decided",
        "Turkish_100_CI_AS | width | server one | ordinal two | ignoring case two | dialect not decided",
        "Turkish_100_CI_AS | a trailing blank | server one | ordinal two | ignoring case two | dialect one",
        "Turkish_100_CI_AS | nothing in common | server two | ordinal two | ignoring case two | dialect two",
    ];

    // ── Names a collation may take for one by something else than case, accents and width ──

    /// <summary>Three collations of a language each, where a sequence of letters is read as another: asked for the sequences alone.</summary>
    private static readonly string[] CollationsOfALanguage =
    [
        "Danish_Norwegian_CI_AS",
        "Hungarian_CI_AS",
        "German_PhoneBook_CI_AS",
    ];

    /// <summary>
    /// A character a collation may pass over or take for a blank: a soft hyphen and a
    /// zero-width space are format characters, a no-break space and an ideographic space are
    /// blanks. The dialect's table has a line for the soft hyphen and for the ideographic
    /// space, and none for the other two (decided 2026-12-04 with #396, from these rows).
    /// </summary>
    private static readonly (string What, string First, string Second)[] Characters =
    [
        ("a soft hyphen", "IX_ab", "IX_a\u00ADb"),
        ("a zero-width space", "IX_a", "IX_a\u200B"),
        ("a no-break space", "IX_a b", "IX_a\u00A0b"),
        ("an ideographic space", "IX_a b", "IX_a\u3000b"),
        ("an ideographic space at the end", "IX_a", "IX_a\u3000"),
    ];

    /// <summary>
    /// A sequence of letters a language's collation may read as another, each beside a control
    /// the server has to keep apart: a database that took the control for one name would be
    /// taking anything for one.
    /// </summary>
    private static readonly (string What, string First, string Second)[] Sequences =
    [
        ("aa and å", "IX_aab", "IX_åb"),
        ("aa and a (the control)", "IX_aab", "IX_ab"),
        ("ccs and cscs", "IX_ccs", "IX_cscs"),
        ("ccs and cs (the control)", "IX_ccs", "IX_cs"),
        ("ae and ä", "IX_Baer", "IX_Bär"),
        ("ae and a (the control)", "IX_Baer", "IX_Bar"),
    ];

    /// <summary>A name with the characters nobody sees written as their code points.</summary>
    private static string Shown(string name)
        => string.Concat(name.Select(character => character is '\u00AD' or '\u200B' or '\u00A0' or '\u3000' ? $"<U+{(int)character:X4}>" : character.ToString()));

    private static List<string> MeasuredBeyond()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        List<string> rows = [];
        var asked = Collations.Select(collation => (collation, Characters)).Concat(CollationsOfALanguage.Select(collation => ((string?)collation, Sequences)));
        foreach (var (collation, pairs) in asked)
        {
            using var database = new LiveDatabase(collation);
            var name = collation ?? database.Column("SELECT CAST(SERVERPROPERTY('Collation') AS nvarchar(128))").Single() + " (the server's own)";

            var number = 0;
            foreach (var (what, first, second) in pairs)
            {
                number++;
                database.Execute($"CREATE TABLE T{number} (Id int NOT NULL)");
                database.Execute($"CREATE INDEX [{first}] ON T{number} (Id)");
                var refused = database.Refused($"CREATE INDEX [{second}] ON T{number} (Id)");
                Assert.IsTrue(refused is null or 1913, $"{name}, {what}: Msg {refused}");

                var answered = dialect.Compare(dialect.Identifier(first), dialect.Identifier(second)) switch
                {
                    NameComparison.OneName  => "one",
                    NameComparison.TwoNames => "two",
                    _                       => "not decided",
                };

                rows.Add($"{name} | {what} | {Shown(first)} and {Shown(second)} | server {(refused is 1913 ? "one" : "two")} | dialect {answered}");
            }
        }

        return rows;
    }

    /// <summary>
    /// What the server takes for one name where the two differ in a character nobody sees, or
    /// in a sequence of letters a language's collation reads as another, beside what the
    /// dialect answers. Asked for by the review of #404; what followed from the rows was
    /// decided by the maintainer on 2026-12-04.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The characters are a rule. A soft hyphen is passed over by the three collations of
    /// version 100 that are not binary, and an ideographic space is a blank under every
    /// collation asked but the binary one, inside a name and at its end. The dialect's table
    /// has a line for each, so the pair is not decided, and refused at the diff as
    /// <c>SK1002</c>: under every collation, the binary one and, for the soft hyphen, the
    /// server's own included, where the server keeps the two apart. That is the price of not
    /// knowing the collation, as for a case. A zero-width space and a no-break space make
    /// another name under all five, have no line, and are answered "two". No row of a
    /// character that the server takes for one name is answered "two", and none it keeps
    /// apart is answered "one".
    /// </para>
    /// <para>
    /// The sequences are records, and the limit of the dialect's reading, which goes a
    /// character at a time: <c>ccs</c> and <c>cscs</c> under the Hungarian collation, and
    /// <c>ae</c> and <c>ä</c> under the German phone-book one, are one name to the server and
    /// two to the dialect. Such a pair passes the diff and is refused by the server when the
    /// migration is applied (Msg 1913), with nothing replaced. Nothing is built for them: they
    /// are listed by name in <see cref="TakenForOneAndCalledTwo" />. A row that changes is a
    /// server whose collation tables changed, or a dialect whose rule did.
    /// </para>
    /// </remarks>
    [TestMethod]
    public void What_the_server_takes_for_one_name_by_a_character_nobody_sees_or_a_sequence_of_letters()
    {
        var rows = MeasuredBeyond();

        static bool Server(string row) => row.Contains("| server one |", StringComparison.Ordinal);
        static bool Dialect(string row, string answer) => row.EndsWith($"| dialect {answer}", StringComparison.Ordinal);
        static string Literals(IEnumerable<string> lines) => string.Join("\n", lines.Select(line => $"        \"{line}\","));

        var missed = rows.Where(row => Server(row) && Dialect(row, "two")).ToList();

        CollectionAssert.AreEqual(
            ExpectedBeyond, rows,
            $"The rows as measured:\n{Literals(rows)}\nTaken for one name by the server and called two by the dialect:\n{Literals(missed)}");
        CollectionAssert.AreEqual(TakenForOneAndCalledTwo, missed, Literals(missed));

        // The characters, which are a rule: none the server takes for one name is answered "two",
        // and none is answered "one", which no collation's word for another would bear. The
        // rows the server keeps apart and the dialect does not decide are the price of not
        // knowing the collation.
        var characters = rows.Take(Collations.Length * Characters.Length).ToList();
        Assert.AreEqual(0, characters.Count(row => Server(row) && Dialect(row, "two")), "A character the server passes over is answered two.");
        Assert.AreEqual(0, characters.Count(row => Dialect(row, "one")), "A character is answered one.");
        Assert.AreEqual((15, 10), (characters.Count(row => Dialect(row, "not decided")), characters.Count(row => Dialect(row, "two"))));

        // The premise of the sequences: under each collation of a language the server keeps the controls apart.
        var controls = rows.Where(row => row.Contains("(the control)", StringComparison.Ordinal)).ToList();
        Assert.HasCount(CollationsOfALanguage.Length * 3, controls);
        Assert.IsFalse(controls.Any(Server), string.Join("\n", controls.Where(Server)));
        Assert.HasCount(Collations.Length * Characters.Length + CollationsOfALanguage.Length * Sequences.Length, rows);
    }

    /// <summary>
    /// Measured on SQL Server 2022, on the pull request's lane (2026-12-04): the server's
    /// answers at d56eb5b, and the row of an ideographic space at the end with the two lines
    /// of the table.
    /// </summary>
    private static readonly string[] ExpectedBeyond =
    [
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | a soft hyphen | IX_ab and IX_a<U+00AD>b | server two | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | a zero-width space | IX_a and IX_a<U+200B> | server two | dialect two",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | a no-break space | IX_a b and IX_a<U+00A0>b | server two | dialect two",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | an ideographic space | IX_a b and IX_a<U+3000>b | server one | dialect not decided",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | an ideographic space at the end | IX_a and IX_a<U+3000> | server one | dialect not decided",
        "Latin1_General_100_CI_AI | a soft hyphen | IX_ab and IX_a<U+00AD>b | server one | dialect not decided",
        "Latin1_General_100_CI_AI | a zero-width space | IX_a and IX_a<U+200B> | server two | dialect two",
        "Latin1_General_100_CI_AI | a no-break space | IX_a b and IX_a<U+00A0>b | server two | dialect two",
        "Latin1_General_100_CI_AI | an ideographic space | IX_a b and IX_a<U+3000>b | server one | dialect not decided",
        "Latin1_General_100_CI_AI | an ideographic space at the end | IX_a and IX_a<U+3000> | server one | dialect not decided",
        "Latin1_General_100_CS_AS | a soft hyphen | IX_ab and IX_a<U+00AD>b | server one | dialect not decided",
        "Latin1_General_100_CS_AS | a zero-width space | IX_a and IX_a<U+200B> | server two | dialect two",
        "Latin1_General_100_CS_AS | a no-break space | IX_a b and IX_a<U+00A0>b | server two | dialect two",
        "Latin1_General_100_CS_AS | an ideographic space | IX_a b and IX_a<U+3000>b | server one | dialect not decided",
        "Latin1_General_100_CS_AS | an ideographic space at the end | IX_a and IX_a<U+3000> | server one | dialect not decided",
        "Latin1_General_100_BIN2 | a soft hyphen | IX_ab and IX_a<U+00AD>b | server two | dialect not decided",
        "Latin1_General_100_BIN2 | a zero-width space | IX_a and IX_a<U+200B> | server two | dialect two",
        "Latin1_General_100_BIN2 | a no-break space | IX_a b and IX_a<U+00A0>b | server two | dialect two",
        "Latin1_General_100_BIN2 | an ideographic space | IX_a b and IX_a<U+3000>b | server two | dialect not decided",
        "Latin1_General_100_BIN2 | an ideographic space at the end | IX_a and IX_a<U+3000> | server two | dialect not decided",
        "Turkish_100_CI_AS | a soft hyphen | IX_ab and IX_a<U+00AD>b | server one | dialect not decided",
        "Turkish_100_CI_AS | a zero-width space | IX_a and IX_a<U+200B> | server two | dialect two",
        "Turkish_100_CI_AS | a no-break space | IX_a b and IX_a<U+00A0>b | server two | dialect two",
        "Turkish_100_CI_AS | an ideographic space | IX_a b and IX_a<U+3000>b | server one | dialect not decided",
        "Turkish_100_CI_AS | an ideographic space at the end | IX_a and IX_a<U+3000> | server one | dialect not decided",
        "Danish_Norwegian_CI_AS | aa and å | IX_aab and IX_åb | server two | dialect two",
        "Danish_Norwegian_CI_AS | aa and a (the control) | IX_aab and IX_ab | server two | dialect two",
        "Danish_Norwegian_CI_AS | ccs and cscs | IX_ccs and IX_cscs | server two | dialect two",
        "Danish_Norwegian_CI_AS | ccs and cs (the control) | IX_ccs and IX_cs | server two | dialect two",
        "Danish_Norwegian_CI_AS | ae and ä | IX_Baer and IX_Bär | server two | dialect two",
        "Danish_Norwegian_CI_AS | ae and a (the control) | IX_Baer and IX_Bar | server two | dialect two",
        "Hungarian_CI_AS | aa and å | IX_aab and IX_åb | server two | dialect two",
        "Hungarian_CI_AS | aa and a (the control) | IX_aab and IX_ab | server two | dialect two",
        "Hungarian_CI_AS | ccs and cscs | IX_ccs and IX_cscs | server one | dialect two",
        "Hungarian_CI_AS | ccs and cs (the control) | IX_ccs and IX_cs | server two | dialect two",
        "Hungarian_CI_AS | ae and ä | IX_Baer and IX_Bär | server two | dialect two",
        "Hungarian_CI_AS | ae and a (the control) | IX_Baer and IX_Bar | server two | dialect two",
        "German_PhoneBook_CI_AS | aa and å | IX_aab and IX_åb | server two | dialect two",
        "German_PhoneBook_CI_AS | aa and a (the control) | IX_aab and IX_ab | server two | dialect two",
        "German_PhoneBook_CI_AS | ccs and cscs | IX_ccs and IX_cscs | server two | dialect two",
        "German_PhoneBook_CI_AS | ccs and cs (the control) | IX_ccs and IX_cs | server two | dialect two",
        "German_PhoneBook_CI_AS | ae and ä | IX_Baer and IX_Bär | server one | dialect two",
        "German_PhoneBook_CI_AS | ae and a (the control) | IX_Baer and IX_Bar | server two | dialect two",
    ];

    /// <summary>
    /// The rows of <see cref="ExpectedBeyond" /> the server takes for one name and the dialect
    /// calls two: 2 of 43, both a sequence of letters, which a table of characters cannot say.
    /// The Hungarian collation reads <c>ccs</c> as <c>cscs</c> and the German phone-book
    /// collation <c>ä</c> as <c>ae</c>; the Danish one keeps <c>aa</c> and <c>å</c> apart.
    /// Before the table had its lines for the soft hyphen and the ideographic space there were
    /// seven more: an ideographic space under every collation but the binary one, and a soft
    /// hyphen under the three of version 100 that are not binary.
    /// </summary>
    private static readonly string[] TakenForOneAndCalledTwo =
    [
        "Hungarian_CI_AS | ccs and cscs | IX_ccs and IX_cscs | server one | dialect two",
        "German_PhoneBook_CI_AS | ae and ä | IX_Baer and IX_Bär | server one | dialect two",
    ];

    private sealed class Collated : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.UseCollation("Latin1_General_100_CS_AS");
            modelBuilder.Entity<Order>().ToTable("Orders");
        }
    }

    /// <summary>
    /// Where the model does know: with <c>UseCollation</c> EF Core creates the database under the
    /// collation the model states, and its names compare by it. A model that states none leaves
    /// the collation to the server, and nothing offline says which that is.
    /// </summary>
    [TestMethod]
    public void A_model_that_states_a_collation_gets_a_database_whose_names_compare_by_it()
    {
        using var placeholder = new LiveDatabase();
        var name = $"sk_{Guid.NewGuid():N}";
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(placeholder.ConnectionString) { InitialCatalog = name }.ToString();

        using var context = Contexts.Of<Collated>(connection);
        Assert.AreEqual("Latin1_General_100_CS_AS", context.DesignTimeModel().GetCollation());
        try
        {
            context.Database.EnsureCreated();

            using var created = new Microsoft.Data.SqlClient.SqlConnection(connection);
            created.Open();
            using var asked = new Microsoft.Data.SqlClient.SqlCommand(
                """
                SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS nvarchar(128));
                CREATE INDEX IX_orders ON Orders (Id);
                CREATE INDEX IX_ORDERS ON Orders (Id);
                """, created);
            Assert.AreEqual("Latin1_General_100_CS_AS", (string)asked.ExecuteScalar()!);
        }
        finally
        {
            context.Database.EnsureDeleted();
        }

        using var plain = Contexts.Of<Models.Bare>();
        Assert.IsNull(plain.DesignTimeModel().GetCollation());
    }
}
