using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Migrations;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>
/// What a message of the kernel's says to write, on PostgreSQL (#554): <see cref="WaysOutTests" />
/// holds that it scaffolds, and SQL written by hand is the server's to take. The rows of the sample
/// contributors are left out, whose statements no server knows.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class WaysOutLiveTests
{
    public static IEnumerable<object[]> Ways => WaysOutTests.Out.OnAServer;

    [TestMethod, DynamicData(nameof(Ways))]
    public void The_way_a_message_names_applies_and_goes_back(string way)
    {
        List<string> databases = [];
        using var server = PostgresServer.Open();
        try
        {
            WaysOutTests.Out.Apply(way, RefusalTableTests.NpgsqlOn, New, Indexes);
        }
        finally
        {
            foreach (var database in databases) server.Execute($"DROP DATABASE \"{database}\" WITH (FORCE)");
        }

        string New()
        {
            var name = $"sk_{Guid.NewGuid():N}";
            server.Execute($"CREATE DATABASE \"{name}\"");
            databases.Add(name);
            return new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString();
        }

        static IReadOnlyList<string> Indexes(string connection)
        {
            using var database = new NpgsqlConnection(connection);
            database.Open();
            return database.Column("SELECT indexdef FROM pg_indexes WHERE schemaname = 'public' ORDER BY 1");
        }
    }
}
