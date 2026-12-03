using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using Microsoft.Data.SqlClient;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>A database of a test's own on the server of <c>SCHEMAKIT_TEST_MSSQL</c>, dropped when the test is done.</summary>
internal sealed class LiveDatabase : IDisposable
{
    private readonly string _name = $"sk_{Guid.NewGuid():N}";

    /// <param name="collation">The database's collation, which is how its names compare; null for the server's own.</param>
    public LiveDatabase(string? collation = null)
    {
        using var server = SqlServerInstance.Open();
        server.Execute($"CREATE DATABASE [{_name}]" + (collation is null ? "" : $" COLLATE {collation}"));
        ConnectionString = new SqlConnectionStringBuilder(SqlServerInstance.ConnectionString()) { InitialCatalog = _name, Pooling = false }.ToString();
    }

    public string ConnectionString { get; }

    public SqlConnection Open()
    {
        var connection = new SqlConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    public void Execute(string sql)
    {
        using var connection = Open();
        connection.Execute(sql);
    }

    /// <summary>The number of the message the server refuses the statement with, or null when it takes it.</summary>
    public int? Refused(string sql)
    {
        try
        {
            Execute(sql);
            return null;
        }
        catch (SqlException refused)
        {
            return refused.Number;
        }
    }

    public List<string> Column(string sql)
    {
        using var connection = Open();
        return connection.Column(sql);
    }

    /// <summary>
    /// Runs a script batch by batch, a line that says <c>GO</c> ending each, on one connection of
    /// SqlClient, whose session has <c>QUOTED_IDENTIFIER</c> on. A batch the server refuses ends
    /// the run with its exception.
    /// </summary>
    public void ExecuteScript(string script)
    {
        using var connection = Open();
        var batch = new System.Text.StringBuilder();
        foreach (var line in script.Split('\n'))
        {
            if (line.Trim().Equals("GO", StringComparison.OrdinalIgnoreCase))
            {
                Run();
                continue;
            }

            batch.Append(line).Append('\n');
        }

        Run();

        void Run()
        {
            if (!string.IsNullOrWhiteSpace(batch.ToString())) connection.Execute(batch.ToString());
            batch.Clear();
        }
    }

    public void Dispose()
    {
        using var server = SqlServerInstance.Open();
        server.Execute($"IF DB_ID(N'{_name}') IS NOT NULL BEGIN ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]; END");
    }
}
