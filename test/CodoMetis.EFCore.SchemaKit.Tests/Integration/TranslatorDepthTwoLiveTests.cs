using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>
/// PostgreSQL's word on the depth-two sweep (issue 548). The offline test says which pairs of texts
/// are one expression once the planner's rewrites are done to both; this asks the planner. Where the
/// translator's text and the query's are not character for character one, an index is built on the
/// first and has to be used for the second, or the pair is one of <see cref="DepthTwo.Accepted" />.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed partial class TranslatorDepthTwoLiveTests
{
    private const int Workers = 8;

    /// <summary>
    /// The compiled lambda of every row of the sweep over a hundred rows, against the stored text on
    /// the server (issues 549, 550 and 518): a condition is true of the rows its lambda is true of,
    /// and a key has the lambda's value. The rows hold none of what PostgreSQL reads otherwise than
    /// C# whatever is written: a no-break space, a letter outside ASCII, whose case the locale of the
    /// database decides. Each of those is a record of <c>LambdaOverARowLiveTests</c>.
    /// </summary>
    [TestMethod]
    [TestCategory("Nightly")]
    public void Every_lambda_of_the_sweep_answers_over_a_row_as_its_text_does_on_the_server()
    {
        var rows = Rows();
        var differ = new ConcurrentBag<string>();

        // A key that is a property stored as cents is its column, and holds cents. And one that is a
        // concatenation has the query's text of a number inside it, "a5.0" where C# has "a5", or no
        // query would find it; a condition has C#'s (A_decimal_inside_an_expression_is_written_by_its_mapping).
        var asked = DepthTwo.Results.Where(row => row.Package is not null && row.Case.Lambda != "x => x.Cents" && !IsAKeyWithTheQuerysNumber(row)).ToList();
        Assert.HasCount(2, DepthTwo.Results.Where(IsAKeyWithTheQuerysNumber), "The keys that are not asked.");
        Assert.IsGreaterThan(12000, asked.Count);

        InADatabase(rows, (server, worker) =>
        {
            foreach (var row in asked.Where((_, at) => at % Workers == worker))
            {
                var isFilter = row.Case.Kind == ParityKind.Filter;
                var inCSharp = Answers(row.Lambda!, rows);
                try
                {
                    using var command = new NpgsqlCommand($"SELECT \"Id\", ({row.Package}) FROM {ParityModel.Table}", server);
                    using var reader = command.ExecuteReader();
                    while (reader.Read())
                    {
                        // A row the lambda throws for, .Value of a null, has no answer in C#.
                        if (!inCSharp.TryGetValue(reader.GetInt32(0), out var expected)) continue;
                        var found = reader.IsDBNull(1) ? null : reader.GetValue(1);
                        if (isFilter ? expected is true != found is true : !Same(expected, found))
                        {
                            differ.Add($"row {reader.GetInt32(0)}: {expected ?? "null"} in C#, {found ?? "NULL"} on the server\n{row}");
                            break;
                        }
                    }
                }
                catch (PostgresException refused)
                {
                    differ.Add($"{refused.SqlState}: {refused.MessageText}\n{row}");
                }
            }
        });

        Assert.IsEmpty(differ, $"{differ.Count} of {asked.Count}:\n\n" + string.Join("\n\n", differ.Order(StringComparer.Ordinal).Where((_, at) => at % (differ.Count / 30 + 1) == 0)));
    }

    private static bool IsAKeyWithTheQuerysNumber(ParityResult row)
        => row.Case.Kind == ParityKind.Expression && row.Package is { } package && package.Contains("||", StringComparison.Ordinal) && package.Contains(", 5.0)", StringComparison.Ordinal);

    private static List<ParityRow> Rows()
    {
        var random = new Random(4711);
        T Pick<T>(params T[] from) => from[random.Next(from.Length)];
        string? Text() => Pick<string?>(null, "", "a", "A", "b", "ab", "AB", "ab ", " ab", "a-b", "\tab", "ab\n", "abc", "xab", "bb");
        int? Number() => Pick<int?>(null, 0, 1, 2, 4, 5, 6, -1);
        DateTime Day() => new(2026, 1, Pick(1, 2), 0, 0, 0, DateTimeKind.Utc);

        return Enumerable.Range(1, 100).Select(id => new ParityRow
        {
            Id = id, Str = Text() ?? "", Str2 = Text() ?? "", NStr = Text(), NStr2 = Text(), Email = new ParityEmail { Value = Text() ?? "" }, Place = Text() is { } city ? new ParityPlace { City = city } : null,
            Int = Number() ?? 5, NInt = Number(), Long = Number() ?? 5, NLong = Number(), Short = (short)(Number() ?? 5), NShort = (short?)Number(), NByte = Number() is { } small and >= 0 ? (byte)small : null, NULong = Number() is { } big and >= 0 ? (ulong)big : null,
            Dec = (Number() ?? 5) + Pick(0m, 0.5m), NDec = Number() is { } price ? price + Pick(0m, 0.5m) : null, Cents = (Number() ?? 5) + Pick(0m, 0.5m), Dbl = Pick(0.1, 5, 5.5), NDbl = Pick<double?>(null, 0.1, 5, 5.5), Flt = Pick(0.1f, 5f, 5.5f), NFlt = Pick<float?>(null, 0.1f, 5f, 5.5f),
            Bool = Pick(true, false), NBool = Pick<bool?>(null, true, false), Flag = Pick(true, false), NFlag = Pick<bool?>(null, true, false), Chr = Pick('a', 'b'), NChr = Pick<char?>(null, 'a', 'b'),
            Date = Day(), NDate = Pick(true, false) ? Day() : null, NGuid = Pick<Guid?>(null, Guid.Empty), Doc = new ParityDoc { Chr = 'a', Flag = id % 2 == 0, NFlag = (id % 3) switch { 0 => null, 1 => true, _ => false } },
            State = Pick(ParityState.Open, ParityState.Closed), NState = Pick<ParityState?>(null, ParityState.Open, ParityState.Closed), Stage = Pick(ParityState.Open, ParityState.Closed), NStage = Pick<ParityState?>(null, ParityState.Open, ParityState.Closed),
        }).ToList();
    }

    private static Dictionary<int, object?> Answers(LambdaExpression lambda, List<ParityRow> rows)
    {
        var compiled = Expression.Lambda<Func<ParityRow, object?>>(Expression.Convert(lambda.Body, typeof(object)), lambda.Parameters).Compile(preferInterpretation: true);
        Dictionary<int, object?> answers = [];
        foreach (var row in rows)
            try
            {
                answers[row.Id] = compiled(row);
            }
            catch (Exception e) when (e is NullReferenceException or InvalidOperationException or ArgumentException)
            {
                // No answer in C#: a null read as a value, a substring past the end.
            }

        return answers;
    }

    private static bool Same(object? expected, object? found)
        => expected is null || found is null    ? expected is null && found is null
         : expected is string or char           ? expected.ToString() == found.ToString()
         :                                        Convert.ToDouble(expected, CultureInfo.InvariantCulture) == Convert.ToDouble(found, CultureInfo.InvariantCulture);

    /// <summary>The sweep's table with some rows, in a database of the test's own, asked by several connections at once.</summary>
    private static void InADatabase(IEnumerable<ParityRow> rows, Action<NpgsqlConnection, int> ask)
    {
        using var admin = PostgresServer.Open();
        var name = $"sk_depth_{Guid.NewGuid():N}";
        admin.Execute($"CREATE DATABASE {name}");
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)!) { Database = name }.ConnectionString;

        try
        {
            using (var context = new ParityQueryContext(ParityModel.Options(connection)))
            {
                context.GetService<IRelationalDatabaseCreator>().CreateTables();
                context.Rows.AddRange(rows);
                context.SaveChanges();
            }

            Parallel.For(0, Workers, new ParallelOptions { MaxDegreeOfParallelism = Workers }, worker =>
            {
                using var server = new NpgsqlConnection(connection);
                server.Open();
                ask(server, worker);
            });
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            admin.Execute($"DROP DATABASE {name} WITH (FORCE)");
        }
    }

    [TestMethod]
    [TestCategory("Nightly")]
    public void The_planner_uses_the_index_on_each_expression_for_the_query_EF_Core_writes()
    {
        // Two rows of each pair of texts, whatever their literals are: the planner is asked about a shape.
        var pairs = DepthTwo.Results.Where(row => row.Outcome == ParityOutcome.Differ)
            .GroupBy(row => Literal().Replace(row.Package! + "|" + row.EfCore, "'…'")).SelectMany(shape => shape.Take(2)).ToList();
        Assert.IsGreaterThan(1500, pairs.Count, "Pairs of texts to ask about.");

        var answers = new ConcurrentBag<(ParityResult Row, bool Used, string? Error)>();
        InADatabase(ParitySeed.Rows(), (server, worker) =>
        {
            // A table of its own for each worker, and no key, which would be an index to read it by.
            server.Execute($"""CREATE TABLE probed_{worker} (LIKE {ParityModel.Table}); INSERT INTO probed_{worker} SELECT * FROM {ParityModel.Table}; ANALYZE probed_{worker}""");
            server.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
            foreach (var row in pairs.Where((_, at) => at % Workers == worker))
                answers.Add(Asked(server, $"probed_{worker}", row));
        });

        var failures = new List<string>();
        var unused = new Dictionary<string, int>();
        foreach (var (row, used, error) in answers)
        {
            // A query whose condition is a constant reads every row or none, and no index by its
            // condition, though the rules make the constant of both texts.
            // So does a part of one: the accepted difference is asked before the rules.
            var accepted = DepthTwo.AcceptedAs(row) is { Served: false } known && (used is false || !DepthTwo.IsOneExpression(row)) ? known : null;
            if (accepted is { Served: false })
            {
                if (!used) unused[accepted.Name] = unused.GetValueOrDefault(accepted.Name) + 1;
            }
            else if (error is not null)
                failures.Add($"{error}\n{row}");
            else if (!used)
                failures.Add($"The query does not use the index, and the rules make one expression of the two ({string.Join(", ", DepthTwo.RulesNeeded(row))}):\n{row}");
        }

        Console.WriteLine($"{pairs.Count} pairs asked about, {answers.Count(answer => answer.Used)} served" + string.Concat(unused.Select(one => $"\n{one.Value} are not: {one.Key}")));
        Assert.IsEmpty(failures, $"{failures.Count} of {pairs.Count} pairs:\n\n" + string.Join("\n\n", failures.OrderBy(failure => failure, StringComparer.Ordinal).Where((_, at) => at % (failures.Count / 30 + 1) == 0)));

        // An accepted difference whose every pair is served after all is none.
        Assert.AreEqual("", string.Join(", ", DepthTwo.Accepted.Where(accepted => !accepted.Served && !unused.ContainsKey(accepted.Name)).Select(accepted => accepted.Name)), "Said to serve no query, and serves each.");
    }

    private static (ParityResult Row, bool Used, string? Error) Asked(NpgsqlConnection server, string table, ParityResult row)
    {
        var (index, query) = row.Case.Kind == ParityKind.Filter
            ? ($"CREATE INDEX probe_{table} ON {table} (\"Id\") WHERE {row.Package}", $"EXPLAIN SELECT p.\"Id\" FROM {table} AS p WHERE {row.EfCore}")
            : ($"CREATE INDEX probe_{table} ON {table} (({row.Package}))", $"EXPLAIN SELECT p.\"Id\" FROM {table} AS p ORDER BY {row.EfCore}");

        try
        {
            server.Execute(index);
            var used = server.Column(query).Any(line => line.Contains("probe_", StringComparison.Ordinal));
            return (row, used, null);
        }
        catch (PostgresException refused)
        {
            return (row, false, $"{refused.SqlState}: {refused.MessageText}");
        }
        finally
        {
            // The probe may not be there when its CREATE failed; this is the harness tidying up, not a migration.
            server.Execute($"DROP INDEX IF EXISTS probe_{table}");
        }
    }

    [GeneratedRegex("'(?:[^']|'')*'")]
    private static partial Regex Literal();
}
