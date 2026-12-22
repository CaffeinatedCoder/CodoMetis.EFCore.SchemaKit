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

    private const string NotCompiled = "#541: EF Core writes the character into the migration's code as it is, and the code does not compile";

    private const string ScriptsTagReason = "Npgsql writes an idempotent script's block between $EF$ and $EF$, and the tag in the text ends it";

    // What stays the server's to refuse, or is another rule's: with its reason, and off the list when it is no longer so.
    private static (HostileOutcome, string?) Expected(HostileText text, HostileSlot slot)
    {
        var declared = slot.Declared is not null;

        // A carried column is one property: anything else is refused where it is written.
        if (slot.Shape == HostileSlots.Path) return (text.Sql(slot.Shape) == "{RoleId}" ? HostileOutcome.Applied : HostileOutcome.Refused, null);

        // A value is whatever it is. Two things in one a way of applying changes or does not take.
        var sql = text.Sql(slot.Shape);
        if (slot.IsValue)
        {
            return sql.AsSpan().ContainsAny('\r', '\n') ? (HostileOutcome.Refused, null)
                : sql.AsSpan().ContainsAny('\u0085', '\u2028', '\u2029') ? (HostileOutcome.Broken, NotCompiled)
                : sql.Contains("$EF$", StringComparison.Ordinal) ? (HostileOutcome.Broken, ScriptsTagReason)
                : (HostileOutcome.Applied, null);
        }

        return text.Name switch
        {
            // Nothing SchemaKit writes behind it closes the comment, and no part of a statement is lost.
            HostileText.OpenBlockComment => (HostileOutcome.RefusedByTheServer, "42601"),
            // A literal without an end.
            HostileText.OddQuote => (HostileOutcome.RefusedByTheServer, "42601"),
            // SK4001 (#514): the idempotent script would indent the line inside the literal.
            HostileText.BreakInALiteral when declared => (HostileOutcome.Refused, null),
            HostileText.BreakInALiteral when slot.Stored is not null
                => (HostileOutcome.Broken, "the way back to a 5.x snapshot, by an idempotent script, which indents the line inside the literal"),
            // Beside a path in braces Sql.Raw takes no two dollar signs (#224).
            HostileText.ScriptsTag when declared => (HostileOutcome.Refused, null),
            HostileText.ScriptsTag => (HostileOutcome.Broken, ScriptsTagReason),
            _ when declared && text.Name.StartsWith(HostileText.EndsALineOfCSharp, StringComparison.Ordinal) => (HostileOutcome.Broken, NotCompiled),
            // 5.x's scan was turned round, and what it left is read as it was (#547, #558). Behind a name the
            // index is the one of that reading, over another text; behind a comment it left a path in
            // braces, and its statement was refused as this one is.
            HostileText.NameAheadOfBraces when slot.Stored is not null && slot.Name.EndsWith("filter", StringComparison.Ordinal)
                => (HostileOutcome.Broken, "the index 5.x built compares with another text (#558)"),
            _ when text.TurnsAScanRoundThatReadsNoComment && slot.Stored is not null && slot.Name.EndsWith("filter", StringComparison.Ordinal)
                => (HostileOutcome.RefusedByTheServer, "42601"),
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
