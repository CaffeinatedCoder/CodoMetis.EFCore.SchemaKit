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
        }
        """;

    private static string Declares(string elements) => $$"""
        using Microsoft.EntityFrameworkCore;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;

        public static class Probe
        {
            public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Reservation>().DeclarePostgres(pg => [pg.Exclusion({{elements}})]);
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
}
