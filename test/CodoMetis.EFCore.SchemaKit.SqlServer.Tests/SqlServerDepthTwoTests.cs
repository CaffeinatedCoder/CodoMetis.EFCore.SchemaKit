using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The sweep at depth two (issue 548) with this package's spelling: every construct of its tables in
/// every operand slot of every construct, against the query EF Core's SQL Server provider writes for
/// the same lambda. The kernel's twin is <c>TranslatorDepthTwoTests</c>, over PostgreSQL's spelling;
/// what is the kernel's to write is held on both, and a difference is excused by what it is and
/// never by its row.
/// </summary>
[TestClass]
public sealed class SqlServerDepthTwoTests
{
    [TestMethod]
    public void Every_construct_in_every_slot_of_every_construct_is_written_as_EF_Cores_query_writes_it()
    {
        var results = DepthTwoSweep.Results;
        var alike = results.Count(DepthTwoSweep.IsOneExpression);
        Console.WriteLine($"{results.Count} rows: {results.Count(row => row.Agree)} are one text, {alike - results.Count(row => row.Agree)} one condition, {results.Count(row => row.Refused is not null)} refused");

        // Not hollow. Measured on 2026-12-22: 11,200 of some 16,000 rows.
        Assert.IsGreaterThan(10000, alike, "Rows that are one expression.");
        Assert.IsEmpty(results.Where(row => row.Refused is null && row.EfCore is null).ToList(), "EF Core has a query for every lambda the package takes.");

        var differ = results.Where(row => row.Refused is null && !DepthTwoSweep.IsOneExpression(row) && !DepthTwoSweep.Accepted.Any(accepted => accepted.Has(row))).ToList();
        Assert.IsEmpty(differ, $"{differ.Count} rows are another expression than EF Core's query has, and no accepted difference says why:\n\n" + string.Join("\n", differ.Take(40)));
    }

    [TestMethod]
    public void Every_accepted_difference_is_needed()
    {
        var differ = DepthTwoSweep.Results.Where(row => row.Refused is null && !DepthTwoSweep.IsOneExpression(row)).ToList();
        var classes = differ.GroupBy(row => DepthTwoSweep.Accepted.FirstOrDefault(accepted => accepted.Has(row))?.Name ?? "").ToDictionary(group => group.Key, group => group.Count());

        Console.WriteLine(string.Join("\n", classes.Select(one => $"{one.Value} rows: {one.Key}")));
        Assert.AreEqual("", string.Join(", ", DepthTwoSweep.Accepted.Select(accepted => accepted.Name).Where(name => !classes.ContainsKey(name))), "Accepted, and no row differs that way.");
    }
}
