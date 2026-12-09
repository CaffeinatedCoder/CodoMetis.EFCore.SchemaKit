using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Integration;

/// <summary>
/// A database of a test's own on the server of <c>SCHEMAKIT_TEST_PG</c>, dropped when the test is
/// done. The server has to offer pgvector: the integration lane runs <c>pgvector/pgvector</c>,
/// which is PostgreSQL's own image with the extension installed. A server without it is
/// inconclusive locally and fails on CI, as a missing server does.
/// </summary>
internal sealed class LiveDatabase : IDisposable
{
    private readonly string _name = $"sk_{Guid.NewGuid():N}";

    public LiveDatabase()
    {
        using var server = PostgresServer.Open();
        if (server.Column("SELECT name::text FROM pg_catalog.pg_available_extensions WHERE name = 'vector'").Count == 0)
        {
            const string missing = "The server of SCHEMAKIT_TEST_PG has no pgvector; the image pgvector/pgvector has.";
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))) Assert.Fail(missing);
            Assert.Inconclusive(missing);
        }

        server.Execute($"CREATE DATABASE \"{_name}\"");
        ConnectionString = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = _name, Pooling = false }.ToString();
    }

    public string ConnectionString { get; }

    public NpgsqlConnection Open()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    public void Execute(string sql)
    {
        using var connection = Open();
        connection.Execute(sql);
    }

    /// <summary>
    /// Every index that is no primary key: its table and its definition as the server writes it,
    /// which names the index, its method, its class, its parameters and its condition.
    /// </summary>
    public List<string> Indexes()
    {
        using var connection = Open();
        return connection.Column(
            """
            SELECT n.nspname || '.' || t.relname || ' | ' || pg_get_indexdef(i.indexrelid)
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE NOT i.indisprimary AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
            ORDER BY 1
            """);
    }

    /// <summary>The storage of an index, by its name: changed when the server built the index again.</summary>
    public string Storage(string index)
    {
        using var connection = Open();
        return connection.Column($"SELECT relfilenode::text FROM pg_class WHERE relname = '{index}'").Single();
    }

    /// <summary>What <c>EnsureCreated()</c> builds for the model.</summary>
    public void EnsureCreated<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(ConnectionString);
        context.Database.EnsureCreated();
    }

    /// <summary>Applies what the differ scaffolds for a new database: the first migration.</summary>
    public void Create<TModel>() where TModel : ITestModel => Apply<TModel>(source: null);

    /// <summary>Applies what the differ scaffolds to get from one model to the other, through the provider's generator.</summary>
    public void Migrate<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.Of<TFrom>();
        Apply<TTo>(from.Relational());
    }

    private void Apply<TTo>(IRelationalModel? source) where TTo : ITestModel
    {
        using var context = Contexts.Of<TTo>(ConnectionString);
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(source, context.Relational());
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
    }

    /// <summary>What the verifier reports for the model on this database.</summary>
    public SchemaVerificationReport Verify<TModel>(bool readOnly = false) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(ConnectionString);
        return context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        using var server = PostgresServer.Open();
        server.Execute($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)");
    }
}
