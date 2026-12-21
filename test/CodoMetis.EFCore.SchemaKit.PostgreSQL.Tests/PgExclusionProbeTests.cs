namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The design's probe for an exclusion constraint (<c>design/schemakit-api.md</c>, P2) and the
/// forms that start its elements (#257), compiled against the shipped assembly with nothing
/// suppressed: a draft of equality elements is no constraint's elements, however it was started,
/// and its twin, which differs in the one thing, compiles. <c>DayRange</c> stands for a range of
/// another library: a type the typed <c>Overlaps</c> does not take.
/// </summary>
[TestClass]
public sealed class PgExclusionProbeTests
{
    private const string Model = """
        using System;
        using NpgsqlTypes;

        public readonly record struct DayRange(DateOnly From, DateOnly To);

        public sealed class Reservation
        {
            public int Id { get; set; }
            public int RoomId { get; set; }
            public int GuestId { get; set; }
            public DayRange Days { get; set; }
            public NpgsqlRange<DateOnly> Period { get; set; }
            public NpgsqlRange<DateOnly>? Hold { get; set; }
            public NpgsqlRange<DateOnly>[] Stays { get; set; } = [];
        }
        """;

    private static string Declares(string elements) => DeclaresAll($"pg.Exclusion({elements})");

    private static string DeclaresAll(string declarations) => $$"""
        using Microsoft.EntityFrameworkCore;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public static class Probe
        {
            public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Reservation>().DeclarePostgres(pg => [{{declarations}}]);
        }
        """;

    [TestMethod]
    // P2: elements that are all compared by "=" are a draft, which nothing takes.
    [DataRow("P2.exclusion-without-overlap", "pg.Equal(x => x.RoomId).Equal(x => x.GuestId).Overlaps(x => x.Period)", "pg.Equal(x => x.RoomId).Equal(x => x.GuestId)", "CS1503")]
    // #257: the elements begin with an operator of one's own, alone and before an equality element.
    [DataRow("range-alone", """pg.WithUncheckedOperator(x => x.Days, "&&")""", "pg.Equal(x => x.Days)", "CS1503")]
    [DataRow("range-first", """pg.WithUncheckedOperator(x => x.Days, "&&").Equal(x => x.RoomId)""", "pg.Equal(x => x.Days).Equal(x => x.RoomId)", "CS1503")]
    [DataRow("range-after", """pg.Equal(x => x.RoomId).WithUncheckedOperator(x => x.Days, "&&")""", "pg.Equal(x => x.RoomId)", "CS1503")]
    // The typed form still takes Npgsql's ranges alone: the starting form is the way for any other operand.
    [DataRow("typed-overlaps-of-another-type", """pg.WithUncheckedOperator(x => x.Days, "&&")""", "pg.Overlaps(x => x.Days)", "CS0411")]
    // The operator is said, as text: no form takes an element without one.
    [DataRow("no-operator", """pg.WithUncheckedOperator(x => x.Days, "-|-")""", "pg.WithUncheckedOperator(x => x.Days)", "CS7036")]
    public void Elements_that_are_no_exclusion_constraints_do_not_compile(string probe, string allowed, string forbidden, string diagnostic)
    {
        var compiles = ConsumerCompileTests.Compile(Model, Declares(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var refused = ConsumerCompileTests.Compile(Model, Declares(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.IsTrue(refused.All(d => d.Id == diagnostic), $"{probe}:\n{string.Join("\n", refused)}");
    }

    /// <summary>
    /// Issue 347: an SP-GiST index has one column, and PostgreSQL backs an exclusion constraint
    /// with it only where the column's operator is not <c>=</c>. The factory takes one range: a
    /// second element, an element compared by <c>=</c>, a multirange (SP-GiST has no operator
    /// class for one) and a type the typed <c>Overlaps</c> does not take do not compile.
    /// </summary>
    [TestMethod]
    [DataRow("spgist.second-range", """pg.SpGistExclusion(x => x.Period, where: x => x.RoomId > 0, deferral: Deferral.InitiallyDeferred, name: "ex_sp")""", "pg.SpGistExclusion(x => x.Period, x => x.Hold)", "CS0029,CS1662")]
    [DataRow("spgist.two-elements", "pg.SpGistExclusion(x => x.Period)", "pg.SpGistExclusion(pg.Overlaps(x => x.Period).Equal(x => x.RoomId))", "CS0411")]
    [DataRow("spgist.equality-element", "pg.SpGistExclusion(x => x.Period)", "pg.SpGistExclusion(x => x.RoomId)", "CS0411")]
    [DataRow("spgist.equality-draft", "pg.SpGistExclusion(x => x.Hold)", "pg.SpGistExclusion(pg.Equal(x => x.RoomId))", "CS0411")]
    [DataRow("spgist.multirange", """pg.Exclusion(pg.Overlaps(x => x.Stays))""", "pg.SpGistExclusion(x => x.Stays)", "CS0411")]
    [DataRow("spgist.another-librarys-range", "pg.SpGistExclusion(x => x.Period)", "pg.SpGistExclusion(x => x.Days)", "CS0411")]
    public void An_SP_GiST_constraint_has_one_range_and_nothing_else_compiles(string probe, string allowed, string forbidden, string diagnostics)
    {
        var compiles = ConsumerCompileTests.Compile(Model, DeclaresAll(allowed));
        Assert.AreEqual(0, compiles.Count, $"{probe}, the allowed twin:\n{string.Join("\n", compiles)}");

        var refused = ConsumerCompileTests.Compile(Model, DeclaresAll(forbidden));
        Assert.IsTrue(refused.Count > 0, $"{probe} compiles: {forbidden}");
        Assert.AreEqual(diagnostics, string.Join(",", refused.Select(d => d.Id).Distinct().Order(StringComparer.Ordinal)), $"{probe}:\n{string.Join("\n", refused)}");
    }
}
