using System.Globalization;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// How SQL Server compares two names: by the collation of the database, which a model states
/// only when it calls <c>UseCollation</c>. The measurements #200 was decided on: what the
/// server takes for one name under five collations, beside what three comparisons that need
/// no database say of the same pair.
/// </summary>
/// <remarks>
/// Records, not rules: the dialect compares nothing yet. Since #395 no declaration says how
/// its names compare, and two claims are compared by code point until the dialect says whether
/// two names are one (#396, decided 2026-12-04 with #200). A row that changes is a server
/// whose collation tables changed.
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

    /// <summary>
    /// The strictest reading: one name when any collation could take the two for one. Case,
    /// accents, width and kana type are passed over, and so are trailing blanks.
    /// </summary>
    private static bool Strictest(string first, string second)
        => CultureInfo.InvariantCulture.CompareInfo.Compare(
            first.TrimEnd(' '), second.TrimEnd(' '),
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth) == 0;

    private static List<string> Measured()
    {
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

                string Says(bool one) => one ? "one" : "two";
                rows.Add($"{name} | {what} | server {Says(refused is 1913)} | ordinal {Says(Ordinal(first, second))} | ignoring case {Says(IgnoreCase(first, second))} | strictest {Says(Strictest(first, second))}");
            }
        }

        return rows;
    }

    /// <summary>
    /// The table. Neither comparison of the contract is the server's: ignoring case misses the
    /// names a collation takes for one otherwise (a sharp s, an accent, a width, a trailing
    /// blank) and takes two names for one where the collation tells cases apart. The strictest
    /// reading misses none of the rows, and takes for one what some database keeps as two.
    /// </summary>
    [TestMethod]
    public void What_the_server_takes_for_one_name_under_each_collation()
    {
        var rows = Measured();

        CollectionAssert.AreEqual(Expected, rows, string.Join("\n", rows));

        static bool Server(string row) => row.Contains("| server one |", StringComparison.Ordinal);
        static bool Said(string row, string comparison) => row.Contains($"| {comparison} one", StringComparison.Ordinal);

        // A collision a comparison misses is a migration that scaffolds and fails at the server;
        // one it invents is a model refused that the database would take.
        int Missed(string comparison) => rows.Count(row => Server(row) && !Said(row, comparison));
        int Invented(string comparison) => rows.Count(row => !Server(row) && Said(row, comparison));

        Assert.AreEqual(19, rows.Count(Server), "Of the 35 rows the server takes another number for one name.");
        Assert.AreEqual((19, 0), (Missed("ordinal"), Invented("ordinal")));
        Assert.AreEqual((14, 5), (Missed("ignoring case"), Invented("ignoring case")));
        Assert.AreEqual((0, 11), (Missed("strictest"), Invented("strictest")));
    }

    /// <summary>Measured on SQL Server 2022 (16.0.4305.5), whose own collation is the installation's default.</summary>
    private static readonly string[] Expected =
    [
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | case | server one | ordinal two | ignoring case one | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | sharp s | server one | ordinal two | ignoring case two | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | accent | server two | ordinal two | ignoring case two | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | dotted and dotless i | server one | ordinal two | ignoring case one | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | width | server one | ordinal two | ignoring case two | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | a trailing blank | server one | ordinal two | ignoring case two | strictest one",
        "SQL_Latin1_General_CP1_CI_AS (the server's own) | nothing in common | server two | ordinal two | ignoring case two | strictest two",
        "Latin1_General_100_CI_AI | case | server one | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_CI_AI | sharp s | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CI_AI | accent | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CI_AI | dotted and dotless i | server one | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_CI_AI | width | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CI_AI | a trailing blank | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CI_AI | nothing in common | server two | ordinal two | ignoring case two | strictest two",
        "Latin1_General_100_CS_AS | case | server two | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_CS_AS | sharp s | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CS_AS | accent | server two | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CS_AS | dotted and dotless i | server two | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_CS_AS | width | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CS_AS | a trailing blank | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_CS_AS | nothing in common | server two | ordinal two | ignoring case two | strictest two",
        "Latin1_General_100_BIN2 | case | server two | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_BIN2 | sharp s | server two | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_BIN2 | accent | server two | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_BIN2 | dotted and dotless i | server two | ordinal two | ignoring case one | strictest one",
        "Latin1_General_100_BIN2 | width | server two | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_BIN2 | a trailing blank | server one | ordinal two | ignoring case two | strictest one",
        "Latin1_General_100_BIN2 | nothing in common | server two | ordinal two | ignoring case two | strictest two",
        "Turkish_100_CI_AS | case | server one | ordinal two | ignoring case one | strictest one",
        "Turkish_100_CI_AS | sharp s | server one | ordinal two | ignoring case two | strictest one",
        "Turkish_100_CI_AS | accent | server two | ordinal two | ignoring case two | strictest one",
        "Turkish_100_CI_AS | dotted and dotless i | server two | ordinal two | ignoring case one | strictest one",
        "Turkish_100_CI_AS | width | server one | ordinal two | ignoring case two | strictest one",
        "Turkish_100_CI_AS | a trailing blank | server one | ordinal two | ignoring case two | strictest one",
        "Turkish_100_CI_AS | nothing in common | server two | ordinal two | ignoring case two | strictest two",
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
