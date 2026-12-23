using System.Collections.Concurrent;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// SQL Server 2022's word for every cell of <see cref="TakenGrid" /> (#559): the table as EF Core
/// creates it, and on it each index by the very statement the package writes, also for a model the
/// package refuses. Each is asked in a transaction that has written something already, as the
/// migration that creates the table has: the server takes some indexes only ahead of everything
/// else (Msg 10635, #585), which a statement by itself does not show.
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

    /// <summary>
    /// The one cell the package leaves to the server that is about the table and not a column, a
    /// record of issue 576: a memory-optimized table takes no <c>CREATE INDEX</c> of any kind (Msg
    /// 10794), its indexes stand in the statement that creates it. The diff says nothing, and the
    /// migration fails when it is applied. When the package refuses the model, this goes.
    /// </summary>
    [TestMethod]
    public void A_memory_optimized_table_takes_no_index_and_the_diff_does_not_say_so()
    {
        static TakenGrid.Context Rows(bool declared) => TakenGrid.Context.With(modelBuilder =>
        {
            var row = modelBuilder.Entity<TakenGrid.Row<int>>().ToTable("rows", table => table.IsMemoryOptimized());
            row.HasKey(x => x.Id).IsClustered(false);
            row.Property(x => x.Id).ValueGeneratedNever();
            if (declared) row.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Other, name: "o")]);
        });

        using LiveDatabase database = new();
        using var connection = database.Open();
        using var table = Rows(declared: false);
        using var context = Rows(declared: true);
        Assert.AreEqual("", TakenGrid.Said(context));

        var operations = table.GetService<IMigrationsModelDiffer>().GetDifferences(null, table.Relational());
        foreach (var command in table.GetService<IMigrationsSqlGenerator>().Generate(operations, table.DesignTimeModel())) connection.Execute(command.CommandText);

        var refused = Assert.ThrowsExactly<SqlException>(() => connection.Execute(TakenGrid.Statements(context, table, context)));
        Assert.AreEqual(10794, refused.Number, refused.Message);
    }

    /// <summary>
    /// The two halves of <see cref="OptionNotTaken" /> in the other order: the index is there, and the
    /// column comes later. The server takes a <c>text</c>, an <c>ntext</c> and an <c>image</c>
    /// beside a clustered index that was built online, and never builds that index so again
    /// (Msg 2725). A sparse column beside a compressed index it takes in no order (Msg 11418).
    /// </summary>
    [TestMethod]
    [DataRow("text"), DataRow("ntext"), DataRow("image")]
    public void The_server_takes_a_text_beside_an_index_built_online_and_builds_the_index_no_more(string type)
    {
        const string create = "CREATE CLUSTERED INDEX o ON dbo.rows (Other) WITH (ONLINE = ON, DATA_COMPRESSION = NONE)";
        using LiveDatabase database = new();
        using var connection = database.Open();
        connection.Execute("CREATE TABLE dbo.rows (Id int NOT NULL PRIMARY KEY NONCLUSTERED, Other int NOT NULL); INSERT dbo.rows VALUES (1, 1), (2, 2)");
        connection.Execute(create);

        connection.Execute($"ALTER TABLE dbo.rows ADD C {type} NULL");

        connection.Execute("DROP INDEX o ON dbo.rows");
        Assert.AreEqual(2725, Assert.ThrowsExactly<SqlException>(() => connection.Execute(create)).Number);
        connection.Execute(create.Replace("ONLINE = ON, ", "", StringComparison.Ordinal));
    }

    [TestMethod]
    [DataRow("CLUSTERED", "PAGE"), DataRow("CLUSTERED", "ROW"), DataRow("NONCLUSTERED", "PAGE"), DataRow("NONCLUSTERED", "ROW")]
    public void The_server_takes_no_sparse_column_beside_a_compressed_index_that_is_there_already(string kind, string compression)
    {
        using LiveDatabase database = new();
        using var connection = database.Open();
        connection.Execute("CREATE TABLE dbo.rows (Id int NOT NULL PRIMARY KEY NONCLUSTERED, Other int NOT NULL, B nvarchar(50) NULL)");
        connection.Execute($"CREATE {kind} INDEX o ON dbo.rows (Other) WITH (DATA_COMPRESSION = {compression})");

        foreach (var column in new[] { "ADD C nvarchar(50) SPARSE NULL", "ALTER COLUMN B nvarchar(50) SPARSE NULL" })
            Assert.AreEqual(11418, Assert.ThrowsExactly<SqlException>(() => connection.Execute($"ALTER TABLE dbo.rows {column}")).Number, column);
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

            connection.Execute("BEGIN TRANSACTION; CREATE TABLE dbo.others (Id int)");
            var message = Refused(statement);
            connection.Execute("IF @@TRANCOUNT > 0 ROLLBACK");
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
