using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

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

    /// <summary>The numbers of the messages the server refuses the statement with, or none when it takes it.</summary>
    public List<int> Messages(string sql)
    {
        try
        {
            Execute(sql);
            return [];
        }
        catch (SqlException refused)
        {
            return [.. refused.Errors.Cast<SqlError>().Select(error => error.Number)];
        }
    }

    /// <summary>
    /// Every index the database holds but the heaps and EF Core's history table, as the catalog
    /// has it: its table, its name, which of the two it is and whether it is unique, its keys with
    /// their order, the columns it carries, and its fill factor and compression where the catalog
    /// holds one that is not the server's own, and its filter as the catalog writes it.
    /// </summary>
    public List<string> Indexes()
    {
        using var connection = Open();
        return Indexes(connection);
    }

    /// <summary>The same on a connection that is open.</summary>
    public static List<string> Indexes(SqlConnection connection)
    {
        Dictionary<(int Object, int Index), (List<string> Keys, List<string> Included)> columns = [];
        using (var command = new SqlCommand(
                   """
                   SELECT ic.object_id, ic.index_id, c.name, ic.is_included_column, ic.is_descending_key
                   FROM sys.index_columns ic
                   JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
                   ORDER BY ic.object_id, ic.index_id, ic.is_included_column, ic.key_ordinal, ic.index_column_id
                   """, connection))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var key = (reader.GetInt32(0), reader.GetInt32(1));
                if (!columns.TryGetValue(key, out var lists)) columns[key] = lists = ([], []);
                if (reader.GetBoolean(3)) lists.Included.Add(reader.GetString(2));
                else lists.Keys.Add(reader.GetString(2) + (reader.GetBoolean(4) ? " DESC" : ""));
            }
        }

        List<string> indexes = [];
        using (var command = new SqlCommand(
                   """
                   SELECT s.name, t.name, i.name, i.type_desc, i.is_unique, i.is_primary_key, i.is_unique_constraint, i.fill_factor, p.data_compression_desc, i.object_id, i.index_id, i.filter_definition
                   FROM sys.indexes i
                   JOIN sys.tables t ON t.object_id = i.object_id
                   JOIN sys.schemas s ON s.schema_id = t.schema_id
                   JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id AND p.partition_number = 1
                   WHERE i.type > 0 AND t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory'
                   """, connection))
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var (keys, included) = columns[(reader.GetInt32(9), reader.GetInt32(10))];
                var what = reader.GetString(3)
                           + (reader.GetBoolean(5) ? " PRIMARY KEY" : reader.GetBoolean(6) ? " UNIQUE CONSTRAINT" : reader.GetBoolean(4) ? " UNIQUE" : "");
                indexes.Add(
                    $"{reader.GetString(0)}.{reader.GetString(1)} | {reader.GetString(2)} | {what} ({string.Join(", ", keys)})"
                    + (included.Count > 0 ? $" INCLUDE ({string.Join(", ", included)})" : "")
                    + (reader.GetByte(7) is var fillFactor and > 0 ? $" FILLFACTOR {fillFactor}" : "")
                    + (reader.GetString(8) is var compression and not "NONE" ? $" COMPRESSION {compression}" : "")
                    + (reader.IsDBNull(11) ? "" : $" WHERE {reader.GetString(11)}"));
            }
        }

        indexes.Sort(StringComparer.Ordinal);
        return indexes;
    }

    /// <summary>
    /// How every table's rows are compressed, a table without a clustered index among them: its
    /// heap is a row of the catalog like an index, and <see cref="Indexes" /> leaves it out.
    /// </summary>
    public List<string> Compressions()
    {
        using var connection = Open();
        using var command = new SqlCommand(
            """
            SELECT s.name, t.name, i.name, i.type_desc, p.data_compression_desc
            FROM sys.indexes i
            JOIN sys.tables t ON t.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id AND p.partition_number = 1
            WHERE t.is_ms_shipped = 0 AND t.name <> N'__EFMigrationsHistory'
            """, connection);
        using var reader = command.ExecuteReader();

        List<string> rows = [];
        while (reader.Read())
            rows.Add($"{reader.GetString(0)}.{reader.GetString(1)} | {(reader.IsDBNull(2) ? "(heap)" : reader.GetString(2))} | {reader.GetString(3)} | {reader.GetString(4)}");

        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    /// <summary>The declared indexes alone: every index that backs no key of EF Core's.</summary>
    public List<string> Declared() => [.. Indexes().Where(index => !index.Contains(" PRIMARY KEY (", StringComparison.Ordinal))];

    /// <summary>
    /// What tells an index that was renamed, or left where it was, from one that was dropped and
    /// created: the identity of its storage. A rename keeps it; a create allocates another.
    /// </summary>
    public string StorageOf(string index)
        => Column($"SELECT p.hobt_id FROM sys.indexes i JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id WHERE i.name = N'{index.Replace("'", "''")}'").Single();

    /// <summary>
    /// Puts a property of the server's own on an index, which goes with the index when it is
    /// dropped. It tells an index that was left where it is from one that was dropped and created
    /// also where the server builds the storage again by itself, as it does for a column that may
    /// be null from now on in an index that had none (issue 402): <see cref="StorageOf" /> is
    /// another then, and the index was never gone.
    /// </summary>
    public void Mark(string index) => Execute(
        $"""
         DECLARE @schema sysname, @table sysname;
         SELECT @schema = SCHEMA_NAME(t.schema_id), @table = t.name FROM sys.indexes i JOIN sys.tables t ON t.object_id = i.object_id WHERE i.name = N'{index}';
         EXEC sp_addextendedproperty N'marked', N'by the test', N'SCHEMA', @schema, N'TABLE', @table, N'INDEX', N'{index}';
         """);

    /// <summary>Whether the index of this name is the one <see cref="Mark" /> was called for.</summary>
    public bool IsMarked(string index)
        => Column($"SELECT e.name FROM sys.extended_properties e JOIN sys.indexes i ON i.object_id = e.major_id AND i.index_id = e.minor_id WHERE e.class = 7 AND i.name = N'{index}'").Count == 1;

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

    /// <summary>The same from the model as a consumer's next diff reads it: its compiled snapshot.</summary>
    public void MigrateFromSnapshot<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Contexts.Of<TFrom>();
        Apply<TTo>(from.Snapshot());
    }

    private void Apply<TTo>(IRelationalModel? source) where TTo : ITestModel
    {
        using var context = Contexts.Of<TTo>(ConnectionString);
        Apply(context, source);
    }

    /// <summary>The same for a context a test built itself, on this database: from <paramref name="source" />, or from nothing.</summary>
    public void Apply(Microsoft.EntityFrameworkCore.DbContext context, IRelationalModel? source)
    {
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(source, context.Relational());
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.DesignTimeModel());
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());
    }

    public void Dispose()
    {
        using var server = SqlServerInstance.Open();
        server.Execute($"IF DB_ID(N'{_name}') IS NOT NULL BEGIN ALTER DATABASE [{_name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_name}]; END");
    }
}
