using Microsoft.EntityFrameworkCore;
using Npgsql;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What a session is set to changes how the server writes what the catalog holds, and how it reads
/// what the verifier creates to compare it with. No setting makes a right object another one (#659).
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class PgSettingsLiveTests
{
    public sealed class Doc
    {
        public string Label { get; set; } = "";
        public int No { get; set; }
    }

    /// <summary>A column of each type whose constant a setting has a say in.</summary>
    public sealed class Sample
    {
        public int Id { get; set; }
        public string Text { get; set; } = "";
        public string? Nick { get; set; }
        public float Ratio { get; set; }
        public double Wide { get; set; }
        public decimal Price { get; set; }
        public decimal Cash { get; set; }
        public byte[] Bytes { get; set; } = [];
        public DateOnly On { get; set; }
        public TimeOnly At { get; set; }
        public DateTime Moment { get; set; }
        public DateTime Local { get; set; }
        public TimeSpan Took { get; set; }
        public Guid Key { get; set; }
        public bool Open { get; set; }
        public string Xml { get; set; } = "";
        public int[] Numbers { get; set; } = [];
        public NpgsqlRange<DateOnly> Period { get; set; }
        public Doc Doc { get; set; } = new();
    }

    /// <summary>Every kind of object there is, with a constant of each type in a condition and in a key.</summary>
    public sealed class EveryKind : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Sample>(sample =>
            {
                sample.ToTable("samples");
                sample.ComplexProperty(x => x.Doc, doc => doc.ToJson());
                sample.Property(x => x.Cash).HasColumnType("money");
                sample.Property(x => x.Local).HasColumnType("timestamp without time zone");
                sample.Property(x => x.Took).HasColumnType("interval");
                sample.Property(x => x.Xml).HasColumnType("xml");
                sample.DeclarePostgres(pg =>
                [
                    pg.Unique([pg.Key(x => x.Id).Desc(), pg.Key(x => x.Text)], fillFactor: 70, name: "s_unique"),
                    pg.Hash(x => x.Id, name: "s_hash"),
                    pg.Gist(x => x.Period, name: "s_gist"),
                    pg.SpGist(x => x.Period, name: "s_spgist"),
                    pg.Gin(x => x.Numbers, name: "s_gin"),
                    pg.Brin(x => x.Id, pagesPerRange: 32, name: "s_brin"),
                    pg.BTree(x => x.Id, where: x => x.Text != "c:\\x" && x.Text != "it's" && x.Text != "a\nb" && x.Nick != "\\", name: "s_text"),
                    pg.BTree(x => x.Text.Replace("\\", "/").ToLower(), name: "s_key"),
                    pg.BTree(x => (x.Nick ?? "\\n") + "\\" + x.Id, name: "s_joined"),
                    pg.BTree(x => x.Id, where: x => x.Ratio > 0.1234567f && x.Wide > 0.12345678901234567 && x.Price > 1234.5m, name: "s_numbers"),
                    pg.BTree(x => x.Id, where: x => x.On > new DateOnly(2026, 2, 1) && x.At > new TimeOnly(1, 2, 3, 456), name: "s_dates"),
                    pg.BTree(x => x.Id, where: x => x.Moment > new DateTime(2014, 10, 26, 1, 30, 0, DateTimeKind.Utc) && x.Local > new DateTime(2026, 2, 1, 1, 2, 3), name: "s_moments"),
                    pg.BTree(x => x.Id, where: x => x.Took > new TimeSpan(1, 2, 3, 4) && x.Took != -new TimeSpan(2, 3, 4) && x.Took != TimeSpan.FromDays(-1) && x.Took != -new TimeSpan(1, 2, 3, 4), name: "s_took"),
                    pg.BTree(x => x.Id, where: x => x.Key != new Guid("11111111-2222-3333-4444-555555555555") && x.Open, name: "s_key_of"),
                    pg.BTree(x => x.Id, where: x => x.Doc.No > 3 && x.Doc.Label != "c:\\x", name: "s_member"),
                    pg.Unique(x => x.Doc.Label, name: "s_label"),
                    pg.BTree(x => x.Id, where: x => x.Bytes != new byte[] { 0, 39, 92, 200 }, name: "s_bytes"),
                    pg.Exclusion(pg.Equal(x => x.Id).Overlaps(x => x.Period), where: x => x.Text != "c:\\x" && x.On > new DateOnly(2026, 2, 1), deferral: Deferral.InitiallyDeferred, name: "s_exclusion"),
                    pg.DeleteGuard("s_guard", when: x => x.Text == "c:\\x" || x.Took == -new TimeSpan(2, 3, 4) || x.On > new DateOnly(2026, 2, 1)),
                    pg.DeleteGuard("s_guard_cash", when: x => x.Cash > 1234.5m),
                    pg.DeleteGuard("s_guard_took", when: x => x.Took < -new TimeSpan(1, 2, 3, 4)),
                    pg.DeleteGuard("s_guard_always"),
                ]);
            });
        }
    }

    /// <summary>
    /// The settings that change how the server writes a value, a type or a name, how it reads one, or
    /// how it runs a statement, each as the <c>Options</c> of a connection string has it. A new one is a
    /// line. Not here: a <c>search_path</c> that does not find the table, which is another table to the
    /// verifier (<c>A_table_without_a_schema_is_the_one_the_session_finds</c>).
    /// </summary>
    private static readonly string[] Settings =
    [
        "quote_all_identifiers=on",
        "standard_conforming_strings=off",
        "standard_conforming_strings=off -c backslash_quote=off",
        "standard_conforming_strings=off -c escape_string_warning=off",
        "escape_string_warning=off",
        "backslash_quote=on",
        "backslash_quote=off",
        "bytea_output=escape",
        "IntervalStyle=sql_standard",
        "IntervalStyle=postgres_verbose",
        "IntervalStyle=iso_8601",
        "DateStyle=SQL,DMY",
        "DateStyle=German",
        "DateStyle=Postgres,YMD",
        "TimeZone=Europe/Moscow",
        "DateStyle=SQL,DMY -c TimeZone=Europe/Moscow",
        "extra_float_digits=0",
        "extra_float_digits=-15",
        "lc_monetary=en_US.utf8",
        "lc_monetary=C",
        "lc_numeric=en_US.utf8",
        "lc_time=en_US.utf8",
        "xmloption=document",
        "xmlbinary=hex",
        "array_nulls=off",
        "transform_null_equals=on",
        "search_path=public,pg_catalog",
        "search_path=nowhere,public",
        "default_transaction_isolation=serializable",
        "default_transaction_deferrable=on",
        "session_replication_role=replica",
        "check_function_bodies=off",
        "default_text_search_config=pg_catalog.simple",
        "row_security=off",
        "jit=on -c jit_above_cost=0",
    ];

    private static LiveDatabase Created()
    {
        var database = new LiveDatabase();
        using var context = Contexts.Of<EveryKind>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database;
    }

    private static SchemaVerificationReport Verify(LiveDatabase database, string? setting, bool readOnly = false)
    {
        using var context = Contexts.Of<EveryKind>(database.ConnectionString + (setting is null ? "" : $";Options=-c {setting}"));
        return context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Every object <c>EnsureCreated()</c> built is present in a session with each setting. With the
    /// write forbidden an expression is not compared, and nothing is called different or missing.
    /// </summary>
    [TestMethod]
    public void A_right_object_is_present_whatever_the_session_is_set_to()
    {
        using var database = Created();
        Assert.IsTrue(Verify(database, null).IsClean, "The control: in a session as it is.");

        List<string> wrong = [];
        foreach (var setting in Settings)
        {
            wrong.AddRange(Verify(database, setting).NotPresent.Select(o => $"{setting}: {o}"));
            wrong.AddRange(Verify(database, setting, readOnly: true).NotPresent.Where(o => o.Finding is not CatalogFinding.Unverifiable).Select(o => $"{setting}, read only: {o}"));
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
    }

    /// <summary>
    /// The control of the one above: under the settings the verifier sets aside for itself, an object
    /// that is another one is still told, by the backslash alone.
    /// </summary>
    [TestMethod]
    [DataRow("quote_all_identifiers=on")]
    [DataRow("standard_conforming_strings=off")]
    public void An_object_that_differs_in_a_backslash_is_different_whatever_the_session_is_set_to(string setting)
    {
        using var database = Created();
        database.Execute("""DROP INDEX s_label; CREATE UNIQUE INDEX s_label ON samples (("Doc" ->> 'Label')) WHERE "Text" <> 'c:x'; DROP TRIGGER s_guard ON samples; CREATE TRIGGER s_guard BEFORE DELETE ON samples FOR EACH ROW WHEN (OLD."Text" = 'c:x' OR OLD."Took" = '-02:03:04'::interval OR OLD."On" > '2026-02-01'::date) EXECUTE FUNCTION codometis_row_constraint()""");

        var report = Verify(database, setting);
        CollectionAssert.AreEquivalent(new[] { "s_guard", "s_label" }, report.NotPresent.Where(o => o.Finding is CatalogFinding.Different).Select(o => o.Name).ToList(), string.Join("\n", report.NotPresent));
        Assert.HasCount(2, report.NotPresent);
    }

    /// <summary>A session that takes no writes says so, and calls nothing different for it.</summary>
    [TestMethod]
    public void A_session_that_takes_no_writes_leaves_an_expression_unverified()
    {
        using var database = Created();
        var report = Verify(database, "default_transaction_read_only=on");
        Assert.IsNotEmpty(report.NotPresent);
        foreach (var o in report.NotPresent) StringAssert.Contains(Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(o.Finding, o.ToString()).Reason, "25006");
    }

    /// <summary>What the shadow sets for itself is what it was afterwards, inside a transaction of the caller's.</summary>
    [TestMethod]
    public void The_way_a_literal_is_read_is_the_callers_again_after_a_shadow()
    {
        using var database = Created();
        using var context = Contexts.Of<EveryKind>(database.ConnectionString);
        context.Database.OpenConnection();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        using var transaction = context.Database.BeginTransaction();
        connection.Execute("SET standard_conforming_strings = off");

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);

        Assert.AreEqual("off", connection.Column("SELECT current_setting('standard_conforming_strings')").Single());
    }
}
