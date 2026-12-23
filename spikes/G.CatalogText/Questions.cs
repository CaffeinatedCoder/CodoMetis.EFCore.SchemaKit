using System.Diagnostics;
using Npgsql;

namespace SchemaKit.Spikes.G;

/// <summary>
/// One test per question of #255. The real object is created in the schema <c>app</c> by one
/// statement, the declared one is written by another, and <see cref="ShadowKit" /> lets the server
/// say what the declared one is.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class Questions
{
    public static IEnumerable<object[]> Versions => [["16"], ["18"]];

    /// <summary>A statement on a table, with <c>{0}</c> where the table stands.</summary>
    private static string On(string table, string statement) => string.Format(statement, table);

    private static (Parts Real, Parts Shadow) Both(Server server, string table, string real, string declared, string name = "o")
    {
        using var connection = server.Open();
        ShadowKit.Execute(connection, On($"app.{table}", real));
        try
        {
            return (ShadowKit.Read(connection, "app", name)!, ShadowKit.Shadow(connection, "app", table, declared, name));
        }
        finally
        {
            ShadowKit.Execute(connection, real.Contains("ADD CONSTRAINT") ? $"ALTER TABLE app.{table} DROP CONSTRAINT {name}" : $"DROP INDEX app.{name}");
        }
    }

    // ── Q1: the same object, written in two ways, is one text ──

    /// <summary>What the database was given, and what a declaration writes for the same object.</summary>
    public static IEnumerable<object[]> TheSame =>
        from version in new[] { "16", "18" }
        from row in new (string Case, string Table, string Real, string Declared)[]
        {
            ("the statement itself", "things", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'"),
            ("parentheses and a cast the server adds", "things", "CREATE INDEX o ON {0} (n) WHERE (((mood = 'ok'::app.mood)))", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'"),
            ("!= and <>", "things", "CREATE INDEX o ON {0} (n) WHERE n <> 1", "CREATE INDEX o ON {0} (n) WHERE n != 1"),
            ("IN and = ANY", "things", "CREATE INDEX o ON {0} (n) WHERE n IN (1, 2)", "CREATE INDEX o ON {0} (n) WHERE n = ANY (ARRAY[1, 2])"),
            ("BETWEEN and two comparisons", "things", "CREATE INDEX o ON {0} (n) WHERE n BETWEEN 1 AND 2", "CREATE INDEX o ON {0} (n) WHERE n >= 1 AND n <= 2"),
            ("a varchar compared with text", "things", """CREATE INDEX o ON {0} (n) WHERE "Tag" <> 'blocked' AND d IS NULL""", """CREATE INDEX o ON {0} (n) WHERE ("Tag" <> 'blocked') AND (d IS NULL)"""),
            ("CAST and ::", "things", "CREATE INDEX o ON {0} ((CAST(doc ->> 'k' AS numeric(10,2))))", "CREATE INDEX o ON {0} (((doc ->> 'k')::numeric(10,2)))"),
            ("a member of a JSON document by a path", "things", "CREATE INDEX o ON {0} ((doc #>> '{{a,b}}'))", "CREATE INDEX o ON {0} ((doc #>> '{{a,b}}'::text[]))"),
            ("an expression in parentheses of its own, as 5.x wrote it", "things", "CREATE INDEX o ON {0} ((lower(c)))", "CREATE INDEX o ON {0} (lower(c))"),
            ("the operator class that is the default, stated and not", "things", "CREATE INDEX o ON {0} (c text_ops)", "CREATE INDEX o ON {0} (c)"),
            ("the order PostgreSQL has anyway", "things", "CREATE INDEX o ON {0} (n DESC NULLS FIRST)", "CREATE INDEX o ON {0} (n DESC)"),
            ("a collation, an operator class, an order, an included column", "things", """CREATE INDEX o ON {0} (code text_pattern_ops, c COLLATE "POSIX" DESC NULLS LAST) INCLUDE (n)""", """CREATE INDEX o ON {0} (code text_pattern_ops, c COLLATE "POSIX" DESC NULLS LAST) INCLUDE (n)"""),
            ("the types of two extensions", "things", "CREATE INDEX o ON {0} (name, path) WHERE name <> 'x'", "CREATE INDEX o ON {0} (name, path) WHERE name <> 'x'"),
            ("a generated column, by itself and in an expression", "things", "CREATE INDEX o ON {0} (lo, (lo || c)) WHERE lo IS NOT NULL", "CREATE INDEX o ON {0} (lo, (lo || c)) WHERE lo IS NOT NULL"),
            ("a function of a schema", "things", "CREATE INDEX o ON {0} (app.norm(c))", "CREATE INDEX o ON {0} (app.norm(c))"),
            ("GIN over an array and a document", "things", "CREATE INDEX o ON {0} USING gin (tags, doc jsonb_path_ops)", "CREATE INDEX o ON {0} USING gin (tags, doc jsonb_path_ops)"),
            ("unique with nulls not distinct", "things", "CREATE UNIQUE INDEX o ON {0} (n) NULLS NOT DISTINCT", "CREATE UNIQUE INDEX o ON {0} (n) NULLS NOT DISTINCT"),
            ("SQL that names its table without a schema", "things", "CREATE INDEX o ON {0} (n) WHERE things.n > 0", "CREATE INDEX o ON {0} (n) WHERE things.n > 0"),
            ("the row as a whole", "things", "CREATE INDEX o ON {0} (n) WHERE (things.*) IS NOT NULL", "CREATE INDEX o ON {0} (n) WHERE (things.*) IS NOT NULL"),
            ("an index of a partitioned table", "events", "CREATE INDEX o ON {0} (lower(kind)) WHERE kind IS NOT NULL", "CREATE INDEX o ON {0} (lower(kind)) WHERE kind IS NOT NULL"),
            ("an exclusion constraint", "things",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH =, period WITH &&) WHERE (d IS NULL) DEFERRABLE INITIALLY DEFERRED",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH =, period WITH &&) WHERE (d IS NULL) DEFERRABLE INITIALLY DEFERRED"),
            ("an exclusion constraint over an expression", "things",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist ((lower(c)) WITH =, period WITH &&)",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (lower(c) WITH =, period WITH &&)"),
        }
        select new object[] { version, row.Case, row.Table, row.Real, row.Declared };

    [TestMethod]
    [DynamicData(nameof(TheSame))]
    public void Q1_the_same_object_written_in_two_ways_is_one_text(string version, string @case, string table, string real, string declared)
    {
        using var server = Server.Of(version);

        var (was, shadow) = Both(server, table, real, declared);

        Assert.AreEqual(was, shadow, @case);
    }

    // ── Q2: an object that was altered by hand is another text ──

    /// <summary>What the database holds, what the model declares, and the part that differs.</summary>
    public static IEnumerable<object[]> Altered =>
        from version in new[] { "16", "18" }
        from row in new (string Case, string Real, string Declared, string Part)[]
        {
            ("another value in the condition", "CREATE INDEX o ON {0} (n) WHERE mood = 'bad'", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "Condition"),
            ("a condition added to", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok' AND d IS NULL", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "Condition"),
            ("a condition taken away", "CREATE INDEX o ON {0} (n)", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "Condition"),
            ("IS NULL for IS NOT NULL", "CREATE INDEX o ON {0} (n) WHERE d IS NOT NULL", "CREATE INDEX o ON {0} (n) WHERE d IS NULL", "Condition"),
            ("another function over the key", "CREATE INDEX o ON {0} (upper(c))", "CREATE INDEX o ON {0} (lower(c))", "Keys"),
            ("another member of the document", "CREATE INDEX o ON {0} ((doc ->> 'j'))", "CREATE INDEX o ON {0} ((doc ->> 'k'))", "Keys"),
            ("another cast of the member", "CREATE INDEX o ON {0} (((doc ->> 'k')::integer))", "CREATE INDEX o ON {0} (((doc ->> 'k')::numeric(10,2)))", "Keys"),
            ("another operator class", "CREATE INDEX o ON {0} (c text_pattern_ops)", "CREATE INDEX o ON {0} (c)", "Keys"),
            ("another collation", """CREATE INDEX o ON {0} (c COLLATE "POSIX")""", "CREATE INDEX o ON {0} (c)", "Keys"),
            ("another order", "CREATE INDEX o ON {0} (n DESC)", "CREATE INDEX o ON {0} (n)", "Keys"),
            ("the nulls of a unique index", "CREATE UNIQUE INDEX o ON {0} (n) NULLS NOT DISTINCT", "CREATE UNIQUE INDEX o ON {0} (n)", "NullsNotDistinct"),
            ("an operator of a constraint",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH <>, period WITH &&)",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH =, period WITH &&)", "Constraint"),
            ("the condition of a constraint",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH =, period WITH &&) WHERE (d IS NOT NULL)",
                "ALTER TABLE {0} ADD CONSTRAINT o EXCLUDE USING gist (n WITH =, period WITH &&) WHERE (d IS NULL)", "Condition"),
            // The same rows, another text: the server keeps a condition as it was written, and so a
            // declaration that says it otherwise is another object to it, and to EnsureCreated().
            ("NOT (a = b) for a <> b", "CREATE INDEX o ON {0} (n) WHERE NOT (n = 1)", "CREATE INDEX o ON {0} (n) WHERE n <> 1", "Condition"),
            ("the two sides of AND the other way round", "CREATE INDEX o ON {0} (n) WHERE d IS NULL AND n > 0", "CREATE INDEX o ON {0} (n) WHERE n > 0 AND d IS NULL", "Condition"),
        }
        select new object[] { version, row.Case, row.Real, row.Declared, row.Part };

    [TestMethod]
    [DynamicData(nameof(Altered))]
    public void Q2_an_object_altered_by_hand_is_another_text(string version, string @case, string real, string declared, string part)
    {
        using var server = Server.Of(version);

        var (was, shadow) = Both(server, "things", real, declared);

        Assert.AreNotEqual(was, shadow, @case);
        Assert.AreNotEqual(typeof(Parts).GetProperty(part)!.GetValue(was), typeof(Parts).GetProperty(part)!.GetValue(shadow), $"{@case}: {part}");
    }

    // ── Q3: the alternative, text against text ──

    /// <summary>
    /// The control for Q1: what a declaration holds is not what the catalog says of the same
    /// object, so text compared with text reports objects that are the same. Parentheses and
    /// spaces taken off both do not help where the server adds a cast or writes another form.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q3_a_declarations_text_is_not_the_catalogs_text_for_the_same_object(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();

        (string Declared, string Catalog)[] conditions =
        [
            ("d IS NULL", "(d IS NULL)"),
            ("""("Tag" <> 'blocked') AND (d IS NULL)""", """((("Tag")::text <> 'blocked'::text) AND (d IS NULL))"""),
            ("mood = 'ok'", "(mood = 'ok'::app.mood)"),
            ("n IN (1, 2)", "(n = ANY (ARRAY[1, 2]))"),
            ("amount BETWEEN 1 AND 2.5", "((amount >= (1)::numeric) AND (amount <= 2.5))"),
        ];

        var loose = 0;
        foreach (var (declared, catalog) in conditions)
        {
            ShadowKit.Execute(connection, $"CREATE INDEX o ON app.things (n) WHERE {declared}");
            Assert.AreEqual(catalog, ShadowKit.Read(connection, "app", "o")!.Condition);
            ShadowKit.Execute(connection, "DROP INDEX app.o");

            if (Loose(declared) == Loose(catalog)) loose++;
        }

        Assert.AreEqual(1, loose, "Only the first is the same text once parentheses and spaces are taken off.");

        static string Loose(string sql) => sql.Replace("(", "").Replace(")", "").Replace(" ", "");
    }

    // ── Q4: what it needs ──

    /// <summary>
    /// A role with no right on the table reads the catalog and gets a shadow whose columns are
    /// written out; <c>LIKE</c> is refused it. Without <c>TEMP</c> on the database there is no
    /// shadow, and with the catalog taken from it nothing is read at all. Each refusal is 42501.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q4_the_privileges_a_role_needs(string version)
    {
        using var server = Server.Of(version);
        using (var admin = server.Open())
        {
            ShadowKit.Execute(admin, "DROP ROLE IF EXISTS sk_spike_g");
            ShadowKit.Execute(admin, "CREATE ROLE sk_spike_g");
            // To name a type of the schema, as the shadow's columns do. No right on the table.
            ShadowKit.Execute(admin, "GRANT USAGE ON SCHEMA app TO sk_spike_g");
            ShadowKit.Execute(admin, "CREATE INDEX o ON app.things (n) WHERE mood = 'ok'");
        }

        try
        {
            using (var connection = server.Open("sk_spike_g"))
            {
                Assert.AreEqual("(mood = 'ok'::app.mood)", ShadowKit.Read(connection, "app", "o")!.Condition);
                Assert.AreEqual(ShadowKit.Read(connection, "app", "o"), ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "o"));
                Assert.AreEqual("42501", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Execute(connection, "CREATE TEMPORARY TABLE things (LIKE app.things)")).SqlState);
            }

            using (var admin = server.Open())
                ShadowKit.Execute(admin, "REVOKE TEMPORARY ON DATABASE spike_g FROM PUBLIC");
            using (var connection = server.Open("sk_spike_g"))
                Assert.AreEqual("42501", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n)", "o")).SqlState);

            using (var admin = server.Open())
                ShadowKit.Execute(admin, "REVOKE SELECT ON pg_catalog.pg_index FROM PUBLIC");
            using (var connection = server.Open("sk_spike_g"))
                Assert.AreEqual("42501", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Read(connection, "app", "o")).SqlState);
        }
        finally
        {
            using var admin = server.Open();
            ShadowKit.Execute(admin, "GRANT SELECT ON pg_catalog.pg_index TO PUBLIC");
            ShadowKit.Execute(admin, "DROP OWNED BY sk_spike_g");
            ShadowKit.Execute(admin, "DROP ROLE sk_spike_g");
        }
    }

    /// <summary>
    /// A transaction that is read only, which is what every transaction on a standby is, reads
    /// the catalog and refuses the shadow (25006). The standby itself was measured by hand.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q4_a_read_only_transaction_has_no_shadow(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();
        ShadowKit.Execute(connection, "CREATE INDEX o ON app.things (n) WHERE mood = 'ok'");
        ShadowKit.Execute(connection, "SET default_transaction_read_only = on");

        Assert.AreEqual("(mood = 'ok'::app.mood)", ShadowKit.Read(connection, "app", "o")!.Condition);
        Assert.AreEqual("25006", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n)", "o")).SqlState);
    }

    // ── Q5: what it takes ──

    /// <summary>
    /// A shadow whose columns are written out locks nothing of the real table, and <c>LIKE</c>
    /// locks it for reading. Behind a migration that holds the table exclusively the catalog's
    /// tables are read and the shadow is made, while the functions that write the real object's
    /// text wait: that wait is the reading's, with a shadow or without.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q5_the_locks(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();
        ShadowKit.Execute(connection, "CREATE INDEX o ON app.things (n) WHERE mood = 'ok'");
        ShadowKit.Execute(connection, "ALTER TABLE app.things ADD CONSTRAINT x EXCLUDE USING gist (n WITH =)");

        const string locks = "SELECT count(*) FROM pg_locks WHERE pid = pg_backend_pid() AND relation = 'app.things'::regclass";
        using (var transaction = connection.BeginTransaction())
        {
            ShadowKit.Execute(connection, ShadowKit.TableOf(connection, "app", "things", transaction), transaction);
            ShadowKit.Execute(connection, """CREATE INDEX o ON pg_temp.things (n) WHERE mood = 'ok'""", transaction);
            Assert.AreEqual(0L, ShadowKit.Scalar(connection, locks, transaction), "columns written out");
            transaction.Rollback();
        }

        using (var transaction = connection.BeginTransaction())
        {
            ShadowKit.Execute(connection, "CREATE TEMPORARY TABLE things (LIKE app.things)", transaction);
            Assert.AreEqual(1L, ShadowKit.Scalar(connection, locks, transaction), "LIKE");
            Assert.AreEqual("AccessShareLock", ShadowKit.Scalar(connection, "SELECT mode FROM pg_locks WHERE pid = pg_backend_pid() AND relation = 'app.things'::regclass", transaction));
            transaction.Rollback();
        }

        using var migration = server.Open();
        using var held = migration.BeginTransaction();
        ShadowKit.Execute(migration, "LOCK TABLE app.things IN ACCESS EXCLUSIVE MODE", held);
        ShadowKit.Execute(connection, "SET lock_timeout = 300");

        Assert.AreEqual(3L, ShadowKit.Scalar(connection, "SELECT count(*) FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid WHERE t.relname = 'things'"), "the catalog's tables");
        using (var transaction = connection.BeginTransaction())
        {
            ShadowKit.Execute(connection, ShadowKit.TableOf(connection, "app", "things", transaction), transaction);
            ShadowKit.Execute(connection, """CREATE INDEX o ON pg_temp.things (n) WHERE mood = 'ok'""", transaction);
            Assert.AreEqual("(mood = 'ok'::app.mood)", ShadowKit.Read(connection, schema: null, "o", transaction)!.Condition, "the shadow");
            transaction.Rollback();
        }

        const string index = "(SELECT c.oid FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'app' AND c.relname = 'o')";
        Assert.AreEqual("55P03", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Scalar(connection, $"SELECT pg_get_indexdef({index})")).SqlState, "pg_get_indexdef");
        Assert.AreEqual("55P03", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Scalar(connection, $"SELECT pg_get_indexdef({index}, 1, false)")).SqlState, "pg_get_indexdef of a key");
        Assert.AreEqual("55P03", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Scalar(connection, $"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = {index}")).SqlState, "pg_get_expr");
        Assert.AreEqual("55P03", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Scalar(connection, "SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'x'")).SqlState, "pg_get_constraintdef");
        Assert.AreEqual("55P03", Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Execute(connection, "CREATE TEMPORARY TABLE things (LIKE app.things)")).SqlState, "LIKE");
    }

    /// <summary>
    /// What a shadow leaves when it is rolled back: no relation, two transaction ids, and dead
    /// rows in the catalog's own tables, which autovacuum takes away. The numbers are written
    /// to the test's output; the README has those of the day it was measured.
    /// </summary>
    /// <remarks>
    /// The ids are counted in the shadow's own session, just before its rollback: whether the
    /// transaction has an id, and how many subtransactions with an id the session holds
    /// (<c>pg_stat_get_backend_subxact</c>, PostgreSQL 16 on). <c>txid_current()</c> is the
    /// server's counter, which every other session that writes moves too: counted that way the
    /// question failed in CI whenever another test wrote beside it (#324). A second session
    /// takes ids in a loop during the runs, so the two counts are told apart in every run: the
    /// server's is more than the shadow's, and the shadow's is still two.
    /// <para>
    /// The dead rows are counted as they are written, and not as they lie there: the server's
    /// estimate of them (<c>pg_stat_get_dead_tuples</c>) goes back when a vacuum takes them, and
    /// an autovacuum between the two counts failed the question (#581). What was inserted and
    /// updated is a total no vacuum changes, and it has what was rolled back. With as many rows to
    /// be read as before, each row written is dead or has left a dead one. The question vacuums the
    /// tables itself before it counts, so that every run has what failed it.
    /// </para>
    /// </remarks>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q5_what_a_rollback_leaves_and_what_it_costs(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();

        const string declared = """CREATE UNIQUE INDEX o ON {0} (lower("Tag"), n DESC) WHERE d IS NULL AND "Tag" <> 'blocked'""";
        ShadowKit.Shadow(connection, "app", "things", declared, "o");

        const string written =
            """
            SELECT coalesce(sum(pg_stat_get_tuples_inserted(oid) + pg_stat_get_tuples_updated(oid)), 0)::bigint FROM pg_class
            WHERE relnamespace = 'pg_catalog'::regnamespace AND relname IN ('pg_class', 'pg_attribute', 'pg_index', 'pg_type', 'pg_depend')
            """;
        const string live =
            """
            SELECT (SELECT count(*) FROM pg_class) + (SELECT count(*) FROM pg_attribute) + (SELECT count(*) FROM pg_index)
                 + (SELECT count(*) FROM pg_type) + (SELECT count(*) FROM pg_depend)
            """;
        const string ids =
            """
            SELECT (pg_current_xact_id_if_assigned() IS NOT NULL)::int + s.subxact_count
            FROM pg_stat_get_backend_idset() AS b(id), pg_stat_get_backend_subxact(b.id) AS s
            WHERE pg_stat_get_backend_pid(b.id) = pg_backend_pid()
            """;
        var xid = (long)ShadowKit.Scalar(connection, "SELECT txid_current()")!;
        ShadowKit.Execute(connection, "SELECT pg_stat_force_next_flush()");
        Thread.Sleep(700);
        var before = (long)ShadowKit.Scalar(connection, written)!;
        var rows = (long)ShadowKit.Scalar(connection, live)!;

        using var stop = new CancellationTokenSource();
        var others = 0;
        var writer = Task.Run(() =>
        {
            using var other = server.Open();
            while (!stop.IsCancellationRequested)
            {
                ShadowKit.Scalar(other, "SELECT txid_current()");
                Interlocked.Increment(ref others);
            }
        });
        while (Volatile.Read(ref others) == 0 && !writer.IsCompleted) Thread.Sleep(5);

        var watch = Stopwatch.StartNew();
        const int runs = 20;
        var taken = new List<long>();
        for (var run = 0; run < runs; run++)
            ShadowKit.Shadow(connection, "app", "things", declared, "o", inside: within =>
            {
                ShadowKit.Execute(connection, "SELECT pg_stat_clear_snapshot()", within);
                taken.Add(Convert.ToInt64(ShadowKit.Scalar(connection, ids, within)));
            });
        watch.Stop();

        stop.Cancel();
        writer.Wait();
        ShadowKit.Execute(connection, "SELECT pg_stat_force_next_flush()");
        Thread.Sleep(700);
        ShadowKit.Execute(connection, "VACUUM pg_class, pg_attribute, pg_index, pg_type, pg_depend");
        var after = (long)ShadowKit.Scalar(connection, written)!;
        var used = (long)ShadowKit.Scalar(connection, "SELECT txid_current()")! - xid - 1;

        Assert.AreEqual(0L, ShadowKit.Scalar(connection, "SELECT count(*) FROM pg_class WHERE relnamespace = pg_my_temp_schema()"), "relations left");
        CollectionAssert.AreEqual(Enumerable.Repeat(2L, runs).ToList(), taken, "two transaction ids for each shadow: the transaction's and the savepoint's");
        Assert.IsTrue(used > 2 * runs, $"The server's counter has the other session's ids too: {used} for {runs} shadows.");
        Assert.AreEqual(rows, ShadowKit.Scalar(connection, live), "rows left to be read in the catalog");
        Assert.IsTrue(after - before >= runs, $"A rolled-back shadow leaves dead rows in the catalog: {after - before} were written for {runs} shadows.");
        Console.WriteLine(FormattableString.Invariant($"PostgreSQL {version}: {watch.Elapsed.TotalMilliseconds / runs:F1} ms and {(after - before) / (double)runs:F0} dead catalog rows for one table of 14 columns with one index."));
    }

    // ── Q6: what it does not reproduce ──

    /// <summary>
    /// SQL written by hand that names its table with the schema finds no such table in the
    /// shadow (42P01). The savepoint is rolled back, and the transaction goes on: the next
    /// object is compared as if nothing had happened.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q6_SQL_that_names_its_table_with_the_schema_has_no_shadow(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();
        ShadowKit.Execute(connection, "CREATE INDEX o ON app.things (n) WHERE app.things.n > 0");
        using var transaction = connection.BeginTransaction();

        var refused = Assert.ThrowsExactly<PostgresException>(() => ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n) WHERE app.things.n > 0", "o", transaction));
        Assert.AreEqual("42P01", refused.SqlState);

        Assert.AreEqual(ShadowKit.Read(connection, "app", "o", transaction), ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n) WHERE things.n > 0", "o", transaction));
    }

    // ── Q7: where it runs ──

    /// <summary>Inside a transaction of the caller's the shadow is a savepoint: the caller's work is as it was, and nothing of the shadow is left.</summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q7_inside_a_transaction_of_the_callers_it_is_a_savepoint(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();
        ShadowKit.Execute(connection, "CREATE INDEX o ON app.things (n) WHERE mood = 'ok'");
        using var transaction = connection.BeginTransaction();
        ShadowKit.Execute(connection, "INSERT INTO app.things (id) VALUES (1)", transaction);

        var shadow = ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (n) WHERE mood = 'ok'", "o", transaction);

        Assert.AreEqual(ShadowKit.Read(connection, "app", "o", transaction), shadow);
        Assert.AreEqual(1L, ShadowKit.Scalar(connection, "SELECT count(*) FROM app.things", transaction));
        Assert.AreEqual(0L, ShadowKit.Scalar(connection, "SELECT count(*) FROM pg_class WHERE relnamespace = pg_my_temp_schema()", transaction));
        // The real table again, not the shadow of its name.
        Assert.AreEqual("app.things", ShadowKit.Scalar(connection, "SELECT 'app.things'::regclass::text", transaction));
    }

    /// <summary>
    /// The server writes a function with its schema or without, by the session's search path.
    /// Both objects are read in one session, so the two texts move together.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Versions))]
    public void Q7_the_search_path_moves_both_texts(string version)
    {
        using var server = Server.Of(version);
        using var connection = server.Open();
        ShadowKit.Execute(connection, "CREATE INDEX o ON app.things (app.norm(c))");

        var qualified = ShadowKit.Read(connection, "app", "o")!;
        Assert.AreEqual(qualified, ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (app.norm(c))", "o"));

        ShadowKit.Execute(connection, "SET search_path = app, public");
        var bare = ShadowKit.Read(connection, "app", "o")!;
        Assert.AreNotEqual(qualified.Keys, bare.Keys);
        StringAssert.StartsWith(bare.Keys, "norm(c)");
        Assert.AreEqual(bare, ShadowKit.Shadow(connection, "app", "things", "CREATE INDEX o ON {0} (app.norm(c))", "o"));
    }
}
