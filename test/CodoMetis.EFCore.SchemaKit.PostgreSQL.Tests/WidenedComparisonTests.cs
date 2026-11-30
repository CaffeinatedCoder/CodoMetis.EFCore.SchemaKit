using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public sealed class Tally
{
    public int Id { get; set; }
    public int Count { get; set; }
    public short Small { get; set; }
    public byte Tiny { get; set; }
    public long Total { get; set; }
}

/// <summary>
/// A comparison of two integer types, where the compiler widens the narrower side (issue 125).
/// EF Core's query casts the column where the two types have different store types,
/// <c>"Count"::bigint = 5</c>, and PostgreSQL proves a query's predicate from a partial index's
/// only through the same cast: <c>"Count" = 5</c> served no query written with the same lambda.
/// The parity sweep holds every such row against EF Core's query; this holds one on the planner.
/// </summary>
[TestClass]
public sealed class WidenedComparisonTests
{
    internal sealed class Widened : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Tally>().ToTable("tallies").DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Id, where: x => x.Count == 5L, name: "ix_tally_count"),
                pg.BTree(x => x.Id, where: x => x.Small < x.Total, name: "ix_tally_small"),
                pg.BTree(x => x.Id, where: x => x.Tiny == 5ul, name: "ix_tally_tiny"),
                pg.BTree(x => x.Id, where: x => x.Small == 5, name: "ix_tally_promoted"),
            ]);
    }

    [TestMethod]
    public void A_widened_column_is_cast_where_its_store_type_is_another()
    {
        using var context = Contexts.Of<Widened>();
        var tally = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Tally))!;

        string Where(string name) => tally.FindDeclaration<PgIndex>(name)!.Where!.Template.ToString();

        Assert.AreEqual("CAST({Count} AS bigint) = 5", Where("ix_tally_count"));
        Assert.AreEqual("CAST({Small} AS bigint) < {Total}", Where("ix_tally_small"));
        Assert.AreEqual("CAST({Tiny} AS numeric(20,0)) = 5.0", Where("ix_tally_tiny"));

        // C#'s promotion of a short to int is no conversion to EF Core's query, and none here.
        Assert.AreEqual("{Small} = 5", Where("ix_tally_promoted"));
    }

    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void The_partial_index_serves_the_query_EF_Core_writes_for_the_widened_comparison()
    {
        using var database = new LiveDatabase();
        database.Create<Widened>();
        using var context = Contexts.Of<Widened>(database.ConnectionString);

        var query = context.Set<Tally>().Where(x => x.Count == 5L).Select(x => x.Id).ToQueryString();
        StringAssert.Contains(query, "::bigint", query);

        using var connection = database.Open();
        // An empty table is read in sequence whatever indexes it has; without that choice the plan says whether the index can serve the query.
        connection.Execute("SET enable_seqscan = off");
        StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), "ix_tally_count", query);
    }
}
