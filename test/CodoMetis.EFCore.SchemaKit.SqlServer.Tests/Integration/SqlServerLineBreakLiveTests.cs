using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// Why a line break in a name is refused of the own model (#658), and that a project whose snapshot
/// holds one gets away from it. EF Core's own migrator applies each migration.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class SqlServerLineBreakLiveTests
{
    // An empty model: what a snapshot holds is written for it as it is, and nothing is refused.
    private static HostileDb Context(string connection, params HostileMigration[] migrations) => new(
        new DbContextOptionsBuilder<HostileDb>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .ReplaceService<IModelCacheKeyFactory, HostileModelKey>()
            .ReplaceService<IMigrationsAssembly, HostileMigrations>()
            .UseSqlServer(connection, o => o.UseSchemaKit()).Options,
        _ => { }, migrations);

    private static (IModel Model, IReadOnlyList<MigrationOperation> Create) Snapshot(TicketDb model)
    {
        using var empty = Context(Contexts.Offline);
        var snapshot = Snapshots.Written(model).Model;
        var relational = empty.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();
        return (snapshot, empty.GetService<IMigrationsModelDiffer>().GetDifferences(null, relational));
    }

    private static void Script(LiveDatabase database, DbContext context, string? from, string? to, MigrationsSqlGenerationOptions options)
        => database.ExecuteScript(context.GetService<IMigrator>().GenerateScript(from, to, options));

    /// <summary>
    /// The idempotent script indents the line of the name, and the commands write a carriage return
    /// and a line feed as this machine's line break. A record of EF Core's: when every way leaves
    /// the name of the model, the refusal can go.
    /// </summary>
    [TestMethod]
    [DataRow(LineBreakNames.Nonclustered)]
    [DataRow(LineBreakNames.Clustered)]
    [DataRow(LineBreakNames.Filtered)]
    [DataRow(LineBreakNames.Table)]
    [DataRow(LineBreakNames.Key)]
    [DataRow(LineBreakNames.Carried)]
    public void A_line_break_in_a_name_is_another_name_on_another_way(string place)
    {
        Assert.AreEqual("a\nb", Applied("a\nb", (_, context) => context.Database.Migrate()));
        Assert.AreEqual("a\nb", Applied("a\nb", (database, context) => Script(database, context, null, null, default)));
        Assert.AreEqual("a\n    b", Applied("a\nb", (database, context) => Script(database, context, null, null, MigrationsSqlGenerationOptions.Idempotent)));

        // The commands name an index a⏎b on Linux and macOS. A table or a column of that name is
        // EF Core's CREATE TABLE's, which keeps the carriage return, and the index is refused beside it.
        Assert.AreEqual("a\r\nb", Applied("a\r\nb", (database, context) => Script(database, context, null, null, default)));
        if (Environment.NewLine == "\n" && place is LineBreakNames.Nonclustered or LineBreakNames.Clustered or LineBreakNames.Filtered)
            Assert.AreEqual("a\nb", Applied("a\r\nb", (_, context) => context.Database.Migrate()));

        string Applied(string name, Action<LiveDatabase, HostileDb> apply)
        {
            using var model = LineBreakNames.Of(place, name);
            var (snapshot, create) = Snapshot(model);
            using var database = new LiveDatabase();
            using var context = Context(database.ConnectionString, new Probed(create, snapshot));
            apply(database, context);

            // The one name of the catalog that is not of the model with a name on one line.
            return database.Column(
                "SELECT name FROM sys.indexes WHERE name LIKE N'a%b' UNION SELECT name FROM sys.tables WHERE name LIKE N'a%b' " +
                "UNION SELECT c.name FROM sys.columns c JOIN sys.tables t ON t.object_id = c.object_id WHERE c.name LIKE N'a%b'").Single();
        }
    }

    /// <summary>A schema with such a name is created by no way: EF Core asks for it with a <c>CONCAT</c> inside an <c>EXEC</c>.</summary>
    [TestMethod]
    public void EF_Core_creates_no_schema_with_a_line_break_in_its_name()
    {
        using var model = LineBreakNames.Of(LineBreakNames.Schema, "a\nb");
        var (snapshot, create) = Snapshot(model);
        using var database = new LiveDatabase();
        using var context = Context(database.ConnectionString, new Probed(create, snapshot));

        Assert.AreEqual(102, Assert.ThrowsExactly<Microsoft.Data.SqlClient.SqlException>(context.Database.Migrate).Number);
    }

    /// <summary>
    /// The model and the snapshot of an earlier version differ in the name alone: a drop and a
    /// create, by commands, by a script and by an idempotent one, each on the database it built.
    /// </summary>
    [TestMethod]
    [DataRow(LineBreakNames.Nonclustered)]
    [DataRow(LineBreakNames.Clustered)]
    [DataRow(LineBreakNames.Filtered)]
    public void The_way_out_of_a_name_with_a_line_break_applies_and_goes_back(string place)
    {
        using var before = LineBreakNames.Of(place, "a\nb");
        using var now = LineBreakNames.Of(place, "IX_a");
        var (snapshot, create) = Snapshot(before);
        var differ = now.GetService<IMigrationsModelDiffer>();
        var (up, down) = (differ.GetDifferences(before.WrittenSnapshot(), now.Relational()), differ.GetDifferences(now.Relational(), before.WrittenSnapshot()));

        foreach (var way in new MigrationsSqlGenerationOptions?[] { null, MigrationsSqlGenerationOptions.Default, MigrationsSqlGenerationOptions.Idempotent })
        {
            using var database = new LiveDatabase();
            using var context = Context(database.ConnectionString, new Probed(create, snapshot), new Unprobed(up, down));

            To(null, Probed.Id);
            var was = database.Declared();
            To(Probed.Id, Unprobed.Id);
            CollectionAssert.AreEqual(was.Select(index => index.Replace("| a\n    b |", "| IX_a |").Replace("| a\nb |", "| IX_a |")).ToList(), database.Declared(), $"{way}");
            StringAssert.Contains(string.Join("\n", database.Declared()), "| IX_a |");
            To(Unprobed.Id, Probed.Id);
            CollectionAssert.AreEqual(was, database.Declared(), $"{way}, back");

            void To(string? from, string to)
            {
                if (way is { } options) Script(database, context, from, to, options);
                else context.GetService<IMigrator>().Migrate(to);
            }
        }
    }

    /// <summary>
    /// A table and a column are EF Core's to rename, and it writes the <c>CONCAT</c> too. A record,
    /// on a context without SchemaKit: the changelog says to rename them with a statement of one's own, which the server takes.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void EF_Core_renames_no_table_and_no_column_with_a_line_break_in_its_name(bool column)
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE TABLE [a\nb] ([a\nb] int)");
        using var context = new DbContext(
            new DbContextOptionsBuilder().UseSqlServer(database.ConnectionString).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning)).Options);
        MigrationOperation rename = column
            ? new RenameColumnOperation { Table = "a\nb", Name = "a\nb", NewName = "ab" }
            : new RenameTableOperation { Name = "a\nb", NewName = "ab" };

        var command = context.GetService<IMigrationsSqlGenerator>().Generate([rename]).Single().CommandText;
        StringAssert.Contains(command, "sp_rename CONCAT(");
        Assert.AreEqual(102, database.Messages(command)[0]);

        database.Execute(column ? "EXEC sp_rename N'[a\nb].[a\nb]', N'ab', N'COLUMN'" : "EXEC sp_rename N'[a\nb]', N'ab'");
        Assert.AreEqual("ab", database.Column(column ? "SELECT name FROM sys.columns WHERE name = N'ab'" : "SELECT name FROM sys.tables WHERE name = N'ab'").Single());
    }

    /// <summary>An index an idempotent script built is not there under the model's name: the drop fails, and leaves it.</summary>
    [TestMethod]
    public void An_index_an_idempotent_script_built_is_not_dropped_under_the_models_name()
    {
        using var before = LineBreakNames.Of(LineBreakNames.Nonclustered, "a\nb");
        using var now = LineBreakNames.Of(LineBreakNames.Nonclustered, "IX_a");
        var (snapshot, create) = Snapshot(before);
        var up = now.GetService<IMigrationsModelDiffer>().GetDifferences(before.WrittenSnapshot(), now.Relational());
        using var database = new LiveDatabase();
        using var context = Context(database.ConnectionString, new Probed(create, snapshot), new Unprobed(up, []));

        Script(database, context, null, Probed.Id, MigrationsSqlGenerationOptions.Idempotent);
        Assert.AreEqual(3701, Assert.ThrowsExactly<Microsoft.Data.SqlClient.SqlException>(context.Database.Migrate).Number);

        database.Execute("EXEC sp_rename N'[Tickets].[a\n    b]', N'a\nb', N'INDEX'");
        context.Database.Migrate();
        StringAssert.Contains(database.Declared().Single(), "| IX_a |");
    }
}
