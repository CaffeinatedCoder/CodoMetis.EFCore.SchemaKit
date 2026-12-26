using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests;

/// <summary>
/// What a migration holds for the SQL Server index, without a server: the statements and their
/// place among EF Core's operations. Whether they do what they say is
/// <see cref="Integration.SqlServerIndexLiveTests" />'s, which applies each of these pairs.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerIndexMigrationTests
{
    private const string Create =
        "EXEC(N'CREATE NONCLUSTERED INDEX [IX_orders_open] ON [Orders] ([CustomerId]) INCLUDE ([Total]) WHERE [ShippedAt] IS NULL');";

    private const string Drop = "DROP INDEX [IX_orders_open] ON [Orders];";

    private static List<string> Shape<TFrom, TTo>(Action<ProbeIndexContributor>? arrange = null)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.SqlServer<TFrom>();
        using var to = Contexts.SqlServer<TTo>();
        arrange?.Invoke(to.Contributor<ProbeIndexContributor>());
        return from.DiffTo(to).Shape();
    }

    [TestMethod]
    public void The_create_script_creates_the_index_after_its_table()
    {
        using var context = Contexts.SqlServer<Sales.Indexed>();
        var script = context.Database.GenerateCreateScript();

        Assert.IsTrue(script.IndexOf("CREATE TABLE [Orders]", StringComparison.Ordinal) is >= 0 and var table && table < script.IndexOf(Create, StringComparison.Ordinal), script);
    }

    [TestMethod]
    public void A_new_index_is_one_statement()
        => CollectionAssert.AreEqual(new[] { Create }, Shape<Sales.Bare, Sales.Indexed>());

    /// <summary>An index without a filter is the statement itself: nothing in it is bound when a batch is compiled.</summary>
    [TestMethod]
    public void An_index_without_a_filter_is_written_as_it_is()
        => CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_orders_number] ON [Orders] ([Number]) INCLUDE ([Total]);" },
            Shape<Sales.Bare, Sales.IndexedByNumber>());

    [TestMethod]
    public void An_index_no_longer_declared_is_dropped_by_name_on_its_table()
        => CollectionAssert.AreEqual(new[] { Drop }, Shape<Sales.Indexed, Sales.Bare>());

    /// <summary>The new name goes into the procedure as it is; delimited, the index would be named with its brackets.</summary>
    [TestMethod]
    public void Another_name_is_a_rename_through_the_procedure()
        => CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[Orders].[IX_orders_open]', N'IX_orders_unshipped', N'INDEX';" },
            Shape<Sales.Indexed, Sales.Renamed>());

    /// <summary>
    /// SQL Server alters nothing of an index but its name. Whatever else differs under one name
    /// is a drop and a create: without this, the change would be written as a rename to the name
    /// the index has, which the server takes, and the index would stay as it was.
    /// </summary>
    [TestMethod]
    public void Another_filter_under_the_same_name_is_a_drop_and_a_create()
        => CollectionAssert.AreEqual(new[] { Drop, Create.Replace("IS NULL", "IS NOT NULL") }, Shape<Sales.Indexed, Sales.IndexedOnTheShipped>());

    [TestMethod]
    public void Another_included_column_under_the_same_name_is_a_drop_and_a_create()
        => CollectionAssert.AreEqual(
            new[] { Drop, Create.Replace("INCLUDE ([Total])", "INCLUDE ([Total], [Note])") },
            Shape<Sales.Indexed, Sales.IndexedWithTheNoteIncluded>());

    [TestMethod]
    public void Uniqueness_under_the_same_name_is_a_drop_and_a_create()
        => CollectionAssert.AreEqual(
            new[] { Drop, Create.Replace("CREATE NONCLUSTERED", "CREATE UNIQUE NONCLUSTERED") },
            Shape<Sales.Indexed, Sales.IndexedUniquely>());

    /// <summary>The keys and the included columns in the order they are declared in, and a default name of all the keys, as EF Core names its own.</summary>
    [TestMethod]
    public void Keys_and_included_columns_are_written_in_their_order()
        => CollectionAssert.AreEqual(
            new[] { "CREATE NONCLUSTERED INDEX [IX_Orders_CustomerId_Number] ON [Orders] ([CustomerId], [Number]) INCLUDE ([Total], [Note]);" },
            Shape<Sales.Bare, Sales.IndexedByCustomerAndNumber>());

    [TestMethod]
    public void Another_order_of_the_keys_is_another_index()
        => CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX [IX_Orders_CustomerId_Number] ON [Orders];",
                "CREATE NONCLUSTERED INDEX [IX_Orders_Number_CustomerId] ON [Orders] ([Number], [CustomerId]) INCLUDE ([Note], [Total]);",
            },
            Shape<Sales.IndexedByCustomerAndNumber, Sales.IndexedByNumberAndCustomer>());

    /// <summary>
    /// Every statement names the table with its schema: the drop, the create and the procedure's
    /// first argument. Without it each would look for the table in the schema of the user who
    /// runs the migration.
    /// </summary>
    [TestMethod]
    public void An_index_of_a_table_in_a_schema_is_dropped_renamed_and_rebuilt_under_the_schema()
    {
        const string DropInSales = "DROP INDEX [IX_orders_open] ON [sales].[Orders];";

        CollectionAssert.AreEqual(new[] { DropInSales }, Shape<Sales.TableMoved, Sales.MovedBare>());

        CollectionAssert.AreEqual(
            new[] { "EXEC sp_rename N'[sales].[Orders].[IX_orders_open]', N'IX_orders_unshipped', N'INDEX';" },
            Shape<Sales.TableMoved, Sales.MovedAndRenamed>());

        CollectionAssert.AreEqual(
            new[] { DropInSales, nameof(AlterColumnOperation), Create.Replace("ON [Orders]", "ON [sales].[Orders]") },
            Shape<Sales.TableMoved, Sales.MovedAndKeyColumnWidened>());
    }

    /// <summary>
    /// A filter that names its column itself tells nothing of what it reads, so it is taken to
    /// read every column: the rename of any column of the table has the index out of its way.
    /// </summary>
    [TestMethod]
    public void A_filter_without_a_placeholder_is_taken_to_read_every_column()
        => CollectionAssert.AreEqual(
            new[] { Drop, nameof(RenameColumnOperation), Create },
            Shape<Sales.FilteredByRawSql, Sales.FilteredByRawSqlAndTheNoteRenamed>());

    /// <summary>The index follows the rename of a key and of an included column, so SchemaKit writes nothing.</summary>
    [TestMethod]
    public void A_renamed_key_or_included_column_is_EF_Cores_rename_alone()
    {
        CollectionAssert.AreEqual(new[] { nameof(RenameColumnOperation) }, Shape<Sales.Indexed, Sales.KeyColumnRenamed>());
        CollectionAssert.AreEqual(new[] { nameof(RenameColumnOperation) }, Shape<Sales.Indexed, Sales.IncludedColumnRenamed>());
    }

    /// <summary>A default name is built from the key, so the index is renamed after its column, in place and on the names EF Core has left.</summary>
    [TestMethod]
    public void A_renamed_key_column_renames_a_default_named_index()
        => CollectionAssert.AreEqual(
            new[] { nameof(RenameColumnOperation), "EXEC sp_rename N'[Orders].[IX_Orders_CustomerId]', N'IX_Orders_BuyerId', N'INDEX';" },
            Shape<Sales.Unnamed, Sales.UnnamedKeyColumnRenamed>());

    /// <summary>The rename of a column the filter reads is refused while the index is there, so the index is out of its way.</summary>
    [TestMethod]
    public void A_renamed_filter_column_is_a_drop_before_and_a_create_after()
        => CollectionAssert.AreEqual(
            new[] { Drop, nameof(RenameColumnOperation), Create.Replace("[ShippedAt]", "[SentAt]") },
            Shape<Sales.Indexed, Sales.FilterColumnRenamed>());

    [TestMethod]
    public void A_renamed_table_takes_its_index_along()
    {
        CollectionAssert.AreEqual(
            new[] { nameof(DropPrimaryKeyOperation), nameof(RenameTableOperation), nameof(AddPrimaryKeyOperation) },
            Shape<Sales.Indexed, Sales.TableRenamed>());

        CollectionAssert.AreEqual(
            new[]
            {
                nameof(DropPrimaryKeyOperation), nameof(RenameTableOperation), nameof(AddPrimaryKeyOperation),
                "EXEC sp_rename N'[Purchases].[IX_Orders_CustomerId]', N'IX_Purchases_CustomerId', N'INDEX';",
            },
            Shape<Sales.Unnamed, Sales.UnnamedTableRenamed>());
    }

    [TestMethod]
    public void A_moved_table_takes_its_index_along()
        => CollectionAssert.AreEqual(
            new[] { nameof(EnsureSchemaOperation), nameof(RenameTableOperation) },
            Shape<Sales.Indexed, Sales.TableMoved>());

    /// <summary>
    /// The rename in place runs after EF Core's operations, so it names the table where the move
    /// has put it. The kernel hands <c>Plan</c> the source under the target's table, for a move as
    /// for a rename, which is why it does not matter which of the two descriptors the statement
    /// takes the table from.
    /// </summary>
    [TestMethod]
    public void A_moved_table_and_its_renamed_index_are_the_move_and_then_the_rename()
        => CollectionAssert.AreEqual(
            new[]
            {
                nameof(EnsureSchemaOperation), nameof(RenameTableOperation),
                "EXEC sp_rename N'[sales].[Orders].[IX_orders_open]', N'IX_orders_unshipped', N'INDEX';",
            },
            Shape<Sales.Indexed, Sales.MovedAndRenamed>());

    /// <summary>
    /// The drop names the table as it is before EF Core's operations and the create as it is after
    /// them. The change names the table and the column as the source has them, as the descriptor
    /// does.
    /// </summary>
    [TestMethod]
    public void A_renamed_table_and_a_renamed_filter_column_in_one_migration()
        => CollectionAssert.AreEqual(
            new[]
            {
                Drop,
                nameof(DropPrimaryKeyOperation), nameof(RenameTableOperation), nameof(RenameColumnOperation), nameof(AddPrimaryKeyOperation),
                Create.Replace("[Orders]", "[Purchases]").Replace("[ShippedAt]", "[SentAt]"),
            },
            Shape<Sales.Indexed, Sales.TableAndFilterColumnRenamed>());

    /// <summary>A change of type is refused under an index, in whatever way the index reads the column (Msg 5074).</summary>
    [TestMethod]
    public void An_altered_column_is_a_drop_before_and_a_create_after()
    {
        string[] around = [Drop, nameof(AlterColumnOperation), Create];

        CollectionAssert.AreEqual(around, Shape<Sales.Indexed, Sales.KeyColumnWidened>());
        CollectionAssert.AreEqual(around, Shape<Sales.Indexed, Sales.IncludedColumnWidened>());
        CollectionAssert.AreEqual(around, Shape<Sales.Indexed, Sales.FilterColumnRetyped>());
        CollectionAssert.AreEqual(around, Shape<Sales.Indexed, Sales.KeyColumnComputed>());
    }

    /// <summary>The drop of a column is refused under an index (Msg 5074, Msg 4922); PostgreSQL would drop the index with it.</summary>
    [TestMethod]
    public void A_dropped_column_is_a_drop_before_and_a_create_after()
    {
        CollectionAssert.AreEqual(
            new[] { Drop, nameof(DropColumnOperation), Create.Replace(" INCLUDE ([Total])", "") },
            Shape<Sales.Indexed, Sales.WithoutTheTotal>());

        CollectionAssert.AreEqual(
            new[] { Drop, nameof(DropColumnOperation), "CREATE NONCLUSTERED INDEX [IX_orders_open] ON [Orders] ([CustomerId]) INCLUDE ([Total]);" },
            Shape<Sales.Indexed, Sales.WithoutTheShippingDate>());

        CollectionAssert.AreEqual(
            new[] { Drop, nameof(DropColumnOperation), Create.Replace("([CustomerId])", "([Number])") },
            Shape<Sales.Indexed, Sales.WithoutTheCustomer>());
    }

    [TestMethod]
    public void A_dropped_column_the_index_does_not_read_is_EF_Cores_drop_alone()
        => CollectionAssert.AreEqual(new[] { nameof(DropColumnOperation) }, Shape<Sales.Indexed, Sales.WithoutTheNote>());

    /// <summary>
    /// The change says what was altered (#117), so the index stays through what the server takes
    /// under it: a default, which is a constraint of its own on SQL Server and for which EF Core
    /// writes no <c>ALTER COLUMN</c>, and a column that may be null from now on. The contract
    /// could not say either (#119), and the index was dropped and built again for nothing, which
    /// on a large table is the cost of the migration. A column that has to be there from now on
    /// takes the index out of the way (#402), and so does any change of nullability of the
    /// column the filter reads.
    /// </summary>
    [TestMethod]
    public void A_default_and_a_column_made_optional_leave_the_index_where_it_is()
    {
        CollectionAssert.AreEqual(
            new[] { "DROP INDEX [IX_orders_number] ON [Orders];", nameof(AlterColumnOperation), "CREATE NONCLUSTERED INDEX [IX_orders_number] ON [Orders] ([Number]) INCLUDE ([Total]);" },
            Shape<Sales.IndexedByAnOptionalNumber, Sales.IndexedByNumber>());
        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation) }, Shape<Sales.IndexedByNumber, Sales.IndexedByAnOptionalNumber>());
        CollectionAssert.AreEqual(new[] { Drop, nameof(AlterColumnOperation), Create }, Shape<Sales.Indexed, Sales.FilterColumnRequired>());

        using var from = Contexts.SqlServer<Sales.IndexedByNumber>();
        using var to = Contexts.SqlServer<Sales.IndexedByANumberWithADefault>();
        var operations = from.DiffTo(to);

        CollectionAssert.AreEqual(new[] { nameof(AlterColumnOperation) }, operations.Shape());

        var written = string.Join("\n", to.GetService<IMigrationsSqlGenerator>()
            .Generate([.. operations.OfType<AlterColumnOperation>()], to.GetService<IDesignTimeModel>().Model)
            .Select(command => command.CommandText));
        Assert.IsFalse(written.Contains("ALTER COLUMN", StringComparison.Ordinal), written);
        StringAssert.Contains(written, "ADD DEFAULT N'none' FOR [Number]");
    }

    /// <summary>
    /// EF Core's generator answers the same question for an index of its own, and by what was
    /// altered: it takes the index out of the way of a change of type and of a column that
    /// becomes required, leaves it through one that becomes optional, and writes no
    /// <c>ALTER COLUMN</c> for a default. That is the distinction <c>ColumnAltered.What</c> hands
    /// a contributor.
    /// </summary>
    [TestMethod]
    public void EF_Core_takes_its_own_index_out_of_the_way_for_a_change_of_type_and_a_column_made_required()
    {
        using var context = Contexts.SqlServer<Sales.RenamedAndItsOldNameReused>();

        string Written(Action<AlterColumnOperation> change)
        {
            var alter = new AlterColumnOperation
            {
                Table = "Orders", Name = "Number", ClrType = typeof(string), ColumnType = "nvarchar(40)", MaxLength = 40,
                OldColumn = new AddColumnOperation { ClrType = typeof(string), ColumnType = "nvarchar(40)", MaxLength = 40 },
            };
            change(alter);
            return string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
                .Generate([alter], context.GetService<IDesignTimeModel>().Model)
                .Select(command => command.CommandText));
        }

        var type = Written(alter => (alter.ColumnType, alter.MaxLength) = ("nvarchar(80)", 80));
        StringAssert.Contains(type, "DROP INDEX [IX_orders_open] ON [Orders]");
        StringAssert.Contains(type, "CREATE INDEX [IX_orders_open] ON [Orders] ([Number])");

        var optional = Written(alter => alter.IsNullable = true);
        StringAssert.Contains(optional, "ALTER COLUMN [Number]");
        Assert.IsFalse(optional.Contains("DROP INDEX", StringComparison.Ordinal), optional);

        var required = Written(alter => alter.OldColumn.IsNullable = true);
        StringAssert.Contains(required, "DROP INDEX [IX_orders_open] ON [Orders]");
        StringAssert.Contains(required, "CREATE INDEX [IX_orders_open] ON [Orders] ([Number])");

        var withDefault = Written(alter => alter.DefaultValue = "none");
        Assert.IsFalse(withDefault.Contains("ALTER COLUMN", StringComparison.Ordinal) || withDefault.Contains("DROP INDEX", StringComparison.Ordinal), withDefault);
    }

    // ── Names ──

    private static SchemaValidationException? Collision<TModel>(bool dialect = true) where TModel : ITestModel
    {
        using var context = Contexts.SqlServer<TModel>(dialect: dialect);
        WithoutAConstant(context, dialect);
        return context.Collisions();
    }

    // The kernel's own dialect writes no statement as a constant (issue 156), so a filtered
    // index is refused there where it is created, after the names were compared. What these
    // tests ask is the names, so the index is written as the statement it is.
    private static void WithoutAConstant(DbContext context, bool dialect)
    {
        if (!dialect) context.Contributor<ProbeIndexContributor>().CreateAsAPlainStatement = true;
    }

    /// <summary>
    /// SQL Server builds a primary key and a unique constraint on an index of their name, so the
    /// name is taken among the table's indexes. With the namespaces said by SQL Server's dialect
    /// the collision is found where the migration is scaffolded.
    /// </summary>
    [TestMethod]
    public void An_index_named_like_a_key_of_its_table_is_refused_at_the_diff()
    {
        var primary = Collision<Sales.NamedLikeThePrimaryKey>()!.Diagnostics.Single();
        Assert.AreEqual("SK1001", primary.Id);
        Assert.AreEqual(
            "SK1001: Probe.SqlServerIndex nonclustered 'PK_Orders' on CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness.Order and the primary key 'PK_Orders' of 'Orders' both claim the name "
            + "'PK_Orders' among the indexes of table 'Orders'. The database keeps a name once there: give one of them another name.",
            primary.Message);

        Assert.AreEqual("SK1001", Collision<Sales.NamedLikeAUniqueConstraint>()!.Diagnostics.Single().Id);
    }

    /// <summary>
    /// The dialect compares two names (#396), and for SQL Server it cannot decide two that differ
    /// in case: they are one name under the server's default collation and two under one that
    /// tells the cases apart, and the model states neither. Two such indexes are still two
    /// declarations, since a key folds nothing (#395), and at the diff they are refused as names
    /// that may be one, and so is an index named like its table's key in another case. The
    /// server has both words: <c>Two_names_the_collation_takes_for_one_are_refused_at_the_diff_and_by_the_server</c>
    /// and <c>Two_names_that_differ_in_case_are_two_in_a_case_sensitive_database_and_not_decided_at_the_diff</c>.
    /// </summary>
    [TestMethod]
    public void Names_that_differ_in_case_are_refused_at_the_diff_as_names_that_may_be_one()
    {
        using (var context = Contexts.SqlServer<Sales.TwoIndexesThatDifferInCase>())
            Assert.AreEqual(2, context.Model.GetEntityTypes().Single(e => e.ClrType == typeof(Order)).GetDeclarations<ProbeIndex>().Count);

        var declared = (SchemaDiagnostic.PossibleNameCollision)Collision<Sales.TwoIndexesThatDifferInCase>()!.Diagnostics.Single();
        Assert.AreEqual("SK1002", declared.Id);
        CollectionAssert.AreEquivalent(new[] { "IX_orders", "IX_ORDERS" }, new[] { declared.FirstName, declared.SecondName });
        Assert.AreEqual("the indexes of table 'Orders'", declared.FirstNamespace);

        var withTheKey = (SchemaDiagnostic.PossibleNameCollision)Collision<Sales.NamedLikeThePrimaryKeyInAnotherCase>()!.Diagnostics.Single();
        Assert.AreEqual(("pk_orders", "PK_Orders", "the primary key 'PK_Orders' of 'Orders'"), (withTheKey.FirstName, withTheKey.SecondName, withTheKey.Second));
    }

    /// <summary>A foreign key and a check constraint are objects of the schema and have no index: their names are free among the table's indexes.</summary>
    [TestMethod]
    public void An_index_named_like_a_foreign_key_or_a_check_constraint_of_its_table_is_let_through()
    {
        Assert.IsNull(Collision<Sales.NamedLikeItsForeignKey>());
        Assert.IsNull(Collision<Sales.NamedLikeACheckConstraint>());
    }

    // ── The dialect's answers for EF Core's own objects ──

    /// <summary>
    /// Where SQL Server keeps the name of each kind of object EF Core creates, as the dialect says
    /// it. Each row has its row on the server (<c>SqlServerNameLiveTests</c>): an index is named
    /// within its table (Msg 1913), everything else within its schema (Msg 2714), and a key is
    /// both, since it is built on an index of its name.
    /// </summary>
    [TestMethod]
    public void The_dialect_says_where_SQL_Server_keeps_each_name()
    {
        using var context = Contexts.SqlServer<Sales.Bare>();
        var dialect = context.GetService<ISchemaDialect>();
        var (table, name) = (new TableRef(dialect.Identifier("sales"), dialect.Identifier("Orders")), dialect.Identifier("N"));
        NameClaim inTheSchema = new(ProbeSqlServerDialect.SchemaObjects, new SchemaScope.Schema(table.Schema), name);
        NameClaim amongTheTablesIndexes = new(DefaultNameKinds.Index, new SchemaScope.Table(table), name);

        void Claims(SchemaModelObject kind, params NameClaim[] expected)
            => CollectionAssert.AreEqual(expected, dialect.Claims(kind, table, name).ToList(), kind.ToString());

        Claims(SchemaModelObject.Table, inTheSchema);
        Claims(SchemaModelObject.Sequence, inTheSchema);
        Claims(SchemaModelObject.ForeignKey, inTheSchema);
        Claims(SchemaModelObject.CheckConstraint, inTheSchema);
        Claims(SchemaModelObject.Index, amongTheTablesIndexes);
        Claims(SchemaModelObject.PrimaryKey, inTheSchema, amongTheTablesIndexes);
        Claims(SchemaModelObject.UniqueConstraint, inTheSchema, amongTheTablesIndexes);
    }

    /// <summary>
    /// The collisions of a name claimed among the objects of the schema, in a model that has one
    /// object of each kind SQL Server keeps there. No index is such an object and this
    /// contributor has no other, so the index stands in for one: its claim is replaced
    /// (<c>ClaimedAs</c>), and what is compared is the dialect's answer for EF Core's object.
    /// </summary>
    private static SchemaValidationException? CollisionOfAnObjectOfTheSchemaNamed(string name, bool dialect = true)
        => CollisionOfAnObjectOfTheSchemaNamed<Sales.WithObjectsOfTheSchema>(name, dialect);

    private static SchemaValidationException? CollisionOfAnObjectOfTheSchemaNamed<TModel>(string name, bool dialect = true) where TModel : ITestModel
    {
        using var context = Contexts.SqlServer<TModel>(dialect: dialect);
        var identifier = context.GetService<ISchemaDialect>().Identifier(name);
        // Under the kind the dialect in use claims a table under: SQL Server's objects of a
        // schema, or the kernel's own kind where the kernel's dialect is asked.
        var kind = dialect ? ProbeSqlServerDialect.SchemaObjects : DefaultNameKinds.Relation;
        context.Contributor<ProbeIndexContributor>().ClaimedAs = index => [new NameClaim(kind, new SchemaScope.Schema(index.Table.Schema), identifier)];
        WithoutAConstant(context, dialect);
        return context.Collisions();
    }

    /// <summary>The diff's side of Msg 2714: an object of the schema may not be called what a table, a sequence or a constraint of any table is called.</summary>
    [TestMethod]
    [DataRow("Numbers", DisplayName = "a sequence")]
    [DataRow("FK_Orders_Customers_CustomerId", DisplayName = "a foreign key")]
    [DataRow("CK_Orders_Total", DisplayName = "a check constraint")]
    [DataRow("PK_Orders", DisplayName = "a primary key")]
    [DataRow("Orders", DisplayName = "a table without a schema")]
    public void An_object_of_the_schema_is_refused_at_the_diff_when_it_is_named_like(string name)
        => Assert.AreEqual("SK1001", CollisionOfAnObjectOfTheSchemaNamed(name)?.Diagnostics.Single().Id);

    /// <summary>An index of EF Core's is named within its table: the schema does not hold its name.</summary>
    [TestMethod]
    public void An_object_of_the_schema_may_be_named_like_an_index()
        => Assert.IsNull(CollisionOfAnObjectOfTheSchemaNamed("IX_Orders_CustomerId"));

    /// <summary>
    /// What the dialect's default schema decides. The object is claimed for a table without a
    /// schema and <c>Customers</c> is mapped to <c>dbo</c> by name: one schema on the server
    /// (<c>A_table_created_without_a_schema_is_in_dbo</c>), and one to the check because the
    /// dialect says so. The kernel's own dialect does not guess, and lets the name through.
    /// </summary>
    [TestMethod]
    public void A_name_taken_in_dbo_is_taken_for_a_table_without_a_schema()
    {
        Assert.AreEqual("SK1001", CollisionOfAnObjectOfTheSchemaNamed("Customers")?.Diagnostics.Single().Id);
        Assert.AreEqual("SK1001", CollisionOfAnObjectOfTheSchemaNamed("PK_Customers")?.Diagnostics.Single().Id);

        Assert.IsNull(CollisionOfAnObjectOfTheSchemaNamed("Customers", dialect: false));
    }

    /// <summary>
    /// A name is taken in its schema and in no other: the dialect claims a table and its key in
    /// the table's schema. The object is claimed for a table without a schema, which is
    /// <c>dbo</c>, and the customers are in <c>crm</c>. The server keeps two tables of one name in
    /// two schemas (<c>SqlServerIndexLiveTests.Dropping_an_index_leaves_its_namesake_in_another_schema</c>).
    /// </summary>
    [TestMethod]
    public void A_name_taken_in_another_schema_is_free_in_this_one()
    {
        Assert.IsNull(CollisionOfAnObjectOfTheSchemaNamed<Sales.WithCustomersInAnotherSchema>("Customers"));
        Assert.IsNull(CollisionOfAnObjectOfTheSchemaNamed<Sales.WithCustomersInAnotherSchema>("PK_Customers"));

        Assert.AreEqual("SK1001", CollisionOfAnObjectOfTheSchemaNamed<Sales.WithCustomersInAnotherSchema>("Orders")?.Diagnostics.Single().Id);
    }

    /// <summary>
    /// What the consumer is told then: SQL Server's objects of a schema, in the dialect's own
    /// words (#396). The audit of #119 found them described as PostgreSQL's relations, among
    /// them indexes, which on SQL Server are the one kind that is not in the schema's namespace.
    /// </summary>
    [TestMethod]
    public void A_collision_in_the_schema_is_described_in_the_dialects_own_words()
        => StringAssert.Contains(
            CollisionOfAnObjectOfTheSchemaNamed("Numbers")!.Diagnostics.Single().Message,
            "both claim the name 'Numbers' among the objects of the default schema (tables, sequences and constraints)");

    /// <summary>
    /// The kernel's own dialect, which a provider without a package gets, names a constraint
    /// within its table and knows of no index behind one. On SQL Server that is wrong: the
    /// collision passes the diff (and the server refuses the migration, Msg 1913:
    /// <c>SqlServerNameLiveTests</c>).
    /// </summary>
    [TestMethod]
    public void The_kernels_own_scopes_let_a_key_named_index_through()
    {
        Assert.IsNull(Collision<Sales.NamedLikeThePrimaryKey>(dialect: false));
        Assert.IsNull(Collision<Sales.NamedLikeAUniqueConstraint>(dialect: false));
    }

    /// <summary>One index name on two tables is two indexes, told apart by the table each is on.</summary>
    [TestMethod]
    public void One_name_on_two_tables_is_no_collision_and_one_of_the_two_is_dropped_by_its_table()
    {
        Assert.IsNull(Collision<Sales.TwoTables>());
        CollectionAssert.AreEqual(new[] { Drop }, Shape<Sales.TwoTables, Sales.TwoTablesOneIndex>());
    }

    /// <summary>The index of a table that goes is dropped by name before its table: the planner drops what is no longer declared.</summary>
    [TestMethod]
    public void A_dropped_tables_index_is_dropped_before_the_table()
        => CollectionAssert.AreEqual(
            new[] { "DROP INDEX [IX_orders_open] ON [Invoices];", nameof(DropTableOperation) },
            Shape<Sales.TwoTables, Sales.OrdersAlone>());

    /// <summary>
    /// What a table without a schema is compared under. On SQL Server that is the default schema
    /// of the user who runs the migration, <c>dbo</c> for a database's owner
    /// (<c>SqlServerNameLiveTests.A_table_created_without_a_schema_is_in_dbo</c>); the kernel's own
    /// dialect does not guess and says none.
    /// </summary>
    [TestMethod]
    public void The_dialect_names_the_schema_of_a_table_without_one()
    {
        using var probe = Contexts.SqlServer<Sales.Bare>();
        using var kernel = Contexts.SqlServer<Sales.Bare>(dialect: false);

        Assert.AreEqual("dbo", probe.GetService<ISchemaDialect>().DefaultSchema?.Name);
        Assert.IsNull(kernel.GetService<ISchemaDialect>().DefaultSchema);
    }

    // ── A name a rename frees or takes in the same migration (#99, on the second provider) ──

    /// <summary>
    /// EF Core creates an index under the name the declared index gives up, and a rename in place
    /// runs after EF Core's operations: the rename becomes a drop before and a create after.
    /// </summary>
    [TestMethod]
    public void An_index_of_EF_Cores_takes_the_name_a_renamed_index_gives_up()
        => CollectionAssert.AreEqual(
            new[] { Drop, nameof(CreateIndexOperation), Create.Replace("IX_orders_open", "IX_orders_unshipped") },
            Shape<Sales.Indexed, Sales.RenamedAndItsOldNameReused>());

    /// <summary>The other way the name is free by then: EF Core's drop has run, and the rename stays one.</summary>
    [TestMethod]
    public void A_renamed_index_takes_the_name_of_an_index_EF_Core_drops()
        => CollectionAssert.AreEqual(
            new[] { nameof(DropIndexOperation), "EXEC sp_rename N'[Orders].[IX_orders_unshipped]', N'IX_orders_open', N'INDEX';" },
            Shape<Sales.RenamedAndItsOldNameReused, Sales.Indexed>());

    // ── A snapshot ──

    /// <summary>
    /// The model against its own compiled snapshot is nothing, both ways: the snapshot is what the
    /// next <c>migrations add</c> reads, and a difference here is a migration nobody asked for.
    /// </summary>
    [TestMethod]
    public void A_snapshot_round_trip_changes_nothing()
    {
        using var context = Contexts.SqlServer<Sales.Indexed>();
        var snapshot = context.Snapshot();
        var differ = context.GetService<IMigrationsModelDiffer>();

        Assert.AreEqual(0, differ.GetDifferences(snapshot, context.Relational()).Count);
        Assert.AreEqual(0, differ.GetDifferences(context.Relational(), snapshot).Count);
        Assert.IsFalse(differ.HasDifferences(snapshot, context.Relational()));
        Assert.AreEqual(Sales.Open, snapshot.Model.GetEntityTypes().Single().GetDeclarations<ProbeIndex>().Single());
    }

    /// <summary>A snapshot is a property bag without CLR types, and the same change is the same migration from it.</summary>
    [TestMethod]
    public void A_change_from_the_snapshot_is_the_change_from_the_model()
    {
        using var from = Contexts.SqlServer<Sales.Indexed>();
        using var to = Contexts.SqlServer<Sales.FilterColumnRenamed>();

        CollectionAssert.AreEqual(
            from.DiffTo(to).Shape(),
            to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Snapshot(), to.Relational()).Shape());
    }

    /// <summary>The stored form, as it stands in a consumer's snapshot.</summary>
    [TestMethod]
    public void The_declaration_is_one_annotation_in_the_snapshot()
    {
        using var context = Contexts.SqlServer<Sales.Indexed>();
        var code = CodoMetis.EFCore.SchemaKit.Tests.Harness.Snapshots.Of(context).Code;

        StringAssert.Contains(code, "b.HasAnnotation(\"CodoMetis:Probe.SqlServerIndex:");
        StringAssert.Contains(code, """{\"$kind\":\"nonclustered\",\"v\":3,\"r\":1,\"name\":\"IX_orders_open\",\"keys\":[\"CustomerId\"],\"include\":[\"Total\"],\"where\":[{\"col\":\"ShippedAt\"},\" IS NULL\"],\"unique\":false}""");
    }

    /// <summary>
    /// The contract carries a package's check of the model as a whole without internals (#400,
    /// #411): this contributor, written against the public contract alone, refuses a filter that
    /// reads a computed column at the diff, from the relational model's column, on either side
    /// of it, with a finding of its own kind and range. A key on the same column is taken, and a
    /// snapshot that holds the filter is read.
    /// </summary>
    [TestMethod]
    public void A_filter_on_a_computed_column_is_refused_by_the_contributors_own_check()
    {
        using var bare = Contexts.SqlServer<Sales.Bare>();
        using var computed = Contexts.SqlServer<Sales.FilteredOnAComputedColumn>();
        var differ = computed.GetService<IMigrationsModelDiffer>();

        var up = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(bare.Relational(), computed.Relational()));
        var down = Assert.ThrowsExactly<SchemaValidationException>(() => differ.GetDifferences(computed.Relational(), bare.Relational()));
        Assert.AreEqual(up.Message, down.Message);

        var finding = up.Diagnostics.Single();
        Assert.AreEqual("PROBE1001", finding.Id);
        Assert.AreEqual("ShippedAt", finding.Details["column"]);
        Assert.AreEqual("Orders", finding.Details["table"]);
        StringAssert.Contains(finding.Message, "(Msg 10609)");

        // The controls: the column as a key, and the filter on a column that is not computed.
        using var keyed = Contexts.SqlServer<Sales.KeyedOnAComputedColumn>();
        Assert.HasCount(1, bare.DiffTo(keyed).Shape().Where(operation => operation.StartsWith("CREATE NONCLUSTERED INDEX", StringComparison.Ordinal)));
        Assert.AreEqual(Create, Shape<Sales.Bare, Sales.Indexed>().Single());

        // A snapshot that holds it is read, both ways: only the context's own model is checked.
        var snapshot = computed.GetService<IModelRuntimeInitializer>()
            .Initialize(CodoMetis.EFCore.SchemaKit.Tests.Harness.Snapshots.Written(computed).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();
        var bareDiffer = bare.GetService<IMigrationsModelDiffer>();
        CollectionAssert.Contains(bareDiffer.GetDifferences(snapshot, bare.Relational()).Shape(), Drop);
        Assert.IsNotEmpty(bareDiffer.GetDifferences(bare.Relational(), snapshot));
    }
}
