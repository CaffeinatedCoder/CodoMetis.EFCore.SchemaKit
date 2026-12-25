using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// What a message of the package's says to write, on a live SQL Server 2022 (#554):
/// <see cref="WaysOutTests" /> holds that it scaffolds, and a filter or a computed column is the
/// server's to take.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class WaysOutLiveTests
{
    public static IEnumerable<object[]> Ways => WaysOutTests.Out.OnAServer;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_applies_and_goes_back(string way)
    {
        List<LiveDatabase> databases = [];
        try
        {
            WaysOutTests.Out.Apply(
                way,
                (options, connection) => options.UseSqlServer(connection, o => o.UseSchemaKit()),
                () =>
                {
                    databases.Add(new LiveDatabase());
                    return databases[^1].ConnectionString;
                },
                connection => databases.Single(database => database.ConnectionString == connection).Indexes());
        }
        finally
        {
            databases.ForEach(database => database.Dispose());
        }
    }

    private sealed class Native(string connection, bool? clustered) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options
            .UseSqlServer(connection)
            .EnableServiceProviderCaching(false)
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Folder>(e =>
        {
            e.ToTable("folders").Ignore(x => x.Content);
            e.HasKey(x => x.Id).IsClustered(false);
            var index = e.HasIndex(x => x.B);
            if (clustered is { } said) index.IsClustered(said);
        });
    }

    /// <summary>
    /// Why the message about a clustered index of EF Core's names two migrations, on a context
    /// without SchemaKit: EF Core writes the index that stops being clustered as one statement, which
    /// the server refuses. A record: when it is taken, the sentence goes.
    /// </summary>
    [TestMethod]
    public void EF_Core_writes_an_index_that_stops_being_clustered_as_a_statement_the_server_refuses()
    {
        using LiveDatabase database = new();
        using Native clustered = new(database.ConnectionString, true), nonclustered = new(database.ConnectionString, null);
        clustered.Database.EnsureCreated();

        var operations = nonclustered.GetService<IMigrationsModelDiffer>().GetDifferences(Leaving.Own(clustered), Leaving.Own(nonclustered));
        var command = nonclustered.GetService<IMigrationsSqlGenerator>().Generate(operations, nonclustered.GetService<IDesignTimeModel>().Model).Single().CommandText;

        StringAssert.Contains(command, "WITH (DROP_EXISTING = ON)");
        Assert.AreEqual(1925, database.Refused(command));
    }

    /// <summary>
    /// Why <see cref="OptionNotTaken" /> refuses an online build beside these types, and does not name
    /// one of them as the way out of a <c>text</c> (#585): the server takes the build by itself, and
    /// refuses it once the transaction has written anything (Msg 10635), as every migration that
    /// creates the table or drops the index it replaces has. When it is taken there, the refusal goes.
    /// </summary>
    [TestMethod, DataRow("nvarchar(max)"), DataRow("varchar(max)"), DataRow("varbinary(max)"), DataRow("xml"), DataRow("geography"), DataRow("geometry")]
    public void Beside_a_max_column_a_clustered_index_is_built_online_only_ahead_of_everything_else(string type)
    {
        var table = $"CREATE TABLE notes (Id int NOT NULL, Shelf int NOT NULL, Body {type} NULL);";
        const string online = "CREATE CLUSTERED INDEX cx ON notes (Shelf) WITH (ONLINE = ON);";
        const string plain = "CREATE CLUSTERED INDEX cx ON notes (Id);";

        using (LiveDatabase database = new())
        {
            Assert.AreEqual(10635, database.Refused($"BEGIN TRANSACTION; {table} {online} COMMIT;"), "with its table");
            database.Execute(table);
            Assert.AreEqual(10635, database.Refused($"BEGIN TRANSACTION; CREATE TABLE others (Id int); {online} COMMIT;"), "behind another table");
            database.Execute($"BEGIN TRANSACTION; {online} COMMIT;");
        }

        using LiveDatabase changed = new();
        changed.Execute($"{table} {plain}");
        Assert.AreEqual(10635, changed.Refused($"BEGIN TRANSACTION; DROP INDEX cx ON notes; {online} COMMIT;"), "in the place of the index it replaces");
    }

    private const string Written = "BEGIN TRANSACTION; CREATE TABLE others (Id int);";
    private const string OnlineBuild = "CREATE CLUSTERED INDEX cx ON notes (Shelf) WITH (ONLINE = ON); COMMIT;";

    /// <summary>
    /// A large column the package does not see: a computed one, whose type is its expression's, an
    /// alias type, and a type written in brackets or with its schema. The diff passes each, and the
    /// server refuses the build. A record: where the package learns one, its row goes.
    /// </summary>
    [TestMethod]
    [DataRow("AS CAST(Title AS nvarchar(max))"), DataRow("AS CAST(Title AS nvarchar(max)) PERSISTED"), DataRow("Long"), DataRow("[nvarchar](max)"), DataRow("sys.geography")]
    public void A_large_column_the_model_does_not_show_is_the_servers_to_refuse(string column)
    {
        using LiveDatabase database = new();
        database.Execute("CREATE TYPE Long FROM nvarchar(max)");
        database.Execute($"CREATE TABLE notes (Id int NOT NULL, Shelf int NOT NULL, Title nvarchar(50) NULL, Body {column});");
        Assert.AreEqual(10635, database.Refused($"{Written} {OnlineBuild}"));
    }

    /// <summary>The package takes a model whose large column the same migration drops or gives a length, and so does the server.</summary>
    [TestMethod, DataRow("DROP COLUMN Body"), DataRow("ALTER COLUMN Body nvarchar(50)")]
    public void A_large_column_that_goes_in_the_same_migration_stops_no_online_build(string change)
    {
        using LiveDatabase database = new();
        database.Execute("CREATE TABLE notes (Id int NOT NULL, Shelf int NOT NULL, Body nvarchar(max) NULL); INSERT notes VALUES (1, 1, N'x');");
        database.Execute($"BEGIN TRANSACTION; ALTER TABLE notes {change}; {OnlineBuild}");
    }

    /// <summary>A nonclustered index is built online with the column in it, on a table with a clustered key and rows, behind something written.</summary>
    [TestMethod]
    public void A_nonclustered_index_that_carries_a_large_column_is_built_online()
    {
        using LiveDatabase database = new();
        database.Execute("CREATE TABLE notes (Id int NOT NULL PRIMARY KEY, Shelf int NOT NULL, Body nvarchar(max) NULL); INSERT notes VALUES (1, 1, N'x');");
        database.Execute($"{Written} CREATE NONCLUSTERED INDEX ix ON notes (Shelf) INCLUDE (Body) WITH (ONLINE = ON); COMMIT;");
    }
}
