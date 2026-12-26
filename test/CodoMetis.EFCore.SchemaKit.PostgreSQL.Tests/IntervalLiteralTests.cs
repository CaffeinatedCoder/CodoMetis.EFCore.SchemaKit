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
    /// the mapping's literal alike, both wrong: another literal would find no row.
    /// </summary>
    [TestMethod]
    public void A_member_of_a_document_is_compared_with_the_text_the_document_holds()
    {
        using var context = WithGuard(x => x.Doc.Took == -Day);
        StringAssert.Contains(Statement(context, "TRIGGER"), "WHEN ((CAST(OLD.\"Doc\" ->> 'Took' AS interval)) = INTERVAL '-1 02:03:04')");
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void Probe()
    {
        using var database = new LiveDatabase();
        List<string> lines = [];
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();
        lines.Add(connection.Column("SELECT version()").Single());

        string One(string sql, params object[] values)
        {
            try
            {
                using var command = new NpgsqlCommand(sql, connection);
                foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
                using var reader = command.ExecuteReader();
                List<string> found = [];
                while (reader.Read()) found.Add(string.Join(" | ", Enumerable.Range(0, reader.FieldCount).Select(i => reader.IsDBNull(i) ? "NULL" : reader.GetValue(i).ToString())));
                return string.Join(" ; ", found);
            }
            catch (Exception e)
            {
                return $"{e.GetType().Name} {(e as PostgresException)?.SqlState} {e.Message}";
            }
        }

        foreach (var style in new[] { "postgres", "postgres_verbose", "sql_standard", "iso_8601" })
        {
            connection.Execute($"SET IntervalStyle = {style}");
            foreach (var (value, literal, isTheMappings) in Values)
            {
                var mapped = isTheMappings ? literal : literal.Replace(" days -", " ");
                lines.Add($"{style} {value}: mapping {mapped} => {One($"SELECT extract(epoch FROM {mapped})::text, {mapped}::text, ({mapped} = $1)::text", value)}");
                if (!isTheMappings) lines.Add($"{style} {value}: spelling {literal} => {One($"SELECT extract(epoch FROM {literal})::text, {literal}::text, ({literal} = $1)::text", value)}");
            }
            lines.Add($"{style} -26:03:04 => " + One("SELECT extract(epoch FROM INTERVAL '-26:03:04')::text"));
        }
        connection.Execute("RESET IntervalStyle");

        connection.Execute("CREATE TABLE odd (t time, d date, z timetz)");
        lines.Add("time -1.02:03:04 parameter: " + One("INSERT INTO odd (t) VALUES ($1::time) RETURNING t::text", -Day));
        lines.Add("time -02:03:04 typed: " + Typed(new NpgsqlParameter { Value = new TimeSpan(-2, 0, 0), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Time }));
        lines.Add("time 1.02:03:04 typed: " + Typed(new NpgsqlParameter { Value = Day, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Time }));
        lines.Add("time 1.00:00:00 typed: " + Typed(new NpgsqlParameter { Value = TimeSpan.FromDays(1), NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Time }));
        lines.Add("time of a literal: " + One("SELECT (TIME '02:03:04')::text"));
        foreach (var literal in new[] { "TIMETZ '03:04:05+2'", "TIMETZ '03:04:05-2'", "TIMETZ '03:04:05+05:30'", "TIMETZ '03:04:05-03:30'", "TIMESTAMPTZ '2026-01-02T03:04:05-03:30'", "TIMESTAMPTZ '0001-01-02T00:00:00+00:00'", "DATE '0033-02-01'", "INTERVAL 'P1MT-22H'", "INTERVAL 'P-1DT-2H-3M'", "-5.5::money", "TIME '23:59:59.999999'" })
            lines.Add($"{literal} => {One($"SELECT ({literal})::text")}");

        // The planner: the query with the constant, and the value as a parameter, under a custom and a generic plan.
        using (var context = WithIndex(x => x.Took == -Day, database.ConnectionString))
        {
            connection.Execute(Statement(context, "INDEX"));
            connection.Execute("SET enable_seqscan = off");
            var query = context.Set<Shift>().Where(x => x.Took == -new TimeSpan(1, 2, 3, 4)).Select(x => x.Id).ToQueryString();
            lines.Add("constant " + query.ReplaceLineEndings(" ") + " => " + One("EXPLAIN " + query));
            lines.Add("parameter => " + One("EXPLAIN SELECT \"Id\" FROM shifts WHERE \"Took\" = $1", -Day));
            connection.Execute("SET plan_cache_mode = force_generic_plan");
            lines.Add("generic => " + One("EXPLAIN SELECT \"Id\" FROM shifts WHERE \"Took\" = $1", -Day));
            connection.Execute("RESET plan_cache_mode");
            lines.Add("catalog " + One("SELECT pg_get_indexdef('ix'::regclass)"));
        }

        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(new Shift { Id = 1, Took = -Day, Breaks = [-Day], Doc = new() { Took = -Day } }, new Shift { Id = 2, Took = TimeSpan.FromSeconds(-79016), Breaks = [TimeSpan.FromSeconds(-79016)], Doc = new() { Took = TimeSpan.FromSeconds(-79016) } });
            context.SaveChanges();
        }
        lines.Add("rows " + One("SELECT \"Id\", \"Took\"::text, extract(epoch FROM \"Took\")::text, \"Doc\"::text, extract(epoch FROM CAST(\"Doc\" ->> 'Took' AS interval))::text, \"Breaks\" = ARRAY[INTERVAL '-1 days -02:03:04']::interval[] FROM shifts ORDER BY 1"));

        Assert.Fail("\n" + string.Join("\n", lines));

        string Typed(NpgsqlParameter parameter)
        {
            try
            {
                using var command = new NpgsqlCommand("INSERT INTO odd (t) VALUES ($1) RETURNING t::text", connection);
                command.Parameters.Add(parameter);
                return command.ExecuteScalar()?.ToString() ?? "NULL";
            }
            catch (Exception e)
            {
                return $"{e.GetType().Name} {(e as PostgresException)?.SqlState} {e.Message}";
            }
        }
    }
}
