using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// SQL Server's word on the depth-two sweep (issue 548): every condition of it the package takes for
/// the filter of an index is one, and where the filter is another text than EF Core's query has, the
/// query can be answered from the index all the same. The index is forced by a hint, which the
/// server refuses (Msg 8622) when it cannot prove that the filter covers the query.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerDepthTwoLiveTests
{
    [TestMethod]
    [TestCategory("Nightly")]
    public void The_server_takes_each_filter_and_answers_EF_Cores_query_from_it()
    {
        using var database = new LiveDatabase();
        using (var context = new ParityQueryContext(DepthTwoSweep.Options(database.ConnectionString)))
            context.GetService<IRelationalDatabaseCreator>().CreateTables();

        var filters = DepthTwoSweep.Results
            // A query that is told TRUE or FALSE has no condition to serve.
            .Where(row => row.Case.Kind == ParityKind.Filter && row.Package is not null && row.EfCore is not (null or "TRUE" or "FALSE") && IsAFilter(row))
            .DistinctBy(row => (row.Package, row.EfCore))
            .ToList();
        Assert.IsGreaterThan(300, filters.Count, "Distinct filters the package takes.");

        List<string> failures = [];
        var (served, accepted) = (0, new Dictionary<string, int>());

        Parallel.ForEach(filters.Chunk(filters.Count / 6 + 1), new ParallelOptions { MaxDegreeOfParallelism = 6 }, (some, _, worker) =>
        {
            // A table of its own for each worker: creating an index locks it.
            using var server = database.Open();
            var table = $"filtered_{worker}";
            server.Execute($"SELECT * INTO {table} FROM {ParityModel.Table}");

            foreach (var row in some)
            {
                try
                {
                    server.Execute($"CREATE INDEX probe ON {table} ([Id]) WHERE {row.Package}");
                }
                catch (SqlException refused)
                {
                    lock (failures) failures.Add($"Msg {refused.Number}, no filter: {row}");
                    continue;
                }

                var used = Uses(server, $"SELECT [p].[Id] FROM {table} AS [p] WITH (INDEX(probe)) WHERE {row.EfCore}");
                server.Execute($"DROP INDEX probe ON {table}");

                lock (failures)
                    if (used) served++;
                    else if (DepthTwoSweep.Accepted.FirstOrDefault(difference => difference.Has(row)) is { } known) accepted[known.Name] = accepted.GetValueOrDefault(known.Name) + 1;
                    else failures.Add($"The query is not answered from the index: {row}");
            }
        });

        Console.WriteLine($"{filters.Count} distinct filters, {served} serve the query" + string.Concat(accepted.Select(one => $"\n{one.Value} do not: {one.Key}")));
        Assert.IsEmpty(failures, $"{failures.Count} of {filters.Count}:\n\n" + string.Join("\n", failures.Take(30)));
    }

    // Taken at both moments the package asks: where the lambda is written, and at the diff.
    private static bool IsAFilter(DepthTwoResult row)
    {
        // A member of a document is the dialect's to refuse, which reads the model and not the text.
        if (row.Case.Lambda.Contains("x.Doc.", StringComparison.Ordinal))
            return false;

        try
        {
            _ = SqlServerSchema.Where((Expression<Func<ParityRow, bool>>)row.Lambda);
        }
        catch (NotSupportedException)
        {
            return false;
        }

        return SqlServerFilters.RequireTaken(row.Filter!) is null;
    }

    private static bool Uses(SqlConnection server, string query)
    {
        try
        {
            server.Execute("SET SHOWPLAN_TEXT ON");
            server.Execute(query);
            return true;
        }
        catch (SqlException refused) when (refused.Number == 8622)
        {
            return false;
        }
        finally
        {
            server.Execute("SET SHOWPLAN_TEXT OFF");
        }
    }
}
