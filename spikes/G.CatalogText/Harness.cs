using Npgsql;

namespace SchemaKit.Spikes.G;

/// <summary>
/// A server the questions are asked of: its own connection string, or spike E's for the same
/// version where that is not set. The database <c>spike_g</c> is dropped and made anew for
/// each test.
/// </summary>
public sealed class Server : IDisposable
{
    private const string Database = "spike_g";
    private readonly string _admin;

    private Server(string admin)
    {
        _admin = admin;
        using (var server = new NpgsqlConnection(admin))
        {
            server.Open();
            ShadowKit.Execute(server, $"DROP DATABASE IF EXISTS {Database} WITH (FORCE)");
            ShadowKit.Execute(server, $"CREATE DATABASE {Database}");
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(admin) { Database = Database, Pooling = false }.ToString();
        using var connection = Open();
        ShadowKit.Execute(connection, Schema);
    }

    public string ConnectionString { get; }

    /// <summary>The server of that major version, or the test ends inconclusive; with <c>CI</c> set it fails.</summary>
    public static Server Of(string version)
    {
        var value = Environment.GetEnvironmentVariable($"SPIKE_G_PG{version}") ?? Environment.GetEnvironmentVariable($"SPIKE_E_PG{version}");
        if (!string.IsNullOrEmpty(value)) return new Server(value);

        var message = $"SPIKE_G_PG{version} is not set: nothing was measured on PostgreSQL {version}.";
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))) Assert.Fail(message);
        Assert.Inconclusive(message);
        throw new InvalidOperationException();
    }

    public NpgsqlConnection Open(string? role = null)
    {
        var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        if (role is not null) ShadowKit.Execute(connection, $"SET ROLE {role}");
        return connection;
    }

    public void Dispose()
    {
        using var server = new NpgsqlConnection(_admin);
        server.Open();
        ShadowKit.Execute(server, $"DROP DATABASE IF EXISTS {Database} WITH (FORCE)");
    }

    // A table with one column of each kind a declaration may read: a type of an extension, a
    // domain, an enum, an array, a collation of the column's own, a JSON document, a generated
    // column; and a partitioned table.
    private const string Schema =
        """
        CREATE EXTENSION IF NOT EXISTS citext;
        CREATE EXTENSION IF NOT EXISTS ltree;
        CREATE EXTENSION IF NOT EXISTS btree_gist;
        CREATE SCHEMA app;
        CREATE FUNCTION app.norm(text) RETURNS text LANGUAGE sql IMMUTABLE AS 'select lower($1)';
        CREATE DOMAIN app.code AS varchar(10) CHECK (VALUE <> '');
        CREATE TYPE app.mood AS ENUM ('ok', 'bad');
        CREATE TABLE app.things (
            id int PRIMARY KEY, name citext, path ltree, code app.code, mood app.mood, tags text[],
            c text COLLATE "C", n int, doc jsonb, lo text GENERATED ALWAYS AS (lower(c)) STORED, d date,
            "Tag" varchar(40), amount numeric(10,2), period daterange, gone int);
        ALTER TABLE app.things DROP COLUMN gone;
        CREATE TABLE app.events (id int, at date NOT NULL, kind text) PARTITION BY RANGE (at);
        CREATE TABLE app.events_2026 PARTITION OF app.events FOR VALUES FROM ('2026-01-01') TO ('2027-01-01');
        """;
}
