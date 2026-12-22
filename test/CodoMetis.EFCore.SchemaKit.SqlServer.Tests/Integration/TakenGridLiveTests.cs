using System.Collections.Concurrent;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// SQL Server 2022's word for every cell of <see cref="TakenGrid" /> (#559): the table as EF Core
/// creates it, and on it each index by the very statement the package writes, also for a model the
/// package refuses.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class TakenGridLiveTests
{
    private const int Workers = 5;

    /// <summary>
    /// <c>TakenGrid.txt</c> is the server's word. With <c>SCHEMAKIT_WRITE_TAKEN_GRID</c> set the file
    /// is written, for a new type, option or kind; a line that moves without one is the server's to explain.
    /// </summary>
    [TestMethod]
    public void The_file_is_what_the_server_answers()
    {
        ConcurrentQueue<(int Type, int Option)> columns = new(
            from type in Enumerable.Range(0, TakenGrid.Types.Length)
            from option in Enumerable.Range(0, TakenGrid.Options.Length)
            select (type, option));
        TakenGrid.Answers answers = new();

        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() =>
        {
            using LiveDatabase database = new();
            using var connection = database.Open();
            using var asked = TakenGrid.Context.With(_ => { });
            while (columns.TryDequeue(out var column)) Ask(column.Type, column.Option, asked, connection, answers);
        }, TaskCreationOptions.LongRunning))]);

        var written = answers.Written();
        if (Environment.GetEnvironmentVariable("SCHEMAKIT_WRITE_TAKEN_GRID") is { Length: > 0 }) File.WriteAllText(TakenGrid.Path, written);

        Assert.AreEqual(File.ReadAllText(TakenGrid.Path).ReplaceLineEndings("\n"), written);
    }

    private static void Ask(int type, int option, TakenGrid.Context asked, SqlConnection connection, TakenGrid.Answers answers)
    {
        var (mapped, name) = (TakenGrid.Types[type], TakenGrid.Options[option]);
        using var table = mapped.Of(name);

        connection.Execute("DROP TABLE IF EXISTS dbo.rows");
        if (Refused(TakenGrid.Statements(asked, null, table)) is { } none)
        {
            lock (answers) answers.NoTable(type, option, none);
            return;
        }

        foreach (var kind in TakenGrid.Kinds)
        foreach (var with in TakenGrid.With)
        {
            using var context = mapped.Of(name, kind, with);
            var statement = TakenGrid.Statements(asked, table, context);
            StringAssert.Contains(statement, "INDEX");

            var message = Refused(statement);
            if (message is null) connection.Execute("DROP INDEX o ON dbo.rows");
            lock (answers) answers.Add(type, option, kind, with, message);
        }

        int? Refused(string statement)
        {
            try
            {
                connection.Execute(statement);
                return null;
            }
            catch (SqlException refused)
            {
                return refused.Number;
            }
        }
    }
}
