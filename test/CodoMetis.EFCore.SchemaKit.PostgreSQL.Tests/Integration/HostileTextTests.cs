using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// SQL written by hand in every slot of the package, on every way a migration is applied (#546).
/// Each cell is one of two things: every way leaves the object the same SQL said plainly leaves,
/// or the model is refused before a migration exists and a snapshot that holds it can be left. A
/// text that is accepted, scaffolded and then fails at apply, or builds another object, is what
/// the grid is there to find.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HostileTextTests
{
    private static PgHostileGrid? s_grid;

    [ClassCleanup]
    public static void Drop() => s_grid?.Dispose();

    // What stays the server's to refuse, or is another rule's: with its reason, and off the list when it is no longer so.
    private static (HostileOutcome, string?) Expected(HostileText text, HostileSlot slot)
    {
        var declared = slot.Declared is not null;

        // A carried column is one property: anything else is refused where it is written.
        if (slot.Shape == HostileSlots.Path) return (text.Sql(slot.Shape) == "{RoleId}" ? HostileOutcome.Applied : HostileOutcome.Refused, null);

        return text.Name switch
        {
            HostileText.OpenBlockComment => (HostileOutcome.Broken, "nothing SchemaKit writes behind it closes the comment, and no part of a statement is lost: 42601 on every way"),
            HostileText.OddQuote => (HostileOutcome.Broken, "a literal without an end, 42601 on every way"),
            HostileText.BreakInALiteral when declared => (HostileOutcome.Broken, "#514: the idempotent script indents the line inside the literal"),
            HostileText.BreakInALiteral => (HostileOutcome.Broken, "#539: the idempotent script indents the line inside the literal, as it did for 5.x"),
            HostileText.TerminatorAheadOfAComment => (HostileOutcome.Broken, "#557: a terminator that is not at the end is left, since only the server's grammar says whether it is one"),
            _ when text.TurnsAScanRoundThatReadsNoComment && slot.Stored is not null && slot.Name.EndsWith("filter", StringComparison.Ordinal)
                => (HostileOutcome.Broken, "5.x left the path in braces behind such a comment, and its statement was refused as this one is (42601): no database holds the object (#547)"),
            _ => (HostileOutcome.Applied, null),
        };
    }

    [TestMethod]
    [TestCategory("Integration")]
    [DynamicData(nameof(Texts))]
    public void A_text_leaves_the_same_object_on_every_way_or_is_refused_before_a_migration_exists(string name)
    {
        var text = HostileText.All.Single(text => text.Name == name);
        var wrong = (s_grid ??= new PgHostileGrid()).Run(text, HostileSlots.All, slot => Expected(text, slot));

        Assert.IsEmpty(wrong, $"{wrong.Count} of {HostileSlots.All.Count} slots:\n{string.Join("\n", wrong)}");
    }

    private static IEnumerable<object[]> Texts => HostileText.All.Select(text => new object[] { text.Name });

    /// <summary>A parameter that takes a lambda and has no slot is one the grid does not ask about.</summary>
    [TestMethod]
    public void Every_parameter_that_takes_a_lambda_has_a_slot()
        => Assert.IsEmpty(HostileGrid.WithoutASlot(typeof(PgSchema).Assembly, HostileSlots.All));
}
