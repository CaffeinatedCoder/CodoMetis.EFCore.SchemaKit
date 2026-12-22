using System.Collections.Concurrent;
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

    [TestMethod]
    public void The_planner_uses_the_index_on_each_expression_for_the_query_EF_Core_writes()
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
                context.Rows.AddRange(ParitySeed.Rows());
                context.SaveChanges();
            }

            // Two rows of each pair of texts, whatever their literals are: the planner is asked about a shape.
            var pairs = DepthTwo.Results.Where(row => row.Outcome == ParityOutcome.Differ)
                .GroupBy(row => Literal().Replace(row.Package! + "|" + row.EfCore, "'…'")).SelectMany(shape => shape.Take(2)).ToList();
            Assert.IsGreaterThan(1500, pairs.Count, "Pairs of texts to ask about.");

            var answers = new ConcurrentBag<(ParityResult Row, bool Used, string? Error)>();
            Parallel.For(0, Workers, new ParallelOptions { MaxDegreeOfParallelism = Workers }, worker =>
            {
                using var server = new NpgsqlConnection(connection);
                server.Open();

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
        finally
        {
            NpgsqlConnection.ClearAllPools();
            admin.Execute($"DROP DATABASE {name} WITH (FORCE)");
        }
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
