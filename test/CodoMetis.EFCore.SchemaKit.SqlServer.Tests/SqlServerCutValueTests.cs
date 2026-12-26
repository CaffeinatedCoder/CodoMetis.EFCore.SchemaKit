using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

public readonly record struct Due(DateTime Value);

/// <summary>A column of each type that cuts a value.</summary>
public sealed class Mooring
{
    public int Id { get; set; }
    public DateTime Day { get; set; } = new(2026, 1, 1);
    public DateTime? Maybe { get; set; }
    public Due Due { get; set; } = new(new DateTime(2026, 1, 1));
    public DateTime Old { get; set; } = new(2026, 1, 1);
    public DateTime Small { get; set; } = new(2026, 1, 1);
    public DateTime Whole { get; set; }
    public DateTime Milli { get; set; }
    public DateTime Exact { get; set; }
    public DateTimeOffset Zoned { get; set; }
    public TimeOnly Clock { get; set; }
    public TimeOnly Second { get; set; }
    public TimeSpan Closes { get; set; }
    public TimeSpan Tenth { get; set; }
    public double Ratio { get; set; }
    public decimal Rate { get; set; }
    public decimal Price { get; set; }
    public string? Code { get; set; }
}

/// <summary>
/// A value a column cuts (#696), does not reach (#703, #711) or has no literal for (#704). The filter was true of the
/// rows that hold what is left of the value, or was rejected. <c>ValueGridTests</c> has every type with every value;
/// here are the words, what stays taken, and that each value a message names is the one the column holds.
/// </summary>
[TestClass]
public sealed class SqlServerCutValueTests
{
    private static readonly DateTime Noon = new(2026, 1, 2, 12, 0, 0);

    private static readonly (string Property, string Type)[] Columns =
    [
        ("Day", "date"), ("Maybe", "date"), ("Old", "datetime"), ("Small", "smalldatetime"), ("Whole", "datetime2(0)"), ("Milli", "datetime2(3)"), ("Zoned", "datetimeoffset(1)"),
        ("Second", "time(0)"), ("Tenth", "time(1)"), ("Rate", "decimal(10,2)"), ("Price", "money"), ("Code", "varchar(5)"),
    ];

    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.Entity<Mooring>(moorings =>
            {
                moorings.ToTable("moorings").Property(x => x.Id).ValueGeneratedNever();
                foreach (var (property, type) in Columns) moorings.Property(property).HasColumnType(type);
                moorings.Property(x => x.Due).HasConversion(v => v.Value, v => new Due(v)).HasColumnType("date");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Create(Expression<Func<Mooring, bool>> condition)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Mooring>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: condition, name: "probe")]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).OfType<SqlOperation>().Single().Sql;
    }

    private static string Where(Expression<Func<Mooring, bool>> condition)
    {
        var create = Create(condition).Replace("''", "'", StringComparison.Ordinal);
        return create[(create.IndexOf(" WHERE ", StringComparison.Ordinal) + 7)..create.LastIndexOf("')", StringComparison.Ordinal)];
    }

    private static string Refused(Expression<Func<Mooring, bool>> condition)
        => Assert.ThrowsExactly<NotSupportedException>(() => Create(condition), condition.Body.ToString()).Message;

    private static string Said(string path, string reason) => $"A value compared with '{path}' on Mooring cannot be written as that column stores it: {reason}";

    private static string Cut(string type, string value, string left, bool isBelow = true)
        => $"a column of the type '{type}' does not hold {value}: {left} is left of it there. Write {left} instead, and {(isBelow ? "<= in place of < for the rows below" : ">= in place of > for the rows above")} {value}.";

    [TestMethod]
    public void The_message_has_the_value_the_column_holds_and_the_operator_that_keeps_the_rows()
    {
        var day = Cut("date", "2026-01-02T12:00:00", "2026-01-02T00:00:00");
        foreach (var condition in new Expression<Func<Mooring, bool>>[] { x => x.Day == Noon, x => x.Day < Noon, x => x.Day > Noon, x => x.Day != Noon })
            Assert.AreEqual(Said("Day", day), Refused(condition));
        Assert.AreEqual(Said("Maybe", day), Refused(x => x.Maybe >= Noon));
        Assert.AreEqual(Said("Due", day), Refused(x => x.Due == new Due(Noon)));
        Assert.AreEqual(Said("Due.Value", day), Refused(x => x.Due.Value > Noon));

        Assert.AreEqual(Said("Old", Cut("datetime", "2026-01-02T12:00:00.001", "2026-01-02T12:00:00")), Refused(x => x.Old == Noon.AddMilliseconds(1)));
        Assert.AreEqual(Said("Old", Cut("datetime", "2026-01-02T12:00:00.002", "2026-01-02T12:00:00.003", isBelow: false)), Refused(x => x.Old == Noon.AddMilliseconds(2)));
        Assert.AreEqual(Said("Small", Cut("smalldatetime", "2026-01-02T12:00:29", "2026-01-02T12:00:00")), Refused(x => x.Small == Noon.AddSeconds(29)));
        Assert.AreEqual(Said("Small", Cut("smalldatetime", "2026-01-02T12:00:30", "2026-01-02T12:01:00", isBelow: false)), Refused(x => x.Small == Noon.AddSeconds(30)));
        Assert.AreEqual(Said("Small", Cut("smalldatetime", "2026-01-02T12:00:29.9989", "2026-01-02T12:01:00", isBelow: false)), Refused(x => x.Small == Noon.AddTicks(299989000)));
        Assert.AreEqual(Said("Whole", Cut("datetime2(0)", "2026-01-02T12:00:00.5", "2026-01-02T12:00:01", isBelow: false)), Refused(x => x.Whole == Noon.AddMilliseconds(500)));
        Assert.AreEqual(Said("Milli", Cut("datetime2(3)", "2026-01-02T12:00:00.0001", "2026-01-02T12:00:00")), Refused(x => x.Milli == Noon.AddTicks(1000)));
        Assert.AreEqual(Said("Milli", Cut("datetime2(3)", "2026-01-02T12:00:00.0009", "2026-01-02T12:00:00")), Refused(x => x.Milli == Noon.AddTicks(9000)));
        Assert.AreEqual(Said("Zoned", Cut("datetimeoffset(1)", "2026-01-02T12:00:00.04+02:00", "2026-01-02T12:00:00+02:00")), Refused(x => x.Zoned == new DateTimeOffset(Noon.AddMilliseconds(40), TimeSpan.FromHours(2))));
        Assert.AreEqual(Said("Second", Cut("time(0)", "02:03:04.5", "02:03:05", isBelow: false)), Refused(x => x.Second == new TimeOnly(2, 3, 4, 500)));
        Assert.AreEqual(Said("Tenth", Cut("time(1)", "02:03:04.0400000", "02:03:04")), Refused(x => x.Tenth == new TimeSpan(0, 2, 3, 4, 40)));
    }

    [TestMethod]
    public void A_value_the_column_does_not_reach_is_refused()
    {
        // SqlClient saves the last moment there is as the last one of the type, which the message names.
        StringAssert.Contains(Refused(x => x.Old < DateTime.MaxValue), "9999-12-31T23:59:59.997 is left of it there.");
        foreach (var moment in new[] { DateTime.MinValue, new DateTime(1752, 12, 31), new DateTime(9999, 12, 31, 23, 59, 59, 999) })
            Assert.AreEqual(
                Said("Old", $"a column of the type 'datetime' holds a moment from 1753-01-01T00:00:00 to 9999-12-31T23:59:59.997, and {ValueText.Of(moment)} is none, so SQL Server takes no filter with it (Msg 10612). Compare it with a moment between the two, or give the property the type 'datetime2'."),
                Refused(x => x.Old != moment));
        foreach (var moment in new[] { DateTime.MinValue, new DateTime(1899, 12, 31), new DateTime(2079, 6, 7), DateTime.MaxValue })
            StringAssert.Contains(Refused(x => x.Small > moment), $"holds a moment from 1900-01-01T00:00:00 to 2079-06-06T23:59:00, and {ValueText.Of(moment)} is none");

        foreach (var time in new[] { new TimeSpan(-1), -new TimeSpan(1, 2, 3, 4), TimeSpan.FromDays(1), new TimeSpan(1, 2, 3, 4), TimeSpan.MinValue, TimeSpan.MaxValue })
        {
            Assert.AreEqual(Said("Closes", $"a column of the type 'time' holds a time from 00:00 to the last moment before 24:00, and {time} is none. Compare it with a value within the day."), Refused(x => x.Closes < time));
            StringAssert.Contains(Refused(x => x.Tenth == time), $"and {time} is none.");
        }
    }

    [TestMethod]
    public void A_double_the_server_reads_as_0_is_refused()
    {
        foreach (var number in new[] { double.Epsilon, -double.Epsilon, 2.2250738585072009E-308 })
            Assert.AreEqual(
                Said("Ratio", $"SQL Server reads the literal of {ValueText.Of(number)} as 0, and has none for a number that near to 0. Compare it with 0, or with a number from 2.2250738585072014E-308 on."),
                Refused(x => x.Ratio > number));
        Assert.AreEqual("[Ratio] > 2.2250738585072014E-308", Where(x => x.Ratio > 2.2250738585072014E-308));
        Assert.AreEqual("[Ratio] = 0.0E0", Where(x => x.Ratio == 0d));
    }

    /// <summary>The price of the rule, which the maintainer took with it (#696): the last moment there is is no day.</summary>
    [TestMethod]
    public void The_last_moment_there_is_is_refused_beside_a_date()
    {
        Assert.AreEqual(Said("Day", Cut("date", "9999-12-31T23:59:59.9999999", "9999-12-31T00:00:00")), Refused(x => x.Day < DateTime.MaxValue));
        Assert.AreEqual("[Exact] < '9999-12-31T23:59:59.9999999'", Where(x => x.Exact < DateTime.MaxValue));
        Assert.AreEqual("[Day] <> '0001-01-01'", Where(x => x.Day != DateTime.MinValue));
        Assert.AreEqual("[Clock] = '23:59:59.9999999'", Where(x => x.Clock == TimeOnly.MaxValue));
    }

    /// <summary>
    /// Where the literal is the whole value the filter is C#'s, whatever the column rounds. A letter the code page of a varchar
    /// lacks is not refused either: the code page is the database's, and the page of differences says it.
    /// </summary>
    [TestMethod]
    public void A_value_that_is_written_whole_is_taken()
    {
        Assert.AreEqual("[Rate] = 1.234567", Where(x => x.Rate == 1.234567m));
        Assert.AreEqual("[Price] = 1.234567", Where(x => x.Price == 1.234567m));
        Assert.AreEqual("[Code] = 'abcdefgh'", Where(x => x.Code == "abcdefgh"));
        Assert.AreEqual("[Code] = 'ł'", Where(x => x.Code == "ł"));
        Assert.AreEqual("[Old] = '2026-01-02T12:00:00.003'", Where(x => x.Old == Noon.AddMilliseconds(3)));
        Assert.AreEqual("[Small] = '2026-01-02T12:01:00'", Where(x => x.Small == Noon.AddMinutes(1)));
        Assert.AreEqual("[Milli] = '2026-01-02T12:00:00.001'", Where(x => x.Milli == Noon.AddMilliseconds(1)));
        Assert.AreEqual("[Exact] = '2026-01-02T12:00:00.0000001'", Where(x => x.Exact == Noon.AddTicks(1)));
    }

    /// <summary>
    /// A record of who cuts and who rounds: SqlClient leaves out the digits the column lacks but where it has none, which it
    /// leaves to the server, and the server rounds what SQL hands it. The message names the value EF Core saves.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_server_rounds_and_SqlClient_cuts_but_for_a_column_without_a_fraction()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();
        using (var saving = Context(connection: database.ConnectionString))
        {
            saving.Add(new Mooring { Id = 1, Whole = Noon.AddMilliseconds(500), Milli = Noon.AddTicks(5000), Small = Noon.AddSeconds(29.9989) });
            saving.SaveChanges();
        }

        using var connection = database.Open();
        const string each = "CONCAT_WS(' ', CONVERT(varchar(30), [Whole], 108), CONVERT(varchar(30), [Milli], 114), CONVERT(varchar(30), [Small], 108))";
        Assert.AreEqual("12:00:01 12:00:00.000 12:01:00", connection.Column($"SELECT {each} FROM moorings").Single());
        connection.Execute("UPDATE moorings SET [Whole] = CAST('2026-01-02T12:00:00.5' AS datetime2), [Milli] = CAST('2026-01-02T12:00:00.0005' AS datetime2), [Small] = CAST('2026-01-02T12:00:29.9989' AS datetime2)");
        Assert.AreEqual("12:00:01 12:00:00.001 12:00:00", connection.Column($"SELECT {each} FROM moorings").Single());
    }

    private static Action<ModelBuilder> Now(params DateTime[] days) => modelBuilder => modelBuilder.Entity<Mooring>()
        .DeclareSqlServer(ss => [.. days.Select(day => ss.Nonclustered(x => x.Id, where: x => x.Day == day, name: "ix_day"))]);

    /// <summary>
    /// A snapshot holds a text and no lambda, so one that was written for a cut value is read. The text of noon was that of
    /// the day, so the model the message leads to is no migration, and one without the index drops it and has its way back.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_the_text_of_a_cut_value_is_read_and_can_be_left()
    {
        // What 11.0.0-preview.7 stored for x.Day == noon: ValueGrid.txt had this text for each moment of the day.
        using var before = Context(Now(Noon.Date));
        var snapshot = Snapshots.Written(before).Model;
        Assert.AreEqual("[Day] = '2026-01-02'", Where(x => x.Day == Noon.Date));

        Assert.ThrowsExactly<NotSupportedException>(() => { using var still = Context(Now(Noon)); _ = Leaving.Own(still); });

        using var followed = Context(Now(Noon.Date));
        foreach (var answer in Leaving.Ask(followed, snapshot)) Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {string.Join(" ", answer.Shape)}");

        using var without = Context(Now());
        var answers = Leaving.Ask(without, snapshot);
        foreach (var answer in answers) Assert.IsNull(answer.Refusal, answer.Way);
        CollectionAssert.AreEqual(new[] { "DROP INDEX [ix_day] ON [moorings];" }, answers[0].Shape.ToList());
        StringAssert.Contains(answers[1].Shape.Single(), "CREATE NONCLUSTERED INDEX [ix_day] ON [moorings] ([Id]) WHERE [Day] = ''2026-01-02''");
    }

    /// <summary>
    /// What a message names is what the column holds of the value when EF Core saves it, for every last digit the type has
    /// and at both sides of the middle of two, and with the operator the message names the filter is true of the rows
    /// the lambda was. The server creates the index with it.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_value_a_message_names_is_the_one_the_column_holds_and_keeps_the_rows()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();

        List<string> wrong = [];
        Hold(x => x.Day, [Noon, Noon.AddHours(11.99), DateTime.MaxValue]);
        // Each millisecond of a tenth of a second, whose three hundredths repeat, and the fractions around the middle of two.
        Hold(x => x.Old, [.. Enumerable.Range(0, 100).Select(ms => Noon.AddMilliseconds(ms)), .. Enumerable.Range(0, 40).Select(step => Noon.AddTicks(step * 2500 + 1)), new DateTime(9999, 12, 31, 23, 59, 59, 998), DateTime.MaxValue]);
        Hold(x => x.Small, [Noon.AddSeconds(29), Noon.AddSeconds(30), Noon.AddSeconds(31), Noon.AddSeconds(29.5), Noon.AddSeconds(29.9989), Noon.AddSeconds(29.9999), new DateTime(2079, 6, 6, 23, 59, 20)]);
        Hold(x => x.Whole, [Noon.AddMilliseconds(499), Noon.AddMilliseconds(500), Noon.AddTicks(4999999), DateTime.MaxValue]);
        Hold(x => x.Milli, [Noon.AddTicks(4999), Noon.AddTicks(5000), Noon.AddTicks(9999), DateTime.MaxValue]);
        Hold(x => x.Zoned, [new DateTimeOffset(Noon.AddMilliseconds(49), TimeSpan.FromHours(2)), new DateTimeOffset(Noon.AddMilliseconds(50), TimeSpan.FromHours(-2)), DateTimeOffset.MaxValue]);
        Hold(x => x.Second, [new TimeOnly(2, 3, 4, 499), new TimeOnly(2, 3, 4, 500), TimeOnly.MaxValue]);
        Hold(x => x.Tenth, [new TimeSpan(0, 2, 3, 4, 49), new TimeSpan(0, 2, 3, 4, 50), TimeSpan.FromDays(1) - new TimeSpan(1)]);
        Assert.IsEmpty(wrong, string.Join("\n", wrong));

        void Hold<T>(Expression<Func<Mooring, T>> property, T[] values) where T : struct, IComparable<T>
        {
            var set = (PropertyInfo)((MemberExpression)property.Body).Member;
            using var connection = database.Open();
            connection.Execute("DELETE FROM moorings");
            using (var saving = Context(connection: database.ConnectionString))
            {
                for (var i = 0; i < values.Length; i++)
                {
                    var row = new Mooring { Id = i + 1 };
                    set.SetValue(row, values[i]);
                    saving.Add(row);
                }

                saving.SaveChanges();
            }

            List<T> read;
            using (var reading = Context(connection: database.ConnectionString)) read = [.. reading.Set<Mooring>().AsNoTracking().OrderBy(x => x.Id).Select(property)];

            for (var i = 0; i < values.Length; i++)
            {
                var value = values[i];
                if (read[i].Equals(value))
                {
                    if (Refusal(Compared(ExpressionType.Equal, value)) is { } refused) wrong.Add($"{set.Name}: the column holds {ValueText.Of(value)}, and it is refused: {refused}");
                    continue;
                }

                if (Refusal(Compared(ExpressionType.LessThan, value)) is not { } message)
                {
                    wrong.Add($"{set.Name}: the column holds {ValueText.Of(read[i])} of {ValueText.Of(value)}, and it is taken");
                    continue;
                }

                if (!message.Contains($": {ValueText.Of(read[i])} is left of it there.", StringComparison.Ordinal)) wrong.Add($"{set.Name}: the column holds {ValueText.Of(read[i])} of {ValueText.Of(value)}, and the message says {message}");
                if (i % 10 != 0 && i % 10 != 1) continue;

                var isBelow = message.Contains("<= in place of <", StringComparison.Ordinal);
                foreach (var (asked, node) in new[] { (ExpressionType.LessThan, isBelow ? ExpressionType.LessThanOrEqual : ExpressionType.LessThan), (ExpressionType.GreaterThan, isBelow ? ExpressionType.GreaterThan : ExpressionType.GreaterThanOrEqual) })
                {
                    var followed = Compared(node, read[i]);
                    connection.Execute(Create(followed));
                    connection.Execute("DROP INDEX probe ON moorings");
                    var wanted = string.Join(",", Enumerable.Range(0, values.Length).Where(at => asked is ExpressionType.LessThan ? read[at].CompareTo(value) < 0 : read[at].CompareTo(value) > 0).Select(at => at + 1));
                    var found = string.Join(",", connection.Column($"SELECT CAST([Id] AS varchar(9)) FROM moorings WHERE {Where(followed)} ORDER BY [Id]"));
                    if (wanted != found) wrong.Add($"{set.Name} {asked} {ValueText.Of(value)}: {wanted} in C#, and {found} with {Where(followed)}");
                }
            }

            Expression<Func<Mooring, bool>> Compared(ExpressionType node, T with)
                => Expression.Lambda<Func<Mooring, bool>>(Expression.MakeBinary(node, property.Body, Expression.Constant(with, typeof(T))), property.Parameters);
        }

        static string? Refusal(Expression<Func<Mooring, bool>> condition)
        {
            try
            {
                Create(condition);
                return null;
            }
            catch (NotSupportedException refused)
            {
                return refused.Message;
            }
        }
    }

    /// <summary>The premises of what is refused for its literal: the column holds the number, and the server reads the least normal one and no smaller.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void The_server_reads_no_literal_below_the_least_normal_double()
    {
        using var database = new LiveDatabase();
        using var connection = database.Open();

        string Read(string literal) => connection.Column($"SELECT CASE WHEN {literal} = 0 THEN 'zero' ELSE 'a number' END").Single();
        Assert.AreEqual("zero", Read("4.9406564584124654E-324"));
        Assert.AreEqual("zero", Read("2.2250738585072009E-308"));
        Assert.AreEqual("a number", Read("2.2250738585072014E-308"));
        Assert.AreEqual("a number", Read("-2.2250738585072014E-308"));
    }
}
