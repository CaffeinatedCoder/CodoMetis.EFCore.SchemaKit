using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A line break in a name of an index's statement is refused at the diff, as <see cref="TextNotCarried" />,
/// whether the statement is inside <c>EXEC</c> or not (#658): the ways a migration is applied give the
/// database another name each (<c>SqlServerLineBreakLiveTests</c>).
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerLineBreakTests
{
    public static IEnumerable<object[]> Names => from place in LineBreakNames.All from name in new[] { "a\nb", "a\r\nb", "a\rb" } select new object[] { place, name };

    [TestMethod, DynamicData(nameof(Names))]
    public void A_line_break_in_a_name_is_refused_on_either_side_of_a_diff(string place, string name)
    {
        using var context = LineBreakNames.Of(place, name);
        var finding = (TextNotCarried)context.RefusedBothWays().Diagnostics.Single();

        Assert.AreEqual("SK3005", finding.Id);
        StringAssert.StartsWith(finding.WayOut, "Keep the string or the name on one line.");
        StringAssert.Contains(finding.Statement, name);
        StringAssert.Contains(finding.Message, $"{finding.Reason} {finding.WayOut}");

        using var onOneLine = LineBreakNames.Of(place, "a b");
        Assert.IsNotEmpty(onOneLine.First().Sql());
    }

    /// <summary>
    /// What the message says to do is all there is to do: a string or a name on one line has no
    /// backslash ahead of a line break and no line that is GO.
    /// </summary>
    [TestMethod]
    [DataRow("a\\\nb")]
    [DataRow("a\nGO\nb")]
    public void A_line_break_in_a_quote_is_the_reason_that_is_said(string text)
    {
        using var name = LineBreakNames.Of(LineBreakNames.Nonclustered, text);
        using var literal = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>($"{{Tag}} = N'{text}'"))]);

        foreach (var context in new[] { name, literal })
            StringAssert.Contains(((TextNotCarried)context.RefusedBothWays().Diagnostics.Single()).WayOut, "Keep the string or the name on one line.");
    }

    /// <summary>
    /// A snapshot of an earlier version that holds one is left and gone back to. To give the index
    /// another name is a drop and a create: the provider writes a text with a line break as a
    /// <c>CONCAT</c>, which <c>sp_rename</c> does not take.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_line_break_in_an_indexs_name_is_read_both_ways()
    {
        using var before = LineBreakNames.Of(LineBreakNames.Nonclustered, "a\nb");
        using var bare = Tickets.Bare(tickets => tickets.HasKey(x => x.Id).IsClustered(false));
        using var renamed = LineBreakNames.Of(LineBreakNames.Nonclustered, "IX_a");
        var snapshot = before.WrittenSnapshot();
        const string drop = "DROP INDEX [a\nb] ON [Tickets];", create = "CREATE NONCLUSTERED INDEX [a\nb] ON [Tickets] ([QueueId]);";

        CollectionAssert.AreEqual(new[] { drop }, Up(bare));
        CollectionAssert.AreEqual(new[] { create }, Down(bare));
        CollectionAssert.AreEqual(new[] { drop, "CREATE NONCLUSTERED INDEX [IX_a] ON [Tickets] ([QueueId]);" }, Up(renamed));
        CollectionAssert.AreEqual(new[] { "DROP INDEX [IX_a] ON [Tickets];", create }, Down(renamed));

        List<string> Up(DbContext now) => now.GetService<IMigrationsModelDiffer>().GetDifferences(snapshot, now.Relational()).Sql();
        List<string> Down(DbContext now) => now.GetService<IMigrationsModelDiffer>().GetDifferences(now.Relational(), snapshot).Sql();
    }
}
