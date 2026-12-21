using Npgsql;

// The judge of every path of the smoke test. SCHEMAKIT_TEST_PG is the server, as the integration
// tests take it: a connection string whose database this program never writes to, and from which
// it creates and drops the databases the script names.
//
//   version                       the server's own word for its version
//   connection <db>               the connection string of that database
//   create <db> | drop <db>       an empty database, or none
//   drop-prefix <prefix>          every database whose name starts with it (the script's clean-up)
//   apply <db> <file> <times>     a generated script, run as a DBA runs it, into a new database
//   apply-each <db> <file>        the same, one statement at a time as psql sends them: what a
//                                 script with a statement outside a transaction needs
//   check <db> shop|legacy        what the database holds, and what it refuses
var server = Environment.GetEnvironmentVariable("SCHEMAKIT_TEST_PG")
    ?? throw new InvalidOperationException("SCHEMAKIT_TEST_PG is not set.");

string Of(string database) => new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;

string Quote(string name) => "\"" + name.Replace("\"", "\"\"") + "\"";

void Admin(string sql)
{
    using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
    connection.Open();
    using var command = new NpgsqlCommand(sql, connection);
    command.ExecuteNonQuery();
}

void Drop(string database) => Admin($"DROP DATABASE IF EXISTS {Quote(database)} WITH (FORCE)");

void Create(string database)
{
    Drop(database);
    Admin($"CREATE DATABASE {Quote(database)}");
}

switch (args[0])
{
    case "version":
    {
        using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand("SHOW server_version", connection);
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
        using (var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server) { Pooling = false }.ConnectionString))
        {
            connection.Open();
            using var command = new NpgsqlCommand("SELECT datname FROM pg_database WHERE starts_with(datname, $1)", connection);
            command.Parameters.AddWithValue(args[1]);
            using var reader = command.ExecuteReader();
            while (reader.Read()) names.Add(reader.GetString(0));
        }

        foreach (var name in names) Drop(name);
        Console.WriteLine($"DROPPED: {names.Count}");
        return 0;
    }

    // The text of a script that "contains the constraint" proves nothing: a script without a
    // statement terminator passed that check in spike B and did not run. This runs it.
    case "apply":
    {
        Create(args[1]);
        var script = File.ReadAllText(args[2]);
        using var connection = new NpgsqlConnection(Of(args[1]));
        connection.Open();
        for (var i = 1; i <= int.Parse(args[3]); i++)
        {
            using var command = new NpgsqlCommand(script, connection);
            try
            {
                command.ExecuteNonQuery();
            }
            catch (PostgresException e)
            {
                Console.WriteLine($"APPLY-FAILED: run {i}: {e.SqlState}: {e.MessageText}");
                return 1;
            }
        }

        Console.WriteLine($"APPLIED: {args[3]} time(s)");
        return 0;
    }

    // A script whose statements are sent one by one, on one session: EF Core separates them by
    // an empty line. Sent as one command, the whole script is one implicit transaction, in which
    // PostgreSQL refuses CREATE INDEX CONCURRENTLY whatever the script says around it.
    case "apply-each":
    {
        Create(args[1]);
        using var connection = new NpgsqlConnection(Of(args[1]));
        connection.Open();
        var statements = System.Text.RegularExpressions.Regex.Split(File.ReadAllText(args[2]), @"\r?\n\s*\r?\n")
            .Select(statement => statement.Trim().TrimStart('\uFEFF'))
            .Where(statement => statement.Length > 0)
            .ToList();
        foreach (var statement in statements)
        {
            using var command = new NpgsqlCommand(statement, connection);
            try
            {
                command.ExecuteNonQuery();
            }
            catch (PostgresException e)
            {
                Console.WriteLine($"APPLY-FAILED: {e.SqlState}: {e.MessageText}: {statement}");
                return 1;
            }
        }

        Console.WriteLine($"APPLIED: {statements.Count} statement(s)");
        return 0;
    }

    case "check":
    {
        using var connection = new NpgsqlConnection(Of(args[1]));
        connection.Open();
        Constraints(connection);
        return args[2] switch
        {
            "shop" => Behaviour(connection, "bookings", "\"RoomId\", \"Period\", \"CancelledOn\"", cancelled: true),
            "legacy" => Behaviour(connection, "\"Booking\"", "\"RoomId\", \"During\"", cancelled: false),
            "indexes" => Duplicate(connection),
            _ => throw new InvalidOperationException($"Unknown model '{args[2]}'."),
        };
    }

    default:
        Console.Error.WriteLine($"Unknown command '{args[0]}'.");
        return 2;
}

// Every exclusion constraint of the database, as the catalog states it, and btree_gist.
static void Constraints(NpgsqlConnection connection)
{
    using (var command = new NpgsqlCommand(
        """
        SELECT n.nspname || '.' || t.relname, c.conname, pg_get_constraintdef(c.oid)
        FROM pg_constraint c
        JOIN pg_class t ON t.oid = c.conrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        WHERE c.contype = 'x'
        ORDER BY 1, 2
        """, connection))
    using (var reader = command.ExecuteReader())
    {
        var any = false;
        while (reader.Read())
        {
            any = true;
            Console.WriteLine($"CONSTRAINT {reader.GetString(0)} {reader.GetString(1)}: {reader.GetString(2)}");
        }

        if (!any) Console.WriteLine("CONSTRAINTS: none");
    }

    // Every index that is neither a primary key nor a constraint's own, as the catalog states it,
    // and INVALID behind one a concurrent build left unfinished.
    using (var command = new NpgsqlCommand(
        """
        SELECT n.nspname || '.' || t.relname, c.relname, pg_get_indexdef(i.indexrelid) || CASE WHEN i.indisvalid THEN '' ELSE ' INVALID' END
        FROM pg_index i
        JOIN pg_class c ON c.oid = i.indexrelid
        JOIN pg_class t ON t.oid = i.indrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        WHERE NOT i.indisprimary
          AND n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast')
          AND NOT EXISTS (SELECT 1 FROM pg_constraint k WHERE k.conindid = i.indexrelid)
        ORDER BY 1, 2
        """, connection))
    using (var reader = command.ExecuteReader())
        while (reader.Read())
            Console.WriteLine($"INDEX {reader.GetString(0)} {reader.GetString(1)}: {reader.GetString(2)}");

    using (var extension = new NpgsqlCommand("SELECT count(*) FROM pg_extension WHERE extname = 'btree_gist'", connection))
        Console.WriteLine((long)extension.ExecuteScalar()! == 1 ? "EXTENSION: btree_gist" : "EXTENSION: none");

    // The row guard's function, as the catalog states it: its schema, its arguments, what it
    // returns, its language and its body. And what it is for: a trigger written here for the
    // moment, in a transaction that is rolled back, refuses a delete with its own name.
    var functions = new List<string>();
    using (var command = new NpgsqlCommand(
        """
        SELECT n.nspname || '.' || p.proname || '(' || pg_get_function_identity_arguments(p.oid) || ') ' || pg_get_function_result(p.oid) || ' ' || l.lanname || ': ' || p.prosrc
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        JOIN pg_language l ON l.oid = p.prolang
        WHERE p.proname = 'codometis_row_constraint'
        ORDER BY 1
        """, connection))
    using (var reader = command.ExecuteReader())
        while (reader.Read())
            functions.Add(reader.GetString(0));

    foreach (var function in functions) Console.WriteLine($"FUNCTION {function}");
    if (functions.Count == 0)
    {
        Console.WriteLine("FUNCTIONS: none");
        return;
    }

    // Every trigger the model declares, as the catalog states it, with whether it is enabled.
    using (var command = new NpgsqlCommand(
        """
        SELECT n.nspname || '.' || t.relname, g.tgname, g.tgenabled::text, pg_get_triggerdef(g.oid)
        FROM pg_trigger g
        JOIN pg_class t ON t.oid = g.tgrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        WHERE NOT g.tgisinternal
        ORDER BY 1, 2
        """, connection))
    using (var reader = command.ExecuteReader())
        while (reader.Read())
            Console.WriteLine($"TRIGGER {reader.GetString(0)} {reader.GetString(1)} {reader.GetString(2)}: {reader.GetString(3)}");

    using var transaction = connection.BeginTransaction();
    using (var setUp = new NpgsqlCommand(
        "CREATE TABLE smoke_guarded (id integer); INSERT INTO smoke_guarded VALUES (1); "
        + "CREATE TRIGGER rc_smoke BEFORE DELETE ON smoke_guarded FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint()",
        connection, transaction))
        setUp.ExecuteNonQuery();

    using (var delete = new NpgsqlCommand("DELETE FROM smoke_guarded", connection, transaction))
    {
        try
        {
            delete.ExecuteNonQuery();
            Console.WriteLine("GUARD: accepted");
        }
        catch (PostgresException refused)
        {
            Console.WriteLine($"GUARD: {refused.SqlState} {refused.ConstraintName}");
        }
    }

    transaction.Rollback();
}

// What an index 5.x built on an expression is for: a second account whose title differs in case
// alone is refused (23505), by the unique index on lower("Title"). Everything else of the two
// rows differs, so that no other index refuses them. Rolled back.
static int Duplicate(NpgsqlConnection connection)
{
    using (var exists = new NpgsqlCommand("SELECT to_regclass('accounts') IS NOT NULL", connection))
        if (!(bool)exists.ExecuteScalar()!)
        {
            Console.WriteLine("DUPLICATE: no table");
            return 0;
        }

    static string Account(int n, string title)
    {
        var document = "{\"Level\":" + n + ",\"Theme\":\"t\",\"Active\":true,\"Address\":{\"Zip\":\"z\"}}";
        return $"""
            INSERT INTO accounts ("Email", "Nick", "Kind", "Title", "GranteeId", "Rank", "CreatedAt", "Tags", "Period", "Contact_City", "Contact_Phone", payload, prefs)
            VALUES ('e{n}', 'n{n}', 'k{n}', '{title}', {n}, {n}, now(), ARRAY[]::text[], '[2026-01-01,2026-02-01)', 'c', 'p{n}', '{document}', '{document}')
            """;
    }

    using var transaction = connection.BeginTransaction();
    try
    {
        using (var first = new NpgsqlCommand(Account(1, "Rent"), connection, transaction)) first.ExecuteNonQuery();
        using (var second = new NpgsqlCommand(Account(2, "RENT"), connection, transaction)) second.ExecuteNonQuery();
        Console.WriteLine("DUPLICATE: accepted");
    }
    catch (PostgresException refused)
    {
        Console.WriteLine($"DUPLICATE: {refused.SqlState} {refused.ConstraintName}");
    }

    transaction.Rollback();
    return 0;
}

// What the constraint is for: a second, overlapping booking of the room is refused (23P01). In the
// shop's model a cancelled one is not, which is the lambda condition at work. And what the shop's
// delete guard is for: the cancelled booking is kept (23514, with the guard's name), the other goes. Rolled back, so that
// a path checked twice is checked on the same rows.
static int Behaviour(NpgsqlConnection connection, string table, string columns, bool cancelled)
{
    using (var exists = new NpgsqlCommand($"SELECT to_regclass('{table.Replace("'", "''")}') IS NOT NULL", connection))
        if (!(bool)exists.ExecuteScalar()!)
        {
            Console.WriteLine($"TABLE: {table} missing");
            return 0;
        }

    using var transaction = connection.BeginTransaction();
    string Row(string period, string? cancelledOn)
        => cancelled ? $"(1, '{period}', {(cancelledOn is null ? "NULL" : $"'{cancelledOn}'")})" : $"(1, '{period}')";

    string Try(string row)
    {
        transaction.Save("probe");
        try
        {
            using var insert = new NpgsqlCommand($"INSERT INTO {table} ({columns}) VALUES {row}", connection, transaction);
            insert.ExecuteNonQuery();
            transaction.Release("probe");
            return "accepted";
        }
        catch (PostgresException e)
        {
            transaction.Rollback("probe");
            return e.SqlState;
        }
    }

    Console.WriteLine($"FIRST: {Try(Row("[2026-01-01,2026-01-10)", null))}");
    Console.WriteLine($"OVERLAP: {Try(Row("[2026-01-05,2026-01-15)", null))}");
    if (cancelled)
    {
        Console.WriteLine($"CANCELLED-OVERLAP: {Try(Row("[2026-01-05,2026-01-15)", "2026-01-02"))}");
        Console.WriteLine($"DELETE-CANCELLED: {Delete("IS NOT NULL")}");
        Console.WriteLine($"DELETE-OTHER: {Delete("IS NULL")}");
    }

    string Delete(string condition)
    {
        transaction.Save("probe");
        try
        {
            using var delete = new NpgsqlCommand($"DELETE FROM {table} WHERE \"CancelledOn\" {condition}", connection, transaction);
            var deleted = delete.ExecuteNonQuery();
            transaction.Release("probe");
            return $"{deleted} deleted";
        }
        catch (PostgresException refused)
        {
            transaction.Rollback("probe");
            return $"{refused.SqlState} {refused.ConstraintName}";
        }
    }

    transaction.Rollback();
    return 0;
}
