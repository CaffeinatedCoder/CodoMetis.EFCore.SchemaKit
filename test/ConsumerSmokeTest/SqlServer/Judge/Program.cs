using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

// The judge of every path of the SQL Server smoke test. SCHEMAKIT_TEST_MSSQL is the server, as the
// integration tests take it: a connection string whose database this program never writes to, and
// from which it creates and drops the databases the script names.
//
//   version                                 the server's own word for its version
//   connection <db>                         the connection string of that database
//   create <db> | drop <db>                 an empty database, or none
//   drop-prefix <prefix>                    every database whose name starts with it (the clean-up)
//   apply <db> <file> <times> [off]         a generated script, run as sqlcmd runs it, batch by batch
//                                           at each line `GO`, into a new database; `off` runs it with
//                                           QUOTED_IDENTIFIER off, as sqlcmd does without -I
//   check <db>                              what the shop's database holds, and what it refuses
//   check <db> legacy                       the same of the project that comes from 5.x (#419):
//                                           every table's indexes, and what they refuse
var server = Environment.GetEnvironmentVariable("SCHEMAKIT_TEST_MSSQL")
    ?? throw new InvalidOperationException("SCHEMAKIT_TEST_MSSQL is not set.");

string Of(string database) => new SqlConnectionStringBuilder(server) { InitialCatalog = database, Pooling = false }.ConnectionString;

string Master() => new SqlConnectionStringBuilder(server) { InitialCatalog = "master", Pooling = false }.ConnectionString;

string Quote(string name) => "[" + name.Replace("]", "]]") + "]";

string Literal(string text) => "N'" + text.Replace("'", "''") + "'";

void Admin(string sql)
{
    using var connection = new SqlConnection(Master());
    connection.Open();
    using var command = new SqlCommand(sql, connection);
    command.ExecuteNonQuery();
}

void Drop(string database)
    => Admin($"IF DB_ID({Literal(database)}) IS NOT NULL BEGIN ALTER DATABASE {Quote(database)} SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE {Quote(database)}; END");

void Create(string database)
{
    Drop(database);
    Admin($"CREATE DATABASE {Quote(database)}");
}

switch (args[0])
{
    case "version":
    {
        using var connection = new SqlConnection(Master());
        connection.Open();
        using var command = new SqlCommand("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(32)) + N' ' + CAST(SERVERPROPERTY('Edition') AS nvarchar(64))", connection);
        Console.WriteLine(command.ExecuteScalar());
        return 0;
    }

    case "connection":
        Console.WriteLine(Of(args[1]));
        return 0;

    case "create":
        Create(args[1]);
        return 0;

    case "drop":
        Drop(args[1]);
        return 0;

    case "drop-prefix":
    {
        List<string> names = [];
        using (var connection = new SqlConnection(Master()))
        {
            connection.Open();
            using var command = new SqlCommand("SELECT name FROM sys.databases WHERE name LIKE @prefix + N'%'", connection);
            command.Parameters.AddWithValue("@prefix", args[1].Replace("[", "[[]").Replace("_", "[_]").Replace("%", "[%]"));
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
        }

        foreach (var name in names) Drop(name);
        Console.WriteLine($"DROPPED: {names.Count}");
        return 0;
    }

    // The text of a script that "contains the index" proves nothing. This runs it, a batch at a
    // time, as sqlcmd sends it: EF Core writes `GO` between the batches. SqlClient's session has
    // QUOTED_IDENTIFIER on; sqlcmd's has it off unless it is started with -I, which `off` stands for.
    case "apply":
    {
        Create(args[1]);
        var batches = Regex.Split(File.ReadAllText(args[2]), @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
            .Select(batch => batch.Trim().TrimStart('﻿'))
            .Where(batch => batch.Length > 0)
            .ToList();
        using var connection = new SqlConnection(Of(args[1]));
        connection.Open();
        if (args.Length > 4 && args[4] == "off")
        {
            using var off = new SqlCommand("SET QUOTED_IDENTIFIER OFF", connection);
            off.ExecuteNonQuery();
        }

        for (var i = 1; i <= int.Parse(args[3]); i++)
        {
            foreach (var batch in batches)
            {
                using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
                try
                {
                    command.ExecuteNonQuery();
                }
                catch (SqlException e)
                {
                    Console.WriteLine($"APPLY-FAILED: run {i}: Msg {e.Number}: {e.Message}");
                    return 1;
                }
            }
        }

        Console.WriteLine($"APPLIED: {args[3]} time(s), {batches.Count} batches");
        return 0;
    }

    case "check":
    {
        var legacy = args.Length > 2 && args[2] == "legacy";
        using var connection = new SqlConnection(Of(args[1]));
        connection.Open();
        Indexes(connection, legacy);
        return legacy ? LegacyBehaviour(connection) : Behaviour(connection);
    }

    default:
        Console.Error.WriteLine($"Unknown command '{args[0]}'.");
        return 2;
}

// Every index of the shop's two tables as the catalog states it: which of the two it is, whether it
// is unique, its keys with their order, the columns it carries, its fill factor, its compression
// and its filter as the server writes it. A key's index is a line of its own, by kind alone. For
// the project that comes from 5.x, every table's but the migrations history's.
static void Indexes(SqlConnection connection, bool legacy)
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

    List<string> lines = [];
    using (var command = new SqlCommand(
               """
               SELECT s.name + N'.' + t.name, i.name, i.type_desc, i.is_unique, i.is_primary_key, i.fill_factor, p.data_compression_desc, i.object_id, i.index_id, i.filter_definition
               FROM sys.indexes i
               JOIN sys.tables t ON t.object_id = i.object_id
               JOIN sys.schemas s ON s.schema_id = t.schema_id
               JOIN sys.partitions p ON p.object_id = i.object_id AND p.index_id = i.index_id AND p.partition_number = 1
               WHERE i.type > 0 AND (@legacy = 1 AND t.name <> N'__EFMigrationsHistory' OR t.name IN (N'bookings', N'rooms'))
               """, connection) { Parameters = { new SqlParameter("@legacy", legacy) } })
    using (var reader = command.ExecuteReader())
    {
        while (reader.Read())
        {
            if (reader.GetBoolean(4))
            {
                lines.Add($"KEY {reader.GetString(0)} {reader.GetString(1)}: {reader.GetString(2)}");
                continue;
            }

            var (keys, included) = columns[(reader.GetInt32(7), reader.GetInt32(8))];
            lines.Add(
                $"INDEX {reader.GetString(0)} {reader.GetString(1)}: {reader.GetString(2)}{(reader.GetBoolean(3) ? " UNIQUE" : "")} ({string.Join(", ", keys)})"
                + (included.Count > 0 ? $" INCLUDE ({string.Join(", ", included)})" : "")
                + (reader.GetByte(5) is var fillFactor and > 0 ? $" FILLFACTOR {fillFactor}" : "")
                + (reader.GetString(6) is var compression and not "NONE" ? $" COMPRESSION {compression}" : "")
                + (reader.IsDBNull(9) ? "" : $" WHERE {reader.GetString(9)}"));
        }
    }

    lines.Sort(StringComparer.Ordinal);
    foreach (var line in lines) Console.WriteLine(line);
    if (!lines.Any(line => line.StartsWith("INDEX ", StringComparison.Ordinal))) Console.WriteLine("INDEXES: none");
}

// What the indexes are for: a room's number is taken once, and a room is booked once for a start
// among the bookings not cancelled, while a cancelled one is not refused, which is the lambda's
// condition at work. Rolled back, so that a path checked twice is checked on the same rows.
static int Behaviour(SqlConnection connection)
{
    using (var exists = new SqlCommand("SELECT OBJECT_ID(N'dbo.bookings')", connection))
        if (exists.ExecuteScalar() is DBNull)
        {
            Console.WriteLine("TABLE: bookings missing");
            return 0;
        }

    using var transaction = connection.BeginTransaction();

    string Try(string sql)
    {
        transaction.Save("probe");
        try
        {
            using var insert = new SqlCommand(sql, connection, transaction);
            insert.ExecuteNonQuery();
            return "accepted";
        }
        catch (SqlException e)
        {
            transaction.Rollback("probe");
            var index = Regex.Match(e.Message, @"unique index '([^']+)'");
            return $"Msg {e.Number}" + (index.Success ? " " + index.Groups[1].Value : "");
        }
    }

    const string room = "INSERT INTO dbo.rooms (Number, Floor) VALUES (N'101', 1)";
    const string booking = "INSERT INTO dbo.bookings (RoomId, Start, CancelledOn, Guest) VALUES (1, '2026-01-01T10:00:00', {0}, N'g')";

    Console.WriteLine($"ROOM: {Try(room)}");
    Console.WriteLine($"ROOM-AGAIN: {Try(room)}");
    Console.WriteLine($"FIRST: {Try(string.Format(booking, "NULL"))}");
    Console.WriteLine($"DOUBLE: {Try(string.Format(booking, "NULL"))}");
    Console.WriteLine($"CANCELLED-DOUBLE: {Try(string.Format(booking, "'2025-12-20T00:00:00'"))}");
    transaction.Rollback();
    return 0;
}

// What the indexes of the project that comes from 5.x are for, a row each for three of them: a
// member's handle is taken once among the members who stayed, which is the convention's condition
// 5.x added; and a nick is taken once, while two accounts without one are not refused, which is
// the filter IS NOT NULL 5.x gave a unique index over a column that can be null. Rolled back.
static int LegacyBehaviour(SqlConnection connection)
{
    using (var exists = new SqlCommand("SELECT OBJECT_ID(N'dbo.members')", connection))
        if (exists.ExecuteScalar() is DBNull)
        {
            Console.WriteLine("TABLE: members missing");
            return 0;
        }

    using var transaction = connection.BeginTransaction();

    string Try(string sql)
    {
        transaction.Save("probe");
        try
        {
            using var insert = new SqlCommand(sql, connection, transaction);
            insert.ExecuteNonQuery();
            return "accepted";
        }
        catch (SqlException e)
        {
            transaction.Rollback("probe");
            var index = Regex.Match(e.Message, @"unique index '([^']+)'");
            return $"Msg {e.Number}" + (index.Success ? " " + index.Groups[1].Value : "");
        }
    }

    const string member = "INSERT INTO dbo.members (Handle, TeamId, LeftOn) VALUES (N'h', 0, {0})";
    const string account =
        "INSERT INTO dbo.accounts (Email, Nick, Kind, Title, GranteeId, Rank, CreatedAt, Contact_City, Contact_Phone) "
        + "VALUES (N'a{0}', {1}, N'k', N't', {0}, 0, '2026-01-01T00:00:00', N'c', N'p{0}')";

    Console.WriteLine($"MEMBER: {Try(string.Format(member, "NULL"))}");
    Console.WriteLine($"MEMBER-AGAIN: {Try(string.Format(member, "NULL"))}");
    Console.WriteLine($"MEMBER-LEFT-AGAIN: {Try(string.Format(member, "'2026-01-01'"))}");
    Console.WriteLine($"NO-NICK: {Try(string.Format(account, 1, "NULL"))}");
    Console.WriteLine($"NO-NICK-AGAIN: {Try(string.Format(account, 2, "NULL"))}");
    Console.WriteLine($"NICK: {Try(string.Format(account, 3, "N'n'"))}");
    Console.WriteLine($"NICK-AGAIN: {Try(string.Format(account, 4, "N'n'"))}");
    transaction.Rollback();
    return 0;
}
