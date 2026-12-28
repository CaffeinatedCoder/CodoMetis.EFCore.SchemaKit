using System.Collections.Concurrent;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// What <c>Sql.Unchecked</c> promises, on SQL Server 2022 (#715): over a column whose pair of store type and C# type is not measured, the
/// rows an index covers are the rows EF Core's own query returns for the same lambda on the same database. A type here is one
/// line, and nothing is known of it: the query is the judge, by its rows.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class UncheckedPairsLiveTests
{
    private const int Workers = 5;

    public TestContext TestContext { get; set; } = null!;

    /// <summary>The columns: a converter EF Core chose for the store type, which cuts, an integer in an amount of money, and an alias type.</summary>
    private static readonly ValueGrid.Column[] Columns =
    [
        .. Grid<int>("tinyint", "smallint", "money", "smallmoney", "real"), .. Grid<long>("tinyint", "smallint", "int", "money"), .. Grid<double>("real", "money", "decimal(18,2)", "bigint"), .. Grid<float>("money", "decimal(18,2)"),
        .. Grid<decimal>("real", "float", "int", "bigint"), .. Grid<Guid>("binary(16)"), .. Grid<TimeSpan>("bigint"), .. Grid<DateTime>("nvarchar(50)"),
        // The same columns by a converter of EF Core's, and one the column has more room than (#766). And an enum with a value the column cuts.
        By<int, short>("smallint"), By<int, byte>("tinyint"), By<int, ushort>("int"), By<int, float>("real"), By<long, int>("int"), By<long, uint>("bigint"),
        By<double, float>("real"), By<double, decimal>("decimal(18,2)"), By<double, long>("bigint"), By<float, decimal>("decimal(18,2)"),
        By<decimal, double>("float"), By<decimal, float>("real"), By<decimal, int>("int"), By<decimal, ulong>("decimal(20,0)"),
        .. Grid<ValueGrid.Reach>("smallint", "tinyint"),

        .. Grid<string>("dbo.Code", "[varchar](10)"), .. Grid<int>("dbo.Number"), .. Grid<double>("float(24)"),
    ];

    private static IEnumerable<ValueGrid.Column> Grid<T>(params string[] stores) => stores.Select(store => ValueGrid.Column.Of(store, typeof(T), [.. SqlServerValueGrid.ValuesOf(store, typeof(T))]));

    private static ValueGrid.Column By<T, TStated>(string store) => ValueGrid.Column.Of(store, typeof(T), [.. SqlServerValueGrid.ValuesOf(store, typeof(T))], through: typeof(TStated));

    /// <summary>The differences there are, by the column and the place: each is a literal that is another value than the query's, and has its issue.</summary>
    private static readonly (string Cell, string Tracked)[] Known = [];

    [TestMethod]
    public void An_index_over_a_pair_nobody_measured_covers_the_rows_EF_Cores_query_returns()
    {
        using (SqlServerInstance.Open()) { }

        ConcurrentQueue<ValueGrid.Column> columns = new(Columns);
        ConcurrentBag<string> differ = [];
        ConcurrentDictionary<string, string> asked = [];
        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() => ValueGrid.Invariant(() =>
        {
            using LiveDatabase database = new();
            using var connection = database.Open();
            connection.Execute("CREATE TYPE dbo.Code FROM varchar(20)");
            connection.Execute("CREATE TYPE dbo.Number FROM int");
            while (columns.TryDequeue(out var column))
            {
                var (rows, compared, noQuery, rejected) = new ValueGridLiveTests.Judge(connection, column).AgainstTheQuery(differ.Add);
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
    }
}
