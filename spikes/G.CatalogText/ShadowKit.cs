using Npgsql;

namespace SchemaKit.Spikes.G;

/// <summary>
/// An index as the catalog states it, without its name and its table: what two indexes have in
/// common when they are the same index on two tables with the same columns.
/// </summary>
/// <param name="Method">The access method.</param>
/// <param name="Unique">Whether it is unique.</param>
/// <param name="NullsNotDistinct">Whether two nulls are one key.</param>
/// <param name="Keys">Each key: its text as the server writes it, its order, its operator class and its collation, the last two by their ids.</param>
/// <param name="Included">The included columns.</param>
/// <param name="Condition">The condition as the server writes it, or null.</param>
/// <param name="Constraint">The definition of the constraint the index backs, or null.</param>
public sealed record Parts(string Method, bool Unique, bool NullsNotDistinct, string Keys, string Included, string? Condition, string? Constraint);

/// <summary>
/// What the PostgreSQL package's probe would do, in miniature: let the server write the declared
/// object on a temporary table with the real table's columns, read it as the real one is read,
/// and roll back.
/// </summary>
public static class ShadowKit
{
    /// <summary>
    /// The statement for a temporary table of the real table's name with its columns: their names,
    /// their types with their modifiers, and a collation of their own. Written out from
    /// <c>pg_attribute</c>: <c>LIKE</c> needs <c>SELECT</c> on the table and locks it.
    /// </summary>
    public static string TableOf(NpgsqlConnection connection, string schema, string table, NpgsqlTransaction? transaction = null)
        => (string)Scalar(
            connection,
            """
            SELECT format('CREATE TEMPORARY TABLE %I (%s) ON COMMIT DROP', c.relname,
                string_agg(format('%I %s%s', a.attname, format_type(a.atttypid, a.atttypmod),
                    CASE WHEN a.attcollation <> 0 AND a.attcollation <> t.typcollation THEN ' COLLATE ' || a.attcollation::regcollation ELSE '' END), ', ' ORDER BY a.attnum))
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            JOIN pg_type t ON t.oid = a.atttypid
            WHERE n.nspname = @schema AND c.relname = @table
            GROUP BY c.relname
            """,
            transaction,
            ("schema", schema), ("table", table))!;

    /// <summary>The index of that name, in the schema or, with none, among the session's temporary objects.</summary>
    public static Parts? Read(NpgsqlConnection connection, string? schema, string index, NpgsqlTransaction? transaction = null)
    {
        using var command = new NpgsqlCommand(
            """
            SELECT am.amname, i.indisunique, i.indnullsnotdistinct,
                   (SELECT string_agg(pg_get_indexdef(i.indexrelid, k, false) || ' option ' || i.indoption[k - 1] || ' class ' || i.indclass[k - 1] || ' collation ' || i.indcollation[k - 1], ' | ' ORDER BY k)
                    FROM generate_series(1, i.indnkeyatts) k),
                   coalesce((SELECT string_agg(pg_get_indexdef(i.indexrelid, k, false), ' | ' ORDER BY k) FROM generate_series(i.indnkeyatts + 1, i.indnatts) k), ''),
                   pg_get_expr(i.indpred, i.indrelid),
                   (SELECT pg_get_constraintdef(k.oid) FROM pg_constraint k WHERE k.conindid = i.indexrelid)
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indexrelid
            JOIN pg_am am ON am.oid = c.relam
            WHERE c.relname = @index
              AND c.relnamespace = CASE WHEN @schema::text IS NULL THEN pg_my_temp_schema() ELSE (SELECT oid FROM pg_namespace WHERE nspname = @schema) END
            """,
            connection,
            transaction);
        command.Parameters.AddWithValue("index", index);
        command.Parameters.AddWithValue("schema", NpgsqlTypes.NpgsqlDbType.Text, (object?)schema ?? DBNull.Value);

        using var reader = command.ExecuteReader();
        if (!reader.Read()) return null;

        return new Parts(
            reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2), reader.GetString(3), reader.GetString(4),
            reader.IsDBNull(5) ? null : reader.GetString(5),
            reader.IsDBNull(6) ? null : reader.GetString(6));
    }

    /// <summary>
    /// What the server makes of a declared object on the table: the statement is run on a
    /// temporary table of the same name and columns, the index of the given name is read, and
    /// everything is rolled back. Inside a transaction of the caller's it is a savepoint.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="schema">The real table's schema.</param>
    /// <param name="table">The real table.</param>
    /// <param name="declared">The statement, with <c>{0}</c> where the table stands.</param>
    /// <param name="index">The name the statement gives the index, or the constraint.</param>
    /// <param name="transaction">The caller's transaction, or null.</param>
    public static Parts Shadow(NpgsqlConnection connection, string schema, string table, string declared, string index, NpgsqlTransaction? transaction = null, Action<NpgsqlTransaction>? inside = null)
    {
        var own = transaction is null ? connection.BeginTransaction() : null;
        var within = transaction ?? own!;
        within.Save("schemakit_shadow");
        try
        {
            Execute(connection, TableOf(connection, schema, table, within), within);
            Execute(connection, string.Format(declared, $"pg_temp.\"{table}\""), within);
            var parts = Read(connection, schema: null, index, within) ?? throw new InvalidOperationException($"The statement made no index '{index}'.");
            inside?.Invoke(within);
            return parts;
        }
        finally
        {
            within.Rollback("schemakit_shadow");
            own?.Rollback();
            own?.Dispose();
        }
    }

    public static void Execute(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null)
    {
        using var command = new NpgsqlCommand(sql, connection, transaction);
        command.ExecuteNonQuery();
    }

    public static object? Scalar(NpgsqlConnection connection, string sql, NpgsqlTransaction? transaction = null, params (string Name, object Value)[] parameters)
    {
        using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command.ExecuteScalar() is { } result and not DBNull ? result : null;
    }
}
