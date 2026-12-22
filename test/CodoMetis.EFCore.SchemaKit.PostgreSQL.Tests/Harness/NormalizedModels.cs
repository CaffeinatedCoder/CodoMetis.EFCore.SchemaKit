using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>A line of an order, with what an index's lambda may read.</summary>
public sealed class OrderLine
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string? Nick { get; set; }
    public int? Count { get; set; }
    public decimal? Price { get; set; }
    public bool Open { get; set; }
}

/// <summary>
/// Indexes whose lambda EF Core shortens, or casts, before it writes the query (issue 548): one of
/// each shape whose stored text moved with it, each over another expression, so that a plan that
/// names one says which the planner matched.
/// </summary>
public static class NormalizedModels
{
    public const string Pointless = "ix_line_pointless";
    public const string Shortened = "ix_line_shortened";
    public const string Priced = "ix_line_priced";
    public const string Settled = "ix_line_settled";
    public const string SettledByNull = "ix_line_settled_by_null";
    public const string Widened = "ix_line_widened";
    public const string Dropped = "ix_line_dropped";

    private static EntityTypeBuilder<OrderLine> Lines(ModelBuilder modelBuilder)
        => modelBuilder.Entity<OrderLine>().ToTable("order_lines");

    public sealed class Declared : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lines(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => (x.Code ?? "none").ToLower(), name: Pointless),
            pg.BTree(x => (x.Code + x.Nick) ?? "none", name: Shortened),
            pg.BTree(x => x.Price ?? 5m, name: Priced),
            pg.BTree(x => x.Id, where: x => x.Count != null && !(x.Count > 5), name: Settled),
            pg.BTree(x => x.Id, where: x => x.Nick == null || x.Nick != x.Code, name: SettledByNull),
            pg.BTree(x => x.Id, where: x => x.Code.Length > 5L, name: Widened),
            pg.BTree(x => x.Id, where: x => x.Open && x.Code != null, name: Dropped),
        ]);
    }

    /// <summary>The same without names, for the golden corpus: a default name is built from the expression's letters.</summary>
    public sealed class Unnamed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lines(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => (x.Code ?? "none").ToLower()),
            pg.BTree(x => (x.Code + x.Nick) ?? "none"),
            pg.BTree(x => x.Price ?? 5m),
            pg.BTree(x => x.Code, where: x => x.Count != null && !(x.Count > 5)),
            pg.BTree(x => x.Nick, where: x => x.Nick == null || x.Nick != x.Code),
            pg.BTree(x => x.Count, where: x => x.Code.Length > 5L),
            pg.BTree(x => x.Price, where: x => x.Open && x.Code != null),
        ]);
    }

    // ── What a snapshot of 11.0.0-preview.7 holds, and the model that declares the same lambda now ──

    /// <summary>The template the translator wrote for <c>x.Count != null &amp;&amp; !(x.Count &gt; 5)</c> until issue 548.</summary>
    public const string FormerCondition = "({Count} IS NOT NULL AND CASE WHEN {Count} > 5 THEN FALSE ELSE TRUE END)";

    public sealed class StoredBefore : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Lines(modelBuilder).DeclarePostgresUnchecked(
                [new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))]) { Name = Settled, Where = new Predicate(SqlTemplate.FromPlaceholders(FormerCondition)) }]);
    }

    public sealed class Now : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Lines(modelBuilder).DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Count != null && !(x.Count > 5), name: Settled)]);
    }
}
