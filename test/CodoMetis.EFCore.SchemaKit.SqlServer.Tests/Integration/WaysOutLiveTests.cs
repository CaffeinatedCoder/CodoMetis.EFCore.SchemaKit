using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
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
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseSqlServer(connection).EnableServiceProviderCaching(false);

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
}
