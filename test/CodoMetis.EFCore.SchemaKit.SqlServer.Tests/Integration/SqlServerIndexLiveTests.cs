using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The oracles of the plan's section 4 for <see cref="SqlServerIndex" /> (#378), on a live SQL
/// Server 2022: what the catalog holds after each path that creates an index, whether a row it
/// must refuse is refused, and whether a migration leaves the catalog <c>EnsureCreated()</c>
/// builds for its target. Every test has a database of its own.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerIndexLiveTests
{
    private const string Key = "dbo.Invoices | PK_Invoices | CLUSTERED PRIMARY KEY (Id)";

    private const string KeyOfAHeap = "dbo.Invoices | PK_Invoices | NONCLUSTERED PRIMARY KEY (Id)";

    private const string ByNumber = "dbo.Invoices | IX_invoices_number | NONCLUSTERED (Number) INCLUDE (Total)";

    private const string ByIssued = "dbo.Invoices | CX_invoices_issued | CLUSTERED (IssuedOn DESC, Id)";

    private const string OneNumber =
        "dbo.Invoices | UX_invoices_customer_number | NONCLUSTERED UNIQUE (CustomerId, Number DESC) INCLUDE (Total, Note) FILLFACTOR 80 COMPRESSION PAGE";

    private static readonly string[] Both = [ByIssued, KeyOfAHeap, OneNumber];

    private static List<string> Created<TModel>() where TModel : ITestModel
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database.Indexes();
    }

    /// <summary>
    /// What a migration left, said outright. The comparison with <c>EnsureCreated()</c> holds the
    /// two paths to each other, and both are this package's: a statement that is wrong in both
    /// would pass it.
    /// </summary>
    private static Action<LiveDatabase> Leaves(params string[] declared)
        => migrated => CollectionAssert.AreEqual(declared, migrated.Declared());

    // ── Every path that creates the index ──

    [TestMethod]
    public void EnsureCreated_creates_the_indexes()
        => CollectionAssert.AreEqual(Both, Created<IndexModels.Both>());

    [TestMethod]
    public void A_first_migration_creates_the_indexes()
    {
        using var database = new LiveDatabase();

        database.Create<IndexModels.Both>();

        CollectionAssert.AreEqual(Both, database.Indexes());
    }

    /// <summary>The script is applied, not read: one that lacks a terminator, or puts an index before its table, fails here.</summary>
    [TestMethod]
    public void The_create_script_creates_the_indexes()
    {
        using var database = new LiveDatabase();
        using var context = Contexts.Of<IndexModels.Both>();

        database.ExecuteScript(context.Database.GenerateCreateScript());

        CollectionAssert.AreEqual(Both, database.Indexes());
    }

    /// <summary>What the three migrations of <see cref="Stepped" /> lead to: the index on the renamed column, carrying one column less.</summary>
    private static readonly string[] Last =
    [
        ByIssued,
        KeyOfAHeap,
        OneNumber.Replace("Number DESC", "No DESC").Replace("(Total, Note)", "(Total)"),
    ];

    private static string Script(string? from = null, string? to = null, MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
    {
        using var context = Stepped.Of();
        return context.GetService<IMigrator>().GenerateScript(from, to, options);
    }

    /// <summary>
    /// Three migrations as one script: the table, the indexes, and a key's column renamed with
    /// the index created on its new name in the same migration. EF Core writes a migration as
    /// one batch, and the server compiles a batch before it runs any of it: an index's keys are
    /// looked up when the statement runs, so the plain statement is taken. (A filter's columns
    /// are bound when the batch is compiled, which the second provider's probe measured; that is
    /// the filter's to deal with, issue 379.)
    /// </summary>
    [TestMethod]
    public void The_migrations_script_leaves_what_EnsureCreated_builds()
    {
        using var database = new LiveDatabase();
        var script = Script();
        StringAssert.Contains(script, "\nGO\n");
        StringAssert.Contains(script, "EXEC sp_rename N'[Invoices].[Number]', N'No', 'COLUMN';");
        StringAssert.Contains(script, "CREATE UNIQUE NONCLUSTERED INDEX [UX_invoices_customer_number] ON [Invoices] ([CustomerId], [No] DESC)");

        database.ExecuteScript(script);

        CollectionAssert.AreEqual(Created<IndexModels.Renumbered>(), database.Indexes());
        CollectionAssert.AreEqual(Last, database.Indexes());
        CollectionAssert.AreEqual(
            new[] { Stepped.Invoices, Stepped.Indexes, Stepped.Renumbered },
            database.Column("SELECT MigrationId FROM __EFMigrationsHistory ORDER BY MigrationId"));
    }

    /// <summary>
    /// An idempotent script is run against a database at any migration, which is what it is for:
    /// here a new one, one at the second migration, and one that has them all.
    /// </summary>
    [TestMethod]
    public void The_idempotent_script_applies_to_a_database_at_any_migration()
    {
        var script = Script(options: MigrationsSqlGenerationOptions.Idempotent);

        using var empty = new LiveDatabase();
        empty.ExecuteScript(script);
        CollectionAssert.AreEqual(Last, empty.Indexes());

        using var halfway = new LiveDatabase();
        halfway.ExecuteScript(Script(to: Stepped.Indexes));
        CollectionAssert.AreEqual(Both, halfway.Indexes());
        halfway.ExecuteScript(script);
        CollectionAssert.AreEqual(Last, halfway.Indexes());

        // The second run does nothing, and has to get past every batch to find that out.
        empty.ExecuteScript(script);
        CollectionAssert.AreEqual(Last, empty.Indexes());
    }

    /// <summary>The runtime's path: <c>Migrate()</c> applies the three migrations and records them, and takes them back one by one.</summary>
    [TestMethod]
    public void Migrate_applies_the_migrations_and_takes_them_back()
    {
        using var database = new LiveDatabase();
        using var context = Stepped.Of(database.ConnectionString);

        context.Database.Migrate();

        CollectionAssert.AreEqual(Last, database.Indexes());
        Assert.AreEqual(0, context.Database.GetPendingMigrations().Count());

        var migrator = context.GetService<IMigrator>();
        migrator.Migrate(Stepped.Indexes);
        CollectionAssert.AreEqual(Both, database.Indexes());

        migrator.Migrate(Stepped.Invoices);
        CollectionAssert.AreEqual(new[] { KeyOfAHeap }, database.Indexes());
    }

    /// <summary>EF Core's own name for an index on the columns, which is what a consumer who names nothing expects.</summary>
    [TestMethod]
    public void A_default_name_reaches_the_catalog()
    {
        using var database = new LiveDatabase();

        database.Create<IndexModels.Unnamed>();

        CollectionAssert.AreEqual(
            new[]
            {
                "dbo.Invoices | IX_Invoices_CustomerId_Number | NONCLUSTERED (CustomerId, Number)",
                "dbo.Invoices | IX_Invoices_IssuedOn | CLUSTERED (IssuedOn)",
            },
            database.Declared());
    }

    [TestMethod]
    public void A_key_through_a_complex_property_reaches_the_catalog_as_its_column()
    {
        using var database = new LiveDatabase();

        database.Create<IndexModels.ByCityAndZip>();

        CollectionAssert.AreEqual(
            new[] { "dbo.Invoices | IX_Invoices_Billing_City_Billing_Zip | NONCLUSTERED (Billing_City, Billing_Zip DESC) INCLUDE (Number)" },
            database.Declared());
    }

    /// <summary>
    /// Every option the catalog holds reaches it, and the two that say how the index is built
    /// are taken by the server, in the migration's transaction: an edition that builds no index
    /// online refuses the statement, and this one does not.
    /// </summary>
    [TestMethod]
    public void Every_option_reaches_the_catalog()
    {
        using var database = new LiveDatabase();

        database.Create<IndexModels.WithEveryOption>();

        CollectionAssert.AreEqual(new[] { OneNumber }, database.Declared());

        using var plain = new LiveDatabase();
        plain.Create<IndexModels.IndexedBuiltOnline>();
        CollectionAssert.AreEqual(new[] { ByNumber }, plain.Declared());
    }

    /// <summary>
    /// A name that is taken fails and replaces nothing: the statement says neither
    /// <c>DROP_EXISTING</c> nor <c>IF NOT EXISTS</c>, so an index somebody made by hand under the
    /// declared name is still the one it was after the migration that met it was refused (Msg 1913).
    /// </summary>
    [TestMethod]
    public void A_name_that_is_taken_fails_and_replaces_nothing()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.Bare>();
        database.Execute("CREATE NONCLUSTERED INDEX [IX_invoices_number] ON [Invoices] ([CustomerId]);");
        var storage = database.StorageOf(IndexModels.ByNumberName);

        var refused = Assert.ThrowsExactly<SqlException>(() => database.Migrate<IndexModels.Bare, IndexModels.Indexed>());

        Assert.AreEqual(1913, refused.Number);
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | IX_invoices_number | NONCLUSTERED (CustomerId)" }, database.Declared());
        Assert.AreEqual(storage, database.StorageOf(IndexModels.ByNumberName));
    }

    /// <summary>
    /// And a drop says no <c>IF EXISTS</c>: an index that is gone already is a database that
    /// differs from the snapshot, and the migration fails on it (Msg 3701).
    /// </summary>
    [TestMethod]
    public void A_drop_of_an_index_that_is_gone_fails()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.Indexed>();
        database.Execute("DROP INDEX [IX_invoices_number] ON [Invoices];");

        Assert.AreEqual(3701, Assert.ThrowsExactly<SqlException>(() => database.Migrate<IndexModels.Indexed, IndexModels.Bare>()).Number);
    }

    // ── Behaviour: what must fail does, what must pass does ──

    private static void Save<TModel>(LiveDatabase database, int customer, string number, string? note = null)
        where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Set<Invoice>().Add(new Invoice { CustomerId = customer, Number = number, Note = note, IssuedOn = new DateTime(2026, 12, 4) });
        context.SaveChanges();
    }

    [TestMethod]
    public void A_second_invoice_of_a_customers_number_is_refused_and_every_other_is_not()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.Both>();

        Save<IndexModels.Both>(database, 1, "A-1");

        // The one thing the index is for: Msg 2601, a duplicate key in a unique index.
        var refused = Assert.ThrowsExactly<DbUpdateException>(() => Save<IndexModels.Both>(database, 1, "A-1"));
        Assert.AreEqual(2601, ((SqlException)refused.InnerException!).Number);
        StringAssert.Contains(refused.InnerException!.Message, IndexModels.OneNumberName);

        // Each differs from the refused row in one key.
        Save<IndexModels.Both>(database, 1, "A-2");
        Save<IndexModels.Both>(database, 2, "A-1");

        using var read = Contexts.Of<IndexModels.Both>(database.ConnectionString);
        Assert.AreEqual(3, read.Set<Invoice>().Count());
    }

    /// <summary>
    /// The control of the test above: the same index declared without <c>unique:</c> takes the
    /// second row. And a clustered index that is unique refuses it as a nonclustered one does.
    /// </summary>
    [TestMethod]
    public void An_index_that_is_not_unique_takes_the_row_and_a_unique_clustered_one_refuses_it()
    {
        using var plain = new LiveDatabase();
        plain.Create<IndexModels.Indexed>();
        Save<IndexModels.Indexed>(plain, 1, "A-1");
        Save<IndexModels.Indexed>(plain, 1, "A-1");

        using var clustered = new LiveDatabase();
        clustered.Create<IndexModels.OneNote>();
        Save<IndexModels.OneNote>(clustered, 1, "A-1", note: "first");

        var refused = Assert.ThrowsExactly<DbUpdateException>(() => Save<IndexModels.OneNote>(clustered, 2, "A-2", note: "first"));
        Assert.AreEqual(2601, ((SqlException)refused.InnerException!).Number);
        Save<IndexModels.OneNote>(clustered, 2, "A-2", note: "second");
    }

    /// <summary>
    /// SQL Server takes two nulls for the same value: a unique index holds one row without a
    /// note, and refuses the second. PostgreSQL keeps both unless the index says otherwise, which
    /// is why this package has no <c>nullsDistinct:</c>.
    /// </summary>
    [TestMethod]
    public void A_unique_index_takes_one_null_and_refuses_the_second()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.OneNote>();

        Save<IndexModels.OneNote>(database, 1, "A-1", note: null);

        var refused = Assert.ThrowsExactly<DbUpdateException>(() => Save<IndexModels.OneNote>(database, 2, "A-2", note: null));
        Assert.AreEqual(2601, ((SqlException)refused.InnerException!).Number);
    }

    // ── Catalog equivalence: a migration leaves what EnsureCreated would have built ──

    private static void AssertMigratesTo<TFrom, TTo>(Action<LiveDatabase>? also = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var migrated = new LiveDatabase();

        migrated.Create<TFrom>();
        var before = migrated.Indexes();
        migrated.Migrate<TFrom, TTo>();

        CollectionAssert.AreEqual(Created<TTo>(), migrated.Indexes(), "Before the migration: " + string.Join("\n", before));
        also?.Invoke(migrated);
    }

    /// <summary>Whether the index a migration leaves is the one that was there: by its storage, which a rename keeps and a create does not.</summary>
    private static bool KeepsTheIndex<TFrom, TTo>(string name, string? renamedTo = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var database = new LiveDatabase();
        database.Create<TFrom>();
        var storage = database.StorageOf(name);

        database.Migrate<TFrom, TTo>();

        return storage == database.StorageOf(renamedTo ?? name);
    }

    [TestMethod]
    public void Adding_an_index_to_a_table_that_exists()
    {
        AssertMigratesTo<IndexModels.Bare, IndexModels.Indexed>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.BareHeap, IndexModels.Both>(Leaves(ByIssued, OneNumber));
    }

    [TestMethod]
    public void Dropping_an_index()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.Bare>(Leaves());
        AssertMigratesTo<IndexModels.Both, IndexModels.BareHeap>(Leaves());
        AssertMigratesTo<IndexModels.Both, IndexModels.Clustered>(Leaves(ByIssued));
    }

    /// <summary>
    /// Through <c>sp_rename</c>, in place: the index that is there afterwards is the one that was
    /// there before, by the identity of its storage. The last line is the oracle's own control:
    /// an index that was dropped and created has another.
    /// </summary>
    [TestMethod]
    public void Renaming_an_index_keeps_the_index()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.Renamed>(Leaves(ByNumber.Replace(IndexModels.ByNumberName, "IX_invoices_no")));
        AssertMigratesTo<IndexModels.Clustered, IndexModels.ClusteredRenamed>(Leaves(ByIssued.Replace(IndexModels.ByIssuedName, "CX_invoices_date")));

        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.Renamed>(IndexModels.ByNumberName, "IX_invoices_no"));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Clustered, IndexModels.ClusteredRenamed>(IndexModels.ByIssuedName, "CX_invoices_date"));
        Assert.IsFalse(KeepsTheIndex<IndexModels.Indexed, IndexModels.IndexedUniquely>(IndexModels.ByNumberName), "The oracle: an index that was dropped and created has another storage.");
    }

    /// <summary>A name with a bracket, a quote and a dot in it: the procedure finds the index, and the new name is the one declared, to the character.</summary>
    [TestMethod]
    public void Renaming_an_index_whose_name_has_a_bracket_and_a_quote()
    {
        AssertMigratesTo<IndexModels.OddlyNamed, IndexModels.OddlyRenamed>(
            Leaves("dbo.Invoices | IX_it's.plain] | NONCLUSTERED (Number)"));
        Assert.IsTrue(KeepsTheIndex<IndexModels.OddlyNamed, IndexModels.OddlyRenamed>("IX_it's [odd]", "IX_it's.plain]"));
    }

    // ── The index changes under its name ──
    //
    // Nothing of EF Core's is in these migrations, so nothing but the contributor's own answer
    // decides them. Written as a rename to the name the index has, each would be taken by the
    // server and leave the index as it was.

    [TestMethod]
    public void Adding_an_included_column_under_the_same_name()
        => AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedWithTheNoteIncluded>(Leaves(ByNumber.Replace("(Total)", "(Total, Note)")));

    [TestMethod]
    public void Making_an_index_unique_under_the_same_name()
        => AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedUniquely>(Leaves(ByNumber.Replace("NONCLUSTERED (", "NONCLUSTERED UNIQUE (")));

    [TestMethod]
    public void Turning_a_key_around_under_the_same_name()
        => AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedDescending>(Leaves(ByNumber.Replace("(Number)", "(Number DESC)")));

    /// <summary>
    /// A fill factor and a compression are in the catalog, and so they are part of the index
    /// (decided with #29): a change of either is a rebuild, and the catalog holds the new one.
    /// </summary>
    [TestMethod]
    public void Changing_the_fill_factor_and_the_compression_under_the_same_name()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedWithAFillFactor>(Leaves(ByNumber + " FILLFACTOR 70"));
        AssertMigratesTo<IndexModels.IndexedWithAFillFactor, IndexModels.Indexed>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedCompressed>(Leaves(ByNumber + " COMPRESSION ROW"));
        AssertMigratesTo<IndexModels.IndexedCompressed, IndexModels.Indexed>(Leaves(ByNumber));
    }

    /// <summary>
    /// No compression said and <c>Compression.None</c> leave one index, for both kinds: the
    /// catalog holds <c>NONE</c> for each, and a migration between the two models changes
    /// nothing, so the index that was there is there afterwards, by its storage.
    /// </summary>
    [TestMethod]
    public void No_compression_said_and_none_said_leave_one_index()
    {
        CollectionAssert.AreEqual(Compressions<IndexModels.Indexed>(), Compressions<IndexModels.IndexedUncompressed>());
        CollectionAssert.AreEqual(Compressions<IndexModels.ClusteredWithNoCompressionSaid>(), Compressions<IndexModels.ClusteredWithNoneSaid>());
        CollectionAssert.AreEqual(
            new[] { "dbo.Invoices | CX | CLUSTERED | NONE", "dbo.Invoices | PK_Invoices | NONCLUSTERED | NONE" },
            Compressions<IndexModels.ClusteredWithNoCompressionSaid>());

        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.IndexedUncompressed>(IndexModels.ByNumberName));
        Assert.IsTrue(KeepsTheIndex<IndexModels.IndexedUncompressed, IndexModels.Indexed>(IndexModels.ByNumberName));
        Assert.IsTrue(KeepsTheIndex<IndexModels.ClusteredWithNoCompressionSaid, IndexModels.ClusteredWithNoneSaid>("CX"));
        Assert.IsTrue(KeepsTheIndex<IndexModels.ClusteredWithNoneSaid, IndexModels.ClusteredWithNoCompressionSaid>("CX"));
    }

    /// <summary>The compression of every index and heap <c>EnsureCreated()</c> builds for a model.</summary>
    private static List<string> Compressions<TModel>() where TModel : ITestModel
    {
        using var created = new LiveDatabase();
        using var context = Contexts.Of<TModel>(created.ConnectionString);
        context.Database.EnsureCreated();
        return created.Compressions();
    }

    /// <summary>
    /// The bounds the declaration holds a fill factor to are the server's: 1 and 100 are taken,
    /// and the next number on either side is refused (Msg 129).
    /// </summary>
    [TestMethod]
    public void The_bounds_of_a_fill_factor_are_the_servers()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.Bare>();

        CollectionAssert.AreEqual(new[] { 129 }, database.Messages("CREATE NONCLUSTERED INDEX [IX_0] ON [Invoices] ([Number]) WITH (FILLFACTOR = 0);"));
        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages("CREATE NONCLUSTERED INDEX [IX_1] ON [Invoices] ([Number]) WITH (FILLFACTOR = 1);"));
        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages("CREATE NONCLUSTERED INDEX [IX_100] ON [Invoices] ([Number]) WITH (FILLFACTOR = 100);"));
        CollectionAssert.AreEqual(new[] { 129 }, database.Messages("CREATE NONCLUSTERED INDEX [IX_101] ON [Invoices] ([Number]) WITH (FILLFACTOR = 101);"));

        CollectionAssert.AreEqual(
            new[]
            {
                "dbo.Invoices | IX_1 | NONCLUSTERED (Number) FILLFACTOR 1",
                "dbo.Invoices | IX_100 | NONCLUSTERED (Number) FILLFACTOR 100",
            },
            database.Declared());
    }

    /// <summary>Which of the two an index is, under the name it has: the nonclustered one goes and the clustered one comes.</summary>
    [TestMethod]
    public void Making_an_index_the_clustered_one_under_the_same_name()
        => AssertMigratesTo<IndexModels.IndexedOnAHeap, IndexModels.IndexedAsTheClusteredOne>(
            Leaves("dbo.Invoices | IX_invoices_number | CLUSTERED (Number)"));

    /// <summary>
    /// How an index is built is no migration (decided with #29): the index is the one it was, by
    /// its storage, and no statement is written.
    /// </summary>
    [TestMethod]
    public void A_change_of_how_an_index_is_built_leaves_the_index_the_one_it_was()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.IndexedBuiltOnline>(Leaves(ByNumber));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.IndexedBuiltOnline>(IndexModels.ByNumberName));
    }

    // ── EF Core renames what the index reads ──

    /// <summary>The index follows the rename by itself: the catalog names the new column, SchemaKit wrote nothing, and the index is the one it was.</summary>
    [TestMethod]
    public void Renaming_a_column_the_index_reads()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.KeyColumnRenamed>(Leaves(ByNumber.Replace("(Number)", "(No)")));
        AssertMigratesTo<IndexModels.Indexed, IndexModels.IncludedColumnRenamed>(Leaves(ByNumber.Replace("(Total)", "(Amount)")));
        AssertMigratesTo<IndexModels.Clustered, IndexModels.ClusteredKeyColumnRenamed>(Leaves(ByIssued.Replace("IssuedOn", "Issued")));

        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.KeyColumnRenamed>(IndexModels.ByNumberName));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.IncludedColumnRenamed>(IndexModels.ByNumberName));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Clustered, IndexModels.ClusteredKeyColumnRenamed>(IndexModels.ByIssuedName));
    }

    /// <summary>A default name has the column in it: the index is renamed after the column, in place.</summary>
    [TestMethod]
    public void Renaming_the_key_column_of_a_default_named_index()
    {
        AssertMigratesTo<IndexModels.Unnamed, IndexModels.UnnamedKeyColumnRenamed>(Leaves(
            "dbo.Invoices | IX_Invoices_CustomerId_No | NONCLUSTERED (CustomerId, No)",
            "dbo.Invoices | IX_Invoices_IssuedOn | CLUSTERED (IssuedOn)"));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Unnamed, IndexModels.UnnamedKeyColumnRenamed>("IX_Invoices_CustomerId_Number", "IX_Invoices_CustomerId_No"));
    }

    /// <summary>
    /// EF Core renames the table and its primary key with it, which it writes as the key dropped
    /// and added. A declared index follows the table; under a clustered primary key that is
    /// dropped the server builds the nonclustered index again by itself, and it is still there.
    /// </summary>
    [TestMethod]
    public void Renaming_the_table()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.TableRenamed>(Leaves(ByNumber.Replace("dbo.Invoices", "dbo.Bills")));
        AssertMigratesTo<IndexModels.Clustered, IndexModels.ClusteredTableRenamed>(Leaves(ByIssued.Replace("dbo.Invoices", "dbo.Bills")));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Clustered, IndexModels.ClusteredTableRenamed>(IndexModels.ByIssuedName));
    }

    /// <summary>The table and the key's column renamed in one migration: the index follows both, and is the one it was.</summary>
    [TestMethod]
    public void Renaming_the_table_and_a_column_the_index_reads()
    {
        AssertMigratesTo<IndexModels.IndexedOnAHeap, IndexModels.TableAndKeyColumnRenamed>(
            Leaves(ByNumber.Replace("dbo.Invoices", "dbo.Bills").Replace("(Number)", "(No)")));
        Assert.IsTrue(KeepsTheIndex<IndexModels.IndexedOnAHeap, IndexModels.TableAndKeyColumnRenamed>(IndexModels.ByNumberName));
    }

    [TestMethod]
    public void Moving_the_table_to_another_schema_and_back()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.TableMoved>(Leaves(ByNumber.Replace("dbo.Invoices", "billing.Invoices")));
        AssertMigratesTo<IndexModels.TableMoved, IndexModels.Indexed>(Leaves(ByNumber));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.TableMoved>(IndexModels.ByNumberName));
    }

    /// <summary>The move and a rename of the index in one migration: the procedure finds the index in the table's new schema, and it is the same index.</summary>
    [TestMethod]
    public void Moving_the_table_and_renaming_its_index_keeps_the_index()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.TableMovedAndIndexRenamed>(
            Leaves(ByNumber.Replace("dbo.Invoices", "billing.Invoices").Replace(IndexModels.ByNumberName, "IX_invoices_no")));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.TableMovedAndIndexRenamed>(IndexModels.ByNumberName, "IX_invoices_no"));
    }

    [TestMethod]
    public void Dropping_the_index_of_a_table_in_a_schema()
        => AssertMigratesTo<IndexModels.TableMoved, IndexModels.MovedBare>(Leaves());

    // ── EF Core alters or drops what the index reads ──
    //
    // The server refuses each of these while the index is there (SqlServerImpactLiveTests), so
    // the migration takes the index out of the way and builds it again. Answered otherwise, the
    // migration is refused where it is applied.

    [TestMethod]
    public void Altering_the_type_of_a_column_the_index_reads()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.KeyColumnWidened>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.KeyColumnWidened, IndexModels.Indexed>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.Indexed, IndexModels.IncludedColumnRetyped>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.Clustered, IndexModels.ClusteredKeyColumnRetyped>(Leaves(ByIssued));
    }

    /// <summary>
    /// A column that has to be there from now on is refused under an index, and one that may be
    /// null from now on is taken. The change says neither which (issue 402), so both ways have
    /// the index out of the way, and both apply.
    /// </summary>
    [TestMethod]
    public void Changing_whether_a_column_the_index_reads_may_be_null()
    {
        AssertMigratesTo<IndexModels.KeyColumnOptional, IndexModels.Indexed>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.Indexed, IndexModels.KeyColumnOptional>(Leaves(ByNumber));

        const string WithTheNote = "dbo.Invoices | IX_invoices_number | NONCLUSTERED (Number) INCLUDE (Note)";
        AssertMigratesTo<IndexModels.WithTheNoteIncluded, IndexModels.IncludedColumnRequired>(Leaves(WithTheNote));
        AssertMigratesTo<IndexModels.IncludedColumnRequired, IndexModels.WithTheNoteIncluded>(Leaves(WithTheNote));

        const string ByNote = "dbo.Invoices | CX_invoices_note | CLUSTERED (Note)";
        AssertMigratesTo<IndexModels.ByNote, IndexModels.ByNoteRequired>(Leaves(ByNote));
        AssertMigratesTo<IndexModels.ByNoteRequired, IndexModels.ByNote>(Leaves(ByNote));
    }

    /// <summary>
    /// A default is a constraint of its own, and the provider writes no <c>ALTER COLUMN</c> for
    /// it: the index stays, and is the one it was.
    /// </summary>
    [TestMethod]
    public void Giving_a_key_column_a_default_leaves_the_index_the_one_it_was()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.KeyColumnWithADefault>(Leaves(ByNumber));
        AssertMigratesTo<IndexModels.KeyColumnWithADefault, IndexModels.Indexed>(Leaves(ByNumber));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.KeyColumnWithADefault>(IndexModels.ByNumberName));
    }

    [TestMethod]
    public void Dropping_a_column_the_index_reads()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.WithoutTheTotal>(Leaves(ByNumber.Replace(" INCLUDE (Total)", "")));
        AssertMigratesTo<IndexModels.Indexed, IndexModels.WithoutTheNumber>(Leaves(ByNumber.Replace("(Number)", "(CustomerId)")));
        AssertMigratesTo<IndexModels.Clustered, IndexModels.ClusteredWithoutTheDate>(Leaves(ByIssued.Replace("(IssuedOn DESC, Id)", "(CustomerId, Id)")));
    }

    [TestMethod]
    public void Dropping_a_column_the_index_does_not_read_leaves_the_index_the_one_it_was()
    {
        AssertMigratesTo<IndexModels.Indexed, IndexModels.WithoutTheNote>(Leaves(ByNumber));
        Assert.IsTrue(KeepsTheIndex<IndexModels.Indexed, IndexModels.WithoutTheNote>(IndexModels.ByNumberName));
    }

    /// <summary>
    /// The key becomes a computed column. The provider writes that as <c>DROP COLUMN</c> and
    /// <c>ADD</c>, and the dialect says a column was dropped: under the index the drop is refused.
    /// </summary>
    [TestMethod]
    public void Making_a_key_column_a_computed_one()
        => AssertMigratesTo<IndexModels.Indexed, IndexModels.KeyColumnComputed>(Leaves(ByNumber));

    // ── More than one table ──

    private const string OrdersByNumber = "dbo.Orders | IX_invoices_number | NONCLUSTERED (Number)";

    /// <summary>One index name on two tables, and one of the two dropped: the other is still there, and is the one it was.</summary>
    [TestMethod]
    public void Dropping_an_index_leaves_its_namesake_on_another_table()
    {
        AssertMigratesTo<IndexModels.Bare, IndexModels.TwoTables>(Leaves(ByNumber, OrdersByNumber));
        AssertMigratesTo<IndexModels.TwoTables, IndexModels.TwoTablesOneIndex>(Leaves(OrdersByNumber));
    }

    [TestMethod]
    public void Dropping_a_table_and_its_index()
        => AssertMigratesTo<IndexModels.TwoTables, IndexModels.InvoicesAlone>(Leaves(ByNumber));

    /// <summary>
    /// An index declared on the root of a TPC hierarchy is one in each table, under one name,
    /// and each is its table's alone: a code taken in one table is free in the other.
    /// </summary>
    [TestMethod]
    public void An_index_on_a_TPC_root_is_in_each_table_and_each_is_its_tables_alone()
    {
        AssertMigratesTo<IndexModels.TpcBare, IndexModels.Tpc>(Leaves(
            "dbo.Letters | UX_documents_code | NONCLUSTERED UNIQUE (Code)",
            "dbo.Memos | UX_documents_code | NONCLUSTERED UNIQUE (Code)"));
        AssertMigratesTo<IndexModels.Tpc, IndexModels.TpcBare>(Leaves());

        using var database = new LiveDatabase();
        database.Create<IndexModels.Tpc>();
        void Save(Document document)
        {
            using var context = Contexts.Of<IndexModels.Tpc>(database.ConnectionString);
            context.Add(document);
            context.SaveChanges();
        }

        Save(new Letter { Code = "X" });
        Save(new Memo { Code = "X" });
        var refused = Assert.ThrowsExactly<DbUpdateException>(() => Save(new Letter { Code = "X" }));
        Assert.AreEqual(2601, ((SqlException)refused.InnerException!).Number);
        StringAssert.Contains(refused.InnerException!.Message, "dbo.Letters");
    }

    // ── A snapshot ──

    /// <summary>
    /// The migration scaffolded from the compiled snapshot of the model the database was created
    /// from, which is what a consumer's second <c>migrations add</c> diffs.
    /// </summary>
    [TestMethod]
    public void A_migration_from_the_snapshot_leaves_what_EnsureCreated_builds()
    {
        using var migrated = new LiveDatabase();

        migrated.Create<IndexModels.Both>();
        migrated.MigrateFromSnapshot<IndexModels.Both, IndexModels.Renumbered>();

        CollectionAssert.AreEqual(Created<IndexModels.Renumbered>(), migrated.Indexes());
        CollectionAssert.AreEqual(Last, migrated.Indexes());
    }

    /// <summary>
    /// A record of the server's rule, in statements written by hand. Why a clustered index
    /// always says its compression and a nonclustered one need not: a clustered index made of
    /// a compressed heap takes the heap's compression when its statement names none, and a
    /// nonclustered index of the same table takes none.
    /// </summary>
    [TestMethod]
    public void A_clustered_index_takes_the_compression_of_the_heap_it_is_made_of_when_none_is_said()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE [Heap] ([Id] int NOT NULL, [A] int NOT NULL) WITH (DATA_COMPRESSION = PAGE);");

        database.Execute("CREATE CLUSTERED INDEX [CX_heap] ON [Heap] ([A]);");
        database.Execute("CREATE NONCLUSTERED INDEX [IX_heap] ON [Heap] ([Id]);");

        CollectionAssert.AreEqual(
            new[] { "dbo.Heap | CX_heap | CLUSTERED (A) COMPRESSION PAGE", "dbo.Heap | IX_heap | NONCLUSTERED (Id)" },
            database.Indexes());
    }

    // ── A clustered index's compression (the review of pull request 407) ──

    /// <summary>
    /// A clustered index is the table's rows, and SQL Server keeps their compression where a
    /// statement names none. So the statement for a clustered index always names it: declared
    /// with <c>Compression.Page</c> and then with none, or with <c>Compression.None</c>, the
    /// index is rebuilt and is what <c>EnsureCreated()</c> builds, <c>NONE</c>. Without the
    /// word in the statement the rebuilt index stayed <c>PAGE</c>, and the migration applied.
    /// </summary>
    /// <remarks>
    /// The second half is a record, and the migration that applies and leaves another table
    /// than the model declares: the heap a compressed clustered index leaves behind keeps the
    /// compression, when a nonclustered index takes its place and when nothing does, where
    /// <c>EnsureCreated()</c> builds an uncompressed heap. The package creates nothing on the
    /// heap, so no statement of its own reaches it, and it writes no rebuild of a table.
    /// Nothing sees it but this test: <see cref="LiveDatabase.Indexes" /> has no row for a heap.
    /// </remarks>
    [TestMethod]
    public void A_clustered_index_that_stops_saying_its_compression_loses_it_and_the_heap_it_leaves_keeps_it()
    {
        const string Key = "dbo.Invoices | PK_Invoices | NONCLUSTERED | NONE";

        static (List<string> Migrated, List<string> Created) To<TTo>() where TTo : ITestModel
        {
            using var migrated = new LiveDatabase();
            migrated.Create<IndexModels.ClusteredWithPages>();
            CollectionAssert.AreEqual(new[] { "dbo.Invoices | CX | CLUSTERED | PAGE", Key }, migrated.Compressions());
            migrated.Migrate<IndexModels.ClusteredWithPages, TTo>();

            return (migrated.Compressions(), Compressions<TTo>());
        }

        var (migrated, created) = To<IndexModels.ClusteredWithNoCompressionSaid>();
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | CX | CLUSTERED | NONE", Key }, migrated);
        CollectionAssert.AreEqual(migrated, created);

        (migrated, created) = To<IndexModels.ClusteredWithNoneSaid>();
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | CX | CLUSTERED | NONE", Key }, migrated);
        CollectionAssert.AreEqual(migrated, created);

        // The record: the heap.
        (migrated, created) = To<IndexModels.NonclusteredInItsPlace>();
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | (heap) | HEAP | PAGE", "dbo.Invoices | CX | NONCLUSTERED | NONE", Key }, migrated);
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | (heap) | HEAP | NONE", "dbo.Invoices | CX | NONCLUSTERED | NONE", Key }, created);

        (migrated, created) = To<IndexModels.BareHeap>();
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | (heap) | HEAP | PAGE", Key }, migrated);
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | (heap) | HEAP | NONE", Key }, created);

        // The way out the package's page names: a statement of the consumer's own.
        using var byHand = new LiveDatabase();
        byHand.Create<IndexModels.ClusteredWithPages>();
        byHand.Migrate<IndexModels.ClusteredWithPages, IndexModels.BareHeap>();
        byHand.Execute("ALTER TABLE [Invoices] REBUILD WITH (DATA_COMPRESSION = NONE);");
        CollectionAssert.AreEqual(created, byHand.Compressions());
    }

    /// <summary>
    /// What the rule costs, and it is accepted (the maintainer's decision on pull request 407,
    /// 2026-12-04): a clustered index declared without a compression, on a heap somebody
    /// compressed by hand, takes the compression off. The model says the rows are not
    /// compressed, and the statement says what the model says.
    /// </summary>
    [TestMethod]
    public void A_clustered_index_that_says_no_compression_takes_off_what_a_heap_was_given_by_hand()
    {
        const string Key = "dbo.Invoices | PK_Invoices | NONCLUSTERED | NONE";

        using var database = new LiveDatabase();
        database.Create<IndexModels.BareHeap>();
        database.Execute("ALTER TABLE [Invoices] REBUILD WITH (DATA_COMPRESSION = PAGE);");
        CollectionAssert.AreEqual(new[] { "dbo.Invoices | (heap) | HEAP | PAGE", Key }, database.Compressions());

        database.Migrate<IndexModels.BareHeap, IndexModels.ClusteredWithNoCompressionSaid>();

        CollectionAssert.AreEqual(new[] { "dbo.Invoices | CX | CLUSTERED | NONE", Key }, database.Compressions());
        CollectionAssert.AreEqual(Compressions<IndexModels.ClusteredWithNoCompressionSaid>(), database.Compressions());
    }

    /// <summary>
    /// A nonclustered index that says no compression gets none, whatever its table has, so its
    /// statement names a compression only where it is not <c>NONE</c>: rebuilt from an index
    /// that was compressed, on rows that are compressed, and on a heap somebody compressed by
    /// hand. Each is what <c>EnsureCreated()</c> builds for the index.
    /// </summary>
    [TestMethod]
    public void A_nonclustered_index_is_uncompressed_unless_its_statement_says_otherwise()
    {
        const string Key = "dbo.Invoices | PK_Invoices | NONCLUSTERED | NONE";

        using (var rebuilt = new LiveDatabase())
        {
            rebuilt.Create<IndexModels.IndexedCompressed>();
            StringAssert.Contains(string.Join("\n", rebuilt.Compressions()), "dbo.Invoices | IX_invoices_number | NONCLUSTERED | ROW");

            rebuilt.Migrate<IndexModels.IndexedCompressed, IndexModels.Indexed>();

            CollectionAssert.AreEqual(Compressions<IndexModels.Indexed>(), rebuilt.Compressions());
            StringAssert.Contains(string.Join("\n", rebuilt.Compressions()), "dbo.Invoices | IX_invoices_number | NONCLUSTERED | NONE");
        }

        using (var compressed = new LiveDatabase())
        {
            compressed.Create<IndexModels.ClusteredWithPages>();
            compressed.Migrate<IndexModels.ClusteredWithPages, IndexModels.ANonclusteredIndexOnCompressedRows>();

            CollectionAssert.AreEqual(
                new[] { "dbo.Invoices | CX | CLUSTERED | PAGE", "dbo.Invoices | IX | NONCLUSTERED | NONE", Key },
                compressed.Compressions());
            CollectionAssert.AreEqual(Compressions<IndexModels.ANonclusteredIndexOnCompressedRows>(), compressed.Compressions());
        }

        using var byHand = new LiveDatabase();
        byHand.Create<IndexModels.BareHeap>();
        byHand.Execute("ALTER TABLE [Invoices] REBUILD WITH (DATA_COMPRESSION = PAGE);");
        byHand.Migrate<IndexModels.BareHeap, IndexModels.NonclusteredInItsPlace>();

        CollectionAssert.AreEqual(
            new[] { "dbo.Invoices | (heap) | HEAP | PAGE", "dbo.Invoices | CX | NONCLUSTERED | NONE", Key },
            byHand.Compressions());
    }

    // ── Records from the review of pull request 407 ──

    /// <summary>
    /// A column made sparse under an index that reads it: by itself the change takes the index
    /// out of the way, and the migration leaves what <c>EnsureCreated()</c> builds.
    /// </summary>
    [TestMethod]
    public void Making_a_column_the_index_reads_sparse()
    {
        const string WithTheNote = "dbo.Invoices | IX_invoices_number | NONCLUSTERED (Number) INCLUDE (Note)";
        AssertMigratesTo<IndexModels.WithTheNoteIncluded, IndexModels.IncludedColumnSparse>(Leaves(WithTheNote));
        AssertMigratesTo<IndexModels.IncludedColumnSparse, IndexModels.WithTheNoteIncluded>(Leaves(WithTheNote));
        AssertMigratesTo<IndexModels.ByNoteNonclustered, IndexModels.KeyColumnSparse>(Leaves("dbo.Invoices | IX_invoices_note | NONCLUSTERED (Note)"));
    }

    /// <summary>
    /// A record (issue 408). The same change in one migration with a default: the kernel's
    /// change says a default alone, the index is left where it is, and the server refuses the
    /// alteration under it (Msg 5074, Msg 4922). Loud, and against the table's own rule that an
    /// index is never left under a change the server refuses. A column that stops being sparse and gets
    /// a default is a model SQL Server builds; the other way round it is none (Msg 1791: a
    /// sparse column has no default), and the migration is refused before that is met.
    /// </summary>
    [TestMethod]
    public void A_change_of_sparse_beside_a_default_is_refused_by_the_server()
    {
        using (var plain = new LiveDatabase())
        {
            plain.Create<IndexModels.IncludedColumnSparse>();
            var refused = Assert.ThrowsExactly<SqlException>(() => plain.Migrate<IndexModels.IncludedColumnSparse, IndexModels.WithTheNoteIncludedAndADefault>());
            CollectionAssert.AreEqual(new[] { 5074, 4922 }, refused.Errors.Cast<SqlError>().Select(error => error.Number).ToList());
            StringAssert.Contains(refused.Message, IndexModels.ByNumberName);
        }

        using (var sparse = new LiveDatabase())
        {
            sparse.Create<IndexModels.WithTheNoteIncluded>();
            var refused = Assert.ThrowsExactly<SqlException>(() => sparse.Migrate<IndexModels.WithTheNoteIncluded, IndexModels.IncludedColumnSparseWithADefault>());
            CollectionAssert.AreEqual(new[] { 5074, 4922 }, refused.Errors.Cast<SqlError>().Select(error => error.Number).ToList());
        }

        using var created = new LiveDatabase();
        using var context = Contexts.Of<IndexModels.IncludedColumnSparseWithADefault>(created.ConnectionString);
        Assert.AreEqual(1791, Assert.ThrowsExactly<SqlException>(() => context.Database.EnsureCreated()).Number);
    }

    /// <summary>
    /// The record of why a property named twice is refused where it is written
    /// (<c>A_property_named_twice_in_an_index_is_refused_where_it_is_written</c>): SQL Server
    /// takes a column once in an index (Msg 1909), as two keys, as a key and a column the index
    /// carries, or carried twice, for a nonclustered and a clustered index. The statements are
    /// written by hand, as the package wrote them before it refused the declaration: no
    /// declaration makes one any more.
    /// </summary>
    [TestMethod]
    public void A_column_named_twice_in_an_index_is_refused_by_the_server()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.BareHeap>();
        var before = database.Indexes();

        Twice("CREATE NONCLUSTERED INDEX [IX_twice] ON [Invoices] ([Number], [Number] DESC);", "Number");
        Twice("CREATE NONCLUSTERED INDEX [IX_key_included] ON [Invoices] ([Number]) INCLUDE ([Number]);", "Number");
        Twice("CREATE NONCLUSTERED INDEX [IX_included_twice] ON [Invoices] ([Number]) INCLUDE ([Total], [Total]);", "Total");
        Twice("CREATE CLUSTERED INDEX [CX_twice] ON [Invoices] ([IssuedOn], [Id], [IssuedOn]) WITH (DATA_COMPRESSION = NONE);", "IssuedOn");

        // The premise: each column once is taken.
        database.Execute("CREATE NONCLUSTERED INDEX [IX_once] ON [Invoices] ([Number], [IssuedOn] DESC) INCLUDE ([Total]);");

        void Twice(string statement, string column)
        {
            var refused = Assert.ThrowsExactly<SqlException>(() => database.Execute(statement), statement);

            Assert.AreEqual(1909, refused.Number, refused.Message);
            StringAssert.Contains(refused.Message, $"'{column}'");
            CollectionAssert.AreEqual(before, database.Indexes());
        }
    }

    // ── What the server refuses, and nothing here does ──

    /// <summary>
    /// A record (issue 405). A string that states no length is <c>nvarchar(max)</c>, which SQL
    /// Server takes as a column an index carries and not as a key (Msg 1919). EF Core gives the
    /// column of its own index a length; under a declared index nothing does, and nothing here
    /// refuses it, so the migration fails where it is applied.
    /// </summary>
    [TestMethod]
    public void A_key_without_a_length_is_the_servers_to_refuse()
    {
        using var database = new LiveDatabase();
        using (var context = Contexts.Of<IndexModels.ByAStringWithoutALength>(database.ConnectionString))
            Assert.AreEqual(1919, Assert.ThrowsExactly<SqlException>(() => context.Database.EnsureCreated()).Number);

        using var carried = new LiveDatabase();
        carried.Create<IndexModels.CarryingAStringWithoutALength>();
        CollectionAssert.AreEqual(new[] { "dbo.Customers | IX_customers_named | NONCLUSTERED (Id) INCLUDE (Name)" }, carried.Declared());
    }

    // ── A second clustered index: what the server refuses, what it takes, and nothing here refuses (issue 400) ──
    //
    // SQL Server keeps one clustered index for a table, and the primary key is it unless the
    // model says IsClustered(false). Nothing in the package refuses a model that declares a
    // second: the contract hands a contributor one declaration and no other object of its
    // table (accepted for this slice on issue 378, 2026-12-04). These are records of every order
    // a table can come to it in. When the contract has the word they become the refusal's tests.

    /// <summary>The migration is refused by Msg 1902 with the index that is in the way named, and leaves the database as it was.</summary>
    private static void RefusedBecauseOf<TFrom, TTo>(string inTheWay)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var database = new LiveDatabase();
        if (typeof(TFrom) != typeof(Nothing)) database.Create<TFrom>();
        var before = database.Indexes();

        var refused = typeof(TFrom) == typeof(Nothing)
            ? Assert.ThrowsExactly<SqlException>(() => database.Create<TTo>(), typeof(TTo).Name)
            : Assert.ThrowsExactly<SqlException>(() => database.Migrate<TFrom, TTo>(), typeof(TTo).Name);

        Assert.AreEqual(1902, refused.Number, refused.Message);
        StringAssert.Contains(refused.Message, $"'{inTheWay}'");
        CollectionAssert.AreEqual(before, database.Indexes(), "The migration is one transaction, and nothing of it is left.");

        // And no path builds the model from nothing.
        using var created = new LiveDatabase();
        using var context = Contexts.Of<TTo>(created.ConnectionString);
        Assert.AreEqual(1902, Assert.ThrowsExactly<SqlException>(() => context.Database.EnsureCreated()).Number);
    }

    /// <summary>
    /// A record. In these six orders the server refuses the migration when it is applied, loud
    /// and late: beside a primary key that is clustered because the model says nothing, beside
    /// another declared clustered index, and beside a clustered index of EF Core's own, each
    /// in the migration that creates the table and in a later one.
    /// </summary>
    [TestMethod]
    public void A_second_clustered_index_is_the_servers_to_refuse()
    {
        RefusedBecauseOf<Nothing, IndexModels.ClusteredBesideAClusteredPrimaryKey>("PK_Invoices");
        RefusedBecauseOf<IndexModels.Bare, IndexModels.ClusteredBesideAClusteredPrimaryKey>("PK_Invoices");

        RefusedBecauseOf<Nothing, IndexModels.TwoClustered>(IndexModels.ByIssuedName);
        RefusedBecauseOf<IndexModels.Clustered, IndexModels.TwoClustered>(IndexModels.ByIssuedName);

        RefusedBecauseOf<Nothing, IndexModels.ClusteredBesideAClusteredNativeIndex>("IX_Invoices_Number");
        RefusedBecauseOf<IndexModels.Clustered, IndexModels.ClusteredBesideAClusteredNativeIndex>(IndexModels.ByIssuedName);
    }

    /// <summary>
    /// A record, and the two orders the server does not refuse. The table has the declared
    /// clustered index first, and then gets a primary key that says nothing of whether it is
    /// clustered: added to a table that had none, or after the model takes
    /// <c>IsClustered(false)</c> away. EF Core writes <c>PRIMARY KEY</c> without the word, and
    /// SQL Server makes the key nonclustered where a clustered index is there already, without
    /// an error. The migration applies.
    /// </summary>
    /// <remarks>
    /// Nothing the model declares is unenforced afterwards: the index is the clustered one and
    /// the key is a key. What is off is the model: no path builds it from nothing, since on a
    /// new table the same key is the clustered index and the declared one is refused
    /// (Msg 1902). So a database that was migrated is one <c>EnsureCreated()</c>, the create
    /// script and a squashed migration cannot build, and nothing said so when the migration
    /// that led there was scaffolded or applied.
    /// </remarks>
    [TestMethod]
    public void A_primary_key_that_says_nothing_beside_a_declared_clustered_index_applies_and_the_model_builds_from_nothing_no_more()
    {
        string[] left = [ByIssued, KeyOfAHeap];

        using (var added = new LiveDatabase())
        {
            added.Create<IndexModels.ClusteredWithoutAKey>();
            added.Migrate<IndexModels.ClusteredWithoutAKey, IndexModels.ClusteredAndAKeyThatSaysNothing>();
            CollectionAssert.AreEqual(left, added.Indexes());
        }

        using (var taken = new LiveDatabase())
        {
            taken.Create<IndexModels.ClusteredAndAKeyThatSaysNonclustered>();
            taken.Migrate<IndexModels.ClusteredAndAKeyThatSaysNonclustered, IndexModels.ClusteredAndAKeyThatSaysNothing>();
            CollectionAssert.AreEqual(left, taken.Indexes());
        }

        // The model both migrations lead to, from nothing: refused, on each path, each on a
        // database of its own.
        using (var created = new LiveDatabase())
        using (var context = Contexts.Of<IndexModels.ClusteredAndAKeyThatSaysNothing>(created.ConnectionString))
            Assert.AreEqual(1902, Assert.ThrowsExactly<SqlException>(() => context.Database.EnsureCreated()).Number);

        using (var scripted = new LiveDatabase())
        using (var context = Contexts.Of<IndexModels.ClusteredAndAKeyThatSaysNothing>())
            Assert.AreEqual(1902, Assert.ThrowsExactly<SqlException>(() => scripted.ExecuteScript(context.Database.GenerateCreateScript())).Number);

        using (var migrated = new LiveDatabase())
            Assert.AreEqual(1902, Assert.ThrowsExactly<SqlException>(() => migrated.Create<IndexModels.ClusteredAndAKeyThatSaysNothing>()).Number);

        // The control: with the word said, the same catalog is what every path builds.
        CollectionAssert.AreEqual(left, Created<IndexModels.ClusteredAndAKeyThatSaysNonclustered>());
    }
}
