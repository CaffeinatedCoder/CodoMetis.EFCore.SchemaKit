using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// SQL written by hand in every slot of the package, on every way a migration is applied (#546).
/// Each cell is one of two things: every way leaves the index the same SQL said plainly leaves,
/// with its options, or the model is refused before a migration exists and a snapshot that holds
/// it can be left. The verifier has no word here: the package has no probe.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class HostileTextTests
{
    private static SqlServerHostileGrid? s_grid;

    [ClassCleanup]
    public static void Drop() => s_grid?.Dispose();

    // What stays the server's to refuse, or is another rule's: with its reason, and off the list when it is no longer so.
    private static (HostileOutcome, string?) Expected(HostileText text, HostileSlot slot)
    {
        // A key and a carried column are one property: anything else is refused where it is written.
        if (slot.Shape == HostileSlots.Path) return (text.Sql(slot.Shape) == "{Rank}" ? HostileOutcome.Applied : HostileOutcome.Refused, null);

        return text.Name switch
        {
            HostileText.OpenBlockComment => (HostileOutcome.Broken, "nothing SchemaKit writes behind it closes the comment, and no option is lost: Msg 113 on every way"),
            HostileText.OddQuote => (HostileOutcome.Broken, "a literal without an end, Msg 105 on every way"),
            HostileText.DollarQuote => (HostileOutcome.Broken, "SQL Server has no dollar quote: Msg 126 or 102 on every way"),
            HostileText.BreakInALiteral => (HostileOutcome.Broken, "#540: refused at the diff, and the way back to a snapshot that holds it is refused too"),
            // Behind it the constant ends, and nothing is lost.
            HostileText.TerminatorAheadOfAComment when !slot.Name.EndsWith("without options", StringComparison.Ordinal)
                => (HostileOutcome.Broken, "#557: a terminator that is not at the end is left, since only the server's grammar says whether it is one; Msg 102, where the options were lost without a word (#521)"),
            _ when text.TurnsAScanRoundThatReadsNoComment && slot.Stored is not null
                => (HostileOutcome.Broken, "5.x left the path in braces behind such a comment, and its statement was refused as this one is: no database holds the index (#547)"),
            _ => (HostileOutcome.Applied, null),
        };
    }

    [TestMethod]
    [TestCategory("Integration")]
    [DynamicData(nameof(Texts))]
    public void A_text_leaves_the_same_index_on_every_way_or_is_refused_before_a_migration_exists(string name)
    {
        var text = HostileText.All.Single(text => text.Name == name);
        var wrong = (s_grid ??= new SqlServerHostileGrid()).Run(text, HostileSlots.All, slot => Expected(text, slot));

        Assert.IsEmpty(wrong, $"{wrong.Count} of {HostileSlots.All.Count} slots:\n{string.Join("\n", wrong)}");
    }

    private static IEnumerable<object[]> Texts => HostileText.All.Select(text => new object[] { text.Name });

    /// <summary>A parameter that takes a lambda and has no slot is one the grid does not ask about.</summary>
    [TestMethod]
    public void Every_parameter_that_takes_a_lambda_has_a_slot()
        => Assert.IsEmpty(HostileGrid.WithoutASlot(typeof(SqlServerSchema).Assembly, HostileSlots.All));
}
