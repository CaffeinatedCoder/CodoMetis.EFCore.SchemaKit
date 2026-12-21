using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The server's word for each row of <c>SqlServerImpact</c> (#378), on SQL Server 2022: what it
/// does to an index when the statement the provider writes for one of EF Core's operations
/// changes what the index reads. The table is built by the package, a clustered index and a
/// nonclustered one that carries two columns, and then each statement is sent as it is.
/// </summary>
/// <remarks>
/// A row of the table says what a migration has to do, and <c>SqlServerIndexLiveTests</c> applies
/// the migration that rests on it. These say why the row is the one it is: a row is added with
/// its test here, never from the documentation.
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SqlServerImpactLiveTests
{
    private const string Clustered = IndexModels.ByIssuedName;

    private const string Nonclustered = IndexModels.ByNumberName;

    /// <summary>The index is dependent on the column, and the statement failed because an object accesses it.</summary>
    private static readonly int[] Dependent = [5074, 4922];

    private static LiveDatabase Measured()
    {
        var database = new LiveDatabase();
        database.Create<IndexModels.Measured>();
        CollectionAssert.AreEqual(
            new[]
            {
                "dbo.Invoices | CX_invoices_issued | CLUSTERED (IssuedOn DESC, Id)",
                "dbo.Invoices | IX_invoices_number | NONCLUSTERED (Number) INCLUDE (Total, Note)",
            },
            database.Declared());
        return database;
    }

    /// <summary>The statement is taken, and each index is the one it was: by the identity of its storage.</summary>
    private static void TakenAndTheIndexesAreTheOnesTheyWere(LiveDatabase database, string sql)
    {
        var (clustered, nonclustered) = (database.StorageOf(Clustered), database.StorageOf(Nonclustered));

        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages(sql), sql);

        Assert.AreEqual(clustered, database.StorageOf(Clustered), sql);
        Assert.AreEqual(nonclustered, database.StorageOf(Nonclustered), sql);
    }

    // ── ColumnDropped: RebuildAround ──

    /// <summary>
    /// <c>DROP COLUMN</c> is refused while an index reads the column, as a key, as a column it
    /// carries or as the key of the clustered index. PostgreSQL drops the index with the column
    /// in silence; here the index has to be out of the way first.
    /// </summary>
    [TestMethod]
    [DataRow("Number", DisplayName = "a key of a nonclustered index")]
    [DataRow("Total", DisplayName = "a column a nonclustered index carries")]
    [DataRow("IssuedOn", DisplayName = "a key of the clustered index")]
    public void A_dropped_column_is_refused_while_an_index_reads_it(string column)
    {
        using var database = Measured();

        CollectionAssert.AreEqual(Dependent, database.Messages($"ALTER TABLE [Invoices] DROP COLUMN [{column}];"));
    }

    /// <summary>The control: a column no index reads goes, and the indexes are the ones they were.</summary>
    [TestMethod]
    public void A_dropped_column_no_index_reads_is_taken()
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Invoices] DROP COLUMN [CustomerId];");
    }

    // ── ColumnAltered ──

    /// <summary>A change of type is refused while an index reads the column, in whatever way.</summary>
    [TestMethod]
    [DataRow("[Number] nvarchar(10) NOT NULL", DisplayName = "a key of a nonclustered index")]
    [DataRow("[Total] decimal(19,4) NOT NULL", DisplayName = "a column a nonclustered index carries")]
    [DataRow("[IssuedOn] datetime2(3) NOT NULL", DisplayName = "a key of the clustered index")]
    public void A_change_of_type_is_refused_while_an_index_reads_the_column(string column)
    {
        using var database = Measured();

        CollectionAssert.AreEqual(Dependent, database.Messages($"ALTER TABLE [Invoices] ALTER COLUMN {column};"));
    }

    /// <summary>
    /// A record: one change of type is taken under an index, a wider <c>nvarchar</c>. The change
    /// says that the type was altered and not that it grew, so the table has no row for it and
    /// the index is rebuilt around every change of type. When a change can say it, this is the
    /// row's test.
    /// </summary>
    [TestMethod]
    public void A_wider_nvarchar_is_taken_under_an_index_and_the_change_does_not_say_that_it_is_one()
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Invoices] ALTER COLUMN [Number] nvarchar(40) NOT NULL;");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Invoices] ALTER COLUMN [Note] nvarchar(400) NULL;");
    }

    /// <summary>
    /// A column that may be null from now on is taken under an index, and the index is the one
    /// it was: <c>Unaffected</c>. The same column made required again is refused, for which the
    /// table has no row: <c>RebuildAround</c>. The change says which way it went (issue 402).
    /// </summary>
    [TestMethod]
    [DataRow("[Number] nvarchar(20)", DisplayName = "a key of a nonclustered index")]
    [DataRow("[Total] decimal(18,2)", DisplayName = "a column a nonclustered index carries")]
    [DataRow("[IssuedOn] datetime2", DisplayName = "a key of the clustered index")]
    public void A_column_that_may_be_null_from_now_on_is_taken_and_one_that_has_to_be_there_is_refused(string column)
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, $"ALTER TABLE [Invoices] ALTER COLUMN {column} NULL;");

        CollectionAssert.AreEqual(Dependent, database.Messages($"ALTER TABLE [Invoices] ALTER COLUMN {column} NOT NULL;"));
    }

    /// <summary>
    /// What the server does to the storage of an index it leaves where it is. The rows of an
    /// index hold which of their columns are null only when one of them can be, so an index in
    /// which no column could be null is built again by the server when one may, and one that had
    /// such a column keeps its storage. Neither index is dropped: what was attached to it is
    /// still there. SchemaKit has nothing to write for either, and a drop and a create around the
    /// alteration would build the index a second time.
    /// </summary>
    [TestMethod]
    public void The_first_column_that_may_be_null_in_an_index_has_the_server_build_its_storage_again()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.Bare>();
        database.Execute("CREATE NONCLUSTERED INDEX [IX_none] ON [Invoices] ([Number]) INCLUDE ([Total]);");
        database.Execute("CREATE NONCLUSTERED INDEX [IX_one] ON [Invoices] ([Number]) INCLUDE ([Total], [Note]);");
        database.Mark("IX_none");
        database.Mark("IX_one");
        var (none, one) = (database.StorageOf("IX_none"), database.StorageOf("IX_one"));

        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages("ALTER TABLE [Invoices] ALTER COLUMN [Number] nvarchar(20) NULL;"));

        Assert.AreNotEqual(none, database.StorageOf("IX_none"));
        Assert.AreEqual(one, database.StorageOf("IX_one"));
        Assert.IsTrue(database.IsMarked("IX_none") && database.IsMarked("IX_one"));

        // The control: the mark goes with the index.
        database.Execute("DROP INDEX [IX_one] ON [Invoices]; CREATE NONCLUSTERED INDEX [IX_one] ON [Invoices] ([Number]) INCLUDE ([Total], [Note]);");
        Assert.IsFalse(database.IsMarked("IX_one"));
    }

    /// <summary>
    /// A default is a constraint of its own: added and dropped under an index that reads the
    /// column as a key, as a column it carries and as the clustered key, and the indexes are the
    /// ones they were.
    /// </summary>
    [TestMethod]
    [DataRow("Number", "N'none'", DisplayName = "a key of a nonclustered index")]
    [DataRow("Total", "0", DisplayName = "a column a nonclustered index carries")]
    [DataRow("IssuedOn", "'2026-12-04'", DisplayName = "a key of the clustered index")]
    public void A_default_is_taken_under_an_index(string column, string value)
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, $"ALTER TABLE [Invoices] ADD CONSTRAINT [DF_measured] DEFAULT {value} FOR [{column}];");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER TABLE [Invoices] DROP CONSTRAINT [DF_measured];");
    }

    /// <summary>
    /// A column made sparse, and one made plain again, is refused while an index reads it, as a
    /// key and as a column the index carries. EF Core's own generator drops and creates its own
    /// indexes around the change for that reason. The kernel says the change is of another kind
    /// than a type, a nullability, a default or a collation, also beside one of them (issue
    /// 408), no row fits, and the index is out of the way.
    /// </summary>
    [TestMethod]
    [DataRow("CREATE NONCLUSTERED INDEX [IX_read] ON [Invoices] ([Note]);", DisplayName = "a key of a nonclustered index")]
    [DataRow("CREATE NONCLUSTERED INDEX [IX_read] ON [Invoices] ([CustomerId]) INCLUDE ([Note]);", DisplayName = "a column a nonclustered index carries")]
    public void A_column_made_sparse_or_plain_again_is_refused_while_an_index_reads_it(string index)
    {
        const string Sparse = "ALTER TABLE [Invoices] ALTER COLUMN [Note] nvarchar(200) SPARSE NULL;";
        const string Plain = "ALTER TABLE [Invoices] ALTER COLUMN [Note] nvarchar(200) NULL;";

        using var database = new LiveDatabase();
        database.Create<IndexModels.Bare>();
        database.Execute(index);

        CollectionAssert.AreEqual(Dependent, database.Messages(Sparse));

        // The control, and the way back: with the index out of the way the column is made
        // sparse, and under the index again it is not made plain.
        database.Execute("DROP INDEX [IX_read] ON [Invoices];");
        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages(Sparse));
        database.Execute(index);
        CollectionAssert.AreEqual(Dependent, database.Messages(Plain));
    }

    // ── ColumnRenamed, TableRenamed, TableMoved: Follows ──

    /// <summary>
    /// <c>sp_rename</c> of a column carries the index along: it is the one it was, and the
    /// catalog names the new column, as a key, as a column it carries and as the clustered key.
    /// </summary>
    [TestMethod]
    public void A_renamed_column_is_followed()
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Invoices].[Number]', N'No', 'COLUMN';");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Invoices].[Total]', N'Amount', 'COLUMN';");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Invoices].[IssuedOn]', N'Issued', 'COLUMN';");

        CollectionAssert.AreEqual(
            new[]
            {
                "dbo.Invoices | CX_invoices_issued | CLUSTERED (Issued DESC, Id)",
                "dbo.Invoices | IX_invoices_number | NONCLUSTERED (No) INCLUDE (Amount, Note)",
            },
            database.Declared());
    }

    /// <summary>The table renamed, and moved to another schema: the indexes go with it and are the ones they were.</summary>
    [TestMethod]
    public void A_renamed_table_and_a_moved_one_are_followed()
    {
        using var database = Measured();

        TakenAndTheIndexesAreTheOnesTheyWere(database, "EXEC sp_rename N'[Invoices]', N'Bills', 'OBJECT';");
        database.Execute("CREATE SCHEMA [billing];");
        TakenAndTheIndexesAreTheOnesTheyWere(database, "ALTER SCHEMA [billing] TRANSFER [Bills];");

        CollectionAssert.AreEqual(
            new[]
            {
                "billing.Bills | CX_invoices_issued | CLUSTERED (IssuedOn DESC, Id)",
                "billing.Bills | IX_invoices_number | NONCLUSTERED (Number) INCLUDE (Total, Note)",
            },
            database.Declared());
    }

    // ── TableDropped: Lost ──

    /// <summary><c>DROP TABLE</c> takes the table's indexes with it: nothing is left to drop, and a drop written for one would fail.</summary>
    [TestMethod]
    public void A_dropped_table_takes_its_indexes_with_it()
    {
        using var database = Measured();

        CollectionAssert.AreEqual(Array.Empty<int>(), database.Messages("DROP TABLE [Invoices];"));

        Assert.AreEqual(0, database.Indexes().Count);
        Assert.AreEqual("0", database.Column($"SELECT COUNT(*) FROM sys.indexes WHERE name IN (N'{Clustered}', N'{Nonclustered}')").Single());
    }
}
