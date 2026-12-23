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
                    // An operator class for a type that has none: money under hash.
                    database.Execute("CREATE FUNCTION cash_hash(money) RETURNS int LANGUAGE sql IMMUTABLE STRICT AS 'SELECT hashtext($1::text)'");
                    database.Execute("CREATE OPERATOR CLASS cash_ops FOR TYPE money USING hash AS OPERATOR 1 =, FUNCTION 1 cash_hash(money)");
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
