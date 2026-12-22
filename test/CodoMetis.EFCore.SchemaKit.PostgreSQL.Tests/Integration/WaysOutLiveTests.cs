using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What a message of the package's says to write, on the server (#554): <see cref="WaysOutTests" />
/// holds that it scaffolds, and SQL written by hand is the server's to take.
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
                (options, connection) => options.UseNpgsql(connection, o => o.UseSchemaKit()),
                () =>
                {
                    LiveDatabase database = new();
                    databases.Add(database);
                    database.Execute("CREATE SCHEMA ext");
                    database.Execute("CREATE COLLATION ext.note_c FROM \"C\"");
                    return database.ConnectionString;
                },
                connection => databases.Single(database => database.ConnectionString == connection).Indexes());
        }
        finally
        {
            databases.ForEach(database => database.Dispose());
        }
    }
}
