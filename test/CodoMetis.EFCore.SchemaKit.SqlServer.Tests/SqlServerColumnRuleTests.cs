using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// A column an index does not carry, <see cref="CarriedColumnNotTaken" />, and an option of an index
/// that a column of its table rules out, <see cref="OptionNotTaken" />, are refused at the diff
/// (#559), without a server. The server's word for every type and option is
/// <see cref="Integration.TakenGridLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerColumnRuleTests
{
    private static TicketDb Of(Action<EntityTypeBuilder<Ticket>> configure, params Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>>[] declared) => Tickets.Of(modelBuilder =>
    {
        var tickets = Tickets.Table(modelBuilder);
        tickets.HasKey(x => x.Id).IsClustered(false);
        tickets.Property(x => x.Tag).IsRequired(false);
        configure(tickets);
        foreach (var declare in declared) tickets.DeclareSqlServer(ss => [declare(ss)]);
    });

    private static void Typed(EntityTypeBuilder<Ticket> tickets, string type) => tickets.Property(x => x.Tag).HasColumnType(type).Metadata.SetMaxLength(null);

    private static void Taken(Action<EntityTypeBuilder<Ticket>> configure, params Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>>[] declared)
    {
        using var context = Of(configure, declared);
        Assert.HasCount(declared.Length, context.First().Sql());
    }

    /// <summary>
    /// A <c>text</c>, an <c>ntext</c> and an <c>image</c> are carried by no index (Msg 1999), under each
    /// name SQL Server has for them. The type that holds the same is, and so is a computed column
    /// the server alone knows the type of. The id, the names of the details and the message are
    /// permanent once they ship.
    /// </summary>
    [TestMethod]
    public void A_text_an_index_carries_is_refused_at_the_diff()
    {
        using var context = Of(tickets => Typed(tickets, "ntext"), ss => ss.Nonclustered(x => x.Rank, include: [x => x.Tag], name: "IX_rank"));
        var finding = Assert.IsInstanceOfType<CarriedColumnNotTaken>(context.RefusedBothWays().Diagnostics.Single());

        Assert.AreEqual("SK3007", finding.Id);
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "Tickets",
                ["index"] = "SqlServer.Index nonclustered 'IX_rank' on Ticket",
                ["property"] = "Tag",
                ["storeType"] = "ntext",
                ["wayOut"] = finding.WayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            "SK3007: 'Tag' is a carried column of SqlServer.Index nonclustered 'IX_rank' on Ticket on the table 'Tickets', and its column has the type 'ntext', " +
            "which SQL Server carries in no index (Msg 1999). " + finding.WayOut,
            finding.Message);

        foreach (var type in new[] { "TEXT", "national text" })
        {
            using var other = Of(tickets => Typed(tickets, type), ss => ss.Nonclustered(x => x.Rank, include: [x => x.Tag], name: "IX_rank"));
            Assert.AreEqual(type, Assert.IsInstanceOfType<CarriedColumnNotTaken>(other.RefusedBothWays().Diagnostics.Single()).StoreType);
        }

        Taken(tickets => Typed(tickets, "nvarchar(max)"), ss => ss.Nonclustered(x => x.Rank, include: [x => x.Tag], name: "IX_rank"));
        Taken(tickets => { Typed(tickets, "ntext"); tickets.Property(x => x.Tag).HasComputedColumnSql("[Title]"); }, ss => ss.Nonclustered(x => x.Rank, include: [x => x.Tag], name: "IX_rank"));
        Taken(tickets => { Typed(tickets, "ntext"); tickets.ToTable("Tickets", table => table.ExcludeFromMigrations()); }, ss => ss.Nonclustered(x => x.Rank, include: [x => x.Tag], name: "IX_rank"));
    }

    /// <summary>
    /// A compression of rows or pages beside a sparse column (Msg 10622), of either kind of index and
    /// also where the index does not read the column. Without one, with <c>Compression.None</c> and
    /// where nothing is sparse the index is taken.
    /// </summary>
    [TestMethod]
    public void A_compression_on_a_table_with_a_sparse_column_is_refused_at_the_diff()
    {
        static void Sparse(EntityTypeBuilder<Ticket> tickets) => tickets.Property(x => x.Tag).IsSparse();

        using var context = Of(Sparse,
            ss => ss.Nonclustered(x => x.Rank, compression: Compression.Page, name: "IX_rank"),
            ss => ss.Clustered(x => x.QueueId, compression: Compression.Row, name: "CX_queue"));
        var findings = context.RefusedBothWays().Diagnostics.Select(finding => Assert.IsInstanceOfType<OptionNotTaken>(finding)).ToList();
        CollectionAssert.AreEquivalent(new[] { "DATA_COMPRESSION = PAGE", "DATA_COMPRESSION = ROW" }, findings.Select(finding => finding.Option).ToList());

        var page = findings.Single(finding => finding.Option.EndsWith("PAGE", StringComparison.Ordinal));
        Assert.AreEqual("SK3008", page.Id);
        CollectionAssert.AreEqual(
            new Dictionary<string, string>
            {
                ["table"] = "Tickets",
                ["index"] = "SqlServer.Index nonclustered 'IX_rank' on Ticket",
                ["option"] = "DATA_COMPRESSION = PAGE",
                ["column"] = "Tag",
                ["wayOut"] = page.WayOut,
            }.ToList(),
            page.Details.ToList());
        Assert.AreEqual(
            "SK3008: SqlServer.Index nonclustered 'IX_rank' on Ticket on the table 'Tickets' is declared with DATA_COMPRESSION = PAGE, " +
            "and SQL Server does not build it so on a table with the column 'Tag'. " + page.WayOut,
            page.Message);

        Taken(Sparse, ss => ss.Nonclustered(x => x.Rank, name: "IX_rank"), ss => ss.Clustered(x => x.QueueId, compression: Compression.None, name: "CX_queue"));
        Taken(_ => { }, ss => ss.Nonclustered(x => x.Rank, compression: Compression.Page, name: "IX_rank"));
        Taken(tickets => { Sparse(tickets); tickets.ToTable("Tickets", table => table.ExcludeFromMigrations()); }, ss => ss.Nonclustered(x => x.Rank, compression: Compression.Page, name: "IX_rank"));
    }

    /// <summary>A clustered index is built with <c>ONLINE = ON</c> on no table with a <c>text</c>, an <c>ntext</c> or an <c>image</c> (Msg 2725), and a nonclustered one is.</summary>
    [TestMethod]
    public void An_online_build_of_a_clustered_index_beside_a_text_is_refused_at_the_diff()
    {
        static void Text(EntityTypeBuilder<Ticket> tickets) => Typed(tickets, "text");

        using var context = Of(Text, ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));
        var finding = Assert.IsInstanceOfType<OptionNotTaken>(context.RefusedBothWays().Diagnostics.Single());
        Assert.AreEqual(("ONLINE = ON", "Tag"), (finding.Option, finding.Column));
        StringAssert.Contains(finding.WayOut, "online:");

        Taken(Text, ss => ss.Clustered(x => x.Rank, name: "CX_rank"), ss => ss.Nonclustered(x => x.QueueId, online: true, name: "IX_queue"));
        Taken(tickets => Typed(tickets, "nvarchar(max)"), ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));
    }

    /// <summary>
    /// A model that two ordinary migrations reach is refused as one that a first migration would
    /// bring (decided by the maintainer on 2026-12-22): the clustered index is built online, and the
    /// <c>text</c> column comes later, which the server takes
    /// (<c>The_server_takes_a_text_beside_an_index_built_online_and_builds_the_index_no_more</c>). The
    /// check reads the model and not the migration, as <see cref="SecondClusteredIndex" /> does. Up,
    /// Down and the verifier say the same, a snapshot that holds the model is left, and the way
    /// out is no migration of the index.
    /// </summary>
    [TestMethod]
    public void A_model_reached_in_two_migrations_is_refused_and_the_way_out_writes_nothing_for_the_index()
    {
        static TicketDb Step(bool online, bool text) => Tickets.Of(modelBuilder =>
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.HasKey(x => x.Id).IsClustered(false);
            if (text) tickets.Property(x => x.Tag).HasColumnType("text").Metadata.SetMaxLength(null);
            else tickets.Ignore(x => x.Tag);
            tickets.DeclareSqlServer(ss => [ss.Clustered(x => x.Rank, online: online, name: "CX_rank")]);
        });

        using var first = Step(online: true, text: false);
        using var second = Step(online: true, text: true);
        using var wayOut = Step(online: false, text: true);
        Assert.HasCount(1, first.First().Sql());

        var differ = second.GetService<IMigrationsModelDiffer>();
        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(first.Relational(), second.Relational()));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(second.Relational(), first.Relational()));
        var verified = Assert.ThrowsExactly<SchemaValidationException>(() => second.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
        Assert.AreEqual(("ONLINE = ON", "Tag"), (((OptionNotTaken)up.Diagnostics.Single()).Option, ((OptionNotTaken)up.Diagnostics.Single()).Column));
        Assert.AreEqual(up.Message, down.Message);
        Assert.AreEqual(up.Message, verified.Message);

        // From the model before, and from a snapshot that has the refused one already.
        var leaving = wayOut.GetService<IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(new[] { nameof(AddColumnOperation) }, leaving.GetDifferences(first.Relational(), wayOut.Relational()).Shape());
        CollectionAssert.AreEqual(Array.Empty<string>(), leaving.GetDifferences(second.Relational(), wayOut.Relational()).Shape());
        CollectionAssert.AreEqual(Array.Empty<string>(), leaving.GetDifferences(wayOut.Relational(), second.Relational()).Shape());
    }
}
