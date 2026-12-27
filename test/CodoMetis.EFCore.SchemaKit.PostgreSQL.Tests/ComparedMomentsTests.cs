using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class ErrandDoc
{
    public DateTime Zoned { get; set; }
    public DateTime Local { get; set; }
}

/// <summary>A moment in each type of column that holds one, by each name of the type, and in a document.</summary>
public sealed class Errand
{
    public int Id { get; set; }
    public DateTime Due { get; set; }
    public DateTime Alias { get; set; }
    public DateTime Millis { get; set; }
    public DateTimeOffset Offset { get; set; }
    public DateTime Closed { get; set; }
    public DateTime Short { get; set; }
    public DateTime Coarse { get; set; }
    public DateTime Day { get; set; }
    public DateOnly Only { get; set; }
    public DateTime? Moved { get; set; }
    public DateTime? Later { get; set; }
    public DateTime? MovedShort { get; set; }
    public DateTime? MovedCoarse { get; set; }
    public DateTime? MovedDay { get; set; }
    public ErrandDoc Doc { get; set; } = new();
}

/// <summary>
/// Two columns of which one is a <c>timestamp with time zone</c> and one a <c>timestamp without time zone</c> or a <c>date</c>
/// (#731, #742, decided by the maintainer on 2026-12-27). PostgreSQL reads the second in the time zone of the session, so a
/// guard kept another row for another client. EF Core has no query that compares the first two, and has one for a
/// <c>date</c>, which answers as the guard does. Refused when the model is built, by the store types, which no C# type
/// says: each is a <c>DateTime</c>.
/// </summary>
[TestClass]
public sealed class ComparedMomentsTests
{
    private const string Reason = "in the time zone of the session there: the declaration would hold for other rows in another session";

    private static readonly HashSet<string> WithATimeZone = [nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Millis), nameof(Errand.Later)];

    private static readonly HashSet<string> Dates = [nameof(Errand.Day), nameof(Errand.MovedDay)];

    /// <summary>Whether a column with a time zone stands among the columns beside one without.</summary>
    private static bool MixesTimeZones(params string[] columns) => columns.Any(WithATimeZone.Contains) && !columns.All(WithATimeZone.Contains);

    private static void Tables(ModelBuilder modelBuilder) => modelBuilder.Entity<Errand>(errands =>
    {
        errands.ToTable("errands").Property(x => x.Id).ValueGeneratedNever();
        errands.Property(x => x.Alias).HasColumnType("timestamptz");
        errands.Property(x => x.Millis).HasColumnType("timestamp(3) with time zone");
        errands.Property(x => x.Closed).HasColumnType("timestamp without time zone");
        errands.Property(x => x.Short).HasColumnType("timestamp");
        errands.Property(x => x.Coarse).HasColumnType("timestamp(0) without time zone");
        errands.Property(x => x.Day).HasColumnType("date");
        errands.Property(x => x.Moved).HasColumnType("timestamp without time zone");
        errands.Property(x => x.MovedShort).HasColumnType("timestamp");
        errands.Property(x => x.MovedCoarse).HasColumnType("timestamp(0)");
        errands.Property(x => x.MovedDay).HasColumnType("date");
        errands.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Local).HasColumnType("timestamp without time zone"); });
    });

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static Action<ModelBuilder> With(Func<PgSchema<Errand>, IPgDeclaration<Errand>> declare) => m =>
    {
        Tables(m);
        m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        m.Entity<Errand>().DeclarePostgres(pg => [declare(pg)]);
    };

    private static Action<ModelBuilder> Guard(Expression<Func<Errand, bool>> when) => With(pg => pg.DeleteGuard("rc", when: when));

    private static string? RefusalOf(Action<ModelBuilder> model)
    {
        using var context = Leaving.Context(Npgsql, model);
        try
        {
            _ = context.Model;
            return null;
        }
        catch (NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    /// <summary>
    /// Every two columns, compared: refused exactly where one has a time zone and the other has none, by whatever
    /// name of the type and whatever its precision. That is wherever EF Core has no query, and beside a <c>date</c>,
    /// where it has one.
    /// </summary>
    [TestMethod]
    public void Two_columns_are_refused_exactly_where_one_has_a_time_zone()
    {
        string[] names = [nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Millis), nameof(Errand.Later), nameof(Errand.Closed), nameof(Errand.Short), nameof(Errand.Coarse), nameof(Errand.Moved), nameof(Errand.Day)];
        var x = Expression.Parameter(typeof(Errand), "x");
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var refusals = 0;
        foreach (var left in names)
        foreach (var right in names)
        foreach (var kind in new[] { ExpressionType.Equal, ExpressionType.NotEqual, ExpressionType.GreaterThan, ExpressionType.LessThanOrEqual })
        {
            var (one, other) = (Expression.Convert(Expression.Property(x, left), typeof(DateTime?)), Expression.Convert(Expression.Property(x, right), typeof(DateTime?)));
            var lambda = Expression.Lambda<Func<Errand, bool>>(Expression.MakeBinary(kind, one, other), x);
            var refused = RefusalOf(Guard(lambda));
            var hasNoQuery = false;
            try
            {
                _ = bare.Set<Errand>().Where(lambda).ToQueryString();
            }
            catch (NotSupportedException)
            {
                hasNoQuery = true;
            }

            if (refused is not null) refusals++;
            var expected = MixesTimeZones(left, right);
            if (expected != (refused?.Contains(Reason, StringComparison.Ordinal) ?? false) || hasNoQuery != (expected && !Dates.Contains(left) && !Dates.Contains(right))) wrong.Add($"{lambda}: {(hasNoQuery ? "no query" : "a query")}, and {refused ?? "taken"}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.AreEqual(4 * 2 * 4 * 5, refusals);
    }

    /// <summary>
    /// The same in every place two of them stand: under a negation and beside another condition, in a <c>??</c> of a
    /// condition and of a key, a <c>??</c> beside a column, a <c>DateTimeOffset</c> under <c>object</c>, and members of a document.
    /// The message names both, and says the zone in the SQL it proposes.
    /// </summary>
    [TestMethod]
    public void The_two_are_refused_wherever_they_stand_beside_each_other()
    {
        (Action<ModelBuilder> Model, string Without, string With)[] rows =
        [
            (Guard(x => !(x.Due > x.Closed)), "{Closed}", "{Due}"), (Guard(x => x.Id > 1 || x.Closed != x.Due), "{Closed}", "{Due}"),
            (Guard(x => (x.Moved ?? x.Due) == x.Due), "{Moved}", "{Due}"), (Guard(x => (x.Moved ?? x.Later ?? x.Closed) == x.Closed), "{Moved}", "{Later}"),
            (Guard(x => (x.Moved ?? x.Closed) == x.Due), "coalesce({Moved}, {Closed})", "{Due}"), (Guard(x => (object)x.Offset == (object)x.Closed), "{Closed}", "{Offset}"),
            // Behind another ??, by its first column.
            (Guard(x => ((object)(x.MovedShort ?? x.Closed) ?? x.Due) == (object)x.Due), "{MovedShort}", "{Due}"),
            // Under a nullable's Value, and behind another ?? there (#754).
            (Guard(x => (x.Moved ?? x.MovedShort)!.Value > x.Due), "{Moved}", "{Due}"), (Guard(x => (x.Later ?? (x.MovedShort ?? x.Moved)!.Value) == x.Due), "{MovedShort}", "{Later}"),
            (Guard(x => x.Doc.Zoned > x.Closed), "{Closed}", "{Doc.Zoned}"), (Guard(x => x.Doc.Local < x.Due), "{Doc.Local}", "{Due}"), (Guard(x => x.Doc.Local < x.Doc.Zoned), "{Doc.Local}", "{Doc.Zoned}"),
            (With(pg => pg.BTree(x => x.Moved ?? x.Due, name: "ix")), "{Moved}", "{Due}"), (With(pg => pg.BTree(x => x.Id, where: x => x.Due > x.Closed, name: "ix")), "{Closed}", "{Due}"),
        ];
        foreach (var (model, without, with) in rows)
        {
            var refused = RefusalOf(model);
            Assert.IsNotNull(refused, $"{with} beside {without} is taken.");
            StringAssert.Contains(refused, $"{with} is a timestamp with time zone and {without} a timestamp without time zone, which PostgreSQL reads {Reason}");
            StringAssert.Contains(refused, $"{without} AT TIME ZONE 'UTC'");
            StringAssert.Contains(refused, "' on Errand puts two columns beside each other");
            StringAssert.Contains(refused, "and EF Core has no query that compares the two unless Npgsql's legacy switch for timestamps is set.");
        }
    }

    /// <summary>
    /// A <c>??</c> of every two columns, by itself and beside every column on either side: refused exactly where a
    /// column with a time zone is among the three beside one without, and so under a nullable's <c>Value</c>, which hid the two (#754). One over two names of one type, or over two types, has no store type of its own and
    /// was passed over. It is asked about as its first column, which it is to EF Core's query too: wherever that has none the
    /// lambda is refused, and where one is refused that has a query, a <c>date</c> is among them.
    /// </summary>
    [TestMethod]
    public void A_coalesce_of_two_columns_is_refused_exactly_where_one_of_the_three_has_a_time_zone()
    {
        string[] first = [nameof(Errand.Moved), nameof(Errand.MovedShort), nameof(Errand.MovedCoarse), nameof(Errand.MovedDay), nameof(Errand.Later)];
        string[] names = [.. first, nameof(Errand.Due), nameof(Errand.Alias), nameof(Errand.Closed), nameof(Errand.Short), nameof(Errand.Day)];
        var x = Expression.Parameter(typeof(Errand), "x");
        using var bare = Leaving.Context(Npgsql, Tables);
        List<string> wrong = [];
        var refusals = 0;
        foreach (var one in first)
        foreach (var other in names.Where(name => name != one))
        foreach (var beside in names)
        foreach (var isLeft in new[] { true, false })
        foreach (var isUnderValue in first.Contains(other) ? new[] { false, true } : [false])
        {
            Expression chain = Expression.Coalesce(Expression.Property(x, one), Column(other));
            if (isUnderValue) chain = Expression.Convert(Expression.Property(chain, nameof(Nullable<>.Value)), typeof(DateTime?));
            var lambda = Expression.Lambda<Func<Errand, bool>>(isLeft ? Expression.GreaterThan(chain, Column(beside)) : Expression.Equal(Column(beside), chain), x);
            var refused = RefusalOf(Guard(lambda))?.Contains(Reason, StringComparison.Ordinal) ?? false;
            var hasNoQuery = false;
            try
            {
                _ = bare.Set<Errand>().Where(lambda).ToQueryString();
            }
            catch (NotSupportedException)
            {
                hasNoQuery = true;
            }

            if (refused) refusals++;
            var expected = MixesTimeZones(one, other, beside);
            if (expected != refused || hasNoQuery && !expected || expected && !hasNoQuery && !new[] { one, other, beside }.Any(Dates.Contains)) wrong.Add($"{lambda}: {(hasNoQuery ? "no query" : "a query")}, and {(refused ? "refused" : "taken")}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} wrong, {refusals} refused:\n" + string.Join("\n", wrong.Take(40)));
        Assert.AreEqual(784, refusals);

        Expression Column(string name) => Expression.Property(x, name) is var column && column.Type == typeof(DateTime?) ? column : Expression.Convert(column, typeof(DateTime?));
    }

    /// <summary>What stays taken: two of one type, a value, a null test, a date, and SQL written by hand on one side, which nobody judges.</summary>
    [TestMethod]
    public void Two_of_one_type_a_value_and_SQL_by_hand_are_taken()
    {
        var utc = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 1, 2);
        Expression<Func<Errand, bool>>[] taken =
        [
            x => x.Due > x.Alias, x => x.Closed > x.Short, x => (x.Moved ?? x.Closed) == x.Short, x => (x.Later ?? x.Due) == x.Millis, x => (object)x.Offset == (object)x.Due, x => x.Due > utc && x.Closed > local,
            x => x.Moved == null, x => x.Day > x.Closed, x => (x.MovedDay ?? x.Closed) > x.Short, x => x.Day == local, x => x.Doc.Zoned > x.Due, x => x.Due > Sql.Raw<DateTime>("{Closed} AT TIME ZONE 'UTC'"), x => x.Moved.HasValue == x.Later.HasValue,
        ];
        foreach (var lambda in taken) Assert.IsNull(RefusalOf(Guard(lambda)), lambda.ToString());
    }

    /// <summary>
    /// A <c>date</c> beside a <c>timestamp with time zone</c> (#742) in the same places. The message says what PostgreSQL makes of
    /// the date, does not say that EF Core has no query, and casts the date before it names the zone: by itself
    /// <c>AT TIME ZONE</c> makes a <c>timestamp with time zone</c> of it, by the session's.
    /// </summary>
    [TestMethod]
    public void A_date_beside_a_timestamp_with_time_zone_is_refused_wherever_the_two_stand()
    {
        (Action<ModelBuilder> Model, string Date, string With)[] rows =
        [
            (Guard(x => x.Day > x.Due), "{Day}", "{Due}"), (Guard(x => x.Due != x.Day), "{Day}", "{Due}"), (Guard(x => (x.MovedDay ?? x.Due) == x.Due), "{MovedDay}", "{Due}"), (Guard(x => (x.Later ?? x.Day) == x.Due), "{Day}", "{Later}"),
            (Guard(x => (x.MovedDay ?? x.Day) == x.Due), "coalesce({MovedDay}, {Day})", "{Due}"), (Guard(x => (x.MovedDay ?? x.Closed) > x.Due), "{MovedDay}", "{Due}"), (Guard(x => (object)x.Offset == (object)x.Day), "{Day}", "{Offset}"),
            // A DateOnly, which C# compares with neither: the store types are the two.
            (Guard(x => (object)x.Only == (object)x.Due), "{Only}", "{Due}"),
            (Guard(x => x.Doc.Zoned > x.Day), "{Day}", "{Doc.Zoned}"), (With(pg => pg.BTree(x => x.MovedDay ?? x.Due, name: "ix")), "{MovedDay}", "{Due}"),
        ];
        foreach (var (model, date, with) in rows)
        {
            var refused = RefusalOf(model);
            Assert.IsNotNull(refused, $"{with} beside {date} is taken.");
            StringAssert.Contains(refused, $"{with} is a timestamp with time zone and {date} a date, which PostgreSQL reads as the midnight {Reason}");
            StringAssert.Contains(refused, $"{date}::timestamp AT TIME ZONE 'UTC'");
            Assert.DoesNotContain("no query", refused);
        }
    }

    private static Predicate Stored(string sql) => new(SqlTemplate.FromPlaceholders(sql));

    /// <summary>
    /// What an earlier version took and stored is text in a snapshot, and is read as it is: the object is
    /// taken out, created by the way back, and the snapshot is no other than itself. The model that follows the
    /// message is a migration. So for the other two lambdas that are refused with this one, a value object's own
    /// <c>==</c> beside a text (#649) and a text beside a <c>byte[]</c> (#636), whose texts are of the same kind.
    /// </summary>
    [TestMethod]
    [DataRow("{Due} > {Closed}", "WHEN (OLD.\"Due\" > OLD.\"Closed\")")]
    [DataRow("coalesce({Moved}, {Due}) = {Due}", "WHEN (coalesce(OLD.\"Moved\", OLD.\"Due\") = OLD.\"Due\")")]
    [DataRow("{Day} > {Due}", "WHEN (OLD.\"Day\" > OLD.\"Due\")")]
    [DataRow("{Name} = 'a'", "WHEN (OLD.\"Name\" = 'a')")]
    [DataRow("{Bytes} = 'A'", "WHEN (OLD.\"Bytes\" = 'A')")]
    public void A_snapshot_that_holds_the_text_is_read_both_ways(string stored, string written)
    {
        void Bare(ModelBuilder m)
        {
            Tables(m);
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<Errand>().Property<string>("Name");
            m.Entity<Errand>().Property<byte[]>("Bytes");
        }

        var snapshot = Leaving.Written(Npgsql, m => { Bare(m); m.Entity<Errand>().DeclarePostgresUnchecked([new PgRowConstraint.DeleteGuard("rc") { When = Stored(stored) }]); });

        using (var without = Leaving.Context(Npgsql, Bare))
        {
            var answers = Leaving.Ask(without, snapshot);
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
            StringAssert.StartsWith(answers[0].Operations.OfType<SqlOperation>().Single().Sql, "DROP TRIGGER rc");
            StringAssert.Contains(answers[1].Operations.OfType<SqlOperation>().Single().Sql, written);
        }

        using var followed = Leaving.Context(Npgsql, m => { Bare(m); m.Entity<Errand>().DeclarePostgres(pg => [pg.DeleteGuard("rc", when: x => Sql.Raw<bool>("{Due} > {Closed} AT TIME ZONE 'UTC'"))]); });
        foreach (var answer in Leaving.Ask(followed, snapshot)) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
    }

    // ── On a server ──

    private static readonly string[] Zones = ["UTC", "America/New_York", "Asia/Tokyo"];

    /// <summary>
    /// The premise, by the text that was stored: the row whose <c>Due</c> is after its <c>Closed</c> is kept by the guard for
    /// one session and let go for another. By the SQL the message proposes it is the row C# says in each.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_guard_over_the_two_answers_by_the_sessions_time_zone_and_the_way_out_does_not()
    {
        string[] Kept(string condition) => [.. ComparedMomentsTests.Kept(condition, [Row(1, 11, 11), Row(2, 13, null), Row(3, 14, 12)])];
        CollectionAssert.AreEqual(new[] { "1", "", "1,2,3" }, Kept("{Due} > {Closed}"));
        CollectionAssert.AreEqual(new[] { "1", "1", "1" }, Kept("{Due} > {Closed} AT TIME ZONE 'UTC'"));
        CollectionAssert.AreEqual(new[] { "2,3", "2", "2" }, Kept("coalesce({Moved}, {Due}) = {Due}"));
        CollectionAssert.AreEqual(new[] { "2,3", "2,3", "2,3" }, Kept("coalesce({Moved} AT TIME ZONE 'UTC', {Due}) = {Due}"));
    }

    /// <summary>
    /// The same of a <c>date</c>, by the rows of #742: <c>Due</c> is 10 and 3 hours before the midnight in UTC, at it, and 3
    /// and 10 hours after, and the third row alone was moved. In UTC each is what C# says. EF Core's query over the
    /// rows, in the same session, has the ones the guard keeps.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void A_guard_over_a_date_answers_by_the_sessions_time_zone_and_the_way_out_does_not()
    {
        string[] Of(string condition, Expression<Func<Errand, bool>>? asked = null) => [.. Kept(condition, [Due(1, -10), Due(2, -3), Due(3, 0, moved: true), Due(4, 3), Due(5, 10)], asked)];

        CollectionAssert.AreEqual(new[] { "1,2", "1,2,3,4", "1" }, Of("{Day} > {Due}", x => x.Day > x.Due));
        CollectionAssert.AreEqual(new[] { "3", "", "" }, Of("{Day} = {Due}", x => x.Day == x.Due));
        CollectionAssert.AreEqual(new[] { "1,2,3,4,5", "1,2,4,5", "1,2,4,5" }, Of("coalesce({MovedDay}, {Due}) = {Due}", x => (x.MovedDay ?? x.Due) == x.Due));

        CollectionAssert.AreEqual(new[] { "1,2", "1,2", "1,2" }, Of("{Day}::timestamp AT TIME ZONE 'UTC' > {Due}"));
        CollectionAssert.AreEqual(new[] { "3", "3", "3" }, Of("{Day}::timestamp AT TIME ZONE 'UTC' = {Due}"));
        CollectionAssert.AreEqual(new[] { "1,2,3,4,5", "1,2,3,4,5", "1,2,3,4,5" }, Of("coalesce({MovedDay}::timestamp AT TIME ZONE 'UTC', {Due}) = {Due}"));

        // Without the cast the zone is named and the session's decides all the same.
        CollectionAssert.AreNotEqual(new[] { "1,2", "1,2", "1,2" }, Of("{Day} AT TIME ZONE 'UTC' > {Due}"));

        static Errand Due(int id, int hours, bool moved = false)
        {
            var row = Row(id, 12, null);
            row.Due = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc).AddHours(hours);
            row.Day = new DateTime(2026, 1, 2);
            row.MovedDay = moved ? row.Day : null;
            return row;
        }
    }

    // The rows a guard with the condition refuses to delete, in each time zone, which EF Core's query finds where one is given.
    private static List<string> Kept(string condition, Errand[] rows, Expression<Func<Errand, bool>>? asked = null)
    {
        using var database = new LiveDatabase();
        using (var context = Leaving.Context(
                   options => options.UseNpgsql(database.ConnectionString, o => o.UseSchemaKit()),
                   m => { Tables(m); m.DeclarePostgres(pg => [pg.RowConstraintFunction()]); m.Entity<Errand>().DeclarePostgresUnchecked([new PgRowConstraint.DeleteGuard("rc") { When = Stored(condition) }]); }))
        {
            context.Database.EnsureCreated();
            context.AddRange(rows.AsEnumerable<object>());
            context.SaveChanges();
        }

        using var connection = database.Open();
        return [.. Zones.Select(zone =>
        {
            connection.Execute($"SET TIME ZONE '{zone}'");
            var kept = string.Join(",", rows.Select(row => row.Id).Where(id =>
            {
                try
                {
                    connection.Execute($"BEGIN; DELETE FROM errands WHERE \"Id\" = {id}; ROLLBACK");
                    return false;
                }
                catch (PostgresException refused) when (refused.SqlState is "23514")
                {
                    connection.Execute("ROLLBACK");
                    return true;
                }
            }));
            if (asked is not null)
            {
                using var bare = Leaving.Context(options => options.UseNpgsql(connection), Tables);
                Assert.AreEqual(kept, string.Join(",", bare.Set<Errand>().Where(asked).Select(x => x.Id).Order().ToList()), $"{asked} in {zone}");
            }

            return kept;
        })];
    }

    private static Errand Row(int id, int closed, int? moved)
    {
        var utc = new DateTime(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
        return new Errand
        {
            Id = id, Due = utc, Alias = utc, Millis = utc, Offset = utc, Later = utc, Day = utc.Date, Closed = At(closed), Short = At(closed), Coarse = At(closed), Moved = moved is { } hour ? At(hour) : null,
            Doc = new() { Zoned = utc, Local = At(closed) },
        };
    }

    private static DateTime At(int hour) => new(2026, 1, 2, hour, 0, 0, DateTimeKind.Unspecified);
}
