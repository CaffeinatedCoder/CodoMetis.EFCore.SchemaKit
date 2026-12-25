using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A character at which C# ends a line and which EF Core's code for a migration has as it is is
/// refused at the diff, as <see cref="CharacterNotCarried" /> (#541): the migration would not
/// compile, which the kernel's <c>MigrationCodeTests</c> asks of every character, and SQL Server
/// has no other way to write it in an index.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerCharacterTests
{
    private static List<CharacterNotCarried> Refused(DbContext context) => [.. context.RefusedBothWays().Diagnostics.Cast<CharacterNotCarried>()];

    /// <summary>The id, the kind's name, the names of its details and its message are permanent once they ship.</summary>
    [TestMethod]
    public void The_finding_is_held_verbatim()
    {
        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag == "a\u2028b", name: "IX_tag")]);
        var finding = Refused(context).Single();

        Assert.AreEqual("SK3006", finding.Id);
        const string wayOut = "Compare with another value, or take the character out of the SQL of your own.";
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "Tickets", ["object"] = "SqlServer.Index nonclustered 'IX_tag' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket", ["character"] = "U+2028", ["wayOut"] = wayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            "SK3006: SqlServer.Index nonclustered 'IX_tag' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket on the table 'Tickets' holds the character U+2028. EF Core writes it into a migration as it is, " +
            "where it ends a line of C#, so the migration would not compile, and SQL Server has no other way to write it here. " + wayOut,
            finding.Message);

        using var otherwise = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag == "a b", name: "IX_tag")]);
        Assert.HasCount(1, otherwise.First().Sql());
    }

    /// <summary>Each of the three, in a value, in SQL by hand and in a comment of it, and two in one condition as two findings.</summary>
    [TestMethod]
    [DataRow("a\u0085b", "U+0085")]
    [DataRow("a\u2028b", "U+2028")]
    [DataRow("a\u2029b", "U+2029")]
    [DataRow("\u2029a\u0085b\u2029", "U+0085 U+2029")]
    public void Each_character_is_refused_once_wherever_the_condition_has_it(string text, string characters)
    {
        using var value = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag == text)]);
        using var byHand = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>($"{{Tag}} = N'{text}'"))]);
        using var comment = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>($"{{Tag}} = N'a' -- {text}"))]);

        foreach (var context in new[] { value, byHand, comment })
            Assert.AreEqual(characters, string.Join(" ", Refused(context).Select(finding => finding.Character)));
    }

    /// <summary>A name is asked as well: the index's own, its table's, a key's and a carried column's.</summary>
    [TestMethod]
    public void A_character_in_a_name_is_refused_with_the_name_as_the_way_out()
    {
        using var index = Tickets.Declaring(ss => [ss.Clustered(x => x.QueueId, name: "CX\u2028")], tickets => tickets.HasKey(x => x.Id).IsClustered(false));
        using var table = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, name: "IX")], tickets => tickets.ToTable("Tick\u2028ets"));
        using var schema = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, name: "IX")], tickets => tickets.ToTable("Tickets", "a\u2028b"));
        using var key = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, name: "IX")], tickets => tickets.Property(x => x.QueueId).HasColumnName("Queue\u2028"));
        using var carried = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, include: [x => x.Tag], name: "IX")], tickets => tickets.Property(x => x.Tag).HasColumnName("Tag\u2028"));

        foreach (var context in new[] { index, table, schema, key, carried })
        {
            var finding = Refused(context).Single();
            Assert.AreEqual("U+2028", finding.Character);
            StringAssert.StartsWith(finding.WayOut, "Take the character out of the name");
        }
    }

    /// <summary>A snapshot that holds one, which only an edit by hand of its migration made, is read on either side of a diff.</summary>
    [TestMethod]
    public void A_snapshot_with_such_a_character_is_read_both_ways()
    {
        using var before = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag == "a\u2028b", name: "IX_old")]);
        using var now = Tickets.Bare();
        var snapshot = before.WrittenSnapshot();
        var differ = now.GetService<IMigrationsModelDiffer>();

        CollectionAssert.AreEqual(new[] { "DROP INDEX [IX_old] ON [Tickets];" }, differ.GetDifferences(snapshot, now.Relational()).Sql());
        CollectionAssert.AreEqual(
            new[] { "EXEC(N'CREATE NONCLUSTERED INDEX [IX_old] ON [Tickets] ([QueueId]) WHERE [Tag] = N''a\u2028b''');" },
            differ.GetDifferences(now.Relational(), snapshot).Sql());
    }
}
