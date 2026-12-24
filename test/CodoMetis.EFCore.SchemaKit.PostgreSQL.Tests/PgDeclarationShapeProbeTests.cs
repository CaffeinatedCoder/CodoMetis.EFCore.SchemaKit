namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The design's probes P6, P8 and P9 (<c>design/schemakit-api.md</c>) for <see cref="PgIndex" />
/// and <see cref="PgExclusion" />, compiled against the shipped assembly with nothing suppressed
/// (#348): the shapes a consumer builds on, final from <c>11.0.0</c>. Each forbidden form beside an allowed
/// twin that differs in the one thing. P9's missing arm is in <c>PostgresProbeTests</c> of
/// <c>SchemaKit.ApiProbes</c>: the Roslyn this project compiles with (5.9) knows a closed type
/// and not that a switch over its cases is whole, which the SDK's compiler does.
/// </summary>
[TestClass]
public sealed class PgDeclarationShapeProbeTests
{
    private const string Model = """
        using System;
        using NpgsqlTypes;

        public sealed class Grant
        {
            public int Id { get; set; }
            public string Name { get; set; } = "";
            public NpgsqlRange<DateOnly> Period { get; set; }
        }
        """;

    private const string Usings = "using System; using Microsoft.EntityFrameworkCore; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n";

    private static string InAMethod(string statements) => Usings + $$"""
        public static class Probe
        {
            public static void Apply(ModelBuilder modelBuilder)
            {
                var grants = modelBuilder.Entity<Grant>();
                {{statements}}
            }
        }
        """;

    [TestMethod]
    // P6: a deferral is one of three values, and no number is one of them.
    [DataRow("P6.deferral-out-of-range",
        "grants.DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.Period), deferral: Deferral.InitiallyDeferred)]);",
        "grants.DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.Period), deferral: (Deferral)2)]);",
        "CS0030")]
    // P8: a declaration is a value, changed by `with` into another one, never in place.
    [DataRow("P8.no-mutation.index",
        "var index = PgSchema.For<Grant>().BTree(x => x.Name).Declaration; var named = index with { Name = \"ix_grants_name\" };",
        "var index = PgSchema.For<Grant>().BTree(x => x.Name).Declaration; index.Name = \"ix_grants_name\";",
        "CS8852")]
    [DataRow("P8.no-mutation.exclusion",
        "var constraint = PgSchema.For<Grant>().Exclusion(PgSchema.For<Grant>().Overlaps(x => x.Period)).Declaration; var named = constraint with { Name = \"ex_grants\" };",
        "var constraint = PgSchema.For<Grant>().Exclusion(PgSchema.For<Grant>().Overlaps(x => x.Period)).Declaration; constraint.Name = \"ex_grants\";",
        "CS8852")]
    public void A_declaration_written_otherwise_than_its_shape_allows_does_not_compile(string probe, string allowed, string forbidden, string diagnostic)
        => Assert_(probe, InAMethod(allowed), InAMethod(forbidden), diagnostic);

    [TestMethod]
    // P9: the cases of an index and of a constraint are the package's; a record of one's own is no case.
    [DataRow("P9.no-foreign-case.index",
        "public sealed record LtreeIndex(string Path);",
        "public sealed record LtreeIndex(ValueList<BTreeKey> Keys) : PgIndex;",
        "CS9382")]
    [DataRow("P9.no-foreign-case.exclusion",
        "public sealed record BrinExclusion(string Path);",
        "public sealed record BrinExclusion(ExclusionElement Element) : PgExclusion;",
        "CS9382")]
    public void A_case_of_ones_own_does_not_compile(string probe, string allowed, string forbidden, string diagnostic)
        => Assert_(probe, Usings + allowed, Usings + forbidden, diagnostic);

    private static void Assert_(string probe, string allowed, string forbidden, string diagnostic)
    {
        var compiles = ConsumerCompileTests.Compile(Model, allowed);
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var refused = ConsumerCompileTests.Compile(Model, forbidden);
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles");
        Assert.IsTrue(refused.Any(d => d.Id == diagnostic), $"{probe}:\n{string.Join("\n", refused)}");
    }
}
