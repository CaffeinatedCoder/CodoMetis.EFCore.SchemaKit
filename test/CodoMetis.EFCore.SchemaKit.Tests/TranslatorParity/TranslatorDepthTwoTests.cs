using CodoMetis.EFCore.SchemaKit.Translation.Internal;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// The sweep at depth two (issue 548): every construct of the spelling's tables in every operand
/// slot of every construct, compared with EF Core's query for the same lambda. It is what holds the
/// steps the translator takes between a lambda and its SQL (<c>LambdaTranslator.Normalizing.cs</c>):
/// without them 2,492 distinct pairs of texts were two expressions to PostgreSQL's planner, each an
/// index no query written with its lambda used.
/// </summary>
/// <remarks>
/// A difference is excused by what it is and never by its row: by a rewrite PostgreSQL makes itself
/// (<see cref="PostgresCanonicalForm.DepthTwoRules" />), or by one of <see cref="DepthTwo.Accepted" />.
/// <c>TranslatorDepthTwoLiveTests</c> asks the planner about both.
/// </remarks>
[TestClass]
public sealed class TranslatorDepthTwoTests
{
    [TestMethod]
    [TestCategory("Nightly")]
    public void Every_construct_in_every_slot_of_every_construct_is_written_as_EF_Cores_query_writes_it()
    {
        var results = DepthTwo.Results;
        Console.WriteLine(string.Join(", ", results.GroupBy(row => row.Outcome).OrderBy(group => group.Key).Select(group => $"{group.Key}: {group.Count()}")));

        // Not hollow. Measured on 2026-12-22: 13,300 of some 16,000 rows; the others are refused where they are written, or accepted.
        Assert.IsGreaterThan(12000, results.Count(DepthTwo.IsOneExpression), "Rows that are one expression to PostgreSQL.");
        Assert.IsFalse(results.Any(row => row.Outcome is ParityOutcome.CrashedAtDeclaration or ParityOutcome.FailedAtMigrationsAdd),
            string.Join("\n", results.Where(row => row.Outcome is ParityOutcome.CrashedAtDeclaration or ParityOutcome.FailedAtMigrationsAdd).Take(10)));

        var differ = results.Where(row => row.NeedsWaiver && !DepthTwo.IsOneExpression(row) && DepthTwo.AcceptedAs(row) is null).ToList();
        Assert.IsEmpty(differ, $"{differ.Count} rows are another expression than EF Core's query has, and no accepted difference says why:\n\n" + string.Join("\n", differ.Take(40)));
    }

    [TestMethod]
    [TestCategory("Nightly")]
    public void Every_rule_and_every_accepted_difference_is_needed()
    {
        var differ = DepthTwo.Results.Where(row => row.Outcome == ParityOutcome.Differ).ToList();

        var classes = differ.Where(row => !DepthTwo.IsOneExpression(row)).GroupBy(row => DepthTwo.AcceptedAs(row)?.Name ?? "").ToDictionary(group => group.Key, group => group.Count());
        Console.WriteLine(string.Join("\n", classes.Select(one => $"{one.Value} rows: {one.Key}")));
        Assert.IsEmpty(DepthTwo.Accepted.Where(accepted => !accepted.ByTheServerAlone && !classes.ContainsKey(accepted.Name)).Select(accepted => accepted.Name).ToList(), "Accepted, and no row differs that way.");

        var needed = differ.Where(DepthTwo.IsOneExpression).SelectMany(DepthTwo.RulesNeeded).ToHashSet();
        Assert.AreEqual("", string.Join(", ", PostgresCanonicalForm.DepthTwoRules.Except(needed)), "Rules no row needs.");
    }

    /// <summary>The catalogue is run by the SQL Server package's tests too, which see no internal table, so it writes the operators out.</summary>
    [TestMethod]
    public void The_operators_of_the_catalogue_are_the_translators()
    {
        CollectionAssert.AreEquivalent(LambdaTranslator.ValueOperators.ToList(), DepthTwoTables.Values.Keys.ToList());
        CollectionAssert.AreEquivalent(LambdaTranslator.ComparisonOperators.Keys.ToList(), DepthTwoTables.Comparisons.Keys.ToList());
        CollectionAssert.AreEquivalent(LambdaTranslator.LogicalOperators.ToList(), DepthTwoTables.Logicals.Keys.ToList());
    }
}
