using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Curfew(TimeSpan Value);

public sealed class Shutter
{
    public int Id { get; set; }
    public TimeSpan Closes { get; set; }
    public TimeSpan? Maybe { get; set; }
    public TimeSpan Precise { get; set; }
    public TimeSpan Named { get; set; }
    public Curfew Curfew { get; set; }
    public TimeSpan[] Slots { get; set; } = [];
    public TimeOnly Opens { get; set; }
    public TimeSpan Lasts { get; set; }
    public DateTimeOffset Zoned { get; set; }
    public TimeSpan Opening { get; set; }
}

/// <summary>
/// A TimeSpan compared with a <c>time</c> column (issue 686). Npgsql's mapping writes its hours, minutes and
/// seconds alone, so 24:00, which the column holds, was 00:00, and a value the column cannot hold was a
/// time of the day. EF Core's own query for the lambda has the same literal: the rows C# says are the oracle.
/// </summary>
[TestClass]
public sealed class TimeOfDayLiteralTests
{
    private static readonly TimeSpan EndOfDay = TimeSpan.FromDays(1);

    private static void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Shutter>(shutters =>
            {
                shutters.ToTable("shutters").Property(x => x.Id).ValueGeneratedNever();
                shutters.Property(x => x.Closes).HasColumnType("time");
                shutters.Property(x => x.Maybe).HasColumnType("time");
                shutters.Property(x => x.Precise).HasColumnType("time(3)");
                shutters.Property(x => x.Named).HasColumnType("time without time zone");
                shutters.Property(x => x.Curfew).HasConversion(v => v.Value, v => new Curfew(v)).HasColumnType("time");
                shutters.Property(x => x.Slots).HasColumnType("time[]");
                shutters.Property(x => x.Opens).HasColumnType("time");
                shutters.Property(x => x.Zoned).HasColumnType("timetz");
                shutters.Property(x => x.Opening).HasColumnType("opening");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Create(Expression<Func<Shutter, bool>> condition, string kind)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Shutter>().DeclarePostgres(pg =>
            [kind == "INDEX" ? pg.BTree(x => x.Id, where: condition.InMarker(), name: "probe") : pg.DeleteGuard("probe", when: condition.InMarker())]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql().Single(sql => sql.StartsWith("CREATE " + kind, StringComparison.Ordinal));
    }

    private static string Where(Expression<Func<Shutter, bool>> condition) => Create(condition, "INDEX")["CREATE INDEX probe ON shutters (\"Id\") WHERE ".Length..^1];

    [TestMethod]
    public void The_end_of_the_day_is_written_as_24_00()
    {
        Assert.AreEqual("\"Closes\" = TIME '24:00:00'", Where(x => x.Closes == EndOfDay));
        Assert.AreEqual("\"Maybe\" < TIME '24:00:00'", Where(x => x.Maybe < EndOfDay));
        Assert.AreEqual("\"Precise\" = TIME '24:00:00'", Where(x => x.Precise == EndOfDay));
        Assert.AreEqual("\"Named\" = TIME '24:00:00'", Where(x => x.Named == EndOfDay));
        Assert.AreEqual("\"Curfew\" = TIME '24:00:00'", Where(x => x.Curfew == new Curfew(EndOfDay)));
        Assert.AreEqual("\"Curfew\" = TIME '24:00:00'", Where(x => x.Curfew.Value == EndOfDay));
        Assert.AreEqual("\"Slots\" = ARRAY[TIME '00:00:00',TIME '24:00:00',TIME '02:03:04']::time[]", Where(x => x.Slots == new[] { TimeSpan.Zero, EndOfDay, new TimeSpan(2, 3, 4) }));
        StringAssert.Contains(Create(x => x.Closes == EndOfDay, "TRIGGER"), "WHEN (OLD.\"Closes\" = TIME '24:00:00')");
    }

    /// <summary>What the mapping writes right keeps its text, and so does what is no TimeSpan or no time of a day.</summary>
    [TestMethod]
    public void Every_value_within_the_day_and_every_other_column_is_untouched()
    {
        Assert.AreEqual("\"Closes\" = TIME '00:00:00'", Where(x => x.Closes == TimeSpan.Zero));
        Assert.AreEqual("\"Closes\" = TIME '02:03:04'", Where(x => x.Closes == new TimeSpan(2, 3, 4)));
        Assert.AreEqual("\"Precise\" = TIME '02:03:04.123456'", Where(x => x.Precise == new TimeSpan(0, 2, 3, 4, 123, 456)));
        Assert.AreEqual("\"Closes\" = TIME '23:59:59.999999'", Where(x => x.Closes == EndOfDay - TimeSpan.FromMicroseconds(1)));
        Assert.AreEqual("\"Slots\" = ARRAY[TIME '00:00:00']::time[]", Where(x => x.Slots == new[] { TimeSpan.Zero }));
        Assert.AreEqual("\"Opens\" = TIME '00:00:00'", Where(x => x.Opens == TimeOnly.MinValue));
        Assert.AreEqual("\"Opens\" = TIME '23:59:59.999999'", Where(x => x.Opens == new TimeOnly(23, 59, 59, 999, 999)));
        Assert.AreEqual("\"Lasts\" = INTERVAL '1 00:00:00'", Where(x => x.Lasts == EndOfDay));
        Assert.AreEqual("\"Zoned\" = TIMETZ '02:03:04+2'", Where(x => x.Zoned == new DateTimeOffset(1, 1, 2, 2, 3, 4, TimeSpan.FromHours(2))));
    }

    /// <summary>A value the column cannot hold is refused when the model is built, with the value, the property and the way out.</summary>
    [TestMethod]
    public void A_value_outside_the_day_is_refused()
    {
        foreach (var value in new[] { -new TimeSpan(1, 2, 3, 4), -new TimeSpan(2, 3, 4), new TimeSpan(-1), EndOfDay + new TimeSpan(1), new TimeSpan(1, 2, 3, 4), TimeSpan.MinValue, TimeSpan.MaxValue })
        {
            foreach (var (condition, path, type) in new (Expression<Func<Shutter, bool>>, string, string)[]
                     {
                         (x => x.Closes == value, "Closes", "time"), (x => x.Closes != value, "Closes", "time"), (x => x.Maybe > value, "Maybe", "time"),
                         (x => x.Precise == value, "Precise", "time(3) without time zone"), (x => x.Named == value, "Named", "time without time zone"),
                         (x => x.Curfew == new Curfew(value), "Curfew", "time"), (x => x.Curfew.Value < value, "Curfew.Value", "time"),
                         (x => x.Slots == new[] { TimeSpan.Zero, value }, "Slots", "time[]"),
                     })
            foreach (var kind in new[] { "INDEX", "TRIGGER" })
                Assert.AreEqual(
                    $"A value compared with '{path}' on Shutter cannot be written as that column stores it: a column of the type '{type}' holds a time from 00:00 to 24:00, and {value} is none. Compare it with a value within the day.",
                    Assert.ThrowsExactly<NotSupportedException>(() => Create(condition, kind)).Message);
        }
    }

    /// <summary>
    /// Over a domain of time Npgsql writes the value as an interval, which the server compares with the time as C#
    /// does, a value outside the day included: nothing is changed and nothing refused.
    /// </summary>
    [TestMethod]
    public void Over_a_domain_a_value_is_an_interval_and_is_untouched()
    {
        Assert.AreEqual("\"Opening\" = INTERVAL '1 00:00:00'", Where(x => x.Opening == EndOfDay));
        Assert.AreEqual("\"Opening\" > INTERVAL '-02:03:04'", Where(x => x.Opening > -new TimeSpan(2, 3, 4)));
    }

    /// <summary>A record: when it fails, Npgsql writes the days, and nothing is left to write here.</summary>
    [TestMethod]
    public void EF_Cores_query_has_the_time_without_its_day()
    {
        using var context = Context();
        StringAssert.EndsWith(context.Set<Shutter>().Where(x => x.Closes == TimeSpan.FromDays(1)).ToQueryString(), "\"Closes\" = TIME '00:00:00'");
    }

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on
    /// 2026-12-26 for a model with 24:00 in an index and a guard, minus one day 02:03:04 in an index, and
    /// 02:03:04 in one. The declarations are as it wrote them; the names of the context and of the namespace are this test's.
    /// </summary>
    private const string Preview7 = """"
        using System;
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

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

                modelBuilder.Entity("Shutter", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<TimeSpan>("Closes")
                            .HasColumnType("time");

                        b.HasKey("Id");

                        b.ToTable("shutters");

                        b
                            .HasAnnotation("CodoMetis:Pg.Index:14c3d8071460b95b", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_right\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Closes\"},\" > TIME '02:03:04'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:26aab9be8b0ff6b1", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_outside\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Closes\"},\" = TIME '02:03:04'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:b17da3de5599cda1", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_midnight\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Closes\"},\" = TIME '00:00:00'\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:641b3e7a5fab1fce", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_midnight\",\"when\":[{\"col\":\"Closes\"},\" = TIME '00:00:00'\"]}");
                    });
            }
        }
        """";

    private static Action<ModelBuilder> Now(params Func<PgSchema<Shutter>, IPgDeclaration<Shutter>>[] more) => modelBuilder =>
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Shutter>(shutters =>
        {
            shutters.ToTable("shutters").Property(x => x.Id).ValueGeneratedNever();
            shutters.Property(x => x.Closes).HasColumnType("time");
            foreach (var other in new[] { "Maybe", "Precise", "Named", "Curfew", "Slots", "Opens", "Lasts", "Zoned", "Opening" }) shutters.Ignore(other);
            shutters.DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Id, where: x => x.Closes == TimeSpan.FromDays(1), name: "ix_midnight"),
                pg.DeleteGuard("rc_midnight", when: x => x.Closes == TimeSpan.FromDays(1)),
                pg.BTree(x => x.Id, where: x => x.Closes > new TimeSpan(2, 3, 4), name: "ix_right"),
                .. more.Select(declare => declare(pg)),
            ]);
        });
    };

    /// <summary>
    /// The snapshot is read, with the value that is refused now too, since it holds a text and no lambda: 24:00 is
    /// a drop and a create, once. The model that still has the refused value is not built, and one with
    /// another value in its place, or without the index, is an ordinary migration, there and back.
    /// </summary>
    [TestMethod]
    public void The_objects_a_preview_stored_with_the_other_time_are_rebuilt_once()
    {
        Assert.ThrowsExactly<NotSupportedException>(() =>
        {
            using var still = Leaving.Context(Provider, Now(pg => pg.BTree(x => x.Id, where: x => x.Closes == -new TimeSpan(1, 2, 3, 4), name: "ix_outside")));
            _ = Leaving.Own(still);
        });

        foreach (var (model, written) in new (Action<ModelBuilder>, string[])[]
                 {
                     (Now(), []),
                     (Now(pg => pg.BTree(x => x.Id, where: x => x.Closes == new TimeSpan(3, 0, 0), name: "ix_outside")), ["CREATE INDEX ix_outside ON shutters (\"Id\") WHERE \"Closes\" = TIME '03:00:00';"]),
                 })
        {
            using var context = Leaving.Context(Provider, model);
            var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");

            string[] dropped = ["DROP INDEX ix_midnight;", "DROP TRIGGER rc_midnight ON shutters;"];
            CollectionAssert.AreEquivalent((string[])[.. dropped, "DROP INDEX ix_outside;", .. Midnight("24:00:00"), .. written], answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
            CollectionAssert.AreEquivalent(
                (string[])[.. dropped, .. written.Select(_ => "DROP INDEX ix_outside;"), .. Midnight("00:00:00"), "CREATE INDEX ix_outside ON shutters (\"Id\") WHERE \"Closes\" = TIME '02:03:04';"],
                answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));

            foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
                Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");
        }

        static string[] Midnight(string time) =>
        [
            $"CREATE INDEX ix_midnight ON shutters (\"Id\") WHERE \"Closes\" = TIME '{time}';",
            $"CREATE TRIGGER rc_midnight BEFORE DELETE ON shutters FOR EACH ROW WHEN (OLD.\"Closes\" = TIME '{time}') EXECUTE FUNCTION public.codometis_row_constraint();",
        ];
    }

    /// <summary>
    /// The condition of an index and of a guard is true of the rows its lambda is, over a row at each end of
    /// the day. And the premises: the column tells 24:00 from 00:00 and holds nothing outside the two.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_condition_over_a_time_is_true_of_the_rows_its_lambda_is_true_of()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE DOMAIN opening AS time");
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        TimeSpan[] times = [TimeSpan.Zero, new(2, 3, 4), EndOfDay - TimeSpan.FromMicroseconds(1), EndOfDay];
        List<Shutter> rows = [.. times.Select((time, at) => new Shutter { Id = at + 1, Closes = time, Maybe = time, Precise = time, Named = time, Curfew = new Curfew(time), Slots = [time], Zoned = DateTimeOffset.UnixEpoch }), new Shutter { Id = 5, Closes = new(2, 0, 0), Zoned = DateTimeOffset.UnixEpoch }];
        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(rows);
            context.SaveChanges();
        }

        using var connection = database.Open();
        List<string> differ = [];
        foreach (var value in new[] { TimeSpan.Zero, new TimeSpan(2, 3, 4), EndOfDay })
        foreach (var condition in new Expression<Func<Shutter, bool>>[] { x => x.Closes == value, x => x.Closes != value, x => x.Closes < value, x => x.Maybe >= value, x => x.Maybe != value, x => x.Named == value, x => x.Curfew == new Curfew(value) })
        {
            var inCSharp = string.Join(",", rows.Where(condition.Compile()).Select(row => row.Id));
            connection.Execute(Create(condition, "INDEX"));
            var stored = connection.Column("SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'probe'::regclass").Single();
            connection.Execute("DROP INDEX probe");
            var covered = string.Join(",", connection.Column($"SELECT \"Id\"::text FROM shutters WHERE {stored} ORDER BY \"Id\""));
            if (covered != inCSharp) differ.Add($"{condition.Body} {value}: {inCSharp} in C#, the index covers {covered}");

            using var transaction = connection.BeginTransaction();
            connection.Execute(Create(condition, "TRIGGER"));
            var kept = string.Join(",", rows.Where(row => IsKept(transaction, row.Id)).Select(row => row.Id));
            if (kept != inCSharp) differ.Add($"{condition.Body} {value}: {inCSharp} in C#, the guard keeps {kept}");
        }

        Assert.IsEmpty(differ, string.Join("\n", differ));

        // An array by its elements: C# compares two of them by reference.
        CollectionAssert.AreEqual(new[] { "4" }, connection.Column($"SELECT \"Id\"::text FROM shutters WHERE {Where(x => x.Slots == new[] { EndOfDay })}"));

        connection.Execute("UPDATE shutters SET \"Opening\" = \"Closes\"");
        foreach (var row in rows) row.Opening = row.Closes;
        foreach (var condition in new Expression<Func<Shutter, bool>>[] { x => x.Opening == EndOfDay, x => x.Opening > -new TimeSpan(1, 2, 3, 4), x => x.Opening < new TimeSpan(25, 0, 0), x => x.Opening == new TimeSpan(25, 0, 0) })
        {
            connection.Execute(Create(condition, "INDEX"));
            connection.Execute("DROP INDEX probe");
            Assert.AreEqual(string.Join(",", rows.Where(condition.Compile()).Select(row => row.Id)), string.Join(",", connection.Column($"SELECT \"Id\"::text FROM shutters WHERE {Where(condition)} ORDER BY \"Id\"")), condition.Body.ToString());
        }

        foreach (var outside in new[] { new TimeSpan(-1, 0, 0), new TimeSpan(25, 0, 0) })
        {
            using var command = new NpgsqlCommand("SELECT $1", connection);
            command.Parameters.Add(new NpgsqlParameter { Value = outside, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Time });
            Assert.AreEqual("22008", Assert.ThrowsExactly<PostgresException>(() => command.ExecuteScalar()).SqlState);
        }

        bool IsKept(NpgsqlTransaction transaction, int id)
        {
            transaction.Save("before");
            try
            {
                connection.Execute($"DELETE FROM shutters WHERE \"Id\" = {id}");
                return false;
            }
            catch (PostgresException refused) when (refused.SqlState == PostgresErrorCodes.CheckViolation)
            {
                transaction.Rollback("before");
                return true;
            }
        }
    }
}
