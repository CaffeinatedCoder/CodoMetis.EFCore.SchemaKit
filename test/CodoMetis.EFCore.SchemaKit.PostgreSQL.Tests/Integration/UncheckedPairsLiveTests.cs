using System.Collections.Concurrent;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What <c>Sql.Unchecked</c> promises, on the server (#715): over a column whose pair of store type and C# type is not measured, the
/// rows an object covers are the rows EF Core's own query returns for the same lambda on the same database. A type here
/// is one line, and nothing is known of it: the query is the judge, by its rows.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class UncheckedPairsLiveTests
{
    private const int Workers = 5;

    public TestContext TestContext { get; set; } = null!;

    private static readonly Instant Moment = Instant.FromUtc(2026, 1, 2, 3, 4, 5);
    private static readonly LocalDateTime Local = new(2026, 1, 2, 3, 4, 5);

    /// <summary>The columns. The values of a type of the base library are the grid's; NodaTime's have one finer than a microsecond and its two neighbours.</summary>
    private static readonly ValueGrid.Column[] Columns =
    [
        Of("timestamp with time zone", [Moment, Moment.PlusNanoseconds(123456778), Moment.PlusNanoseconds(123456000), Moment.PlusNanoseconds(123457000), Instant.FromUtc(1752, 12, 31, 0, 0)]),
        Of("timestamp with time zone", [new OffsetDateTime(Local, Offset.Zero), new OffsetDateTime(Local.PlusNanoseconds(123456778), Offset.Zero), new OffsetDateTime(Local.PlusNanoseconds(123457000), Offset.Zero)]),
        Of("timestamp without time zone", [Local, Local.PlusNanoseconds(123456778), Local.PlusNanoseconds(123456000), Local.PlusNanoseconds(123457000)]),
        Of("date", [new LocalDate(2026, 1, 2), new LocalDate(1753, 1, 1), new LocalDate(2026, 1, 3)]),
        Of("time without time zone", [LocalTime.Midnight, new LocalTime(3, 4, 5).PlusNanoseconds(123456778), new LocalTime(3, 4, 5).PlusNanoseconds(123456000), new LocalTime(3, 4, 5).PlusNanoseconds(123457000), LocalTime.MaxValue]),
        Of("time with time zone", [new OffsetTime(new LocalTime(3, 4, 5), Offset.Zero), new OffsetTime(new LocalTime(3, 4, 5), Offset.FromHours(2)), new OffsetTime(new LocalTime(5, 4, 5), Offset.FromHours(2))]),
        Of("interval", [Duration.Zero, Duration.FromSeconds(5), -Duration.FromSeconds(93784), Duration.FromNanoseconds(-123456789), Duration.FromNanoseconds(-123456000)]),
        Of("interval", [Period.FromMonths(1), Period.FromDays(30), Period.FromHours(24), Period.FromDays(1), Period.Zero]),

        // A converter the provider chose for the store type, which cuts, and an integer whose text is an amount's.
        .. Grid<int>("money", "smallint", "real"), .. Grid<long>("money", "integer", "smallint", "real"), .. Grid<double>("real", "bigint", "money"), .. Grid<decimal>("real", "double precision", "integer"),

        // The same columns by a converter of EF Core's, and one the column has more room than (#766). And an enum with a value the column cuts.
        By<int, short>("smallint"), By<int, ushort>("integer"), By<int, float>("real"), By<long, int>("integer"), By<long, uint>("bigint"), By<short, byte>("smallint"),
        By<double, float>("real"), By<double, decimal>("numeric"), By<double, long>("bigint"), By<float, decimal>("numeric"),
        By<decimal, double>("double precision"), By<decimal, float>("real"), By<decimal, int>("integer"), By<decimal, ulong>("numeric(20,0)"),
        .. Grid<ValueGrid.Reach>("smallint"),

        // A domain and a composite type, an enum as a text, a type by another name, and arrays with facets.
        .. Grid<string>("note", "mood", "pair", "refcursor"), .. Grid<TimeSpan>("lasting", "opening"), .. Grid<decimal>("cash"), .. Grid<double>("weight"),
        // Types the provider maps in another way under this name: the literal is of the C# type's own store type.
        .. Grid<TimeSpan>("pg_catalog.time"), .. Grid<int>("pg_catalog.numeric(10,2)"), .. Grid<float>("pg_catalog.float8"),
        Of<string[]>("character varying(5)[]", [["abc"], ["abcdef"], ["abcde"]]), Of<decimal[]>("numeric(10,2)[]", [[1.23m], [1.234m], [5m]]), Of<decimal[]>("money[]", [[1.23m], [-5.5m], [5m]]),
        Of<TimeSpan[]>("interval(0)[]", [[new TimeSpan(1, 2, 3)], [-new TimeSpan(1, 2, 3, 4)], [new TimeSpan(0, 1, 2, 3, 500)]]),

        // The order the database has for an enum, which is what the query has.
        Of("priority", [ValueGrid.Priority.Low, ValueGrid.Priority.Medium, ValueGrid.Priority.High]),
    ];

    private static ValueGrid.Column Of<T>(string store, IReadOnlyList<T> values) where T : notnull => ValueGrid.Column.Of(store, typeof(T), [.. values.Select(value => (object)value)]);

    private static IEnumerable<ValueGrid.Column> Grid<T>(params string[] stores) => stores.Select(store => ValueGrid.Column.Of(store, typeof(T), [.. PgValueGrid.ValuesOf(Unqualified(store), typeof(T))]));

    private static ValueGrid.Column By<T, TStated>(string store) => ValueGrid.Column.Of(store, typeof(T), [.. PgValueGrid.ValuesOf(store, typeof(T))], through: typeof(TStated));

    private static string Unqualified(string store) => store.Replace("pg_catalog.", "", StringComparison.Ordinal).Replace("public.", "", StringComparison.Ordinal).Trim('"') is var name && name is "lasting" or "opening" ? "interval" : name;

    private const string OwnTypes = "CREATE DOMAIN lasting AS interval; CREATE DOMAIN opening AS time; CREATE DOMAIN cash AS numeric(10,2); CREATE DOMAIN weight AS numeric;";

    private static bool IsConverted(ValueGrid.Column column) => column.Through is not null || column.Clr == typeof(ValueGrid.Reach);

    /// <summary>The differences there are, by the column and the place: each is a literal that is another value than the query's, and has its issue.</summary>
    private static readonly (string Cell, string Tracked)[] Known =
    [
        // C#'s rows and the NaN's, which is above every number there: the literal is the number the float is (#127), and the query's is 0.1.
        ("pg_catalog.float8 Single | ", "docs/where-the-database-answers-otherwise.md"),
    ];

    [TestMethod]
    [TestCategory("Nightly")]
    public void An_object_over_a_pair_nobody_measured_covers_the_rows_EF_Cores_query_returns()
    {
        ConcurrentQueue<ValueGrid.Column> columns = new(Columns);
        ConcurrentBag<string> differ = [];
        ConcurrentBag<ValueGrid.Answered> converted = [];
        ConcurrentDictionary<string, string> asked = [];
        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() => ValueGrid.Invariant(() =>
        {
            using LiveDatabase database = new();
            using var source = PgValueGrid.WithEnums(database.ConnectionString, withNodaTime: true);
            using var connection = source.OpenConnection();
            connection.Execute(string.Concat(TakenGrid.Extensions.Select(extension => $"CREATE EXTENSION {extension};")) + TakenGrid.OwnTypes + OwnTypes + ValueGridLiveTests.SetUp);
            connection.ReloadTypes();
            while (columns.TryDequeue(out var column))
            {
                var (rows, compared, noQuery, rejected) = ValueGridLiveTests.Judge.AgainstTheQuery(connection, column, differ.Add, IsConverted(column) ? converted.Add : null);
                asked[column.Name] = $"{column.Name}: holds {rows}, {compared} compared, {noQuery} without a query, {rejected} rejected by the server";
            }

            return true;
        }), TaskCreationOptions.LongRunning))]);

        foreach (var line in asked.Values.Order(StringComparer.Ordinal)) TestContext.WriteLine(line);
        Assert.AreEqual(Columns.Length, asked.Count, "The premise: every column was asked.");
        var unknown = differ.Where(line => !Known.Any(known => line.StartsWith(known.Cell, StringComparison.Ordinal))).Order(StringComparer.Ordinal).ToList();
        Assert.IsEmpty(unknown, string.Join("\n", unknown));
        var over = Known.Where(known => !differ.Any(line => line.StartsWith(known.Cell, StringComparison.Ordinal))).ToList();
        Assert.IsEmpty(over, $"Alike now, so they go: {string.Join("; ", over)}");

        // Without the marker (#766): a value that comes back from its column is true of C#'s rows, and any other is refused.
        var (wrong, refusedAndWrong, refusedAndRight, said, taken) = ValueGrid.Invariant(() => ValueGrid.HoldComesBack(PgValueGrid.WithNodaTime, converted));
        TestContext.WriteLine($"{converted.Count} conditions over a column a converter makes narrower: {taken} taken, {refusedAndWrong.Count} refused that answer otherwise than C#, {refusedAndRight.Count} refused that answer as C# does, {said.Count} taken where a page or an issue says otherwise.");
        foreach (var line in refusedAndWrong.Order(StringComparer.Ordinal)) TestContext.WriteLine($"refused, otherwise than C#: {line}");
        foreach (var line in said.Order(StringComparer.Ordinal)) TestContext.WriteLine(line);
        foreach (var line in refusedAndRight.Order(StringComparer.Ordinal)) TestContext.WriteLine($"refused, as C#: {line}");
        Assert.IsEmpty(wrong, string.Join("\n", wrong.Order(StringComparer.Ordinal)));
        Assert.IsTrue(taken > 50 && refusedAndWrong.Count > 20, $"The premise: {taken} taken and {refusedAndWrong.Count} refused.");
    }
}
