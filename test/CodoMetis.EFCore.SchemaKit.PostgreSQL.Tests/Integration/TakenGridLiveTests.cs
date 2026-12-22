using System.Collections.Concurrent;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// PostgreSQL's word for every cell of <see cref="TakenGrid" /> (#560): the table as EF Core creates
/// it, and on it each object by the very statement the package writes, also for a model the package
/// refuses.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class TakenGridLiveTests
{
    private const int Workers = 5;

    /// <summary>
    /// <c>TakenGrid.{major}.txt</c> is the server's word, with the extensions whose types the grid
    /// has. With <c>SCHEMAKIT_WRITE_TAKEN_GRID</c> set the file is written, for a new type, option or
    /// kind; a line that moves without one is the server's to explain.
    /// </summary>
    [TestMethod]
    public void The_file_is_what_the_server_answers()
    {
        int major;
        using (var database = new LiveDatabase())
        using (var connection = database.Open()) major = connection.PostgreSqlVersion.Major;
        if (!TakenGrid.Majors.Contains(major)) Assert.Inconclusive($"No file holds the word of PostgreSQL {major}.");

        var written = Ask(string.Concat(TakenGrid.Extensions.Select(extension => $"CREATE EXTENSION {extension};")), (_, _, _) => true).Written();
        if (Environment.GetEnvironmentVariable("SCHEMAKIT_WRITE_TAKEN_GRID") is { Length: > 0 }) File.WriteAllText(TakenGrid.Path(major), written);

        Assert.AreEqual(File.ReadAllText(TakenGrid.Path(major)).ReplaceLineEndings("\n"), written);
    }

    /// <summary>
    /// An extension may bring what makes the server take a type, <c>btree_gin</c> and <c>intarray</c>
    /// do, and nothing in a model says that one is installed. So every cell the package refuses is
    /// asked again with every extension the server has.
    /// </summary>
    [TestMethod]
    public void What_the_package_refuses_no_extension_of_the_servers_makes_right()
    {
        const string every =
            """
            DO $$ DECLARE e text; BEGIN
              FOR e IN SELECT name FROM pg_available_extensions ORDER BY 1 LOOP
                BEGIN EXECUTE format('CREATE EXTENSION IF NOT EXISTS %I CASCADE', e); EXCEPTION WHEN OTHERS THEN NULL; END;
              END LOOP; END $$;
            """;
        ConcurrentBag<(string Type, string Option, string Kind)> refused = [];
        var answers = Ask(every, (mapped, option, kind) =>
        {
            using var context = mapped.Of(option, kind.Declared());
            if (TakenGrid.Said(context) is "") return false;
            refused.Add((mapped.Type, option, kind.Name));
            return true;
        });

        var taken = refused.Where(cell => answers.HasTable(cell.Type, cell.Option) && answers.Of(cell.Type, cell.Option, cell.Kind) is null).ToList();
        Assert.AreEqual(0, taken.Count, string.Join("\n", taken));
    }

    private static TakenGrid.Answers Ask(string setUp, Func<TakenGrid.Mapped, string, (string Name, Func<IPostgresObject> Declared), bool> asks)
    {
        ConcurrentQueue<(TakenGrid.Mapped Mapped, string Option)> columns = new(
            from mapped in TakenGrid.Types
            from option in TakenGrid.Options
            select (mapped, option));
        TakenGrid.Answers answers = new();

        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() =>
        {
            using LiveDatabase database = new();
            using var connection = database.Open();
            Execute(connection, setUp + TakenGrid.OwnTypes);
            using var asked = TakenGrid.Context.With(_ => { });
            while (columns.TryDequeue(out var column))
            {
                var (mapped, option) = column;
                using var table = mapped.Of(option);
                Execute(connection, "DROP TABLE IF EXISTS rows; DROP FUNCTION IF EXISTS codometis_row_constraint()");
                if (Refused(connection, TakenGrid.Statements(asked, null, table)) is { } none)
                {
                    lock (answers) answers.NoTable(mapped.Type, option, none);
                    continue;
                }

                foreach (var kind in TakenGrid.Kinds)
                {
                    if (!asks(mapped, option, kind)) continue;

                    using var context = mapped.Of(option, kind.Declared());
                    var statement = TakenGrid.Statements(asked, table, context);
                    Assert.IsTrue(statement.Contains("INDEX", StringComparison.Ordinal) || statement.Contains("EXCLUDE", StringComparison.Ordinal) || statement.Contains("TRIGGER", StringComparison.Ordinal), statement);

                    // Undone whatever it answers, so that no object stands beside the next.
                    if (Refused(connection, statement) is { } state)
                    {
                        lock (answers) answers.Add(mapped.Type, option, kind.Name, state);
                    }
                }
            }
        }, TaskCreationOptions.LongRunning))]);

        return answers;
    }

    private static void Execute(NpgsqlConnection connection, string sql)
    {
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    // The error the server refuses the statement with, or null when it takes it. An object is
    // undone either way; the table stays for the next.
    private static string? Refused(NpgsqlConnection connection, string statement)
    {
        using var transaction = connection.BeginTransaction();
        try
        {
            Execute(connection, statement);
            if (statement.Contains("CREATE TABLE", StringComparison.Ordinal)) transaction.Commit();
            return null;
        }
        catch (PostgresException refused)
        {
            return refused.SqlState;
        }
    }
}
