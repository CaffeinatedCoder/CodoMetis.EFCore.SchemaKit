using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// What a migration holds for an index (#378), without a server: the statements and their place
/// among EF Core's operations. Whether they do what they say is
/// <see cref="Integration.SqlServerIndexLiveTests" />'s, which applies each of these pairs.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerIndexMigrationTests
{
    private const string CreateByNumber = "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]);";

    private const string DropByNumber = "DROP INDEX [IX_invoices_number] ON [Invoices];";

    private const string CreateByIssued = "CREATE CLUSTERED INDEX [CX_invoices_issued] ON [Invoices] ([IssuedOn] DESC, [Id]) WITH (DATA_COMPRESSION = NONE);";

    private const string DropByIssued = "DROP INDEX [CX_invoices_issued] ON [Invoices];";

    /// <summary>Every option, in the order EF Core's generator writes its own index's.</summary>
    private const string CreateOneNumber =
        "CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_customer_number] ON [Invoices] ([CustomerId], [Number] DESC) INCLUDE ([Total], [Note]) " +
        "WITH (FILLFACTOR = 80, ONLINE = ON, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE);";

    private const string DropOneNumber = "DROP INDEX [UX_invoices_customer_number] ON [Invoices];";

    private static List<string> Diff<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        var shape = Contexts.Diff<TFrom, TTo>().Shape();

        // What a consumer's second migration diffs is the first model's snapshot, and that has to
        // be the same migration: a property bag without CLR types, resolved by the same rules.
        CollectionAssert.AreEqual(shape, Contexts.DiffFromSnapshot<TFrom, TTo>().Shape(), "From the snapshot of the first model.");
        return shape;
    }

    // ── Every statement ──

    [TestMethod]
    public void The_create_script_creates_the_indexes_after_their_table()
    {
        using var context = Contexts.Of<IndexModels.Both>();
        var script = context.Database.GenerateCreateScript();

        StringAssert.Contains(script, CreateByIssued);
        StringAssert.Contains(script, CreateOneNumber);
        Assert.IsTrue(script.IndexOf("CREATE TABLE [Invoices]", StringComparison.Ordinal) < script.IndexOf(CreateByIssued, StringComparison.Ordinal), script);
        Assert.IsFalse(script.Contains("IF NOT EXISTS", StringComparison.Ordinal), script);
        Assert.IsFalse(script.Contains("DROP_EXISTING", StringComparison.Ordinal), script);
    }

    /// <summary>The package's README shows a declaration and its two statements: this is that declaration, and these are the statements.</summary>
    [TestMethod]
    public void The_readmes_sample_is_these_two_statements()
    {
        using var context = Contexts.Of<IndexModels.AsInTheReadme>();

        CollectionAssert.AreEquivalent(
            new[]
            {
                "CREATE CLUSTERED INDEX [CX_invoices_issued] ON [Invoices] ([IssuedOn] DESC, [Id]) WITH (DATA_COMPRESSION = NONE);",
                "CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]);",
            },
            context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql());
    }

    /// <summary>One statement each, and nothing in EF Core's own index metadata: no <c>CreateIndexOperation</c>.</summary>
    [TestMethod]
    public void A_new_index_is_one_statement()
    {
        CollectionAssert.AreEqual(new[] { CreateByNumber }, Diff<IndexModels.Bare, IndexModels.Indexed>());
        CollectionAssert.AreEqual(new[] { CreateByIssued }, Diff<IndexModels.BareHeap, IndexModels.Clustered>());
        CollectionAssert.AreEqual(new[] { CreateByIssued, CreateOneNumber }, Diff<IndexModels.BareHeap, IndexModels.Both>());
        CollectionAssert.AreEqual(new[] { CreateOneNumber }, Diff<IndexModels.Bare, IndexModels.WithEveryOption>());
    }

    /// <summary>
    /// A drop names the table, since an index is named within one, and says no <c>IF EXISTS</c>:
    /// an index that is gone already is a database that differs from the snapshot.
    /// </summary>
    [TestMethod]
    public void An_index_no_longer_declared_is_dropped_with_its_table_named()
    {
        CollectionAssert.AreEqual(new[] { DropByNumber }, Diff<IndexModels.Indexed, IndexModels.Bare>());
        CollectionAssert.AreEqual(new[] { DropOneNumber, DropByIssued }, Diff<IndexModels.Both, IndexModels.BareHeap>());
        CollectionAssert.AreEqual(new[] { "DROP INDEX [IX_invoices_number] ON [billing].[Invoices];" }, Diff<IndexModels.TableMoved, IndexModels.MovedBare>());
    }

    /// <summary>
    /// Every statement is in the migration's transaction, an index built online too: SQL Server
    /// takes <c>ONLINE = ON</c> in one, unlike PostgreSQL its <c>CONCURRENTLY</c>. So none
    /// carries the stamp of a statement outside a transaction.
    /// </summary>
    [TestMethod]
    public void Every_statement_is_in_the_migrations_transaction()
    {
        var operations = Contexts.Diff<IndexModels.BareHeap, IndexModels.Both>()
            .Concat(Contexts.Diff<IndexModels.Both, IndexModels.BareHeap>())
            .Concat(Contexts.Diff<IndexModels.Indexed, IndexModels.Renamed>())
            .Cast<SqlOperation>()
            .ToList();

        Assert.AreEqual(5, operations.Count);
        Assert.IsFalse(operations.Any(operation => operation.SuppressTransaction));
        Assert.IsFalse(operations.Any(operation => operation.FindAnnotation("CodoMetis:SchemaKit:Object") is not null));
    }

    /// <summary>EF Core's own name for an index on the same columns, which is what a consumer who names nothing expects.</summary>
    [TestMethod]
    public void A_default_name_is_EF_Cores_for_the_same_columns()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                "CREATE CLUSTERED INDEX [IX_Invoices_IssuedOn] ON [Invoices] ([IssuedOn]) WITH (DATA_COMPRESSION = NONE);",
                "CREATE NONCLUSTERED INDEX [IX_Invoices_CustomerId_Number] ON [Invoices] ([CustomerId], [Number]);",
            },
            Diff<IndexModels.BareHeap, IndexModels.Unnamed>());

        using var context = Contexts.Of<NativeTwin>();
        CollectionAssert.AreEquivalent(
            new[] { "IX_Invoices_CustomerId_Number", "IX_Invoices_IssuedOn" },
            context.Relational().Tables.Single().Indexes.Select(index => index.Name).ToList());
    }

    /// <summary>
    /// The clustered index of a table is created ahead of its others and dropped behind them
    /// (#406), whatever their names and keys: the server builds every other one again when it
    /// comes after them or goes ahead of them
    /// (<c>The_server_builds_the_others_again_under_a_clustered_index_that_comes_or_goes</c>).
    /// The names here run through the order of the stored keys, which decided it before.
    /// </summary>
    [TestMethod]
    public void The_clustered_index_is_built_first_and_dropped_last()
    {
        for (var at = 0; at < 8; at++)
        {
            Between.At = at;
            using var from = Contexts.Uncached<IndexModels.BareHeap>();
            using var to = Contexts.Uncached<Between>();
            var differ = to.GetService<IMigrationsModelDiffer>();

            var created = differ.GetDifferences(from.Relational(), to.Relational()).Sql();
            Assert.AreEqual(3, created.Count);
            StringAssert.StartsWith(created[0], "CREATE CLUSTERED INDEX", string.Join("\n", created));

            var dropped = differ.GetDifferences(to.Relational(), from.Relational()).Sql();
            Assert.AreEqual(3, dropped.Count);
            Assert.AreEqual($"DROP INDEX [CX_{at}] ON [Invoices];", dropped[2], string.Join("\n", dropped));
        }
    }

    /// <summary>A clustered index and two others, under names that are other keys each time.</summary>
    private sealed class Between : ITestModel
    {
        public static int At { get; set; }

        public static void Build(ModelBuilder modelBuilder) => IndexModels.Invoices(modelBuilder, heap: true).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Number, name: $"IX_{At}_number"),
            ss.Clustered(x => x.IssuedOn, name: $"CX_{At}"),
            ss.Nonclustered(x => x.CustomerId, name: $"IX_{At}_customer"),
        ]);
    }

    /// <summary>The indexes of <see cref="IndexModels.Unnamed" /> as EF Core's own, for the names it gives them.</summary>
    private sealed class NativeTwin : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var invoices = IndexModels.Invoices(modelBuilder, heap: true);
            invoices.HasIndex(x => x.IssuedOn);
            invoices.HasIndex(x => new { x.CustomerId, x.Number });
        }
    }

    /// <summary>A path through a complex property is its column in the statement, and both of its names in the index's.</summary>
    [TestMethod]
    public void A_key_through_a_complex_property_is_its_column()
        => CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_Invoices_Billing_City_Billing_Zip] ON [Invoices] ([Billing_City], [Billing_Zip] DESC) INCLUDE ([Number]);" },
            Diff<IndexModels.Bare, IndexModels.ByCityAndZip>());

    [TestMethod]
    public void A_declaration_over_an_interface_is_the_entity_types_index()
        => CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_invoices_issued] ON [Invoices] ([IssuedOn]);" },
            Diff<IndexModels.Bare, IndexModels.ByIssuedThroughAnInterface>());

    // ── A model against itself ──

    /// <summary>
    /// The oracle a consumer meets first: a model against the snapshot <c>migrations add</c> made
    /// of it is no migration, up or down. Every model of these tests that declares an index.
    /// </summary>
    [TestMethod]
    public void A_model_against_its_own_snapshot_is_no_migration_both_ways()
    {
        Empty<IndexModels.Indexed>();
        Empty<IndexModels.Clustered>();
        Empty<IndexModels.Both>();
        Empty<IndexModels.WithEveryOption>();
        Empty<IndexModels.Unnamed>();
        Empty<IndexModels.UnnamedAsRecords>();
        Empty<IndexModels.ByCityAndZip>();
        Empty<IndexModels.ByIssuedThroughAnInterface>();
        Empty<IndexModels.TableMoved>();
        Empty<IndexModels.KeyColumnRenamed>();
        Empty<IndexModels.KeyColumnComputed>();
        Empty<IndexModels.TwoTables>();
        Empty<IndexModels.Tpc>();

        static void Empty<TModel>() where TModel : ITestModel
        {
            using var context = Contexts.Of<TModel>();
            var differ = context.GetService<IMigrationsModelDiffer>();
            var snapshot = context.Snapshot();

            Assert.AreEqual(0, differ.GetDifferences(snapshot, context.Relational()).Count, $"{typeof(TModel).Name}, up");
            Assert.AreEqual(0, differ.GetDifferences(context.Relational(), snapshot).Count, $"{typeof(TModel).Name}, down");
            Assert.IsFalse(differ.HasDifferences(snapshot, context.Relational()), $"{typeof(TModel).Name}, the pending-changes check");
            Assert.IsTrue(context.DesignTimeModel().GetEntityTypes().Any(entity => entity.GetDeclarations<SqlServerIndex>().Count > 0), $"{typeof(TModel).Name} declares nothing.");
        }
    }

    /// <summary>The two routes are one model: a record through the unchecked route and the factory's value diff to nothing.</summary>
    [TestMethod]
    public void A_record_and_the_factorys_value_are_one_index()
    {
        Assert.AreEqual(0, Diff<IndexModels.Unnamed, IndexModels.UnnamedAsRecords>().Count);
        Assert.AreEqual(0, Diff<IndexModels.UnnamedAsRecords, IndexModels.Unnamed>().Count);
    }

    // ── The index changes ──

    /// <summary>
    /// SQL Server renames an index through a procedure. The first argument holds the index with
    /// its table, each delimited; the second is the new name as it is.
    /// </summary>
    [TestMethod]
    public void A_renamed_index_is_renamed_in_place()
    {
        CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Invoices].[IX_invoices_number]', N'IX_invoices_no', N'INDEX';" },
            Diff<IndexModels.Indexed, IndexModels.Renamed>());
        CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Invoices].[CX_invoices_issued]', N'CX_invoices_date', N'INDEX';" },
            Diff<IndexModels.Clustered, IndexModels.ClusteredRenamed>());
        CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Invoices].[IX_invoices_no]', N'IX_invoices_number', N'INDEX';" },
            Diff<IndexModels.Renamed, IndexModels.Indexed>());
    }

    /// <summary>A name is written into the procedure's argument as SQL Server reads it there: a bracket and a quote in it are each doubled.</summary>
    [TestMethod]
    public void A_name_with_a_bracket_and_a_quote_is_delimited_inside_the_literal()
        => CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Invoices].[IX_it''s [odd]]]', N'IX_it''s.plain]', N'INDEX';" },
            Diff<IndexModels.OddlyNamed, IndexModels.OddlyRenamed>());

    /// <summary>
    /// Everything but the name is a rebuild (decided with #29): a drop and a create, under the
    /// name the index has. Written as a rename to that name, each would be taken by the server
    /// and leave the index as it was.
    /// </summary>
    [TestMethod]
    public void Everything_but_a_rename_is_a_rebuild()
    {
        Rebuilt<IndexModels.IndexedWithTheNoteIncluded>("CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total], [Note]);");
        Rebuilt<IndexModels.IndexedUniquely>("CREATE UNIQUE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]);");
        Rebuilt<IndexModels.IndexedDescending>("CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number] DESC) INCLUDE ([Total]);");
        Rebuilt<IndexModels.IndexedWithAFillFactor>("CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]) WITH (FILLFACTOR = 70);");
        Rebuilt<IndexModels.IndexedCompressed>("CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]) WITH (DATA_COMPRESSION = ROW);");

        // Which of the two an index is: under one name, another index.
        CollectionAssert.AreEqual(
            new[] { DropByNumber, "CREATE CLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) WITH (DATA_COMPRESSION = NONE);" },
            Diff<IndexModels.IndexedOnAHeap, IndexModels.IndexedAsTheClusteredOne>());

        static void Rebuilt<TTo>(string create) where TTo : ITestModel
        {
            CollectionAssert.AreEqual(new[] { DropByNumber, create }, Diff<IndexModels.Indexed, TTo>(), typeof(TTo).Name);
            CollectionAssert.AreEqual(new[] { DropByNumber, CreateByNumber }, Diff<TTo, IndexModels.Indexed>(), typeof(TTo).Name + ", back");
        }
    }

    /// <summary>
    /// <c>online:</c> and <c>sortInTempDb:</c> say how an index is built (decided with #29): the
    /// index that is there is the declared one either way, so a change of either is no
    /// migration. The next time the index is created, the statement says them.
    /// </summary>
    [TestMethod]
    public void How_an_index_is_built_is_no_migration()
    {
        Assert.AreEqual(0, Diff<IndexModels.Indexed, IndexModels.IndexedBuiltOnline>().Count);
        Assert.AreEqual(0, Diff<IndexModels.IndexedBuiltOnline, IndexModels.Indexed>().Count);

        CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total]) WITH (ONLINE = ON, SORT_IN_TEMPDB = ON);" },
            Diff<IndexModels.Bare, IndexModels.IndexedBuiltOnline>());
    }

    // ── EF Core changes what the index reads ──

    /// <summary>
    /// A rename of a key or of a column the index carries, of the table and of its schema: the
    /// index follows by itself (<c>SqlServerImpactLiveTests</c>), and SchemaKit writes nothing.
    /// </summary>
    [TestMethod]
    public void A_rename_of_what_the_index_reads_is_followed()
    {
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.KeyColumnRenamed>());
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.IncludedColumnRenamed>());
        CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Diff<IndexModels.Clustered, IndexModels.ClusteredKeyColumnRenamed>());
        CollectionAssert.AreEqual(new[] { "DropPrimaryKeyOperation", "RenameTableOperation", "AddPrimaryKeyOperation" }, Diff<IndexModels.Indexed, IndexModels.TableRenamed>());
        CollectionAssert.AreEqual(new[] { "DropPrimaryKeyOperation", "RenameTableOperation", "AddPrimaryKeyOperation" }, Diff<IndexModels.Clustered, IndexModels.ClusteredTableRenamed>());
        CollectionAssert.AreEqual(new[] { "EnsureSchemaOperation", "RenameTableOperation" }, Diff<IndexModels.Indexed, IndexModels.TableMoved>());
        CollectionAssert.AreEqual(new[] { "RenameTableOperation" }, Diff<IndexModels.TableMoved, IndexModels.Indexed>());
    }

    /// <summary>
    /// The table and the key's column renamed in one migration. EF Core renames the column behind
    /// the table and names the table there as the target has it. Not found among what the index
    /// reads, the column has no row that answers, and the index is rebuilt around a rename it
    /// would have followed.
    /// </summary>
    [TestMethod]
    public void A_renamed_column_is_followed_when_its_table_is_renamed_with_it()
    {
        var operations = Diff<IndexModels.IndexedOnAHeap, IndexModels.TableAndKeyColumnRenamed>();

        CollectionAssert.Contains(operations, "RenameColumnOperation");
        CollectionAssert.Contains(operations, "RenameTableOperation");
        Assert.IsFalse(operations.Any(operation => operation.Contains("INDEX", StringComparison.Ordinal)), string.Join("\n", operations));
    }

    /// <summary>
    /// A column that is renamed and becomes optional, or gets a default, in one migration (#533).
    /// EF Core alters it under its new name, and the impact table looked for that name among what
    /// the index reads, which has the old one: no row answered, and an index was dropped and built
    /// again that stays through each of the two alone.
    /// </summary>
    [TestMethod]
    public void A_column_that_is_renamed_and_becomes_optional_leaves_the_index_where_it_is()
    {
        foreach (var declare in new Func<SqlServerSchema<Ticket>, ISqlServerDeclaration<Ticket>>[]
                 {
                     ss => ss.Nonclustered(x => x.Title, name: "IX_t"),
                     ss => ss.Nonclustered(x => x.QueueId, include: [x => x.Title], name: "IX_t"),
                 })
        {
            CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Changed(tickets => tickets.Property(x => x.Title).IsRequired(false)), "the first control");
            CollectionAssert.AreEqual(new[] { "RenameColumnOperation" }, Changed(tickets => tickets.Property(x => x.Title).HasColumnName("Subject")), "the second");

            CollectionAssert.AreEqual(
                new[] { "RenameColumnOperation", "AlterColumnOperation" },
                Changed(tickets => tickets.Property(x => x.Title).HasColumnName("Subject").IsRequired(false)));
            CollectionAssert.AreEqual(
                new[] { "RenameColumnOperation", "AlterColumnOperation" },
                Changed(tickets => tickets.Property(x => x.Title).HasColumnName("Subject").HasDefaultValue("none")));

            List<string> Changed(Action<EntityTypeBuilder<Ticket>> change)
            {
                using var from = Tickets.Declaring(ss => [declare(ss)]);
                using var to = Tickets.Declaring(ss => [declare(ss)], change);
                return to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), to.Relational()).Shape();
            }
        }
    }

    /// <summary>
    /// A default name has the column in it, so the renamed column renames the index: in place,
    /// after EF Core's rename, with the table and the index as they are by then.
    /// </summary>
    [TestMethod]
    public void A_default_name_follows_its_column_as_a_rename_in_place()
        => CollectionAssert.AreEqual(
            new[] { "RenameColumnOperation", "EXEC sp_rename N'[Invoices].[IX_Invoices_CustomerId_Number]', N'IX_Invoices_CustomerId_No', N'INDEX';" },
            Diff<IndexModels.Unnamed, IndexModels.UnnamedKeyColumnRenamed>());

    /// <summary>The move and a rename of the index in one migration: the procedure is told the table's new schema.</summary>
    [TestMethod]
    public void A_moved_tables_index_is_renamed_where_the_table_is_by_then()
        => CollectionAssert.AreEqual(
            new[] { "EnsureSchemaOperation", "RenameTableOperation", "EXEC sp_rename N'[billing].[Invoices].[IX_invoices_number]', N'IX_invoices_no', N'INDEX';" },
            Diff<IndexModels.Indexed, IndexModels.TableMovedAndIndexRenamed>());

    /// <summary>
    /// SQL Server refuses a change of a column's type and a dropped column while an index reads
    /// the column (Msg 5074, Msg 4922), so the index is out of the way before EF Core's
    /// operation and back after it.
    /// </summary>
    [TestMethod]
    public void A_change_of_type_and_a_dropped_column_have_the_index_out_of_their_way()
    {
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.Indexed, IndexModels.KeyColumnWidened>());
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.Indexed, IndexModels.IncludedColumnRetyped>());
        CollectionAssert.AreEqual(new[] { DropByIssued, "AlterColumnOperation", CreateByIssued }, Diff<IndexModels.Clustered, IndexModels.ClusteredKeyColumnRetyped>());

        CollectionAssert.AreEqual(
            new[] { DropByNumber, "DropColumnOperation", "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]);" },
            Diff<IndexModels.Indexed, IndexModels.WithoutTheTotal>());
        CollectionAssert.AreEqual(
            new[] { DropByNumber, "DropColumnOperation", "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([CustomerId]) INCLUDE ([Total]);" },
            Diff<IndexModels.Indexed, IndexModels.WithoutTheNumber>());
        CollectionAssert.AreEqual(
            new[] { DropByIssued, "DropColumnOperation", "CREATE CLUSTERED INDEX [CX_invoices_issued] ON [Invoices] ([CustomerId], [Id]) WITH (DATA_COMPRESSION = NONE);" },
            Diff<IndexModels.Clustered, IndexModels.ClusteredWithoutTheDate>());

        // The provider writes a column that becomes computed as a dropped column and an added one.
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.Indexed, IndexModels.KeyColumnComputed>());

        // A column the index does not read goes without a word here.
        CollectionAssert.AreEqual(new[] { "DropColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.WithoutTheNote>());
    }

    /// <summary>
    /// The same in a migration that renames or moves the table. EF Core drops the column ahead
    /// of the rename, from the table as the source names it, and the kernel carries that name
    /// forward before it asks the index (#516). A record for this package and no guard: an
    /// index that loses a column is another index, which is dropped first and created last
    /// whether it was asked or not. The filter by hand, which reads every column, is where the
    /// answer shows (<c>A_condition_by_hand_is_rebuilt_around_a_dropped_column_also_when_the_table_is_renamed_or_moved</c>).
    /// </summary>
    [TestMethod]
    public void A_dropped_column_of_a_table_that_is_renamed_or_moved_has_the_index_out_of_its_way()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                DropByNumber, "DropPrimaryKeyOperation", "DropColumnOperation", "RenameTableOperation", "AddPrimaryKeyOperation",
                "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Bills] ([CustomerId]) INCLUDE ([Total]);",
            },
            Diff<IndexModels.Indexed, IndexModels.WithoutTheNumberRenamed>());

        CollectionAssert.AreEqual(
            new[]
            {
                DropByNumber, "DropColumnOperation", "EnsureSchemaOperation", "RenameTableOperation",
                "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [billing].[Invoices] ([CustomerId]) INCLUDE ([Total]);",
            },
            Diff<IndexModels.Indexed, IndexModels.WithoutTheNumberMoved>());
    }

    /// <summary>
    /// The server takes a column that may be null from now on under an index, and refuses one
    /// that has to be there from now on (<c>SqlServerImpactLiveTests</c>). The change says which
    /// way it went (issue 402): the first leaves the index where it is, the second has it out of
    /// its way, for a key, a column the index carries and a clustered key. EF Core asks for a
    /// migration's Down with the snapshot as the target, and the answer is the same there.
    /// </summary>
    [TestMethod]
    public void A_column_that_becomes_optional_leaves_the_index_and_one_that_becomes_required_has_it_out_of_its_way()
    {
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.KeyColumnOptional>());
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.KeyColumnOptional, IndexModels.Indexed>());

        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Contexts.DiffToSnapshot<IndexModels.Indexed, IndexModels.KeyColumnOptional>().Shape(), "Down");
        CollectionAssert.AreEqual(
            new[] { DropByNumber, "AlterColumnOperation", CreateByNumber },
            Contexts.DiffToSnapshot<IndexModels.KeyColumnOptional, IndexModels.Indexed>().Shape(), "Down");

        const string Drop = "DROP INDEX [IX_invoices_number] ON [Invoices];";
        const string Create = "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Note]);";
        CollectionAssert.AreEqual(new[] { Drop, "AlterColumnOperation", Create }, Diff<IndexModels.WithTheNoteIncluded, IndexModels.IncludedColumnRequired>());
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.IncludedColumnRequired, IndexModels.WithTheNoteIncluded>());

        const string DropByNote = "DROP INDEX [CX_invoices_note] ON [Invoices];";
        const string CreateByNote = "CREATE CLUSTERED INDEX [CX_invoices_note] ON [Invoices] ([Note]) WITH (DATA_COMPRESSION = NONE);";
        CollectionAssert.AreEqual(new[] { DropByNote, "AlterColumnOperation", CreateByNote }, Diff<IndexModels.ByNote, IndexModels.ByNoteRequired>());
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.ByNoteRequired, IndexModels.ByNote>());

        // With a default that comes or goes in the same alteration.
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.KeyColumnOptionalWithADefault>());
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.KeyColumnWithADefault, IndexModels.KeyColumnOptional>());
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.KeyColumnOptionalWithADefault, IndexModels.Indexed>());
    }

    /// <summary>
    /// For a default whose constraint has a name the provider writes an <c>ALTER COLUMN</c> too,
    /// where it writes none for the default by itself: the change says something else beside the
    /// default (issue 408), no row fits, and the index is out of the way. The server refuses that
    /// statement under a filter that reads the column.
    /// </summary>
    [TestMethod]
    public void A_default_with_a_named_constraint_has_the_index_out_of_its_way()
    {
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.Indexed, IndexModels.KeyColumnWithANamedDefault>());

        Assert.IsFalse(Written<IndexModels.Indexed, IndexModels.KeyColumnWithADefault>().Contains("ALTER COLUMN", StringComparison.Ordinal));
        StringAssert.Contains(Written<IndexModels.Indexed, IndexModels.KeyColumnWithANamedDefault>(), "ALTER TABLE [Invoices] ALTER COLUMN [Number]");

        static string Written<TFrom, TTo>() where TFrom : ITestModel where TTo : ITestModel
        {
            using var to = Contexts.Of<TTo>();
            return string.Join("\n", to.GetService<IMigrationsSqlGenerator>()
                .Generate(Contexts.Diff<TFrom, TTo>(), to.DesignTimeModel())
                .Select(command => command.CommandText));
        }
    }

    /// <summary>A default is a constraint of its own, for which the provider writes no <c>ALTER COLUMN</c>: the index stays where it is.</summary>
    [TestMethod]
    public void A_default_leaves_the_index()
    {
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.Indexed, IndexModels.KeyColumnWithADefault>());
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.KeyColumnWithADefault, IndexModels.Indexed>());
        CollectionAssert.AreEqual(new[] { "AlterColumnOperation" }, Diff<IndexModels.IndexedWithTheNoteIncluded, IndexModels.IncludedColumnWithADefault>());
    }

    // ── More than one table ──

    /// <summary>An index is named within its table: one name on two tables is two indexes, and each statement names its own.</summary>
    [TestMethod]
    public void One_name_on_two_tables_is_two_indexes()
    {
        using (var context = Contexts.Of<IndexModels.TwoTables>())
        {
            var script = context.Database.GenerateCreateScript();
            StringAssert.Contains(script, CreateByNumber);
            StringAssert.Contains(script, "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Orders] ([Number]);");
        }

        CollectionAssert.AreEqual(new[] { DropByNumber }, Diff<IndexModels.TwoTables, IndexModels.TwoTablesOneIndex>());

        // The table goes, and its index with it: dropped first, by its own statement.
        CollectionAssert.AreEqual(new[] { "DROP INDEX [IX_invoices_number] ON [Orders];", "DropTableOperation" }, Diff<IndexModels.TwoTables, IndexModels.InvoicesAlone>());
    }

    /// <summary>
    /// Declared on the root of a TPC hierarchy, an index is one in the table of every type that
    /// has one, as an index of EF Core's declared there is. A stated name stays as it is in each:
    /// an index's name is the table's own, so the copies do not meet.
    /// </summary>
    [TestMethod]
    public void An_index_on_a_TPC_root_is_one_in_each_table_under_one_name()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                "CREATE UNIQUE NONCLUSTERED INDEX [UX_documents_code] ON [Letters] ([Code]);",
                "CREATE UNIQUE NONCLUSTERED INDEX [UX_documents_code] ON [Memos] ([Code]);",
            },
            Diff<IndexModels.TpcBare, IndexModels.Tpc>());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [UX_documents_code] ON [Memos];", "DROP INDEX [UX_documents_code] ON [Letters];" },
            Diff<IndexModels.Tpc, IndexModels.TpcBare>());
    }

    // ── What is refused at the diff ──

    private static SchemaValidationException Collision<TModel>() where TModel : ITestModel
    {
        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<IndexModels.Bare, TModel>());

        // Whichever side the model is on: Down is asked with the context's own model as the source.
        using var bare = Contexts.Of<IndexModels.Bare>();
        using var own = Contexts.Of<TModel>();
        Assert.ThrowsExactly<SchemaValidationException>(() => own.GetService<IMigrationsModelDiffer>().GetDifferences(own.Relational(), bare.Relational()));
        return refusal;
    }

    /// <summary>
    /// An index's name is taken among its table's indexes, EF Core's own among them: a declared
    /// index under the default name of a native one on the same column is one name twice.
    /// </summary>
    [TestMethod]
    public void A_declared_index_under_the_name_of_a_native_one_is_a_collision()
    {
        var diagnostic = (SchemaDiagnostic.NameCollision)Collision<IndexModels.BesideANativeIndexOfTheSameName>().Diagnostics.Single();

        Assert.AreEqual("SK1001", diagnostic.Id);
        Assert.AreEqual("IX_Invoices_Number", diagnostic.Name);
        Assert.AreEqual("the indexes of table 'Invoices'", diagnostic.Namespace);
        Assert.AreEqual("SqlServer.Index nonclustered 'IX_Invoices_Number' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice", diagnostic.First);
    }

    /// <summary>
    /// In a schema of its own the table says the schema and the index's name does not: an index
    /// is named within its table, so its name is the same in every message, whatever schema the
    /// table is in.
    /// </summary>
    [TestMethod]
    public void An_index_is_named_without_its_tables_schema()
    {
        var diagnostic = (SchemaDiagnostic.NameCollision)Assert
            .ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<IndexModels.MovedBare, IndexModels.MovedBesideANativeIndexOfTheSameName>())
            .Diagnostics.Single();

        Assert.AreEqual("SqlServer.Index nonclustered 'IX_Invoices_Number' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice", diagnostic.First);
        Assert.AreEqual("the indexes of table 'billing.Invoices'", diagnostic.Namespace);
    }

    /// <summary>A primary key is built on an index of its name (Msg 1913), which the dialect says: a declared index of that name is refused.</summary>
    [TestMethod]
    public void A_declared_index_under_the_name_of_the_primary_key_is_a_collision()
    {
        var diagnostic = (SchemaDiagnostic.NameCollision)Collision<IndexModels.UnderThePrimaryKeysName>().Diagnostics.Single();

        Assert.AreEqual("PK_Invoices", diagnostic.Name);
        Assert.AreEqual("the primary key 'PK_Invoices' of 'Invoices'", diagnostic.Second);
    }

    /// <summary>
    /// A name that may be another one's is refused as <c>SK1002</c> (#396): SQL Server compares
    /// two names by the database's collation, which no model states, and under the collation an
    /// installation has by default two names that differ in their case are one index name of a
    /// table (Msg 1913, which <c>SqlServerNameComparisonLiveTests</c> holds for the dialect).
    /// The index claims its name among its table's indexes, so it meets another declared index,
    /// a native one and the primary key's there, whichever side of the diff the model is on,
    /// and nothing on another table.
    /// </summary>
    [TestMethod]
    public void A_declared_index_whose_name_may_be_another_ones_is_refused_as_SK1002()
    {
        var two = (SchemaDiagnostic.PossibleNameCollision)Collision<IndexModels.TwoThatDifferInCase>().Diagnostics.Single();
        Assert.AreEqual("SK1002", two.Id);
        CollectionAssert.AreEquivalent(new[] { "IX_one", "IX_ONE" }, new[] { two.FirstName, two.SecondName });
        Assert.AreEqual("the indexes of table 'Invoices'", two.FirstNamespace);
        Assert.AreEqual(two.FirstNamespace, two.SecondNamespace);

        var native = (SchemaDiagnostic.PossibleNameCollision)Collision<IndexModels.BesideANativeIndexThatDiffersInCase>().Diagnostics.Single();
        CollectionAssert.AreEquivalent(new[] { "ix_invoices_number", "IX_Invoices_Number" }, new[] { native.FirstName, native.SecondName });

        var key = (SchemaDiagnostic.PossibleNameCollision)Collision<IndexModels.UnderThePrimaryKeysNameInAnotherCase>().Diagnostics.Single();
        CollectionAssert.AreEquivalent(new[] { "pk_invoices", "PK_Invoices" }, new[] { key.FirstName, key.SecondName });

        // On two tables the two names are in two namespaces, and nothing is refused.
        CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_INVOICES_NUMBER] ON [Orders] ([Number]);" },
            Diff<IndexModels.InvoicesAlone, IndexModels.TwoTablesThatDifferInCase>().Where(statement => statement.StartsWith("CREATE NONCLUSTERED", StringComparison.Ordinal)).ToList());
    }

    /// <summary>Two declarations of one name on one entity type never reach the diff: the second is refused where it is written.</summary>
    [TestMethod]
    public void Two_declared_indexes_of_one_name_are_refused_where_they_are_written()
    {
        using var context = Contexts.Of<IndexModels.TwoOfOneName>();

        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => context.DesignTimeModel());

        StringAssert.Contains(refusal.Message, "'IX_one'");
    }

    /// <summary>
    /// A member of a JSON document is a property path where it is written, and only the model
    /// says that it is no column. SQL Server has no index on one: refused at the diff, with the
    /// member and its document named, and the way out.
    /// </summary>
    [TestMethod]
    public void A_key_that_is_a_member_of_a_document_is_refused_at_the_diff()
    {
        var refusal = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<IndexModels.Bare, IndexModels.ByAMemberOfADocument>());

        StringAssert.Contains(refusal.Message, "'Rank'");
        StringAssert.Contains(refusal.Message, "'Preferences'");
        StringAssert.Contains(refusal.Message, "computed column that is persisted");

        using var context = Contexts.Of<IndexModels.ByAMemberOfADocument>();
        Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.GenerateCreateScript());
    }

    /// <summary>A path that names no property is the resolver's to refuse, as for every declaration: only a record can hold one.</summary>
    [TestMethod]
    public void A_path_that_names_no_property_is_refused_at_the_diff()
    {
        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => Contexts.Diff<IndexModels.Bare, IndexModels.ByAPropertyThatIsNotThere>());

        StringAssert.Contains(refusal.Message, "'Paid'");
    }

    /// <summary>
    /// The verifier is in <c>11.0.0</c> for the PostgreSQL kinds (decided with #29): this
    /// package's contributor has no catalog probe, so each index is unverifiable and the report
    /// is not clean. With no probe to ask no connection is opened: the server of this context's
    /// connection string is not there.
    /// </summary>
    [TestMethod]
    public async Task The_verifier_reports_an_index_as_unverifiable_and_opens_no_connection()
    {
        using var context = Contexts.Of<IndexModels.Both>();

        var report = await context.Database.VerifySchemaKitAsync();

        Assert.IsFalse(report.IsClean);
        CollectionAssert.AreEquivalent(
            new[] { "SqlServer.Index clustered CX_invoices_issued on Invoices", "SqlServer.Index nonclustered UX_invoices_customer_number on Invoices" },
            report.Objects.Select(verified => $"{verified.Owner} {verified.Kind} {verified.Name} on {verified.Table}").ToList());
        Assert.IsTrue(report.Objects.All(verified => verified.Finding is CatalogFinding.Unverifiable));
        Assert.AreEqual(System.Data.ConnectionState.Closed, context.Database.GetDbConnection().State);
    }

    // ── Records from the review of pull request 407: what is scaffolded, and what the server makes of it ──

    /// <summary>
    /// A clustered index always says its compression, <c>NONE</c> where the declaration states
    /// none: it is the table's rows, and SQL Server keeps their compression where a statement
    /// names none, so the rebuild of an index that stops stating one would leave it compressed
    /// (<c>A_clustered_index_that_stops_saying_its_compression_loses_it_and_the_heap_it_leaves_keeps_it</c>).
    /// A nonclustered index says what is not <c>NONE</c>: the server takes none for it whatever
    /// its table has (<c>A_nonclustered_index_is_uncompressed_unless_its_statement_says_otherwise</c>).
    /// </summary>
    /// <remarks>
    /// The fourth diff is the record of what stays: a clustered index that is no longer declared
    /// is a drop alone, and the heap it leaves keeps its compression. No rebuild of the table is
    /// written for it.
    /// </remarks>
    [TestMethod]
    public void A_clustered_index_always_says_its_compression_and_a_nonclustered_one_what_is_not_none()
    {
        const string Drop = "DROP INDEX [CX] ON [Invoices];";
        const string Uncompressed = "CREATE CLUSTERED INDEX [CX] ON [Invoices] ([IssuedOn]) WITH (DATA_COMPRESSION = NONE);";

        CollectionAssert.AreEqual(
            new[] { "CREATE CLUSTERED INDEX [CX] ON [Invoices] ([IssuedOn]) WITH (DATA_COMPRESSION = PAGE);" },
            Diff<IndexModels.BareHeap, IndexModels.ClusteredWithPages>());
        CollectionAssert.AreEqual(new[] { Uncompressed }, Diff<IndexModels.BareHeap, IndexModels.ClusteredWithNoCompressionSaid>());
        CollectionAssert.AreEqual(new[] { Uncompressed }, Diff<IndexModels.BareHeap, IndexModels.ClusteredWithNoneSaid>());

        CollectionAssert.AreEqual(new[] { Drop, Uncompressed }, Diff<IndexModels.ClusteredWithPages, IndexModels.ClusteredWithNoCompressionSaid>());
        CollectionAssert.AreEqual(new[] { Drop, Uncompressed }, Diff<IndexModels.ClusteredWithPages, IndexModels.ClusteredWithNoneSaid>());
        CollectionAssert.AreEqual(
            new[] { Drop, "CREATE NONCLUSTERED INDEX [CX] ON [Invoices] ([IssuedOn]);" },
            Diff<IndexModels.ClusteredWithPages, IndexModels.NonclusteredInItsPlace>());
        CollectionAssert.AreEqual(new[] { Drop }, Diff<IndexModels.ClusteredWithPages, IndexModels.BareHeap>());

        const string ByNumber = "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Total])";
        CollectionAssert.AreEqual(new[] { ByNumber + ";" }, Diff<IndexModels.Bare, IndexModels.Indexed>());
        CollectionAssert.AreEqual(new[] { ByNumber + ";" }, Diff<IndexModels.Bare, IndexModels.IndexedUncompressed>());
        CollectionAssert.AreEqual(new[] { ByNumber + " WITH (DATA_COMPRESSION = ROW);" }, Diff<IndexModels.Bare, IndexModels.IndexedCompressed>());
        CollectionAssert.AreEqual(
            new[] { DropByNumber, ByNumber + ";" },
            Diff<IndexModels.IndexedCompressed, IndexModels.Indexed>());
    }

    /// <summary>
    /// No compression said and <c>Compression.None</c> are one index: the catalog has a
    /// compression for every index, and <c>NONE</c> is what each of the two leaves
    /// (<c>No_compression_said_and_none_said_leave_one_index</c>). A model that changes between
    /// them changes nothing, both ways, for both kinds, from the model and from its snapshot.
    /// With a name the two declarations have one key; without one they have two, and are one
    /// object still, since what is compared is what the database holds. The stored form says
    /// which of the two was written, and is not moved: the last lines.
    /// </summary>
    [TestMethod]
    public void No_compression_said_and_none_said_are_no_migration()
    {
        Same<IndexModels.Indexed, IndexModels.IndexedUncompressed>();
        Same<IndexModels.NonclusteredWithoutANameOrACompression, IndexModels.NonclusteredWithoutANameAndNoneSaid>();
        Same<IndexModels.ClusteredWithNoCompressionSaid, IndexModels.ClusteredWithNoneSaid>();
        Same<IndexModels.ClusteredWithoutANameOrACompression, IndexModels.ClusteredWithoutANameAndNoneSaid>();

        // The control: another compression is another index.
        Assert.AreEqual(2, Diff<IndexModels.Indexed, IndexModels.IndexedCompressed>().Count);
        Assert.AreEqual(2, Diff<IndexModels.IndexedUncompressed, IndexModels.IndexedCompressed>().Count);
        Assert.AreEqual(2, Diff<IndexModels.ClusteredWithNoneSaid, IndexModels.ClusteredWithPages>().Count);

        Assert.AreNotEqual(StoredKey<IndexModels.NonclusteredWithoutANameOrACompression>(), StoredKey<IndexModels.NonclusteredWithoutANameAndNoneSaid>());
        Assert.AreNotEqual(StoredKey<IndexModels.ClusteredWithoutANameOrACompression>(), StoredKey<IndexModels.ClusteredWithoutANameAndNoneSaid>());
        Assert.IsFalse(StoredValue<IndexModels.ClusteredWithNoCompressionSaid>().Contains("compression", StringComparison.Ordinal));
        StringAssert.Contains(StoredValue<IndexModels.ClusteredWithNoneSaid>(), "\"compression\":\"none\"");

        static void Same<TUnsaid, TNone>()
            where TUnsaid : ITestModel
            where TNone : ITestModel
        {
            var models = $"{typeof(TUnsaid).Name}, {typeof(TNone).Name}";
            Assert.AreEqual(0, Contexts.Diff<TUnsaid, TNone>().Count, models);
            Assert.AreEqual(0, Contexts.Diff<TNone, TUnsaid>().Count, models);
            Assert.AreEqual(0, Contexts.DiffFromSnapshot<TUnsaid, TNone>().Count, models);
            Assert.AreEqual(0, Contexts.DiffFromSnapshot<TNone, TUnsaid>().Count, models);
            Assert.AreEqual(0, Contexts.DiffToSnapshot<TUnsaid, TNone>().Count, models);
            Assert.AreEqual(0, Contexts.DiffToSnapshot<TNone, TUnsaid>().Count, models);
        }

        static (string Key, string Value) Stored<TModel>() where TModel : ITestModel
        {
            using var context = Contexts.Of<TModel>();
            var annotation = context.DesignTimeModel().FindEntityType(typeof(Invoice))!.GetAnnotations()
                .Single(annotation => annotation.Name.StartsWith("CodoMetis:SqlServer.Index:", StringComparison.Ordinal));
            return (annotation.Name, (string)annotation.Value!);
        }

        static string StoredKey<TModel>() where TModel : ITestModel => Stored<TModel>().Key;

        static string StoredValue<TModel>() where TModel : ITestModel => Stored<TModel>().Value;
    }

    /// <summary>
    /// SQL Server refuses a column made sparse, or plain again, under an index that
    /// reads it (<c>A_column_made_sparse_or_plain_again_is_refused_while_an_index_reads_it</c>).
    /// The kernel calls the change an alteration of another kind, no row of the table fits, and
    /// the index is out of the way, by itself and beside a default (issue 408). Said as a default
    /// alone, as it was, the row for a default left the index where it is, and the server refused
    /// the migration.
    /// </summary>
    [TestMethod]
    public void A_change_of_sparse_has_the_index_out_of_its_way_by_itself_and_beside_a_default()
    {
        const string Drop = "DROP INDEX [IX_invoices_number] ON [Invoices];";
        const string Create = "CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([Number]) INCLUDE ([Note]);";

        CollectionAssert.AreEqual(new[] { Drop, "AlterColumnOperation", Create }, Diff<IndexModels.WithTheNoteIncluded, IndexModels.IncludedColumnSparse>());
        CollectionAssert.AreEqual(new[] { Drop, "AlterColumnOperation", Create }, Diff<IndexModels.IncludedColumnSparse, IndexModels.WithTheNoteIncluded>());
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [IX_invoices_note] ON [Invoices];", "AlterColumnOperation", "CREATE NONCLUSTERED INDEX [IX_invoices_note] ON [Invoices] ([Note]);" },
            Diff<IndexModels.ByNoteNonclustered, IndexModels.KeyColumnSparse>());

        // A comment is of another kind too, for which the rebuild was not needed.
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.Indexed, IndexModels.KeyColumnWithACommentAndADefault>());
        CollectionAssert.AreEqual(new[] { DropByNumber, "AlterColumnOperation", CreateByNumber }, Diff<IndexModels.KeyColumnWithADefault, IndexModels.KeyColumnWithACommentAndADefault>());

        // Beside a default, in one migration, up and down.
        CollectionAssert.AreEqual(new[] { Drop, "AlterColumnOperation", Create }, Diff<IndexModels.IncludedColumnSparse, IndexModels.WithTheNoteIncludedAndADefault>());
        CollectionAssert.AreEqual(new[] { Drop, "AlterColumnOperation", Create }, Diff<IndexModels.WithTheNoteIncludedAndADefault, IndexModels.IncludedColumnSparse>());
        CollectionAssert.AreEqual(
            new[] { Drop, "AlterColumnOperation", Create },
            Contexts.DiffToSnapshot<IndexModels.WithTheNoteIncludedAndADefault, IndexModels.IncludedColumnSparse>().Shape(), "Down");
    }

    // ── A second clustered index (#400) ──

    /// <summary>
    /// The context's own model refused at the diff, on either side of it: as the target of a
    /// migration from <typeparamref name="TFrom" />, from its snapshot too, and as the source of
    /// the way back, which is how EF Core's scaffolder asks for a Down. The three say the same.
    /// </summary>
    private static List<SchemaDiagnostic> RefusedBothWays<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.Of<TFrom>();
        using var to = Contexts.Of<TTo>();
        var differ = to.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(from.Relational(), to.Relational()), typeof(TTo).Name);
        var fromTheSnapshot = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(from.Snapshot(), to.Relational()), typeof(TTo).Name);
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(to.Relational(), from.Relational()), typeof(TTo).Name);

        Assert.AreEqual(up.Message, fromTheSnapshot.Message);
        Assert.AreEqual(up.Message, down.Message);
        return [.. up.Diagnostics];
    }

    private static SecondClusteredIndex RefusedOnce<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
        => (SecondClusteredIndex)RefusedBothWays<TFrom, TTo>().Single();

    private const string Declared = "SqlServer.Index clustered 'CX_invoices_issued' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice";

    /// <summary>
    /// SQL Server keeps one clustered index for a table (Msg 1902), and a declared clustered index
    /// is refused at the diff wherever the table has one already: beside a primary key that is
    /// clustered because the model says nothing, beside one the model says is clustered, beside
    /// another declared clustered index, beside a clustered unique constraint and beside a
    /// clustered index of EF Core's own. Each finding names the way out.
    /// </summary>
    [TestMethod]
    public void A_second_clustered_index_is_refused_at_the_diff_both_ways()
    {
        var besideTheKey = RefusedOnce<IndexModels.Bare, IndexModels.ClusteredBesideAClusteredPrimaryKey>();
        Assert.AreEqual("SK3001", besideTheKey.Id);
        Assert.AreEqual("Invoices", besideTheKey.Table);
        Assert.AreEqual(Declared, besideTheKey.Object);
        Assert.AreEqual("the primary key 'PK_Invoices'", besideTheKey.Holder);
        StringAssert.Contains(besideTheKey.WayOut, "say HasKey(…).IsClustered(false)");
        StringAssert.Contains(besideTheKey.Message, "SQL Server keeps one clustered index for a table (Msg 1902)");

        var besideAKeySaidClustered = RefusedOnce<IndexModels.Bare, IndexModels.ClusteredBesideAKeySaidClustered>();
        Assert.AreEqual("the primary key 'PK_Invoices'", besideAKeySaidClustered.Holder);
        StringAssert.Contains(besideAKeySaidClustered.WayOut, "The model says the primary key is clustered: say HasKey(…).IsClustered(false) instead");

        var besideAnother = RefusedOnce<IndexModels.BareHeap, IndexModels.TwoClustered>();
        Assert.AreEqual(Declared, besideAnother.Holder);
        Assert.AreEqual("SqlServer.Index clustered 'CX_invoices_number' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice", besideAnother.Object);
        StringAssert.Contains(besideAnother.WayOut, "Declare all but one of them with ss.Nonclustered(…)");

        var besideAConstraint = RefusedOnce<IndexModels.BareHeap, IndexModels.ClusteredBesideAClusteredAlternateKey>();
        Assert.AreEqual("the unique constraint 'AK_Invoices_Number', which the model says is clustered,", besideAConstraint.Holder);
        StringAssert.Contains(besideAConstraint.WayOut, "Take IsClustered() off the alternate key");

        var besideANativeIndex = RefusedOnce<IndexModels.BareHeap, IndexModels.ClusteredBesideAClusteredNativeIndex>();
        Assert.AreEqual("EF Core's index 'IX_Invoices_Number', which the model says is clustered,", besideANativeIndex.Holder);
        StringAssert.Contains(besideANativeIndex.WayOut, "Take IsClustered() off EF Core's index");

        // The control of each: the key said to be nonclustered, a unique constraint that says
        // nothing, which SQL Server makes nonclustered, and one declared clustered index alone.
        CollectionAssert.AreEqual(new[] { CreateByIssued }, Diff<IndexModels.BareHeap, IndexModels.Clustered>());
        CollectionAssert.AreEqual(new[] { "AddUniqueConstraintOperation", CreateByIssued }, Diff<IndexModels.BareHeap, IndexModels.ClusteredBesideAnAlternateKey>());
        CollectionAssert.AreEqual(new[] { "AddUniqueConstraintOperation" }, Diff<IndexModels.BareHeap, IndexModels.ClusteredAlternateKey>());
    }

    /// <summary>
    /// The two orders the server takes are refused too (#400). The table has the declared
    /// clustered index first and then gets a primary key that says nothing: added to a table
    /// that had none, or <c>IsClustered(false)</c> taken away. SQL Server makes such a key
    /// nonclustered without an error, and the model the migration leads to is one no path builds
    /// from nothing. The check reads the model it leads to, so it does not matter which
    /// migration leads there.
    /// </summary>
    [TestMethod]
    public void A_primary_key_that_says_nothing_beside_a_declared_clustered_index_is_refused_whichever_migration_leads_to_it()
    {
        var added = RefusedOnce<IndexModels.ClusteredWithoutAKey, IndexModels.ClusteredAndAKeyThatSaysNothing>();
        var takenAway = RefusedOnce<IndexModels.ClusteredAndAKeyThatSaysNonclustered, IndexModels.ClusteredAndAKeyThatSaysNothing>();

        Assert.AreEqual(added, takenAway);
        Assert.AreEqual("the primary key 'PK_Invoices'", added.Holder);

        // The control: the same model with the word said, from either table.
        CollectionAssert.AreEqual(new[] { "AddPrimaryKeyOperation" }, Diff<IndexModels.ClusteredWithoutAKey, IndexModels.ClusteredAndAKeyThatSaysNonclustered>());
    }

    /// <summary>
    /// Every finding at once, in one exception beside the kernel's own: two declared clustered
    /// indexes beside a clustered primary key are two findings, each naming the key, which holds
    /// the table's clustered index first.
    /// </summary>
    [TestMethod]
    public void Two_clustered_indexes_beside_a_clustered_key_are_two_findings_at_once()
    {
        var findings = RefusedBothWays<IndexModels.Bare, IndexModels.TwoClusteredBesideAClusteredPrimaryKey>().Cast<SecondClusteredIndex>().ToList();

        CollectionAssert.AreEqual(new[] { Declared, "SqlServer.Index clustered 'CX_invoices_number' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice" }, findings.Select(finding => finding.Object).ToList());
        Assert.IsTrue(findings.TrueForAll(finding => finding.Holder == "the primary key 'PK_Invoices'"));
    }

    /// <summary>
    /// A declaration lands where the planner lands it, and the check reads each table it lands
    /// on: on the root of a TPC hierarchy it is one in each table, and each table's primary key
    /// is clustered, so two findings; on a split entity it is in the table that has its columns,
    /// and that table's key is the one named.
    /// </summary>
    [TestMethod]
    public void A_clustered_index_is_checked_in_each_table_it_lands_on()
    {
        var tpc = RefusedBothWays<IndexModels.TpcBare, IndexModels.TpcClustered>().Cast<SecondClusteredIndex>().ToList();
        CollectionAssert.AreEqual(new[] { "Letters", "Memos" }, tpc.Select(finding => finding.Table).ToList());
        CollectionAssert.AreEqual(new[] { "the primary key 'PK_Letters'", "the primary key 'PK_Memos'" }, tpc.Select(finding => finding.Holder).ToList());

        // The control: the key said to be nonclustered in both tables.
        Assert.HasCount(2, Diff<IndexModels.TpcBare, IndexModels.TpcClusteredOnHeaps>().Where(operation => operation.StartsWith("CREATE CLUSTERED INDEX", StringComparison.Ordinal)));

        var split = RefusedOnce<IndexModels.Bare, IndexModels.SplitClustered>();
        Assert.AreEqual("InvoiceNotes", split.Table);
        Assert.AreEqual("the primary key 'PK_InvoiceNotes'", split.Holder);
    }

    /// <summary>
    /// The model does not create a table that is excluded from migrations, so a primary key it
    /// says nothing of may be nonclustered there (decided by the maintainer on 2026-12-22 with
    /// #513): the declared clustered index is scaffolded, up and down, as it is beside a key the
    /// model says is nonclustered.
    /// </summary>
    [TestMethod]
    public void A_primary_key_that_says_nothing_holds_no_clustered_index_of_a_table_excluded_from_migrations()
    {
        Scaffolded<IndexModels.Excluded<IndexModels.Bare>, IndexModels.Excluded<IndexModels.ClusteredBesideAClusteredPrimaryKey>>();

        // As before: the key said to be nonclustered.
        Scaffolded<IndexModels.Excluded<IndexModels.BareHeap>, IndexModels.Excluded<IndexModels.Clustered>>();

        static void Scaffolded<TBare, TClustered>()
            where TBare : ITestModel
            where TClustered : ITestModel
        {
            CollectionAssert.AreEqual(new[] { CreateByIssued }, Diff<TBare, TClustered>());
            CollectionAssert.AreEqual(new[] { DropByIssued }, Diff<TClustered, TBare>());
            CollectionAssert.AreEqual(new[] { DropByIssued }, Contexts.DiffToSnapshot<TClustered, TBare>().Shape(), "Down");
        }
    }

    /// <summary>
    /// What the model does say of a table that is excluded from migrations is held against it: a
    /// primary key, a unique constraint or an index of EF Core's said to be clustered, and a
    /// second declared clustered index, each beside the holder it has on any other table. A
    /// primary key that says nothing is passed over, and what stands behind it is the holder.
    /// </summary>
    [TestMethod]
    public void A_second_clustered_index_the_model_names_is_refused_on_a_table_excluded_from_migrations_too()
    {
        const string Second = "SqlServer.Index clustered 'CX_invoices_number' on CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness.Invoice";

        Refused<IndexModels.ClusteredBesideAKeySaidClustered>(Declared, "the primary key 'PK_Invoices'");
        Refused<IndexModels.ClusteredBesideAClusteredAlternateKey>(Declared, "the unique constraint 'AK_Invoices_Number', which the model says is clustered,");
        Refused<IndexModels.ClusteredBesideAClusteredNativeIndex>(Declared, "EF Core's index 'IX_Invoices_Number', which the model says is clustered,");
        Refused<IndexModels.TwoClustered>(Second, Declared);
        Refused<IndexModels.TwoClusteredBesideAClusteredPrimaryKey>(Second, Declared);

        static void Refused<TModel>(string index, string holder)
            where TModel : ITestModel
        {
            var finding = RefusedOnce<IndexModels.Excluded<IndexModels.Bare>, IndexModels.Excluded<TModel>>();
            Assert.AreEqual("SK3001", finding.Id, typeof(TModel).Name);
            Assert.AreEqual("Invoices", finding.Table, typeof(TModel).Name);
            Assert.AreEqual(index, finding.Object, typeof(TModel).Name);
            Assert.AreEqual(holder, finding.Holder, typeof(TModel).Name);
        }
    }

    /// <summary>
    /// Whether a table is excluded is asked of each table a declaration lands on: of two tables
    /// of a TPC hierarchy the one that is excluded has no finding and the other has, and a split
    /// entity's index is judged by the table that has its columns, whichever the other one is.
    /// </summary>
    [TestMethod]
    public void Whether_a_table_is_excluded_is_asked_of_each_table_a_clustered_index_lands_on()
    {
        var tpc = RefusedOnce<IndexModels.TpcBare, IndexModels.TpcClusteredWithTheLettersExcluded>();
        Assert.AreEqual("Memos", tpc.Table);
        Assert.AreEqual("the primary key 'PK_Memos'", tpc.Holder);

        CollectionAssert.AreEqual(
            new[] { "CREATE CLUSTERED INDEX [CX_invoice_notes] ON [InvoiceNotes] ([Note]) WITH (DATA_COMPRESSION = NONE);" },
            Diff<IndexModels.SplitWithTheNotesExcluded, IndexModels.SplitClusteredWithTheNotesExcluded>());

        var split = RefusedOnce<IndexModels.Bare, IndexModels.Excluded<IndexModels.SplitClustered>>();
        Assert.AreEqual("InvoiceNotes", split.Table);
        Assert.AreEqual("the primary key 'PK_InvoiceNotes'", split.Holder);
    }

    /// <summary>
    /// A snapshot that holds a table with two clustered indexes, as one scaffolded before the
    /// check, is read on either side of a diff: only the context's own model is checked. The
    /// way off it is the key said to be nonclustered.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_second_clustered_index_is_read_both_ways()
    {
        using var before = Contexts.Of<IndexModels.ClusteredBesideAClusteredPrimaryKey>();
        using var now = Contexts.Of<IndexModels.Clustered>();

        // Written by EF Core's snapshot generator alone: scaffolded as a migration, the model is
        // refused first, as it is now.
        var snapshot = before.WrittenSnapshot();

        var differ = now.GetService<IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(new[] { "DropPrimaryKeyOperation", "AddPrimaryKeyOperation" }, differ.GetDifferences(snapshot, now.Relational()).Shape());
        CollectionAssert.AreEqual(new[] { "DropPrimaryKeyOperation", "AddPrimaryKeyOperation" }, differ.GetDifferences(now.Relational(), snapshot).Shape());
    }
}
