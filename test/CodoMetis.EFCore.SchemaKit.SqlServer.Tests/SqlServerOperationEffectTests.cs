using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// What SQL Server's generator does with an operation is the package's dialect's to say (#116,
/// #377), and each of its rules is held here against the generator itself: a patch of the provider
/// that changes the SQL fails this before a consumer's migration meets it.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class SqlServerOperationEffectTests
{
    internal static string Generated(DbContext context, params MigrationOperation[] operations)
        => string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate(operations, context.DesignTimeModel())
            .Select(command => command.CommandText));

    private static (OperationEffect Effect, string Sql) Asked(MigrationOperation operation)
    {
        using var context = Contexts.Of<Models.Bare>();

        // Asked first, as the planner asks at diff time, before a generator has seen the operation.
        var effect = context.Dialect().EffectOf(operation);
        return (effect, Generated(context, operation));
    }

    internal static AlterColumnOperation Alter(Action<AlterColumnOperation>? now = null, Action<AddColumnOperation>? before = null)
    {
        var old = new AddColumnOperation { ClrType = typeof(string), IsNullable = false };
        before?.Invoke(old);
        var alter = new AlterColumnOperation { Table = "Orders", Name = "Number", ClrType = typeof(string), IsNullable = false, OldColumn = old };
        now?.Invoke(alter);
        return alter;
    }

    public static IEnumerable<object[]> Alterations =>
    [
        ["becomes computed", Alter(now: a => a.ComputedColumnSql = "'x'")],
        ["stops being computed", Alter(before: a => a.ComputedColumnSql = "'x'")],
        ["computed otherwise", Alter(now: a => a.ComputedColumnSql = "'y'", before: a => a.ComputedColumnSql = "'x'")],
        ["persisted", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; }, before: a => a.ComputedColumnSql = "'x'")],
        ["no longer persisted", Alter(now: a => a.ComputedColumnSql = "'x'", before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; })],
        ["computed the same, of another type", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.ColumnType = "nvarchar(50)"; }, before: a => a.ComputedColumnSql = "'x'")],
        ["computed the same, nullable", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsNullable = true; }, before: a => a.ComputedColumnSql = "'x'")],
        ["json to another type", Alter(now: a => a.ColumnType = "nvarchar(max)", before: a => a.ColumnType = "json")],
        ["JSON, written in capitals, to another type", Alter(now: a => a.ColumnType = "nvarchar(max)", before: a => a.ColumnType = "JSON")],
        ["json to a type the operation does not say", Alter(before: a => a.ColumnType = "json")],
        ["json as it was, nullable", Alter(now: a => { a.ColumnType = "json"; a.IsNullable = true; }, before: a => a.ColumnType = "json")],
        ["another type to json", Alter(now: a => a.ColumnType = "json", before: a => a.ColumnType = "nvarchar(max)")],
        ["another type", Alter(now: a => a.ColumnType = "nvarchar(50)")],
        ["nullable", Alter(now: a => a.IsNullable = true)],
        ["no longer nullable", Alter(before: a => a.IsNullable = true)],
        ["a default", Alter(now: a => a.DefaultValue = "x")],
        ["a default by SQL", Alter(now: a => a.DefaultValueSql = "N'x'")],
        ["a comment", Alter(now: a => a.Comment = "c")],
        ["a collation", Alter(now: a => a.Collation = "Latin1_General_CI_AS")],
        ["sparse", Alter(now: a => { a.IsNullable = true; a.AddAnnotation("SqlServer:Sparse", true); }, before: a => a.IsNullable = true)],
    ];

    /// <summary>
    /// Which alterations SQL Server's generator writes as a dropped column and an added one:
    /// a computation that changes, a computed column that becomes persisted or stops being it,
    /// and a column of the type <c>json</c> that becomes another type. The server refuses the
    /// drop under an index that reads the column
    /// (<c>A_column_dropped_for_an_alter_is_refused_under_an_index_that_reads_it</c>), so the
    /// dialect has to have said a dropped column, and an altered one for everything else.
    /// </summary>
    [TestMethod, DynamicData(nameof(Alterations))]
    public void The_dialect_says_a_dropped_column_where_the_generator_drops_one(string what, AlterColumnOperation operation)
    {
        var (effect, sql) = Asked(operation);

        var change = ((OperationEffect.Changes)effect).List.Single();
        Assert.AreEqual(sql.Contains("DROP COLUMN", StringComparison.Ordinal), change is BaseChange.ColumnDropped, $"{what}:\n{sql}");
        Assert.IsTrue(change is BaseChange.ColumnDropped or BaseChange.ColumnAltered, what);

        var (table, column) = change switch
        {
            BaseChange.ColumnDropped dropped => (dropped.Table, dropped.Column),
            BaseChange.ColumnAltered altered => (altered.Table, altered.Column),
            _                                => throw new InvalidOperationException(),
        };
        Assert.AreEqual("Orders.Number", $"{table}.{column}");
    }

    /// <summary>The premise of the rows above: both answers occur, and the generator does write a drop for some.</summary>
    [TestMethod]
    public void Some_alterations_are_dropped_columns_and_some_are_not()
    {
        var dropped = Alterations.Count(row => Asked((AlterColumnOperation)row[1]).Sql.Contains("DROP COLUMN", StringComparison.Ordinal));

        Assert.AreEqual(8, dropped, "The generator drops the column for another number of the rows than when they were written.");
    }

    /// <summary>
    /// A computed column whose computation stays is not altered by the generator, whatever else
    /// the operation says of it: no <c>ALTER COLUMN</c> and no drop. The dialect leaves the
    /// kernel's answer, an altered column, which is the stronger one: it costs an object that
    /// reads the column a rebuild it did not need, and never the object. A record: when the
    /// generator alters such a column, the answer is the right one and this sentence goes.
    /// </summary>
    [TestMethod]
    public void A_computed_column_whose_computation_stays_is_not_altered_by_the_generator()
    {
        foreach (var row in Alterations.Where(row => ((string)row[0]).StartsWith("computed the same", StringComparison.Ordinal)))
        {
            var (effect, sql) = Asked((AlterColumnOperation)row[1]);

            Assert.IsFalse(sql.Contains("ALTER COLUMN", StringComparison.Ordinal) || sql.Contains("DROP COLUMN", StringComparison.Ordinal), $"{row[0]}:\n{sql}");
            Assert.IsInstanceOfType<BaseChange.ColumnAltered>(((OperationEffect.Changes)effect).List.Single(), (string)row[0]);
        }

        // The control: the same change of type on a column that is not computed is an ALTER COLUMN.
        StringAssert.Contains(Asked(Alter(now: a => a.ColumnType = "nvarchar(50)")).Sql, "ALTER COLUMN");
    }

    /// <summary>
    /// The rule is the package's: the kernel's own dialect, which is what a provider without a
    /// package has, says an altered column for every alter, since what a generator writes is not
    /// the kernel's to know.
    /// </summary>
    [TestMethod]
    public void The_kernels_own_dialect_says_an_altered_column_for_each()
    {
        using var alone = Contexts.KernelAlone<Models.Bare>();

        foreach (var row in Alterations)
        {
            var change = ((OperationEffect.Changes)alone.Dialect().EffectOf((AlterColumnOperation)row[1])).List.Single();
            Assert.IsInstanceOfType<BaseChange.ColumnAltered>(change, (string)row[0]);
        }
    }

    /// <summary>
    /// Every operation type SQL Server's provider brings is answered, and touches nothing a
    /// declaration is attached to: one it gains fails this before a consumer's migration is
    /// refused for it. The kernel's own dialect knows neither, which is the control.
    /// </summary>
    [TestMethod]
    public void Every_operation_type_of_SQL_Servers_provider_is_described()
    {
        var types = typeof(SqlServerDbContextOptionsBuilder).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(MigrationOperation).IsAssignableFrom(type))
            .ToList();

        CollectionAssert.AreEquivalent(
            new[] { nameof(SqlServerCreateDatabaseOperation), nameof(SqlServerDropDatabaseOperation) },
            types.Select(type => type.Name).ToList(),
            "SQL Server's provider has other operation types than the dialect was written for.");

        using var context = Contexts.Of<Models.Bare>();
        using var alone = Contexts.KernelAlone<Models.Bare>();
        foreach (var type in types)
        {
            var operation = (MigrationOperation)Activator.CreateInstance(type)!;

            var effect = context.Dialect().EffectOf(operation);
            Assert.IsInstanceOfType<OperationEffect.Changes>(effect, type.FullName);
            Assert.AreEqual(0, ((OperationEffect.Changes)effect).List.Count, type.FullName);

            Assert.IsInstanceOfType<OperationEffect.Unknown>(alone.Dialect().EffectOf(operation), type.FullName);
        }
    }

    /// <summary>What the generator writes for its two operations names a database and no table.</summary>
    [TestMethod]
    public void The_providers_own_operations_are_about_a_database()
    {
        using var context = Contexts.Of<Models.Bare>();

        var create = Generated(context, new SqlServerCreateDatabaseOperation { Name = "shop" });
        StringAssert.StartsWith(create, "CREATE DATABASE [shop]");

        var drop = Generated(context, new SqlServerDropDatabaseOperation { Name = "shop" });
        StringAssert.Contains(drop, "DROP DATABASE [shop]");
        Assert.IsFalse((create + drop).Contains("TABLE", StringComparison.Ordinal), create + drop);
    }

    /// <summary>
    /// A table moved back to the default schema, which the operation says as no schema, is
    /// written by this generator: it asks the server for the schema, <c>SCHEMA_NAME()</c>. So the
    /// dialect has no rule for it and the kernel's answer stands, a moved table. Npgsql writes
    /// nothing there (#105), and its dialect says so. This test fails when SQL Server's provider
    /// stops writing the move, and the dialect then needs that rule.
    /// </summary>
    [TestMethod]
    public void A_move_back_to_the_default_schema_is_written()
    {
        static RenameTableOperation Move(string? from, string? to) => new() { Name = "Orders", Schema = from, NewName = "Orders", NewSchema = to };

        var into = Asked(Move(null, "sales"));
        StringAssert.Contains(into.Sql, "ALTER SCHEMA [sales] TRANSFER [Orders];");
        Assert.IsInstanceOfType<BaseChange.TableMoved>(((OperationEffect.Changes)into.Effect).List.Single());

        var back = Asked(Move("sales", null));
        StringAssert.Contains(back.Sql, "SCHEMA_NAME()");
        StringAssert.Contains(back.Sql, "TRANSFER [sales].[Orders];");
        var moved = (BaseChange.TableMoved)((OperationEffect.Changes)back.Effect).List.Single();
        Assert.AreEqual("sales.Orders -> Orders", $"{moved.From} -> {moved.To}");
    }

    /// <summary>
    /// The operations of EF Core Relational that the dialect leaves to the kernel are answered as
    /// the kernel answers them: a rename, a drop, and an operation that touches nothing.
    /// </summary>
    [TestMethod]
    public void What_the_dialect_has_no_rule_for_is_the_kernels_answer()
    {
        using var context = Contexts.Of<Models.Bare>();
        var dialect = context.Dialect();

        var renamed = (BaseChange.ColumnRenamed)((OperationEffect.Changes)dialect.EffectOf(
            new RenameColumnOperation { Table = "Orders", Name = "Number", NewName = "Code" })).List.Single();
        Assert.AreEqual("Orders: Number -> Code", $"{renamed.Table}: {renamed.From} -> {renamed.To}");

        Assert.IsInstanceOfType<BaseChange.ColumnDropped>(((OperationEffect.Changes)dialect.EffectOf(
            new DropColumnOperation { Table = "Orders", Name = "Number" })).List.Single());
        Assert.AreEqual(0, ((OperationEffect.Changes)dialect.EffectOf(
            new CreateIndexOperation { Table = "Orders", Name = "IX", Columns = ["Number"] })).List.Count);
    }
}
