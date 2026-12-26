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
/// condition is true of, or its key tells apart, are the ones the compiled lambda says.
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
            using var connection = database.Open();
            connection.Execute(string.Concat(TakenGrid.Extensions.Select(extension => $"CREATE EXTENSION {extension};")) + TakenGrid.OwnTypes + SetUp);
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

    // Which rows a guard keeps: every delete by itself, undone with the rest.
    private const string SetUp =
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
    private sealed class Judge(NpgsqlConnection connection, ValueGrid.Column column)
    {
        private IReadOnlyList<object> _rows = [];
        private List<int> _ids = [];

        public (List<string> Lines, int Asked) Run()
        {
            var answers = ValueGrid.Write(PgValueGrid.Instance, column);
            if (answers.Values.All(answer => answer.IsRefused)) return ([ValueGrid.Refused(column)], 0);

            Reopen();
            connection.Execute("DROP TABLE IF EXISTS rows; DROP FUNCTION IF EXISTS codometis_row_constraint()");
            using var context = PgValueGrid.Of(modelBuilder => PgValueGrid.Instance.Configure(column, modelBuilder), connection);
            var model = context.GetService<IDesignTimeModel>().Model;
            foreach (var command in context.GetService<IMigrationsSqlGenerator>().Generate(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel()), model))
                connection.Execute(command.CommandText);

            Fill(context);
            _ids = [.. _rows.Select(column.IdOf)];
            var held = _ids.Where(id => id <= column.Values.Count).ToList();
            List<string> lines = [ValueGrid.Holds(column, held)];

            var asked = 0;
            foreach (var cell in column.Cells)
            {
                List<(string Kind, string Word)> words = [];
                foreach (var kind in cell.IsKey ? PgValueGrid.Instance.KeysOf : PgValueGrid.Instance.Conditions)
                {
                    if (answers[(cell, kind)] is not { Statement: { } statement }) continue;
                    asked++;
                    if (Ask(cell, kind, statement) is { } word) words.Add((kind, word));
                }

                lines.AddRange(words.GroupBy(word => word.Word).Select(word => new ValueGrid.Judged(column.Name, cell.Name, string.Join(" ", word.Select(one => one.Kind)), word.Key).ToString()));
            }

            var mapping = (RelationalTypeMapping)model.GetEntityTypes().Single(type => type.ClrType.Name.StartsWith("ValueRow", StringComparison.Ordinal)).FindProperty("C")!.GetTypeMapping();
            foreach (var cell in column.Cells.Where(cell => cell.Place == "C =="))
            {
                if (answers[(cell, "index")] is { Statement: { } statement } && PgValueGrid.Instance.TextIn(statement) is var text && text.StartsWith("\"C\" = ", StringComparison.Ordinal)
                    && Literal(text["\"C\" = ".Length..], mapping, column.Values[cell.Value - 1]) is { } word)
                    lines.Add(new ValueGrid.Judged(column.Name, $"literal {cell.Value}", "select", word).ToString());
            }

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
            using (var command = new NpgsqlCommand($"""INSERT INTO rows ("Id", "C", "M", "N", "Text", "Number", "During") VALUES ({id}, CAST(@v::text AS {column.Store}), CAST(@v::text AS {column.Store}), CAST(@r::text AS {column.Store}), 'z', 7, daterange('2026-01-01'::date + {id}, '2026-01-02'::date + {id}))""", connection))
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
        private string? Ask(ValueGrid.Cell cell, string kind, string statement)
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
                if (cell.IsKey) return Keys(cell, connection.Column($"SELECT pg_get_indexdef('{name}'::regclass, 1, false)").Single());

                var found = kind is "guard"
                    ? connection.Column("SELECT kept()").Single()
                    : string.Join(" ", connection.Column($"SELECT r.\"Id\"::text FROM rows r WHERE {connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{name}'::regclass").Single()} ORDER BY r.\"Id\""));
                var (wanted, thrown) = column.True(cell, _rows);
                return ValueGrid.Wrong(string.Join(" ", found.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(id => !thrown.Contains(int.Parse(id)))), wanted);
            }
            catch (PostgresException refused)
            {
                return $"{refused.SqlState} over the rows";
            }
        }

        private string? Keys(ValueGrid.Cell cell, string expression)
        {
            // The text of any other type is the database's own, and a key over it is there for EF Core's query (#518). That it is a
            // text is all there is to ask: a bytea, a bit string and an array have a || of their own.
            if (cell.Value == 0 && !cell.IsText)
                return connection.Column($"SELECT DISTINCT pg_typeof({expression})::text FROM rows").Single() is var type && type is "text" ? null : $"is a {type} and no text";

            var inCSharp = column.Keys(cell, _rows);
            if (cell.IsText)
                return ValueGrid.Other(connection.Column($"SELECT ({expression})::text FROM rows ORDER BY \"Id\""), inCSharp, _ids);

            var ranks = connection.Column($"SELECT (dense_rank() OVER (ORDER BY {expression}))::text FROM rows ORDER BY \"Id\"");
            return ValueGrid.OtherwiseApart(ranks, inCSharp, _ids);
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
