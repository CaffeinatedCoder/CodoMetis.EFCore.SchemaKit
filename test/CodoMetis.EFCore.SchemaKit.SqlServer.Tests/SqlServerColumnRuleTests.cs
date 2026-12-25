using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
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
                ["object"] = "SqlServer.Index nonclustered 'IX_rank' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket",
                ["property"] = "Tag",
                ["storeType"] = "ntext",
                ["wayOut"] = finding.WayOut,
            }.ToList(),
            finding.Details.ToList());
        Assert.AreEqual(
            "SK3007: 'Tag' is a carried column of SqlServer.Index nonclustered 'IX_rank' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket on the table 'Tickets', and its column has the type 'ntext', " +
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
                ["object"] = "SqlServer.Index nonclustered 'IX_rank' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket",
                ["option"] = "DATA_COMPRESSION = PAGE",
                ["column"] = "Tag",
                ["wayOut"] = page.WayOut,
            }.ToList(),
            page.Details.ToList());
        Assert.AreEqual(
            "SK3008: SqlServer.Index nonclustered 'IX_rank' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Ticket on the table 'Tickets' is declared with DATA_COMPRESSION = PAGE, " +
            "and SQL Server does not build it so on a table with the column 'Tag'. " + page.WayOut,
            page.Message);

        Taken(Sparse, ss => ss.Nonclustered(x => x.Rank, name: "IX_rank"), ss => ss.Clustered(x => x.QueueId, compression: Compression.None, name: "CX_queue"));
        Taken(_ => { }, ss => ss.Nonclustered(x => x.Rank, compression: Compression.Page, name: "IX_rank"));
        Taken(tickets => { Sparse(tickets); tickets.ToTable("Tickets", table => table.ExcludeFromMigrations()); }, ss => ss.Nonclustered(x => x.Rank, compression: Compression.Page, name: "IX_rank"));
    }

    /// <summary>
    /// A clustered index is built with <c>ONLINE = ON</c> on no table with a <c>text</c>, an
    /// <c>ntext</c> or an <c>image</c> (Msg 2725), and beside the other types no key has only where the
    /// transaction has written nothing before (Msg 10635, #585). A nonclustered one is built online
    /// beside each.
    /// </summary>
    [TestMethod]
    [DataRow("text"), DataRow("NVARCHAR(MAX)"), DataRow("nvarchar ( max )"), DataRow("varchar(max)"), DataRow("varbinary(max)"), DataRow("xml"), DataRow("geography"), DataRow("geometry")]
    public void An_online_build_of_a_clustered_index_beside_a_large_column_is_refused_at_the_diff(string type)
    {
        void Text(EntityTypeBuilder<Ticket> tickets) => Typed(tickets, type);

        using var context = Of(Text, ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));
        var finding = Assert.IsInstanceOfType<OptionNotTaken>(context.RefusedBothWays().Diagnostics.Single());
        Assert.AreEqual(("ONLINE = ON", "Tag"), (finding.Option, finding.Column));
        StringAssert.Contains(finding.WayOut, "online:");

        Taken(Text, ss => ss.Clustered(x => x.Rank, name: "CX_rank"), ss => ss.Nonclustered(x => x.QueueId, online: true, name: "IX_queue"));
        Taken(tickets => { Text(tickets); tickets.ToTable("Tickets", table => table.ExcludeFromMigrations()); }, ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));
        Taken(tickets => { Text(tickets); tickets.Property(x => x.Tag).HasComputedColumnSql("[Title]"); }, ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));
    }

    /// <summary>What the diff passes, and the server refuses: <c>WaysOutLiveTests.A_large_column_the_model_does_not_show_is_the_servers_to_refuse</c>.</summary>
    [TestMethod, DataRow("[nvarchar](max)"), DataRow("sys.geography"), DataRow("Long")]
    public void A_type_that_does_not_show_what_it_is_is_left_to_the_server(string type)
        => Taken(tickets => Typed(tickets, type), ss => ss.Clustered(x => x.Rank, online: true, name: "CX_rank"));

    private static ModelOf Model(Action<ModelBuilder> build, IModel? snapshot = null)
        => Leaving.Context(options => options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()), build, snapshot);

    private static OptionNotTaken Refused(Action<ModelBuilder> build)
    {
        using var context = Model(build);
        return Assert.IsInstanceOfType<OptionNotTaken>(
            Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context))).Diagnostics.Single());
    }

    /// <summary>A clustered index built online, on an entity type whose key is none.</summary>
    private static void Online<TEntity>(ModelBuilder modelBuilder) where TEntity : class, IRanked
    {
        modelBuilder.Entity<TEntity>().HasKey(x => x.Id).IsClustered(false);
        modelBuilder.Entity<TEntity>().DeclareSqlServer(ss => [ss.Clustered(x => x.Rank, online: true, name: "CX_rank")]);
    }

    private interface IRanked
    {
        int Id { get; }
        int Rank { get; }
    }

    private sealed class Shelf : IRanked
    {
        public int Id { get; set; }
        public int Rank { get; set; }
        public string Body { get; set; } = "";
        public string Aside { get; set; } = "";
        public Label Label { get; set; } = new();
    }

    private sealed class Label
    {
        public string Text { get; set; } = "";
    }

    private class Vessel : IRanked
    {
        public int Id { get; set; }
        public int Rank { get; set; }
    }

    private sealed class Tug : Vessel
    {
        public int Power { get; set; }
    }

    private sealed class Barge : Vessel
    {
        public string Cargo { get; set; } = "";
    }

    private static void Shelves(ModelBuilder modelBuilder, bool body, bool aside, Action<EntityTypeBuilder<Shelf>>? label = null)
    {
        var shelves = modelBuilder.Entity<Shelf>().ToTable("shelves");
        if (!body) shelves.Property(x => x.Body).HasMaxLength(40);
        if (!aside) shelves.Property(x => x.Aside).HasMaxLength(40);
        if (label is null) shelves.Ignore(x => x.Label);
        else label(shelves);
        Online<Shelf>(modelBuilder);
    }

    /// <summary>
    /// The columns nobody states a type for: a string without a length, and the one a JSON document
    /// is kept in, which is no property's. With a length the index is taken.
    /// </summary>
    [TestMethod]
    public void A_string_without_a_length_and_a_document_are_large_columns_too()
    {
        Assert.AreEqual(("shelves", "Body"), At(Refused(m => Shelves(m, body: true, aside: false))));
        Assert.AreEqual(("shelves", "Label"), At(Refused(m => Shelves(m, body: false, aside: false, shelves => shelves.ComplexProperty(x => x.Label, label => label.ToJson())))));

        using var taken = Model(m => Shelves(m, body: false, aside: false));
        Assert.HasCount(1, taken.GetService<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(taken)).OfType<SqlOperation>().ToList());
    }

    /// <summary>
    /// Every column of the table counts, whoever has it: a sibling type that shares the table, a
    /// complex and an owned property, and with TPC the table of the derived type and not the root's.
    /// </summary>
    [TestMethod]
    public void A_large_column_of_another_type_in_the_table_is_read_too()
    {
        Assert.AreEqual(("vessels", "Cargo"), At(Refused(m => Vessels(m, tpc: false))), "a sibling type's");
        Assert.AreEqual(("shelves", "Label_Text"), At(Refused(m => Shelves(m, body: false, aside: false, shelves => shelves.ComplexProperty(x => x.Label)))), "a complex property's");
        Assert.AreEqual(("shelves", "Label_Text"), At(Refused(m => Shelves(m, body: false, aside: false, shelves => shelves.OwnsOne(x => x.Label)))), "an owned property's");
        Assert.AreEqual(("barges", "Cargo"), At(Refused(m => Vessels(m, tpc: true))), "a derived type's table");

        static void Vessels(ModelBuilder modelBuilder, bool tpc)
        {
            modelBuilder.Entity<Vessel>().ToTable("vessels");
            modelBuilder.Entity<Tug>();
            modelBuilder.Entity<Barge>();
            if (tpc)
            {
                modelBuilder.Entity<Vessel>().UseTpcMappingStrategy();
                modelBuilder.Entity<Tug>().ToTable("tugs");
                modelBuilder.Entity<Barge>().ToTable("barges");
            }

            Online<Vessel>(modelBuilder);
        }
    }

    private static (string Table, string Column) At(OptionNotTaken finding) => (finding.Details["table"], finding.Details["column"]);

    /// <summary>Of two such columns the finding names the first, as the table has them, and it is one finding. The words of the way out are what a consumer goes by.</summary>
    [TestMethod]
    public void Of_two_large_columns_the_first_is_named_and_the_message_says_what_to_do()
    {
        var finding = Refused(m => Shelves(m, body: true, aside: true));
        using var context = Model(m => Shelves(m, body: true, aside: true));
        var columns = Leaving.Own(context).Tables.Single().Columns.Select(column => column.Name).ToList();
        Assert.AreEqual(columns.First(name => name is "Body" or "Aside"), finding.Column, string.Join(", ", columns));

        Assert.AreEqual(
            "SQL Server builds no clustered index online on a table with a text, an ntext or an image column (Msg 2725), and beside a column of a max type, an xml, a geography " +
            "or a geometry only where the migration has written nothing before it (Msg 10635), so never in one that creates the table or rebuilds the index. A string property " +
            "without a length is an nvarchar(max). Take online: out of the declaration, which writes no migration. A migration that was never applied and has ONLINE = ON still " +
            "fails: scaffold it again, or take ONLINE = ON out of it.",
            finding.WayOut);
    }

    /// <summary>
    /// An application whose database has the index, from a migration of its own, meets the finding
    /// when it starts: <c>Migrate()</c> asks whether the model has changes, before it opens a
    /// connection. Without <c>online:</c> the same snapshot has none.
    /// </summary>
    [TestMethod]
    public void Migrate_throws_for_a_model_whose_database_has_the_index()
    {
        static void Deployed(ModelBuilder modelBuilder) => Shelves(modelBuilder, body: true, aside: false);
        IModel Snapshot() => Leaving.Written(options => options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()), Deployed);

        using var starting = Model(Deployed, Snapshot());
        Assert.AreEqual("SK3008", Assert.ThrowsExactly<SchemaValidationException>(starting.Database.Migrate).Diagnostics.Single().Id);

        using var corrected = Model(m =>
        {
            Deployed(m);
            m.Entity<Shelf>().Metadata.Redeclare<SqlServerIndex>(index => index with { Online = false });
        });
        foreach (var answer in Leaving.Ask(corrected, Snapshot())) Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, $"{answer.Way}: {answer.Refusal}");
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
