using Microsoft.Data.SqlClient;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;

/// <summary>
/// The SQL Server the integration tests run against: <c>SCHEMAKIT_TEST_MSSQL</c>, a SqlClient
/// connection string to a server on which the tests may create and drop databases.
/// </summary>
/// <remarks>
/// Without it a local run goes inconclusive. When <c>CI</c> is set it fails instead: an unreachable
/// server must not quietly retire the tests that touch a database while the build reports green.
/// </remarks>
internal static class SqlServerInstance
{
    public const string Variable = "SCHEMAKIT_TEST_MSSQL";

    public static string ConnectionString()
    {
        var connectionString = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI")))
                Assert.Fail($"{Variable} is not set, and this is CI: the integration tests must run here.");
            Assert.Inconclusive($"{Variable} is not set; no SQL Server to test against.");
        }

        return connectionString;
    }

    public static SqlConnection Open()
    {
        var connection = new SqlConnection(ConnectionString());
        connection.Open();
        return connection;
    }

    public static void Execute(this SqlConnection connection, string sql)
    {
        using var command = new SqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    public static List<string> Column(this SqlConnection connection, string sql)
    {
        using var command = new SqlCommand(sql, connection);
        using var reader = command.ExecuteReader();
        List<string> values = [];
        while (reader.Read()) values.Add(Convert.ToString(reader.GetValue(0), System.Globalization.CultureInfo.InvariantCulture)!);
        return values;
    }
}
