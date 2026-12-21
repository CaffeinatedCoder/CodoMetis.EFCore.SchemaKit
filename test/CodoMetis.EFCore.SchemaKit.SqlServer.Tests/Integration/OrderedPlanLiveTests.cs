using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The one list of a migration (#115) on SQL Server 2022: what a table is made of is created in a
/// schema the same migration creates and ahead of the table, the schema of a declared object is
/// there, and why a clustered index goes first (#406).
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class OrderedPlanLiveTests
{
    /// <summary>Every schema a test made, every type of its own, and every column with its type.</summary>
    private static List<string> Catalog(LiveDatabase database) => database.Column(
        """
        SELECT CONCAT('schema ', name) FROM sys.schemas WHERE name IN (N'codes')
        UNION ALL
        SELECT CONCAT('type ', SCHEMA_NAME(schema_id), '.', name, ' ', TYPE_NAME(system_type_id), ' ', max_length) FROM sys.types WHERE is_user_defined = 1
        UNION ALL
        SELECT CONCAT('column ', SCHEMA_NAME(t.schema_id), '.', t.name, '.', c.name, ' ', SCHEMA_NAME(y.schema_id), '.', y.name)
        FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id JOIN sys.types y ON y.user_type_id = c.user_type_id
        ORDER BY 1
        """);

    private static List<string> Created<TModel>() where TModel : ITestModel
    {
        using var database = new LiveDatabase();
        using (var context = CodeTypeContexts.Of<TModel>(database.ConnectionString)) context.Database.EnsureCreated();
        return Catalog(database);
    }

    private static void Apply(LiveDatabase database, DbContext context, IReadOnlyList<MigrationOperation> operations)
        => context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(
            context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.DesignTimeModel()), context.GetService<IRelationalConnection>());

    /// <summary>
    /// A type and a table made of it, in a schema of theirs: the migration applies and leaves what
    /// <c>EnsureCreated()</c> builds, and the way back leaves the schema alone, as EF Core does.
    /// </summary>
    [TestMethod]
    public void A_type_and_a_table_made_of_it_in_a_new_schema()
    {
        using var database = new LiveDatabase();
        using (var context = CodeTypeContexts.Of<CodeTypeModels.ColumnOfTheType>(database.ConnectionString)) database.Apply(context, source: null);

        CollectionAssert.Contains(Catalog(database), "column codes.Items.Code codes.code");
        CollectionAssert.AreEqual(Created<CodeTypeModels.ColumnOfTheType>(), Catalog(database));

        using (var from = CodeTypeContexts.Of<CodeTypeModels.ColumnOfTheType>())
        using (var to = CodeTypeContexts.Of<CodeTypeModels.PlainColumn>(database.ConnectionString)) database.Apply(to, from.Snapshot());
        CollectionAssert.AreEquivalent((string[])["schema codes", .. Created<CodeTypeModels.PlainColumn>()], Catalog(database));
    }

    /// <summary>
    /// The schema no table is in is there for the declared object, also in a migration the
    /// consumer wrote the line into, as they had to before (#446), and on a database that has it.
    /// </summary>
    [TestMethod]
    public void The_schema_of_a_declared_object_is_created_and_a_line_of_the_consumers_beside_it_is_no_trouble()
    {
        var created = Created<CodeTypeModels.TypeAlone>();
        CollectionAssert.IsSubsetOf(new[] { "schema codes", "type codes.code nvarchar 40" }, created);

        foreach (var byHand in new[] { false, true })
        {
            using var database = new LiveDatabase();
            using (var first = CodeTypeContexts.Of<CodeTypeModels.PlainColumn>(database.ConnectionString)) database.Apply(first, source: null);

            using var from = CodeTypeContexts.Of<CodeTypeModels.PlainColumn>();
            using var to = CodeTypeContexts.Of<CodeTypeModels.TypeAlone>(database.ConnectionString);
            var operations = to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Snapshot(), to.Relational());
            Assert.AreEqual(1, operations.OfType<EnsureSchemaOperation>().Count());

            Apply(database, to, byHand ? [new EnsureSchemaOperation { Name = "codes" }, .. operations] : operations);
            CollectionAssert.AreEqual(created, Catalog(database), $"By hand too: {byHand}");

            // Down leaves the schema, and up again finds it there.
            Apply(database, to, to.GetService<IMigrationsModelDiffer>().GetDifferences(to.Relational(), from.Snapshot()));
            CollectionAssert.Contains(Catalog(database), "schema codes");
            Apply(database, to, operations);
            CollectionAssert.AreEqual(created, Catalog(database));
        }
    }

    /// <summary>
    /// A record, and no order's to change: SQL Server looks a column's type up when it compiles
    /// the batch, so a type and a table made of it cannot be in one batch (Msg 2715). The create
    /// script has each command in a batch of its own, and the migrations script a whole migration
    /// in one. A package for such a type has to know it; the type alone applies either way.
    /// </summary>
    [TestMethod]
    public void A_type_and_a_table_made_of_it_are_refused_in_one_batch()
    {
        using var context = CodeTypeContexts.Of<CodeTypeModels.ColumnOfTheType>();
        var commands = context.GetService<IMigrationsSqlGenerator>()
            .Generate(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()), context.DesignTimeModel())
            .Select(command => command.CommandText).ToList();

        using (var one = new LiveDatabase())
            Assert.AreEqual(2715, one.Refused(string.Join("\n", commands)));

        using var script = new LiveDatabase();
        script.ExecuteScript(context.Database.GenerateCreateScript());
        CollectionAssert.AreEqual(Created<CodeTypeModels.ColumnOfTheType>(), Catalog(script));

        using var alone = CodeTypeContexts.Of<CodeTypeModels.TypeAlone>();
        using var batch = new LiveDatabase();
        batch.Execute(string.Join("\n", alone.GetService<IMigrationsSqlGenerator>()
            .Generate(alone.GetService<IMigrationsModelDiffer>().GetDifferences(null, alone.Relational()), alone.DesignTimeModel())
            .Select(command => command.CommandText)));
        CollectionAssert.AreEqual(Created<CodeTypeModels.TypeAlone>(), Catalog(batch));
    }

    /// <summary>
    /// Why the package creates a clustered index first and drops it last: the server builds each
    /// nonclustered index of the table again, by its storage, when the clustered one comes after
    /// it or goes ahead of it. The other way round there is nothing to build again.
    /// </summary>
    [TestMethod]
    public void The_server_builds_the_others_again_under_a_clustered_index_that_comes_or_goes()
    {
        using var database = new LiveDatabase();
        database.Create<IndexModels.BareHeap>();
        database.Execute("CREATE NONCLUSTERED INDEX [IX_other] ON [Invoices] ([Number]);");
        var before = database.StorageOf("IX_other");

        database.Execute("CREATE CLUSTERED INDEX [CX_first] ON [Invoices] ([IssuedOn]);");
        var under = database.StorageOf("IX_other");
        Assert.AreNotEqual(before, under, "Built again when the clustered index came.");

        database.Execute("DROP INDEX [CX_first] ON [Invoices];");
        Assert.AreNotEqual(under, database.StorageOf("IX_other"), "And when it went.");
    }
}
