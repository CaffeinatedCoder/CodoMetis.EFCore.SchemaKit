using System.Collections.Concurrent;
using System.Diagnostics;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// PostgreSQL's word for every cell of <see cref="ValueGrid" /> (#691). Each object is created by the statement
/// the migration has, over rows with every value the column takes and one without, and the rows its
/// condition is true of, or its key tells apart, are the ones the compiled lambda says. A key over a concatenation
/// holds what EF Core's query has and serves it.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ValueGridLiveTests
{
    private const int Workers = 5;

    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// <c>ValueGrid.{major}.txt</c> has every cell that is not right, and no other: one that goes wrong is a new line, and
    /// one that a fix makes right is a line that has to go, and its entry of <c>ValueGridTests</c> with the last.
    /// With <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    [TestCategory("Nightly")]
    public void The_file_has_every_cell_that_is_not_right()
    {
        int major;
        using (var database = new LiveDatabase())
        using (var connection = database.Open()) major = connection.PostgreSqlVersion.Major;
        if (!TakenGrid.Majors.Contains(major)) Assert.Inconclusive($"No file holds the word of PostgreSQL {major}.");

        var clock = Stopwatch.StartNew();
        ConcurrentDictionary<string, List<string>> lines = [];
        ConcurrentQueue<ValueGrid.Column> columns = new(PgValueGrid.Columns.Value);
        ConcurrentBag<string> failures = [];
        var asked = 0;
        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() => ValueGrid.Invariant(() =>
        {
            using LiveDatabase database = new();
            using var source = PgValueGrid.WithEnums(database.ConnectionString + ";Search Path=public,ext");
            using var connection = source.OpenConnection();
            connection.Execute("CREATE SCHEMA ext;" + string.Concat(TakenGrid.Extensions.Select(extension => $"CREATE EXTENSION {extension}{(extension is "ltree" ? " SCHEMA ext" : "")};")) + TakenGrid.OwnTypes + SetUp);
            connection.ReloadTypes();
            while (columns.TryDequeue(out var column))
            {
                try
                {
                    var (said, count) = new Judge(connection, column).Run();
                    lines[column.Name] = said;
                    Interlocked.Add(ref asked, count);
                }
                catch (Exception failed)
                {
                    // One column says nothing of the next: every one is asked, and the test fails for each.
                    lines[column.Name] = [$"{column.Name}: not judged, {ValueGrid.OneLine(failed.ToString())}"];
                    failures.Add($"{column.Name}: {failed.Message}");
                }
            }

            return true;
        }), TaskCreationOptions.LongRunning))]);

        var written = string.Join("\n", PgValueGrid.Columns.Value.SelectMany(column => lines[column.Name])) + "\n";
        TestContext.WriteLine($"{asked} statements over {PgValueGrid.Columns.Value.Count} columns in {clock.Elapsed.TotalSeconds:0} s");
        Assert.IsGreaterThan(8000, asked, "The premise: a grid.");

        ValueGrid.HoldFile(PgValueGrid.JudgedPath(major), written, $"PostgreSQL {major}", TestContext.WriteLine);
        Assert.IsTrue(failures.IsEmpty, string.Join("\n", failures));
    }

    /// <summary>Each other name the grid has for a type is that type to the server (#715), an extension's in a schema of its own too.</summary>
    [TestMethod]
    public void Every_other_name_of_a_type_is_the_type()
    {
        using LiveDatabase database = new();
        using var connection = database.Open();
        connection.Execute("CREATE SCHEMA ext; SET search_path = public, ext;" + string.Concat(TakenGrid.Extensions.Select(extension => $"CREATE EXTENSION {extension} SCHEMA ext;")));

        var names = PgValueGrid.Columns.Value.Where(column => column.Twin is null).SelectMany(column => PgValueGrid.OtherNames(column).Select(name => (Own: PgValueGrid.Unfaceted(column.Store), Other: PgValueGrid.Unfaceted(name)))).Distinct().ToList();
        Assert.IsGreaterThan(80, names.Count, "The premise: the names of a grid.");
        Assert.AreEqual("", string.Join("\n", names.Where(name => connection.Column($"SELECT coalesce((to_regtype('{name.Own}') = to_regtype('{name.Other}'))::text, 'no type')").Single() is not "true")));
    }

    // Which rows a guard keeps: every delete by itself, undone with the rest.
    internal const string SetUp =
        """
        SET TIME ZONE 'UTC';
        CREATE FUNCTION kept() RETURNS text LANGUAGE plpgsql AS $$
        DECLARE r record; ids text := '';
        BEGIN
            FOR r IN SELECT "Id" FROM rows ORDER BY 1 LOOP
                BEGIN
                    DELETE FROM rows WHERE "Id" = r."Id";
                EXCEPTION WHEN check_violation THEN ids := ids || ' ' || r."Id";
                END;
            END LOOP;
            RETURN ltrim(ids);
        END $$;
        """;

    /// <summary>One column: its table with a row for each value, and each object on it in a transaction that is rolled back.</summary>
    internal sealed class Judge(NpgsqlConnection connection, ValueGrid.Column column)
    {
        /// <summary>
        /// Each condition over a column no list has, beside EF Core's query for its lambda: the rows the column holds, how many were compared, how many
        /// have no query and how many the server rejects.
        /// </summary>
        public static (string Rows, int Compared, int NoQuery, int Rejected) AgainstTheQuery(NpgsqlConnection connection, ValueGrid.Column column, Action<string> differ, Action<ValueGrid.Answered>? answered = null)
            => new Judge(connection, column).AgainstTheQuery(differ, answered);

        private (string, int, int, int) AgainstTheQuery(Action<string> differ, Action<ValueGrid.Answered>? answered)
        {
            var provider = PgValueGrid.WithNodaTime;
            var answers = ValueGrid.Write(provider, column);
            Reopen();
            using var context = PgValueGrid.Of(modelBuilder => provider.Configure(column, modelBuilder), connection, withNodaTime: true);
            Create(context);
            var (compared, noQuery, rejected) = (0, 0, 0);
            foreach (var ((cell, kind), written) in answers.Where(answer => !answer.Key.Cell.IsKey && !answer.Value.IsRefused))
            {
                using (var transaction = connection.BeginTransaction())
                {
                    string found;
                    try
                    {
                        connection.Execute(written.Statement!);
                        found = Found(kind, provider.NameIn(written.Statement!)!);
                    }
                    catch (PostgresException)
                    {
                        rejected++;
                        continue;
                    }

                    transaction.Rollback();
                    var (queried, _) = column.Queried(cell, context);
                    Reopen();
                    if (queried is null) noQuery++;
                    else compared++;
                    var (wanted, thrown) = column.True(cell, _rows);
                    string Without(string rows) => string.Join(" ", rows.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(id => !thrown.Contains(int.Parse(id))));
                    if (ValueGrid.AgainstTheQuery(column, cell, kind, Without(found), queried is null ? null : Without(queried), wanted) is { } line) differ(line);
                    if (answered is null) continue;
                    var variable = column.Queried(cell, context, inAVariable: true).Rows;
                    Reopen();
                    answered(new ValueGrid.Answered(column, cell, kind, Without(found), queried is null ? null : Without(queried), variable is null ? null : Without(variable), wanted));
                }
            }

            return (string.Join(" ", _ids), compared, noQuery, rejected);
        }

        private void Create(DbContext context)
        {
            connection.Execute("DROP TABLE IF EXISTS rows; DROP TYPE IF EXISTS priority, grade; DROP FUNCTION IF EXISTS codometis_row_constraint()");
            var model = context.GetService<IDesignTimeModel>().Model;
            foreach (var command in context.GetService<IMigrationsSqlGenerator>().Generate(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel()), model))
                connection.Execute(command.CommandText);
            if (PgValueGrid.IsOfItsOwn(column)) connection.ReloadTypes();

            Fill(context);
            _ids = [.. _rows.Select(column.IdOf)];
        }

        // The rows a guard keeps, or an index covers, as the server holds the condition.
        private string Found(string kind, string name)
            => kind is "guard"
                ? connection.Column("SELECT kept()").Single()
                : string.Join(" ", connection.Column($"SELECT r.\"Id\"::text FROM rows r WHERE {connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{name}'::regclass").Single()} ORDER BY r.\"Id\""));

        private IReadOnlyList<object> _rows = [];
        private List<int> _ids = [];

        public (List<string> Lines, int Asked) Run()
        {
            var answers = ValueGrid.Answers(PgValueGrid.Instance, PgValueGrid.Columns.Value)[column.Name];
            Reopen();
            if (answers.Values.All(answer => answer.IsRefused)) return ([ValueGrid.Refused(column), .. OwnOperator()], 0);

            using var context = PgValueGrid.Of(modelBuilder => PgValueGrid.Instance.Configure(column, modelBuilder), connection);
            Create(context);
            var model = context.GetService<IDesignTimeModel>().Model;
            var held = _ids.Where(id => id <= column.Values.Count).ToList();
            List<string> lines = [ValueGrid.Holds(column, held), .. OwnOperator()];

            var queries = column.Cells.Where(cell => cell.IsTheQuerys).ToDictionary(cell => cell, cell => column.QueryBy(cell, context));
            var refusals = queries.ToDictionary(query => query.Key, query => query.Value is null ? "" : Refused(query.Value));
            if (refusals.Where(query => query.Value is not null).Select(query => query.Key.Place["key ".Length..]).ToList() is { Count: > 0 } none)
                lines.Add($"{column.Name}: {ValueGrid.NoQuery} {string.Join(", ", none)}");

            var asked = 0;
            foreach (var cell in column.Cells)
            {
                List<(string Kind, string Word)> words = [];
                foreach (var kind in cell.IsKey ? PgValueGrid.Instance.KeysOf : PgValueGrid.Instance.Conditions)
                {
                    if (answers[(cell, kind)] is not { Statement: { } statement }) continue;
                    asked++;
                    var refusal = refusals.GetValueOrDefault(cell);
                    if (Ask(cell, kind, statement, refusal is null ? queries.GetValueOrDefault(cell) : null) is not { } word) continue;
                    if (word == refusal) word += ", as the query is";
                    words.Add((kind, word));
                }

                lines.AddRange(words.GroupBy(word => word.Word).Select(word => new ValueGrid.Judged(column.Name, cell.Name, string.Join(" ", word.Select(one => one.Kind)), word.Key).ToString()));
            }

            var mapping = (RelationalTypeMapping)model.GetEntityTypes().Single(type => type.ClrType.Name.StartsWith("ValueRow", StringComparison.Ordinal)).FindProperty("C")!.GetTypeMapping();
            foreach (var (cell, value, literal) in ValueGrid.LiteralsOf(PgValueGrid.Instance, column, answers))
                if (Literal(literal, mapping, column.Values[value - 1]) is { } word)
                    lines.Add(new ValueGrid.Judged(column.Name, cell, "select", word).ToString());

            // Without a row nothing would be told from anything, and without a null no compensation.
            Assert.IsTrue(held.Count > 0 && _rows.Any(row => column.IdOf(row) > column.Values.Count), $"{column.Name}: the rows are {string.Join(", ", _rows.Select(column.IdOf))}.");
            return (lines, asked);
        }

        // Npgsql gives a connection up on which it failed to read or to write a value.
        private void Reopen()
        {
            if (connection.State is System.Data.ConnectionState.Open) return;
            connection.Close();
            connection.Open();
            connection.Execute("SET TIME ZONE 'UTC'");
        }

        // By EF Core, a value at a time, since some are none the column takes, and some none Npgsql reads out of it
        // again, a number a decimal has no room for.
        private void Fill(DbContext context)
        {
            List<object> rows = [];
            for (var id = 1; id <= column.Values.Count + 1; id++)
            {
                try
                {
                    var row = context.Add(column.Row(id));
                    row.Property("During").CurrentValue = new NpgsqlRange<DateOnly>(new DateOnly(2026, 1, 1).AddDays(id), true, new DateOnly(2026, 1, 2).AddDays(id), false);
                    context.SaveChanges();
                    rows.Add(column.Read(context, id));
                }
                catch (Exception refused) when (refused is not AssertFailedException)
                {
                    Reopen();
                    connection.Execute($"DELETE FROM rows WHERE \"Id\" = {id}");
                    if (column.Clr == typeof(string) && ByCast(id) is { } text) rows.Add(text);
                }
                finally
                {
                    context.ChangeTracker.Clear();
                }
            }

            _rows = rows;
        }

        // A text goes into a column of an enum or a composite type, and out of it, by a cast, which EF Core writes only
        // for one it knows.
        private object? ByCast(int id)
        {
            var value = id <= column.Values.Count ? column.Values[id - 1] : DBNull.Value;
            using (var command = new NpgsqlCommand($"""INSERT INTO rows ("Id", "C", "P", "M", "N", "Text", "Number", "During") VALUES ({id}, CAST(@v::text AS {column.Store}), CAST(@v::text AS {column.Store}), CAST(@v::text AS {column.Store}), CAST(@r::text AS {column.Store}), 'z', 7, daterange('2026-01-01'::date + {id}, '2026-01-02'::date + {id}))""", connection))
            {
                command.Parameters.Add(new NpgsqlParameter("v", NpgsqlDbType.Text) { Value = value });
                command.Parameters.Add(new NpgsqlParameter("r", NpgsqlDbType.Text) { Value = value is DBNull ? column.Values[0] : value });
                try
                {
                    command.ExecuteNonQuery();
                }
                catch (PostgresException)
                {
                    return null;
                }
            }

            using var read = new NpgsqlCommand($"SELECT \"C\"::text, \"N\"::text FROM rows WHERE \"Id\" = {id}", connection);
            using var reader = read.ExecuteReader();
            reader.Read();
            var row = column.Row(id);
            column.Hold(row, reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetString(1));
            return row;
        }

        /// <summary>What is wrong with one object, or nothing.</summary>
        private string? Ask(ValueGrid.Cell cell, string kind, string statement, string? query)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                connection.Execute(statement);
            }
            catch (PostgresException refused)
            {
                return refused.SqlState;
            }

            var name = PgValueGrid.Instance.NameIn(statement);
            try
            {
                if (cell.IsKey) return Keys(cell, name!, connection.Column($"SELECT pg_get_indexdef('{name}'::regclass, 1, false)").Single(), query);

                var found = Found(kind, name!);
                var (wanted, thrown) = column.True(cell, _rows);
                return ValueGrid.Wrong(string.Join(" ", found.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(id => !thrown.Contains(int.Parse(id)))), wanted);
            }
            catch (PostgresException refused)
            {
                return $"{refused.SqlState} over the rows";
            }
        }

        private string? Keys(ValueGrid.Cell cell, string name, string expression, string? query)
        {
            if (cell.IsTheQuerys)
            {
                if (query is null) return connection.Column($"SELECT DISTINCT pg_typeof({expression})::text FROM rows").Single() is var type && type is "text" ? null : $"is a {type} and no text";
                var ordered = query[(query.IndexOf("ORDER BY ", StringComparison.Ordinal) + "ORDER BY ".Length)..];
                if (ValueGrid.Other(Values(expression), Values(ordered), _ids) is { } other) return other;
                connection.Execute("SET LOCAL enable_seqscan = off; SET LOCAL enable_bitmapscan = off; SET LOCAL enable_sort = off");
                return connection.Column("EXPLAIN " + query).Any(line => line.Contains($" using {name} ", StringComparison.Ordinal)) ? null : "serves no query EF Core writes";

                List<string> Values(string sql) => [.. connection.Column($"SELECT concat(pg_typeof({sql}), ' ', ({sql})::text) FROM rows r ORDER BY r.\"Id\"")];
            }

            var inCSharp = column.Keys(cell, _rows);
            var ranks = connection.Column($"SELECT (dense_rank() OVER (ORDER BY {expression}))::text FROM rows ORDER BY \"Id\"");
            return ValueGrid.OtherwiseApart(ranks, inCSharp, _ids);
        }

        /// <summary>
        /// Where <c>||</c> beside a column of the type makes something else than a text, by the types alone: the types of which a string
        /// is refused in a condition (#688) are these.
        /// </summary>
        private IEnumerable<string> OwnOperator()
        {
            var own = $"CAST(NULL AS {column.Store})";
            var forms = new (string Name, string Sql)[]
            {
                ("itself", $"{own} || {own}"), ("a literal", $"{own} || NULL"), ("a literal in front", $"NULL || {own}"),
                ("a text", $"{own} || CAST(NULL AS text)"), ("a text in front", $"CAST(NULL AS text) || {own}"),
                ("a number", $"{own} || CAST(NULL AS integer)"), ("a number in front", $"CAST(NULL AS integer) || {own}"),
            };
            return forms.Select(form => (form.Name, Type: TypeOf(form.Sql))).Where(form => form.Type is not (null or "text"))
                .GroupBy(form => form.Type).Select(type => $"{column.Name}: joined as {type.Key} with {string.Join(", ", type.Select(form => form.Name))}");

            string? TypeOf(string sql)
            {
                try
                {
                    return connection.Column($"SELECT pg_typeof({sql})::text").Single();
                }
                catch (PostgresException)
                {
                    // No operator for the two.
                    return null;
                }
            }
        }

        /// <summary>The error a query is rejected with, or nothing.</summary>
        private string? Refused(string query)
        {
            try
            {
                connection.Execute(query);
                return null;
            }
            catch (PostgresException refused)
            {
                return refused.SqlState;
            }
        }

        /// <summary>The literal by itself: read back it is the value, or, where it cannot be read, the value sent as a parameter.</summary>
        private string? Literal(string literal, RelationalTypeMapping mapping, object value)
        {
            // Without the facets a cast would cut the literal by, and character alone is one of them.
            var type = PgValueGrid.Unfaceted(column.Store) switch { "character" => "bpchar", "bit" => "bit varying", var other => other };
            var parameter = Said($"SELECT CAST(@p AS {type})::text");
            object? read = null;
            try
            {
                // As a text, which Npgsql reads of a type it does not know too. That of a character(n) has lost its blanks.
                using var command = new NpgsqlCommand($"SELECT CAST({literal} AS {type}){(column.Clr == typeof(string) && type is not "bpchar" ? "::text" : "")}", connection);
                using var reader = command.ExecuteReader();
                reader.Read();
                read = column.Read(reader);
            }
            catch (PostgresException refused)
            {
                // Refused both ways, it is no value of the type.
                return parameter == refused.SqlState ? null : refused.SqlState;
            }
            catch (Exception unread) when (unread is not NpgsqlException)
            {
                // The value is stored through a converter, or Npgsql has no room for it: the two on the server are compared alone.
                Reopen();
            }

            if (read is not null && ValueGrid.Same(read, value)) return null;

            // Another value than the one that was meant, or one nothing here can read: what the parameter is says which.
            var alike = Said($"SELECT (CAST({literal} AS {type}) = CAST(@p AS {type}))::text");
            if (alike is "42883") alike = Said($"SELECT (CAST({literal} AS {type})::text = CAST(@p AS {type})::text)::text");
            // Neither can be asked: the provider has no way to read the one or to send the other.
            if (read is null && alike.EndsWith("Exception", StringComparison.Ordinal)) return null;

            var differs = read is not null ? $"is {ValueGrid.Show(read)}, " : "";
            return alike is "true"
                ? differs is "" ? null : differs + "as the parameter is"
                : differs + (alike is "false" ? "and not the parameter" : $"and the parameter is refused with {alike}");

            string Said(string sql)
            {
                using var command = new NpgsqlCommand(sql, connection);
                try
                {
                    command.Parameters.Add(mapping.CreateParameter(command, "p", value, nullable: true));
                    return command.ExecuteScalar()?.ToString() ?? "";
                }
                catch (PostgresException refused)
                {
                    return refused.SqlState;
                }
                catch (Exception refused) when (refused is InvalidCastException or ArgumentException or OverflowException or NotSupportedException)
                {
                    Reopen();
                    return refused.GetType().Name;
                }
            }
        }
    }
}
