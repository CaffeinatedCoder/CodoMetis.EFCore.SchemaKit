using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// What a migration holds for an index with a condition (#379): the statement, which is written
/// inside <c>EXEC</c>, and what each of EF Core's operations on a column the filter reads does
/// to the index. Without a server; <c>SqlServerFilterLiveTests</c> applies each of these.
/// </summary>
[TestClass]
public sealed class SqlServerFilterMigrationTests
{
    private const string Name = "IX_tickets_tagged";

    private const string Create = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]) WHERE [Tag] IS NOT NULL');";

    private const string Drop = "DROP INDEX [IX_tickets_tagged] ON [Tickets];";

    /// <summary>The index every test starts from: a key, a column it carries, and a condition on a third.</summary>
    private static TicketDb Tagged(Action<EntityTypeBuilder<Ticket>>? configure = null)
        => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: Name)], configure);

    private static List<string> Up(TicketDb from, TicketDb to)
    {
        using (from)
        using (to)
            return from.DiffTo(to).Shape();
    }

    // ── The statement ──

    /// <summary>
    /// The filter stands behind the carried columns and in front of the options, and the whole
    /// statement is one string constant inside <c>EXEC</c>, its quotes doubled. An index
    /// without a condition is the plain statement it was.
    /// </summary>
    [TestMethod]
    public void A_filtered_index_is_created_inside_EXEC_and_one_without_a_filter_is_not()
    {
        using var filtered = Tickets.Declaring(ss =>
        [
            ss.Nonclustered(
                [ss.Key(x => x.QueueId), ss.Key(x => x.Rank).Desc()],
                unique: true,
                where: x => x.Open && x.Title != "it's",
                include: [x => x.Title],
                fillFactor: 80,
                compression: Compression.Page,
                name: "UX_tickets_open"),
        ]);

        Assert.AreEqual(
            "EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [UX_tickets_open] ON [Tickets] ([QueueId], [Rank] DESC) INCLUDE ([Title]) "
            + "WHERE ([Open] = CAST(1 AS bit) AND [Title] <> N''it''''s'') WITH (FILLFACTOR = 80, DATA_COMPRESSION = PAGE)');",
            filtered.First().Sql().Single());

        using var plain = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, include: [x => x.Title], name: Name)]);
        Assert.AreEqual("CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]);", plain.First().Sql().Single());
    }

    public sealed class Bill
    {
        public int Id { get; set; }
        public int CustomerId { get; set; }
        public string? Reference { get; set; }
        public decimal Total { get; set; }
        public DateTime? PaidOn { get; set; }
    }

    /// <summary>
    /// The sample of the package's README under "Index only some of the rows", to the
    /// character: the page's two statements are this model's.
    /// </summary>
    [TestMethod]
    public void The_readmes_sample_with_conditions_is_these_two_statements()
    {
        using var context = Tickets.Of(modelBuilder =>
        {
            var invoices = modelBuilder.Entity<Bill>().ToTable("Invoices");
            invoices.Property(x => x.Reference).HasMaxLength(40);
            invoices.Property(x => x.Total).HasPrecision(18, 2);

            invoices.DeclareSqlServer(ss =>
            [
                ss.Nonclustered(x => x.CustomerId, where: x => x.PaidOn == null, include: [x => x.Total, x => x.PaidOn], name: "IX_invoices_unpaid"),
                ss.Nonclustered(x => x.Reference, unique: true, where: x => x.Reference != null, name: "UX_invoices_reference"),
            ]);
        });

        CollectionAssert.AreEqual(
            new[]
            {
                "EXEC(N'CREATE NONCLUSTERED INDEX [IX_invoices_unpaid] ON [Invoices] ([CustomerId]) INCLUDE ([Total], [PaidOn]) WHERE [PaidOn] IS NULL');",
                "EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_reference] ON [Invoices] ([Reference]) WHERE [Reference] IS NOT NULL');",
            },
            context.First().Sql());
    }

    [TestMethod]
    public void A_filtered_index_is_created_after_its_table_and_dropped_with_its_table_named()
    {
        using var bare = Tickets.Bare();
        using var tagged = Tagged();

        CollectionAssert.AreEqual(new[] { "CreateTableOperation", Create }, tagged.First().Shape());
        CollectionAssert.AreEqual(new[] { Create }, bare.DiffTo(tagged).Shape());
        CollectionAssert.AreEqual(new[] { Drop }, tagged.DiffTo(bare).Shape());
    }

    // ── One object on both sides of a diff ──

    /// <summary>
    /// A model against its own snapshot is no migration, both ways: the condition is read from
    /// the snapshot as the segments it was stored as, and is the same fragment. For a lambda,
    /// for SQL by hand, for the two together and for a condition added to the record.
    /// </summary>
    [TestMethod]
    public void A_model_against_its_own_snapshot_is_no_migration_both_ways()
    {
        Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>>[] indexes =
        [
            ss => ss.Nonclustered(x => x.QueueId, where: x => x.Open && x.ClosedOn == null, name: Name),
            ss => ss.Nonclustered(x => x.QueueId, where: x => x.State == TicketState.Closed && x.Owner == new Guid("00000000-0000-0000-0000-000000000005")),
            ss => ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), name: Name),
            ss => ss.Nonclustered(x => x.QueueId, where: x => x.Open && Sql.Raw<bool>("[Rank] IN (1, 2)")),
            ss => ss.Nonclustered(x => x.QueueId, where: x => x.Open, name: Name).AndWhere(SqlServerFilterTests.NotDeleted),
        ];

        foreach (var index in indexes)
        {
            using var context = Tickets.Declaring(ss => [index(ss)]);
            var differ = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();

            // The premise: the model declares an index with a filter.
            StringAssert.Contains(context.First().Sql().Single(), " WHERE ");

            Assert.IsEmpty(differ.GetDifferences(context.Snapshot(), context.Relational()).Shape());
            Assert.IsEmpty(differ.GetDifferences(context.Relational(), context.Snapshot()).Shape());
            Assert.IsFalse(differ.HasDifferences(context.Snapshot(), context.Relational()));
        }
    }

    /// <summary>A condition is part of what the index is: one that is added, taken away or changed is a drop and a create.</summary>
    [TestMethod]
    public void A_changed_condition_is_a_rebuild()
    {
        const string plain = "CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]);";
        const string open = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]) WHERE ([Tag] IS NOT NULL AND [Open] = CAST(1 AS bit))');";

        TicketDb Plain() => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, include: [x => x.Title], name: Name)]);
        TicketDb Open() => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null && x.Open, include: [x => x.Title], name: Name)]);

        CollectionAssert.AreEqual(new[] { Drop, Create }, Up(Plain(), Tagged()));
        CollectionAssert.AreEqual(new[] { Drop, plain }, Up(Tagged(), Plain()));
        CollectionAssert.AreEqual(new[] { Drop, open }, Up(Tagged(), Open()));
    }

    /// <summary>A rename is still the one change in place: the filter goes with the index.</summary>
    [TestMethod]
    public void A_renamed_filtered_index_is_renamed_in_place()
    {
        using var renamed = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: "IX_tickets_labelled")]);

        CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Tickets].[IX_tickets_tagged]', N'IX_tickets_labelled', N'INDEX';" },
            Up(Tagged(), renamed));
    }

    // ── EF Core's operations on what the filter reads ──

    /// <summary>
    /// SQL Server refuses the rename of a column a filter reads while the index is there
    /// (Msg 4922, <c>A_renamed_column_is_refused_while_a_filter_reads_it</c>), so the index is
    /// out of the way first and created again on the column's new name. The rename of its key
    /// and of a column it carries is followed, as for an index without a condition.
    /// </summary>
    [TestMethod]
    public void A_rename_of_a_column_the_filter_reads_is_a_rebuild_around_it()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                Drop,
                "RenameColumnOperation",
                "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]) WHERE [Label] IS NOT NULL');",
            },
            Up(Tagged(), Tagged(tickets => tickets.Property(x => x.Tag).HasColumnName("Label"))));

        // The controls: the key, and the column the index carries.
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Up(Tagged(), Tagged(tickets => tickets.Property(x => x.QueueId).HasColumnName("Queue"))));
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Up(Tagged(), Tagged(tickets => tickets.Property(x => x.Title).HasColumnName("Subject"))));
    }

    /// <summary>
    /// A column that is a key and is read by the filter is the filter's to answer for: the
    /// server refuses its rename too
    /// (<c>A_renamed_column_is_refused_while_a_filter_reads_it</c>).
    /// </summary>
    [TestMethod]
    public void A_rename_of_a_key_the_filter_also_reads_is_a_rebuild_around_it()
    {
        TicketDb Ranked(Action<EntityTypeBuilder<Ticket>>? configure = null)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.Rank, where: x => x.Rank > 1, name: "IX_tickets_ranked")], configure);

        CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX [IX_tickets_ranked] ON [Tickets];",
                "RenameColumnOperation",
                "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_ranked] ON [Tickets] ([Level]) WHERE [Level] > 1');",
            },
            Up(Ranked(), Ranked(tickets => tickets.Property(x => x.Rank).HasColumnName("Level"))));
    }

    /// <summary>
    /// The server refuses every <c>ALTER COLUMN</c> of a column a filter reads, whichever way
    /// the nullability goes and whatever the type becomes
    /// (<c>Every_alteration_of_a_column_is_refused_while_a_filter_reads_it</c>): the index is
    /// out of the way and created again.
    /// </summary>
    [TestMethod]
    public void An_altered_column_the_filter_reads_is_a_rebuild_around_it()
    {
        // The condition that stays a filter when the column cannot be null any more.
        TicketDb Closed(Action<EntityTypeBuilder<Ticket>>? configure = null)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Score > 5, name: "IX_tickets_scored")], configure);

        string[] around = ["DROP INDEX [IX_tickets_scored] ON [Tickets];", "AlterColumnOperation", "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_scored] ON [Tickets] ([QueueId]) WHERE [Score] > 5');"];

        CollectionAssert.AreEqual(around, Up(Closed(), Closed(tickets => tickets.Property(x => x.Score).IsRequired())), "required from now on");
        CollectionAssert.AreEqual(around, Up(Closed(tickets => tickets.Property(x => x.Score).IsRequired()), Closed()), "optional from now on");

        // Another type, and the value is written by the new type's mapping.
        CollectionAssert.AreEqual(
            new[] { around[0], around[1], "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_scored] ON [Tickets] ([QueueId]) WHERE [Score] > CAST(5 AS bigint)');" },
            Up(Closed(), Closed(tickets => tickets.Property(x => x.Score).HasColumnType("bigint"))));

        // A key that the filter reads too, and one beside a filter that is SQL by hand, which is
        // taken to read every column: optional from now on it is the filter's to answer for,
        // though the server takes it under a key that no filter reads (issue 402).
        TicketDb Keyed(Expression<Func<Ticket, bool>> where, Action<EntityTypeBuilder<Ticket>>? configure = null)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.Score, where: where, name: "IX_tickets_scored")], configure);

        foreach (var where in new Expression<Func<Ticket, bool>>[] { x => x.Score > 5, x => Sql.Raw<bool>("[Rank] IN (1, 2)") })
        {
            var optional = Up(Keyed(where, tickets => tickets.Property(x => x.Score).IsRequired()), Keyed(where));
            Assert.AreEqual(3, optional.Count, string.Join(" | ", optional));
            CollectionAssert.AreEqual(new[] { around[0], around[1] }, optional.Take(2).ToList(), where.ToString());
        }

        // The control: under a filter on another column the key becomes optional and the index stays.
        CollectionAssert.AreEqual(
            new[] { "AlterColumnOperation" },
            Up(Keyed(x => x.Rank > 1, tickets => tickets.Property(x => x.Score).IsRequired()), Keyed(x => x.Rank > 1)));
    }

    /// <summary>
    /// A default whose constraint has a name: the provider writes an <c>ALTER COLUMN</c> with it,
    /// which the server refuses while a filter reads the column, so the index is out of the way
    /// (issue 408). Read as a default alone, the migration was refused where it was applied.
    /// </summary>
    [TestMethod]
    public void A_default_with_a_named_constraint_on_a_column_the_filter_reads_is_a_rebuild_around_it()
    {
        TicketDb Named() => Tagged(tickets => tickets.Property(x => x.Tag).HasDefaultValue("none", "DF_tickets_tag"));

        foreach (var shape in new[] { Up(Tagged(), Named()), Up(Named(), Tagged()) })
        {
            Assert.AreEqual(3, shape.Count, string.Join(" | ", shape));
            Assert.AreEqual($"DROP INDEX [{Name}] ON [Tickets];", shape[0]);
            Assert.AreEqual("AlterColumnOperation", shape[1]);
        }
    }

    /// <summary>
    /// A default is a constraint of its own, and the server takes one on a column a filter
    /// reads (<c>A_default_is_taken_on_a_column_a_filter_reads</c>): the index is left where it
    /// is. Issue 379 expected a rebuild here; the server says otherwise.
    /// </summary>
    [TestMethod]
    public void A_default_on_a_column_the_filter_reads_leaves_the_index()
    {
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Up(Tagged(), Tagged(tickets => tickets.Property(x => x.Tag).HasDefaultValue("none"))));
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Up(Tagged(tickets => tickets.Property(x => x.Tag).HasDefaultValue("none")), Tagged()));
    }

    /// <summary>The server refuses to drop a column a filter reads (Msg 4922): the index goes first.</summary>
    [TestMethod]
    public void A_dropped_column_the_filter_reads_has_the_index_out_of_its_way()
    {
        using var without = Tickets.Declaring(
            ss => [ss.Nonclustered(x => x.QueueId, include: [x => x.Title], name: Name)],
            tickets => tickets.Ignore(x => x.Tag));

        CollectionAssert.AreEqual(
            new[] { Drop, "DropColumnOperation", "CREATE NONCLUSTERED INDEX [IX_tickets_tagged] ON [Tickets] ([QueueId]) INCLUDE ([Title]);" },
            Up(Tagged(), without));
    }

    /// <summary>The table's rename and its move carry a filtered index along, as they do any index.</summary>
    [TestMethod]
    public void A_renamed_and_a_moved_table_are_followed()
    {
        using var renamed = Tickets.Of(modelBuilder => Tickets.Table(modelBuilder, table: "Cases")
            .DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: Name)]));
        CollectionAssert.AreEqual(new[] { "DropPrimaryKeyOperation", "RenameTableOperation", "AddPrimaryKeyOperation" }, Up(Tagged(), renamed));

        CollectionAssert.AreEqual(
            new[] { "EnsureSchemaOperation", "RenameTableOperation" },
            Up(Tagged(), Tagged(tickets => tickets.ToTable("Tickets", "support"))));
    }

    /// <summary>
    /// A condition written by hand names its columns in text nobody reads, so it is taken to
    /// read whichever column changes: the index is out of the way of every rename and every
    /// alteration, also of a column it does not name. A column it names by a path is found, and
    /// the statement that creates the index again has the new name.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_is_rebuilt_around_a_change_of_any_column()
    {
        TicketDb ByHand(Action<EntityTypeBuilder<Ticket>>? configure = null)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), name: "IX_tickets_ranked")], configure);

        const string drop = "DROP INDEX [IX_tickets_ranked] ON [Tickets];";
        const string create = "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_ranked] ON [Tickets] ([QueueId]) WHERE [Rank] IN (1, 2)');";

        CollectionAssert.AreEqual(
            new[] { drop, "RenameColumnOperation", "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_ranked] ON [Tickets] ([QueueId]) WHERE [Level] IN (1, 2)');" },
            Up(ByHand(), ByHand(tickets => tickets.Property(x => x.Rank).HasColumnName("Level"))));

        // A column the SQL does not name, and the index's own key.
        CollectionAssert.AreEqual(new[] { drop, "RenameColumnOperation", create }, Up(ByHand(), ByHand(tickets => tickets.Property(x => x.Tag).HasColumnName("Label"))));
        CollectionAssert.AreEqual(
            new[] { drop, "RenameColumnOperation", "EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_ranked] ON [Tickets] ([Queue]) WHERE [Rank] IN (1, 2)');" },
            Up(ByHand(), ByHand(tickets => tickets.Property(x => x.QueueId).HasColumnName("Queue"))));
        CollectionAssert.AreEqual(new[] { drop, "AlterColumnOperation", create }, Up(ByHand(), ByHand(tickets => tickets.Property(x => x.Title).HasMaxLength(120))));
    }

    /// <summary>
    /// And around a column that is dropped, in a migration that renames or moves the table as
    /// well (#516). EF Core drops the column ahead of the rename, from the table as the source
    /// names it, and the index was not asked about it: it followed the rename and stayed, where
    /// the same drop without the rename had it out of the way. The first row is that control.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_is_rebuilt_around_a_dropped_column_also_when_the_table_is_renamed_or_moved()
    {
        static TicketDb ByHand(Action<EntityTypeBuilder<Ticket>>? configure = null)
            => Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} IN (1, 2)"), name: "IX_tickets_ranked")], configure);

        const string drop = "DROP INDEX [IX_tickets_ranked] ON [Tickets];";
        static string Create(string table) => $"EXEC(N'CREATE NONCLUSTERED INDEX [IX_tickets_ranked] ON {table} ([QueueId]) WHERE [Rank] IN (1, 2)');";

        CollectionAssert.AreEqual(
            new[] { drop, "DropColumnOperation", Create("[Tickets]") },
            Up(ByHand(), ByHand(tickets => tickets.Ignore(x => x.Tag))),
            "the control: the table keeps its name");

        CollectionAssert.AreEqual(
            new[] { drop, "DropPrimaryKeyOperation", "DropColumnOperation", "RenameTableOperation", "AddPrimaryKeyOperation", Create("[Cases]") },
            Up(ByHand(), ByHand(tickets => tickets.ToTable("Cases").Ignore(x => x.Tag))),
            "renamed");

        CollectionAssert.AreEqual(
            new[] { drop, "DropColumnOperation", "EnsureSchemaOperation", "RenameTableOperation", Create("[support].[Tickets]") },
            Up(ByHand(), ByHand(tickets => tickets.ToTable("Tickets", "support").Ignore(x => x.Tag))),
            "moved");
    }
}
