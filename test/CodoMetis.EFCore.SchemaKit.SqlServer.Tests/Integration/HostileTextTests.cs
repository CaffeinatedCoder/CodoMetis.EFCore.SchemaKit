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

    private const string BreakInALiteral = "#539: the idempotent script indents the line inside the literal, as it did for 5.x";

    // What stays the server's to refuse, or is another rule's: with its reason, and off the list when it is no longer so.
    private static (HostileOutcome, string?) Expected(HostileText text, HostileSlot slot)
    {
        // A key and a carried column are one property: anything else is refused where it is written.
        if (slot.Shape == HostileSlots.Path) return (text.Sql(slot.Shape) == "{Rank}" ? HostileOutcome.Applied : HostileOutcome.Refused, null);

        if (slot.IsValue)
        {
            var value = text.Sql(slot.Shape);
            // The provider writes a line break as a function, of which SQL Server takes no filter (SK3002). In a name it is SK3005 (#658).
            return value.AsSpan().ContainsAny('\r', '\n') ? (HostileOutcome.Refused, null)
                // SK3006 (#541): EF Core's code does not carry it, and neither a filter nor a name has another way to say it.
                : value.AsSpan().ContainsAny('\u0085', '\u2028', '\u2029') ? (HostileOutcome.Refused, null)
                : (HostileOutcome.Applied, null);
        }

        return text.Name switch
        {
            // Nothing SchemaKit writes behind it closes the comment, and no option is lost.
            HostileText.OpenBlockComment => (HostileOutcome.RefusedByTheServer, "113"),
            // A literal without an end.
            HostileText.OddQuote => (HostileOutcome.RefusedByTheServer, "105"),
            // SQL Server has no dollar quote.
            _ when text.Name.StartsWith(HostileText.DollarQuote, StringComparison.Ordinal) => (HostileOutcome.RefusedByTheServer, "126 102"),
            // The terminator stays, since a backslash may escape the quote on another database (#657), and the
            // server refuses what stands behind it, an option or a parenthesis. With neither the index is there.
            HostileText.BackslashAheadOfATerminator when slot.Name != HostileSlots.WithNothingBehind => (HostileOutcome.RefusedByTheServer, "102"),
            HostileText.BreakInALiteral when slot.Stored is null => (HostileOutcome.Refused, null),
            HostileText.BreakInALiteral => (HostileOutcome.Broken, BreakInALiteral),
            _ when slot.Stored is null && text.Name.StartsWith(HostileText.EndsALineOfCSharp, StringComparison.Ordinal) => (HostileOutcome.Refused, null),
            // 5.x's scan was turned round, and what it left is read as it was (#547, #558). Behind a name the
            // index is the one of that reading, over another text; behind a comment it left a path in
            // braces, and its statement was refused as this one is.
            HostileText.NameAheadOfBraces when slot.Stored is not null => (HostileOutcome.Broken, "the index 5.x built compares with another text (#558)"),
            _ when text.TurnsAScanRoundThatReadsNoComment && slot.Stored is not null => (HostileOutcome.RefusedByTheServer, "102"),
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
