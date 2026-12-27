using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Due(DateTime Value);

/// <summary>A column of each type that cuts a value, and two that round one and compare it whole.</summary>
public sealed class Mooring
{
    public int Id { get; set; }
    public DateTime Day { get; set; }
    public DateTime? Maybe { get; set; }
    public Due Due { get; set; }
    public DateTime At { get; set; }
    public DateTime Whole { get; set; }
    public DateTime Seen { get; set; }
    public DateTimeOffset Zoned { get; set; }
    public DateTimeOffset Hour { get; set; }
    public TimeOnly Clock { get; set; }
    public TimeSpan Closes { get; set; }
    public TimeSpan Lasts { get; set; }
    public decimal Price { get; set; }
    public decimal? Deposit { get; set; }
    public decimal? Refund { get; set; }
    public string Label { get; set; } = "";
    public DateTime[] Days { get; set; } = [];
    public NpgsqlRange<DateTime> Stay { get; set; }
    public NpgsqlRange<DateTime> Span { get; set; }
    public NpgsqlRange<DateTime>[] Spans { get; set; } = [];
    public decimal Rate { get; set; }
    public string Short { get; set; } = "";
    public NpgsqlCircle Zone { get; set; }
    public NpgsqlCircle Reserve { get; set; }
    public NpgsqlCircle[] Zones { get; set; } = [];
    public NpgsqlBox Area { get; set; }
    public NpgsqlPath Route { get; set; } = new(new NpgsqlPoint(0, 0));
}

/// <summary>
/// A value a column cuts (#696), and a shape PostgreSQL's <c>=</c> compares by its size (#700). The condition was true of
/// the rows that hold what is left of the value, and the lambda of none. <c>ValueGridTests</c> has every type with every
/// value; here are the words, what stays taken, and that each value a message names is the one the column holds.
/// </summary>
[TestClass]
public sealed class CutValueTests
{
    private static readonly DateTime Noon = new(2026, 1, 2, 12, 0, 0);
    private static readonly DateTime Tick = Noon.AddTicks(1);

    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Mooring>(moorings =>
            {
                moorings.ToTable("moorings").Property(x => x.Id).ValueGeneratedNever();
                foreach (var (property, type) in new[]
                         {
                             ("Day", "date"), ("Maybe", "date"), ("At", "timestamp"), ("Whole", "timestamp(0)"), ("Seen", "timestamptz"), ("Zoned", "timestamptz"), ("Hour", "timetz"),
                             ("Clock", "time"), ("Closes", "time"), ("Lasts", "interval"), ("Price", "money"), ("Deposit", "money"), ("Refund", "money"), ("Label", "name"), ("Days", "date[]"), ("Stay", "daterange"), ("Span", "tsrange"),
                             ("Spans", "tsmultirange"), ("Rate", "numeric(10,2)"), ("Short", "varchar(5)"),
                         })
                    moorings.Property(property).HasColumnType(type);
                moorings.Property(x => x.Due).HasConversion(v => v.Value, v => new Due(v)).HasColumnType("date");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Create(Expression<Func<Mooring, bool>> condition, string kind)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Mooring>().DeclarePostgres(pg => [kind switch
        {
            "INDEX" => pg.BTree(x => x.Id, where: condition, name: "probe"),
            "TABLE" => pg.Exclusion(pg.Overlaps(x => x.Span), where: condition, name: "probe"),
            _       => pg.DeleteGuard("probe", when: condition),
        }]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql()
            .Single(sql => sql.StartsWith(kind is "TABLE" ? "ALTER TABLE" : "CREATE " + kind, StringComparison.Ordinal));
    }

    private static string Where(Expression<Func<Mooring, bool>> condition) => Create(condition, "INDEX")["CREATE INDEX probe ON moorings (\"Id\") WHERE ".Length..^1];

    private static string Refused(Expression<Func<Mooring, bool>> condition, string kind = "INDEX")
        => Assert.ThrowsExactly<NotSupportedException>(() => Create(condition, kind), condition.Body.ToString()).Message;

    private static string Said(string path, string reason) => $"A value compared with '{path}' on Mooring cannot be written as that column stores it: {reason}";

    [TestMethod]
    public void The_message_has_the_value_the_column_holds_and_the_operator_that_keeps_the_rows()
    {
        const string day = "a column of the type 'date' does not hold 2026-01-02T12:00:00: 2026-01-02T00:00:00 is left of it there. Write 2026-01-02T00:00:00 instead, which is below 2026-01-02T12:00:00: with <= in place of <, and with > in place of >=.";
        foreach (var kind in new[] { "INDEX", "TABLE", "TRIGGER" })
            Assert.AreEqual(Said("Day", day), Refused(x => x.Day == Noon, kind));
        Assert.AreEqual(Said("Day", day), Refused(x => x.Day != Noon));
        Assert.AreEqual(Said("Day", day), Refused(x => x.Day < Noon));
        Assert.AreEqual(Said("Day", day), Refused(x => Noon < x.Day));
        Assert.AreEqual(Said("Maybe", day), Refused(x => x.Maybe > Noon));
        Assert.AreEqual(Said("Due", day), Refused(x => x.Due == new Due(Noon)));
        Assert.AreEqual(Said("Due.Value", day), Refused(x => x.Due.Value >= Noon));

        // A tenth of a microsecond, in every type of a moment and in the bound of a range.
        var utc = DateTime.SpecifyKind(Tick, DateTimeKind.Utc);
        static string Fraction(string type, string zone = "")
            => $"a column of the type '{type}' does not hold 2026-01-02T12:00:00.0000001{zone}: 2026-01-02T12:00:00{zone} is left of it there. Write 2026-01-02T12:00:00{zone} instead";
        StringAssert.StartsWith(Refused(x => x.At == Tick), Said("At", Fraction("timestamp")));
        StringAssert.StartsWith(Refused(x => x.Seen == utc), Said("Seen", Fraction("timestamptz")));
        StringAssert.StartsWith(Refused(x => x.Zoned == new DateTimeOffset(utc)), Said("Zoned", Fraction("timestamptz", "+00:00")));
        StringAssert.StartsWith(Refused(x => x.Span == new NpgsqlRange<DateTime>(Tick, Tick.AddDays(1))), Said("Span", Fraction("tsrange")));
        StringAssert.StartsWith(Refused(x => x.Spans == new[] { new NpgsqlRange<DateTime>(Noon, Tick) }), Said("Spans", Fraction("tsmultirange")));

        // Npgsql cuts toward 2000, so what is left of a moment before it is above it.
        var before = new DateTime(1999, 12, 31, 12, 0, 0).AddTicks(1234567);
        const string cut = "does not hold 1999-12-31T12:00:00.1234567: 1999-12-31T12:00:00.123457 is left of it there. Write 1999-12-31T12:00:00.123457 instead";
        Assert.AreEqual(Said("At", $"a column of the type 'timestamp' {cut}, which is above 1999-12-31T12:00:00.1234567: with >= in place of >, and with < in place of <=."), Refused(x => x.At >= before));
        Assert.AreEqual(Said("Span", $"a column of the type 'tsrange' {cut}."), Refused(x => x.Span == new NpgsqlRange<DateTime>(before, Noon)));
        // The zone does not decide it, but the moment does: this one is of 1999 where 2000 has begun in the zone.
        StringAssert.Contains(Refused(x => x.Zoned == new DateTimeOffset(new DateTime(2000, 1, 1, 0, 30, 0).AddTicks(1), TimeSpan.FromHours(2))), ": 2000-01-01T00:30:00.000001+02:00 is left of it there.");
        StringAssert.Contains(Refused(x => x.Hour == new DateTimeOffset(new DateTime(1, 1, 2, 12, 0, 0).AddTicks(1), TimeSpan.Zero)), ": 0001-01-02T12:00:00+00:00 is left of it there.");

        // A column whose precision keeps less than a microsecond is compared with every one its literal has.
        const string literal = "and its literal has no more than microseconds: ";
        Assert.AreEqual(
            Said("Whole", $"a column of the type 'timestamp(0) without time zone' does not hold 2026-01-02T12:00:00.1234567, {literal}2026-01-02T12:00:00.123456 is left of it in the literal. Write 2026-01-02T12:00:00.123456 instead, which is below 2026-01-02T12:00:00.1234567: with <= in place of <, and with > in place of >=."),
            Refused(x => x.Whole < Noon.AddTicks(1234567)));
        StringAssert.Contains(Refused(x => x.Whole == before), $"{literal}1999-12-31T12:00:00.123456 is left of it in the literal.");
        StringAssert.Contains(RefusedBeside(new TimeOnly(1234567), "time(0) without time zone"), $"{literal}00:00:00.123456 is left of it in the literal.");
        StringAssert.Contains(RefusedBeside(new TimeSpan(1234567), "interval(5)"), $"{literal}00:00:00.1234560 is left of it in the literal.");
        StringAssert.Contains(RefusedBeside(new TimeSpan(1234567), "interval(6)"), ": 00:00:00.1234560 is left of it there.");

        // What is left of a value below zero is above it.
        Assert.AreEqual(
            Said("Lasts", "a column of the type 'interval' does not hold -00:00:01.0000001: -00:00:01 is left of it there. Write -00:00:01 instead, which is above -00:00:01.0000001: with >= in place of >, and with < in place of <=."),
            Refused(x => x.Lasts == new TimeSpan(-TimeSpan.TicksPerSecond - 1)));
        Assert.AreEqual(
            Said("Price", "a column of the type 'money' does not hold 1.235: 1.24 is left of it there. Write 1.24 instead, which is above 1.235: with >= in place of >, and with < in place of <=."),
            Refused(x => x.Price > 1.235m));

        // A bound, an element and a name are in no order of their own.
        Assert.AreEqual(Said("Days", "a column of the type 'date[]' does not hold 2026-01-02T12:00:00: 2026-01-02T00:00:00 is left of it there. Write 2026-01-02T00:00:00 instead."),
            Refused(x => x.Days == new[] { Noon.Date, Noon }));
        Assert.AreEqual(Said("Stay", "a column of the type 'daterange' does not hold 2026-01-02T12:00:00: 2026-01-02T00:00:00 is left of it there. Write 2026-01-02T00:00:00 instead."),
            Refused(x => x.Stay == new NpgsqlRange<DateTime>(Noon.Date.AddDays(-1), Noon)));
        var name = new string('x', 62) + "ł";
        Assert.AreEqual(Said("Label", $"a column of the type 'name' does not hold '{name}': '{name[..62]}' is left of it there. Write '{name[..62]}' instead."), Refused(x => x.Label == name));

        Assert.AreEqual(Said("Price", "a column of the type 'money' holds an amount from -92233720368547758.08 to 92233720368547758.07, and 92233720368547758.08 is none. Compare it with an amount between the two."),
            Refused(x => x.Price == 92233720368547758.08m));

        // Beside a ?? of two columns, by itself and under a nullable's Value, which hid the two (#754). Beside one the translator has no literal of a moment.
        foreach (var hidden in new Expression<Func<Mooring, bool>>[] { x => (x.Deposit ?? x.Refund) == 0.005m, x => (x.Deposit ?? x.Refund)!.Value == 0.005m, x => 0.005m != (x.Deposit ?? x.Refund)!.Value })
            StringAssert.StartsWith(Refused(hidden), Said("Deposit", "a column of the type 'money' does not hold 0.005: 0.01 is left of it there."), hidden.ToString());
        StringAssert.StartsWith(Refused(x => (x.Deposit ?? x.Refund)!.Value == 92233720368547758.08m), Said("Deposit", "a column of the type 'money' holds an amount from "));
        Assert.AreEqual("coalesce(\"Deposit\", \"Refund\") = 5.5::money", Where(x => (x.Deposit ?? x.Refund)!.Value == 5.5m));
        Assert.AreEqual(Said("Hour", "a column of the type 'timetz' holds a time and no day, and is read as a time of 0001-01-02, so no row holds 2026-01-02T12:00:00+02:00. Write 0001-01-02T12:00:00+02:00 instead."),
            Refused(x => x.Hour == new DateTimeOffset(Noon, TimeSpan.FromHours(2))));
    }

    // The spelling by itself, for a type no property of the model here has.
    private static string RefusedBeside(object value, string storeType, string literal = "a literal")
        => Assert.ThrowsExactly<NotSupportedException>(() => PgSchema.Spelling.ColumnLiteral(value, storeType, literal), $"{value} beside {storeType}").Message;

    /// <summary>Each bound of a range and each range of a multirange is cut like a value of its own, whichever type it is of.</summary>
    [TestMethod]
    public void Each_bound_of_every_range_is_judged()
    {
        var (time, span, zoned) = (new TimeOnly(12, 0), TimeSpan.FromHours(12), new DateTimeOffset(Noon, TimeSpan.Zero));
        foreach (var (whole, cut, storeType, left) in new (object, object[], string, string)[]
                 {
                     (new[] { new NpgsqlRange<DateTime>(Noon.Date, Noon.Date.AddDays(1)) }, [new[] { new NpgsqlRange<DateTime>(Noon, Noon.Date.AddDays(1)) }, new[] { new NpgsqlRange<DateTime>(Noon.Date.AddDays(-1), Noon) }], "datemultirange", "2026-01-02T00:00:00"),
                     (new NpgsqlRange<DateTimeOffset>(zoned, zoned.AddDays(1)), [new NpgsqlRange<DateTimeOffset>(zoned.AddTicks(1), zoned.AddDays(1)), new NpgsqlRange<DateTimeOffset>(zoned.AddDays(-1), zoned.AddTicks(1))], "tstzrange", "2026-01-02T12:00:00+00:00"),
                     (new NpgsqlRange<TimeSpan>(span, span * 2), [new NpgsqlRange<TimeSpan>(span + new TimeSpan(1), span * 2), new NpgsqlRange<TimeSpan>(TimeSpan.Zero, span + new TimeSpan(1))], "intervalrange", "12:00:00"),
                     (new NpgsqlRange<TimeOnly>(time, time.AddHours(1)), [new NpgsqlRange<TimeOnly>(time.Add(new TimeSpan(1)), time.AddHours(1)), new NpgsqlRange<TimeOnly>(TimeOnly.MinValue, time.Add(new TimeSpan(1)))], "timerange", "12:00:00"),
                 })
        {
            Assert.AreEqual("a literal", PgSchema.Spelling.ColumnLiteral(whole, storeType, "a literal"));
            foreach (var value in cut) StringAssert.EndsWith(RefusedBeside(value, storeType), $": {left} is left of it there. Write {left} instead.");
        }
    }

    /// <summary>Two columns compared with each other hold no value of the lambda's, and are compared as before (#700).</summary>
    [TestMethod]
    public void Two_shapes_compared_with_each_other_are_taken_as_before()
    {
        Assert.AreEqual("\"Zone\" = \"Reserve\"", Where(x => x.Zone == x.Reserve));
        Assert.AreEqual("\"Zone\" <> \"Reserve\"", Where(x => x.Zone != x.Reserve));
    }

    [TestMethod]
    public void A_shape_is_refused_with_the_operator_that_compares_it_where_there_is_one()
    {
        const string circle = "PostgreSQL's = compares the area of two circles and not the circles, so it holds for every one of the same size. Write ";
        Assert.AreEqual(Said("Zone", circle + "the operator that compares them by hand, with the property's path in the braces: Sql.Raw<bool>(\"{Property} ~= CIRCLE '<(0,0),1>'\")."), Refused(x => x.Zone == new NpgsqlCircle(0, 0, 1)));
        StringAssert.EndsWith(Refused(x => x.Area != new NpgsqlBox(1, 1, 0, 0)), "Sql.Raw<bool>(\"{Property} ~= BOX '((1,1),(0,0))'\").");
        Assert.AreEqual(Said("Zones", circle + "the condition by hand, with Sql.Raw<bool>(…)."), Refused(x => x.Zones == new[] { new NpgsqlCircle(0, 0, 1) }));

        var path = Refused(x => x.Route == new NpgsqlPath(new NpgsqlPoint(0, 0), new NpgsqlPoint(1, 1)));
        StringAssert.EndsWith(path, "no operator of PostgreSQL's compares the points. Write by hand what the condition asks of the path, with Sql.Raw<bool>(…).");
        Assert.DoesNotContain("~=", path, "A path has no such operator (42883).");
    }

    /// <summary>
    /// The price of the rule, which the maintainer took with it (#696): the last time of a day is no value of the
    /// column, whose last one is a microsecond before midnight. The last moment there is stays taken, being infinity there.
    /// </summary>
    [TestMethod]
    public void The_last_time_of_the_day_is_refused_and_the_last_moment_there_is_is_taken()
    {
        StringAssert.Contains(Refused(x => x.Clock <= TimeOnly.MaxValue), "does not hold 23:59:59.9999999: 23:59:59.999999 is left of it there.");

        var last = DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        Assert.AreEqual("\"Day\" < DATE 'infinity'", Where(x => x.Day < DateTime.MaxValue));
        Assert.AreEqual("\"At\" = TIMESTAMP 'infinity'", Where(x => x.At == DateTime.MaxValue));
        Assert.AreEqual("\"Seen\" = TIMESTAMPTZ 'infinity'", Where(x => x.Seen == last));
        Assert.AreEqual("\"Zoned\" = TIMESTAMPTZ 'infinity'", Where(x => x.Zoned == DateTimeOffset.MaxValue));
        Assert.AreEqual("\"Day\" <> DATE '-infinity'", Where(x => x.Day != DateTime.MinValue));
        StringAssert.Contains(Where(x => x.Span == new NpgsqlRange<DateTime>(Noon, DateTime.MaxValue)), "\"infinity\"");

        // With Npgsql's switch for infinity off the literal is a day, and the moment is cut like any other. The switch is the process's.
        StringAssert.Contains(RefusedBeside(DateTime.MaxValue, "date", "DATE '9999-12-31'"), "9999-12-31T00:00:00 is left of it there.");
        StringAssert.Contains(RefusedBeside(DateTimeOffset.MaxValue, "timestamptz", "TIMESTAMPTZ '9999-12-31T23:59:59.999999Z'"), "9999-12-31T23:59:59.999999+00:00 is left of it there.");
    }

    /// <summary>Where the literal is the whole value the condition is C#'s, whatever the column rounds: nothing is refused, and no text moves.</summary>
    [TestMethod]
    public void A_value_that_is_written_whole_is_taken()
    {
        Assert.AreEqual("\"Rate\" = 1.234567", Where(x => x.Rate == 1.234567m));
        Assert.AreEqual("\"Short\" = 'abcdefgh'", Where(x => x.Short == "abcdefgh"));
        Assert.AreEqual("\"Whole\" = TIMESTAMP '2026-01-02T12:00:00.5'", Where(x => x.Whole == Noon.AddMilliseconds(500)));
        Assert.AreEqual("\"Day\" = DATE '2026-01-02'", Where(x => x.Day == Noon.Date));
        Assert.AreEqual("\"At\" = TIMESTAMP '2026-01-02T12:00:00.000001'", Where(x => x.At == Noon.AddTicks(10)));
        Assert.AreEqual("\"Price\" = 1.23::money", Where(x => x.Price == 1.230m));
        Assert.AreEqual("\"Price\" = (-92233720368547758.08)::money", Where(x => x.Price == -92233720368547758.08m));
        Assert.AreEqual($"\"Label\" = '{new string('x', 63)}'", Where(x => x.Label == new string('x', 63)));
        Assert.AreEqual("\"Hour\" = TIMETZ '12:00:00+2'", Where(x => x.Hour == new DateTimeOffset(1, 1, 2, 12, 0, 0, TimeSpan.FromHours(2))));
        Assert.AreEqual("\"Stay\" = '(,)'::daterange", Where(x => x.Stay == new NpgsqlRange<DateTime>(default, false, true, default, false, true)));
        Assert.AreEqual("\"Span\" = 'empty'::tsrange", Where(x => x.Span == NpgsqlRange<DateTime>.Empty));
    }

    private static Action<ModelBuilder> Now(params DateTime[] days) => modelBuilder => modelBuilder.Entity<Mooring>()
        .DeclarePostgres(pg => [.. days.Select(day => pg.BTree(x => x.Id, where: x => x.Day == day, name: "ix_day"))]);

    /// <summary>
    /// A snapshot holds a text and no lambda, so one that was written for a cut value is read. The text of noon was that of
    /// the day, so the model the message leads to is no migration, and one without the index drops it and has its way back.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_the_text_of_a_cut_value_is_read_and_can_be_left()
    {
        // What 11.0.0-preview.7 stored for x.Day == noon: ValueGrid.txt had this text for each moment of the day.
        using var before = Context(Now(Noon.Date));
        var (snapshot, text) = (Snapshots.Written(before).Model, Where(x => x.Day == Noon.Date));
        Assert.AreEqual("\"Day\" = DATE '2026-01-02'", text);

        Assert.ThrowsExactly<NotSupportedException>(() => { using var still = Context(Now(Noon)); _ = Leaving.Own(still); });

        using var followed = Context(Now(Noon.Date));
        foreach (var answer in Leaving.Ask(followed, snapshot)) Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");

        using var without = Context(Now());
        var answers = Leaving.Ask(without, snapshot);
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, answer.Way);
        CollectionAssert.AreEqual(new[] { "DROP INDEX ix_day;" }, answers[0].Shape.ToList());
        CollectionAssert.AreEqual(new[] { $"CREATE INDEX ix_day ON moorings (\"Id\") WHERE {text};" }, answers[1].Shape.ToList());
    }

    /// <summary>
    /// What a message names is what the column holds of the value when EF Core saves it, and with the operator the message
    /// names the condition is true of the rows the lambda was, over rows at both sides of the value.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_value_a_message_names_is_the_one_the_column_holds_and_keeps_the_rows()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using var connection = database.Open();

        Hold(x => x.Day, Noon, day => day.Date, day => day.Date.AddDays(1));
        Hold(x => x.At, Tick, at => at.AddTicks(-1), at => at.AddTicks(9));
        Hold(x => x.At, Noon.AddTicks(1234567), at => at.AddTicks(-7), at => at.AddTicks(3));
        // Npgsql cuts toward 2000, and a moment before it is a later one in the column.
        Hold(x => x.At, new DateTime(1999, 12, 31, 12, 0, 0).AddTicks(1234567), at => at.AddTicks(3), at => at.AddTicks(-7));
        Hold(x => x.Seen, DateTime.SpecifyKind(new DateTime(1969, 7, 20).AddTicks(9), DateTimeKind.Utc), at => at.AddTicks(1), at => at.AddTicks(-9));
        Hold(x => x.Zoned, new DateTimeOffset(1999, 12, 31, 12, 0, 0, TimeSpan.Zero).AddTicks(1), at => at.AddTicks(9), at => at.AddTicks(-1));
        Hold(x => x.Clock, TimeOnly.MaxValue, time => new TimeOnly(time.Ticks - 9), time => new TimeOnly(time.Ticks - 19));
        Hold(x => x.Lasts, new TimeSpan(-TimeSpan.TicksPerSecond - 1), time => new TimeSpan(time.Ticks + 1), time => new TimeSpan(time.Ticks - 9));
        Hold(x => x.Lasts, TimeSpan.MaxValue, time => new TimeSpan(time.Ticks - 7), _ => TimeSpan.MinValue + new TimeSpan(8));
        Hold(x => x.Price, 1.235m, _ => 1.24m, _ => 1.23m);
        Hold(x => x.Price, 1.225m, _ => 1.23m, _ => 1.22m);
        Hold(x => x.Price, -1.235m, _ => -1.24m, _ => -1.23m);

        // A timestamp(0) rounds what is saved to it, and the message names what the literal has.
        Hold(x => x.Whole, Noon.AddTicks(1234567), _ => Noon, _ => Noon.AddSeconds(1), Noon.AddTicks(1234560));
        Hold(x => x.Whole, Noon.AddTicks(5000001), _ => Noon.AddSeconds(1), _ => Noon, Noon.AddTicks(5000000));

        var before = new DateTime(1999, 12, 31, 12, 0, 0).AddTicks(1234567);
        using (var saving = Context(connection: database.ConnectionString))
        {
            saving.Add(new Mooring { Id = 9, Seen = DateTime.UnixEpoch, Zoned = DateTimeOffset.UnixEpoch, Hour = new DateTimeOffset(1, 1, 2, 0, 0, 0, TimeSpan.Zero), Due = new Due(Noon.Date), Span = new NpgsqlRange<DateTime>(before, Noon) });
            saving.SaveChanges();
        }

        Assert.AreEqual("1999-12-31 12:00:00.123457", connection.Column("SELECT lower(\"Span\")::text FROM moorings WHERE \"Id\" = 9").Single(), "The bound the message names.");

        // A name is cut between two characters, and the text of a message is the one the server keeps.
        foreach (var name in new[] { new string('x', 64), new string('x', 62) + "łł", new string('x', 61) + "\U0001F600", string.Concat(Enumerable.Repeat("ł", 40)) })
        {
            var left = Regex.Match(Refused(x => x.Label == name), "Write '(?<left>[^']*)' instead").Groups["left"].Value;
            Assert.AreEqual(left, connection.Column($"SELECT '{name}'::name::text").Single());
        }

        void Hold<T>(Expression<Func<Mooring, T>> property, T value, Func<T, T> held, Func<T, T> beside, T? named = null) where T : struct, IComparable<T>
        {
            var set = (System.Reflection.PropertyInfo)((MemberExpression)property.Body).Member;
            connection.Execute("DELETE FROM moorings");
            List<Mooring> rows = [];
            foreach (var one in new[] { value, held(value), beside(value) })
            {
                var row = new Mooring { Id = rows.Count + 1, Seen = DateTime.UnixEpoch, Zoned = DateTimeOffset.UnixEpoch, Hour = new DateTimeOffset(1, 1, 2, 0, 0, 0, TimeSpan.Zero), Due = new Due(Noon.Date), Label = "" };
                set.SetValue(row, one);
                rows.Add(row);
            }

            using (var saving = Context(connection: database.ConnectionString))
            {
                saving.AddRange(rows);
                saving.SaveChanges();
            }

            using (var reading = Context(connection: database.ConnectionString)) rows = [.. reading.Set<Mooring>().AsNoTracking().OrderBy(x => x.Id)];
            var read = rows.ConvertAll(row => (T)set.GetValue(row)!);
            Assert.AreEqual(held(value), read[0], $"{set.Name} {value}: the column holds another value than the test says.");
            Assert.AreEqual(read[0], read[1]);
            Assert.AreNotEqual(read[0], read[2], "The premise: a row beside it.");

            var message = Refused(Compared(ExpressionType.LessThan, value));
            StringAssert.Contains(message, $": {CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal.ValueText.Of(named ?? read[0])} is left of it {(named is null ? "there" : "in the literal")}.");
            foreach (var (asked, node) in Advice.Of(message))
            {
                var wanted = rows.Where((_, at) => Advice.Holds(asked, read[at], value)).Select(row => row.Id.ToString());
                CollectionAssert.AreEqual(wanted.ToList(), connection.Column($"SELECT \"Id\"::text FROM moorings WHERE {Where(Compared(node, named ?? read[0]))} ORDER BY \"Id\"").ToList(), $"{set.Name} {asked} {value}");
            }

            Expression<Func<Mooring, bool>> Compared(ExpressionType node, T with)
                => Expression.Lambda<Func<Mooring, bool>>(Expression.MakeBinary(node, property.Body, Expression.Constant(with, typeof(T))), property.Parameters);
        }
    }
}
