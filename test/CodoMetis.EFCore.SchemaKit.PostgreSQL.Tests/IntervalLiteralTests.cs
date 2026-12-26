using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Overtime(TimeSpan Value);

public sealed class ShiftDoc
{
    public TimeSpan Took { get; set; }
}

/// <summary>A TimeSpan in every place a condition reads one: a column, one that can be null, a value object's, an array, a document, and stored as something else.</summary>
public sealed class Shift
{
    public int Id { get; set; }
    public TimeSpan Took { get; set; }
    public TimeSpan? Maybe { get; set; }
    public Overtime Over { get; set; }
    public TimeSpan[] Breaks { get; set; } = [];
    public TimeSpan Ticks { get; set; }
    public TimeSpan Text { get; set; }
    public string Note { get; set; } = "";
    public ShiftDoc Doc { get; set; } = new();
}

/// <summary>An interval under another name than its own: domains over one, whose name is the store type, and the bounds of a range.</summary>
public sealed class Rota
{
    public int Id { get; set; }
    public TimeSpan Took { get; set; }
    public TimeSpan Schemed { get; set; }
    public TimeSpan Quoted { get; set; }
    public TimeSpan Catalog { get; set; }
    public Overtime Over { get; set; }
    public TimeSpan[] Many { get; set; } = [];
    public NpgsqlRange<TimeSpan> Between { get; set; }
}

/// <summary>
/// A negative TimeSpan of more than a day compared with an <c>interval</c> (issue 665). Npgsql's mapping
/// writes its sign ahead of the days alone, <c>INTERVAL '-1 02:03:04'</c>, which PostgreSQL reads as a
/// day back and two hours on. EF Core's own query for the lambda has the same literal, so it is no
/// oracle here: the value a parameter sends is, and the rows C# says.
/// </summary>
[TestClass]
public sealed class IntervalLiteralTests
{
    private static readonly TimeSpan Day = new(1, 2, 3, 4);

    /// <summary>Each value, what is written for it, and whether that is the mapping's own text.</summary>
    private static readonly (TimeSpan Value, string Literal, bool IsTheMappings)[] Values =
    [
        (-Day,                                  "INTERVAL '-1 days -02:03:04'",             false),
        (-(Day + TimeSpan.FromTicks(1200000)),  "INTERVAL '-1 days -02:03:04.12'",          false),
        // An interval holds microseconds: the seventh digit is gone in the mapping's text, in the
        // spelling's and in a parameter alike.
        (-(Day + TimeSpan.FromTicks(1234567)),  "INTERVAL '-1 days -02:03:04.123456'",      false),
        (new TimeSpan(-1, 0, 0, 0, 0, -1),      "INTERVAL '-1 days -00:00:00.000001'",      false),
        (-new TimeSpan(400, 0, 0, 1),           "INTERVAL '-400 days -00:00:01'",           false),
        (TimeSpan.MinValue,                     "INTERVAL '-10675199 days -02:48:05.47758'", false),
        // Right as the mapping has them, and in the query too: none may move.
        (Day,                                   "INTERVAL '1 02:03:04'",                    true),
        (Day + TimeSpan.FromTicks(1234567),     "INTERVAL '1 02:03:04.123456'",             true),
        (-new TimeSpan(2, 3, 4),                "INTERVAL '-02:03:04'",                     true),
        (TimeSpan.FromDays(-1),                 "INTERVAL '-1 00:00:00'",                   true),
        (TimeSpan.FromDays(-3),                 "INTERVAL '-3 00:00:00'",                   true),
        (TimeSpan.FromDays(-1) - new TimeSpan(1), "INTERVAL '-1 00:00:00'",                 true),
        (TimeSpan.Zero,                         "INTERVAL '00:00:00'",                      true),
        (TimeSpan.MaxValue,                     "INTERVAL '10675199 02:48:05.47758'",       true),
    ];

    private static void Tables(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Shift>(shifts =>
        {
            shifts.ToTable("shifts").Property(x => x.Id).ValueGeneratedNever();
            shifts.Property(x => x.Over).HasConversion(v => v.Value, v => new Overtime(v));
            shifts.Property(x => x.Ticks).HasConversion<long>();
            shifts.Property(x => x.Text).HasConversion<string>();
            shifts.ComplexProperty(x => x.Doc, doc => doc.ToJson());
        });

    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            Tables(modelBuilder);
            declare?.Invoke(modelBuilder);
        });

    private static ModelOf WithIndex(Expression<Func<Shift, bool>> condition, string? connection = null)
        => Context(modelBuilder => modelBuilder.Entity<Shift>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]), connection);

    private static ModelOf WithGuard(Expression<Func<Shift, bool>> condition, string? connection = null)
        => Context(modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Shift>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: condition)]);
        }, connection);

    private static string Statement(DbContext context, string kind)
        => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.StartsWith("CREATE " + kind, StringComparison.Ordinal));

    private static string Where(Expression<Func<Shift, bool>> condition)
    {
        using var context = WithIndex(condition);
        return Statement(context, "INDEX")["CREATE INDEX ix ON shifts (\"Id\") WHERE ".Length..^1];
    }

    [TestMethod]
    public void The_sign_of_a_negative_interval_stands_ahead_of_its_time_too()
    {
        foreach (var (value, literal, isTheMappings) in Values)
        {
            Assert.AreEqual($"\"Took\" = {literal}", Where(x => x.Took == value));
            Assert.AreEqual($"\"Took\" > {literal}", Where(x => x.Took > value));
            Assert.AreEqual($"\"Maybe\" = {literal}", Where(x => x.Maybe == value));
            Assert.AreEqual($"\"Over\" = {literal}", Where(x => x.Over == new Overtime(value)));
            Assert.AreEqual($"\"Over\" = {literal}", Where(x => x.Over.Value == value));

            using var context = WithGuard(x => x.Took == value);
            StringAssert.Contains(Statement(context, "TRIGGER"), $"WHEN (OLD.\"Took\" = {literal})");

            var mapped = context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>().FindMapping(typeof(TimeSpan))!.GenerateSqlLiteral(value);
            Assert.AreEqual(isTheMappings, mapped == literal, $"{value}: {mapped}");
        }
    }

    /// <summary>A lambda that holds an array has each of its intervals written so.</summary>
    [TestMethod]
    public void An_array_of_intervals_is_written_the_same_way()
        => Assert.AreEqual("\"Breaks\" = ARRAY[INTERVAL '-1 days -02:03:04',INTERVAL '-02:03:04',INTERVAL '-2 days -02:03:04']::interval[]",
            Where(x => x.Breaks == new[] { -Day, -new TimeSpan(2, 3, 4), -Day - TimeSpan.FromDays(1) }));

    private static string OnTheRota(Expression<Func<Rota, bool>> condition)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => { o.UseSchemaKit(); o.MapRange<TimeSpan>("intervalrange"); }), modelBuilder =>
        {
            modelBuilder.HasPostgresRange("intervalrange", "interval");
            modelBuilder.Entity<Rota>(rota =>
            {
                rota.ToTable("rota");
                rota.Property(x => x.Took).HasColumnType("shift_length");
                rota.Property(x => x.Schemed).HasColumnType("app.shift_length");
                rota.Property(x => x.Quoted).HasColumnType("\"Shift\"");
                rota.Property(x => x.Catalog).HasColumnType("pg_catalog.interval");
                rota.Property(x => x.Over).HasConversion(v => v.Value, v => new Overtime(v)).HasColumnType("shift_length");
                rota.Property(x => x.Many).HasColumnType("shift_length[]");
                rota.Property(x => x.Between).HasColumnType("intervalrange");
                rota.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]);
            });
        });
        return Statement(context, "INDEX");
    }

    /// <summary>Each condition over a domain or a range, what it is written as, and the rows of <see cref="A_condition_over_a_domain_or_a_range_is_true_of_the_row_with_the_value" /> it is true of.</summary>
    private static readonly (Expression<Func<Rota, bool>> Condition, string Where)[] UnderAnotherName =
    [
        (x => x.Took == -Day, "\"Took\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Schemed == -Day, "\"Schemed\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Quoted == -Day, "\"Quoted\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Catalog == -Day, "\"Catalog\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Over == new Overtime(-Day), "\"Over\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Over.Value == -Day, "\"Over\" = INTERVAL '-1 days -02:03:04'"),
        (x => x.Many == new[] { -Day }, "\"Many\" = ARRAY[INTERVAL '-1 days -02:03:04']::shift_length[]"),
        (x => x.Between == new NpgsqlRange<TimeSpan>(-Day, Day), "\"Between\" = '[\"-1 days -02:03:04\",\"1 02:03:04\"]'::intervalrange"),
    ];

    /// <summary>Over a domain Npgsql keeps the domain's name as the store type, and the bounds of a range have no keyword of their own.</summary>
    [TestMethod]
    public void A_domain_over_interval_and_a_range_are_written_the_same_way()
    {
        foreach (var (condition, where) in UnderAnotherName)
            Assert.AreEqual($"CREATE INDEX ix ON rota (\"Id\") WHERE {where};", OnTheRota(condition));

        // Bounds that were right keep their text.
        StringAssert.EndsWith(OnTheRota(x => x.Between == new NpgsqlRange<TimeSpan>(TimeSpan.FromDays(-1), -new TimeSpan(2, 3, 4))), "'[\"-1 00:00:00\",\"-02:03:04\"]'::intervalrange;");
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void A_condition_over_a_domain_or_a_range_is_true_of_the_row_with_the_value()
    {
        using var database = new LiveDatabase();
        using var connection = database.Open();
        connection.Execute(
            """
            CREATE SCHEMA app; CREATE DOMAIN shift_length AS interval; CREATE DOMAIN app.shift_length AS interval; CREATE DOMAIN "Shift" AS interval;
            CREATE TYPE intervalrange AS RANGE (subtype = interval);
            CREATE TABLE rota ("Id" integer, "Took" shift_length, "Schemed" app.shift_length, "Quoted" "Shift", "Catalog" pg_catalog.interval, "Over" shift_length, "Many" shift_length[], "Between" intervalrange);
            INSERT INTO rota SELECT id, v, v, v, v, v, ARRAY[v]::shift_length[], intervalrange(v, INTERVAL '1 02:03:04', '[]')
            FROM (VALUES (1, make_interval(days => -1, hours => -2, mins => -3, secs => -4)), (2, make_interval(secs => -79016))) AS r (id, v);
            """);

        foreach (var (condition, _) in UnderAnotherName)
        {
            var create = OnTheRota(condition);
            connection.Execute(create);
            var stored = connection.Column("SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'ix'::regclass").Single();
            connection.Execute("DROP INDEX ix");
            Assert.AreEqual("1", string.Join(",", connection.Column($"SELECT \"Id\"::text FROM rota WHERE {stored} ORDER BY 1")), create);
        }
    }

    /// <summary>
    /// What is no interval in its column keeps its text: the ticks, the text a converter writes, and a
    /// string that holds the very characters.
    /// </summary>
    [TestMethod]
    public void What_is_stored_as_something_else_is_untouched()
    {
        Assert.AreEqual("\"Ticks\" = -937840000000", Where(x => x.Ticks == -Day));
        Assert.AreEqual("\"Text\" = '-1.02:03:04'", Where(x => x.Text == -Day));
        Assert.AreEqual("\"Note\" = 'INTERVAL ''-1 02:03:04'''", Where(x => x.Note == "INTERVAL '-1 02:03:04'"));
    }

    /// <summary>
    /// A document holds the text the mapping writes, <c>"-1 02:03:04"</c>, so the server reads the member and
    /// the mapping's literal alike: with another literal the condition would miss the row that holds the value.
    /// </summary>
    [TestMethod]
    public void A_member_of_a_document_is_compared_with_the_text_the_document_holds()
    {
        using var context = WithGuard(x => x.Doc.Took == -Day);
        StringAssert.Contains(Statement(context, "TRIGGER"), "WHEN ((CAST(OLD.\"Doc\" ->> 'Took' AS interval)) = INTERVAL '-1 02:03:04')");
    }

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on
    /// 2026-12-26 for the model of <see cref="IntervalModels.Turns" />. No file under test/Fixtures/Previews has an
    /// interval. The declarations are as it wrote them; the names of the context and of the namespace
    /// are this test's.
    /// </summary>
    private const string Preview7 = """"
        using System;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
        using NpgsqlTypes;

        #nullable disable

        namespace Scaffolded;

        [DbContext(typeof(DbContext))]
        partial class Preview7Snapshot : ModelSnapshot
        {
            protected override void BuildModel(ModelBuilder modelBuilder)
            {
                modelBuilder
                    .HasAnnotation("CodoMetis:Pg.RowConstraintFunction:0ae29ffbf967ea4d", "{\"$kind\":\"function\",\"v\":3,\"r\":1,\"name\":\"codometis_row_constraint\",\"signature\":[]}")
                    .HasAnnotation("CodoMetis:SchemaKit", "1")
                    .HasAnnotation("ProductVersion", "11.0.0")
                    .HasAnnotation("Relational:MaxIdentifierLength", 63);

                NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

                modelBuilder.Entity("Turn", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<TimeSpan?>("Maybe")
                            .HasColumnType("interval");

                        b.Property<NpgsqlRange<DateOnly>>("Period")
                            .HasColumnType("daterange");

                        b.Property<TimeSpan>("Took")
                            .HasColumnType("interval");

                        b.HasKey("Id");

                        b.ToTable("turns");

                        b
                            .HasAnnotation("CodoMetis:Pg.Exclusion:fc4cb3ca461ae52a", "{\"$kind\":\"gist\",\"v\":3,\"r\":1,\"name\":\"ex_took\",\"elements\":[{\"column\":\"Id\",\"op\":\"=\"},{\"column\":\"Period\",\"op\":\"&&\"}],\"where\":[{\"col\":\"Took\"},\" = INTERVAL '-1 02:03:04'\"],\"deferral\":\"notDeferrable\"}")
                            .HasAnnotation("CodoMetis:Pg.Index:14c3d8071460b95b", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_right\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[\"((\",{\"col\":\"Took\"},\" > INTERVAL '1 02:03:04' AND \",{\"col\":\"Took\"},\" <> INTERVAL '-02:03:04') AND \",{\"col\":\"Took\"},\" <> INTERVAL '-1 00:00:00')\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:67f78cd4a2686813", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"unique\":{\"nullsDistinct\":true},\"include\":[],\"where\":[{\"col\":\"Maybe\"},\" < INTERVAL '-3 00:00:01'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:c2f505d9809968c5", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_named\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Took\"},\" <> INTERVAL '-1 02:03:04'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:a11d38001d0489b7", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_took\",\"when\":[{\"col\":\"Took\"},\" = INTERVAL '-1 02:03:04'\"]}");
                    });
            }
        }
        """";

    /// <summary>
    /// A snapshot with the literal as it was read before holds another object than the model: a drop and a
    /// create, once, each way. The index whose intervals were right is in no migration.
    /// </summary>
    [TestMethod]
    public void The_objects_a_preview_stored_with_the_other_interval_are_rebuilt_once()
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit()), IntervalModels.Turns.Build);
        var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

        CollectionAssert.AreEquivalent(Rebuilt("-1 days -02:03:04", "-3 days -00:00:01"), answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
        CollectionAssert.AreEquivalent(Rebuilt("-1 02:03:04", "-3 00:00:01"), answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));

        foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
            Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");

        static List<string> Rebuilt(string took, string maybe) =>
        [
            // For the constraint's equality, as whenever it is created.
            "CREATE EXTENSION IF NOT EXISTS btree_gist;",
            "DROP INDEX ix_named;", "DROP INDEX \"IX_turns_Id\";", "ALTER TABLE turns DROP CONSTRAINT ex_took;", "DROP TRIGGER rc_took ON turns;",
            $"CREATE INDEX ix_named ON turns (\"Id\") WHERE \"Took\" <> INTERVAL '{took}';",
            $"CREATE UNIQUE INDEX \"IX_turns_Id\" ON turns (\"Id\") WHERE \"Maybe\" < INTERVAL '{maybe}';",
            $"ALTER TABLE turns ADD CONSTRAINT ex_took EXCLUDE USING gist (\"Id\" WITH =, \"Period\" WITH &&) WHERE (\"Took\" = INTERVAL '{took}');",
            $"CREATE TRIGGER rc_took BEFORE DELETE ON turns FOR EACH ROW WHEN (OLD.\"Took\" = INTERVAL '{took}') EXECUTE FUNCTION public.codometis_row_constraint();",
        ];
    }

    /// <summary>
    /// A record of Npgsql's own literal, which the query of EF Core has: when it fails, Npgsql writes the
    /// whole sign, and <c>NpgsqlSpelling.ColumnLiteral</c> has nothing left to do for a new model. A
    /// snapshot then holds the text of this version, so it goes only if Npgsql's is the same.
    /// </summary>
    [TestMethod]
    public void EF_Cores_query_has_the_sign_on_the_days_alone()
    {
        using var context = Context();
        StringAssert.EndsWith(context.Set<Shift>().Where(x => x.Took == -new TimeSpan(1, 2, 3, 4)).ToQueryString(), "\"Took\" = INTERVAL '-1 02:03:04'");
    }

    /// <summary>
    /// Each literal is the value a parameter sends, under every way a server is set to read an interval. The
    /// mapping's is another for exactly the ones the spelling writes, under every style but <c>sql_standard</c>.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void Each_literal_is_the_interval_a_parameter_is_whatever_the_server_is_set_to()
    {
        using var database = new LiveDatabase();
        using var connection = database.Open();
        using var context = Context();
        var mapping = context.GetService<Microsoft.EntityFrameworkCore.Storage.IRelationalTypeMappingSource>().FindMapping(typeof(TimeSpan))!;

        foreach (var style in new[] { "postgres", "postgres_verbose", "sql_standard", "iso_8601" })
        {
            connection.Execute($"SET IntervalStyle = {style}");
            foreach (var (value, literal, isTheMappings) in Values)
            {
                Assert.IsTrue(IsTheParameter(literal, value), $"{style}: {literal} is not {value}");
                Assert.AreEqual(isTheMappings || style == "sql_standard", IsTheParameter(mapping.GenerateSqlLiteral(value), value), $"{style}: the mapping's literal of {value}");
            }
        }

        bool IsTheParameter(string literal, TimeSpan value)
        {
            using var command = new NpgsqlCommand($"SELECT {literal} = $1", connection);
            command.Parameters.Add(new NpgsqlParameter { Value = value });
            return (bool)command.ExecuteScalar()!;
        }
    }

    /// <summary>
    /// Which query the index serves: the one with the value as a parameter, where the server plans it for the
    /// value. Not the one with the constant, a record of Npgsql's literal: it asks for another interval.
    /// And not a plan for any value, which no partial index serves.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_index_serves_the_query_with_the_value_as_a_parameter()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();
        using var context = WithIndex(x => x.Took == -Day, database.ConnectionString);
        connection.Execute(Statement(context, "INDEX"));
        connection.Execute("SET enable_seqscan = off");

        var sent = -Day;
        var withAParameter = context.Set<Shift>().Where(x => x.Took == sent).Select(x => x.Id);
        StringAssert.Contains(Plan(withAParameter), " ix ");

        var withTheConstant = context.Set<Shift>().Where(x => x.Took == -new TimeSpan(1, 2, 3, 4)).Select(x => x.Id);
        Assert.DoesNotContain(" ix ", Plan(withTheConstant));

        // The control: the same query with the interval as the index has it.
        StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + withTheConstant.ToQueryString().Replace("'-1 02:03:04'", "'-1 days -02:03:04'"))), " ix ");

        connection.Execute("PREPARE took (interval) AS SELECT \"Id\" FROM shifts WHERE \"Took\" = $1");
        foreach (var (mode, isServed) in new[] { ("force_custom_plan", true), ("force_generic_plan", false) })
        {
            connection.Execute($"SET plan_cache_mode = {mode}");
            var plan = string.Join("\n", connection.Column("EXPLAIN EXECUTE took (INTERVAL '-1 days -02:03:04')"));
            Assert.AreEqual(isServed, plan.Contains(" ix ", StringComparison.Ordinal), $"{mode}\n{plan}");
        }

        // The command EF Core sends, with its parameters, on the connection above.
        string Plan(IQueryable<int> query)
        {
            using var command = (NpgsqlCommand)query.CreateDbCommand();
            command.Connection = connection;
            command.CommandText = "EXPLAIN " + command.CommandText;
            using var reader = command.ExecuteReader();
            List<string> lines = [];
            while (reader.Read()) lines.Add(reader.GetString(0));
            return string.Join("\n", lines);
        }
    }

    /// <summary>
    /// A record of the page where the database answers otherwise: a document holds Npgsql's text of the value,
    /// which the server reads as another interval. A guard that asks for equality keeps the row that
    /// holds the value, since the literal is read the same way, and the one that holds what both are read as.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_member_of_a_document_is_the_interval_the_server_reads_in_its_text()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(new Shift { Id = 1, Doc = new() { Took = -Day } }, new Shift { Id = 2, Doc = new() { Took = Day } }, new Shift { Id = 3, Doc = new() { Took = TimeSpan.FromSeconds(-79016) } });
            context.SaveChanges();
        }

        using var connection = database.Open();
        connection.Execute("CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RAISE EXCEPTION ''kept'' USING ERRCODE = ''23514''; END'");
        Assert.AreEqual("1,3", Kept(x => x.Doc.Took == -Day));
        // C# keeps the first row, whose value is below minus one day.
        Assert.AreEqual("", Kept(x => x.Doc.Took < TimeSpan.FromDays(-1)));

        string Kept(Expression<Func<Shift, bool>> condition)
        {
            using var guarded = WithGuard(condition);
            using var transaction = connection.BeginTransaction();
            connection.Execute(Statement(guarded, "TRIGGER"));
            List<int> kept = [];
            foreach (var id in new[] { 1, 2, 3 })
            {
                transaction.Save("before");
                try
                {
                    connection.Execute($"DELETE FROM shifts WHERE \"Id\" = {id}");
                }
                catch (PostgresException refused) when (refused.SqlState == PostgresErrorCodes.CheckViolation)
                {
                    transaction.Rollback("before");
                    kept.Add(id);
                }
            }

            return string.Join(",", kept);
        }
    }
}
