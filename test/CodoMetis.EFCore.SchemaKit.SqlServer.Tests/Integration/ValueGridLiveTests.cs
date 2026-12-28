using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// The word of SQL Server 2022 for every cell of <see cref="ValueGrid" /> (#691). Each index is created by the
/// statement the migration has, over rows with every value the column takes and one without, and
/// the rows its filter is true of are the ones the compiled lambda says.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ValueGridLiveTests
{
    private const int Workers = 5;

    public TestContext TestContext { get; set; } = null!;

    /// <summary>Each other name the grid has for a type is that type to the server (#715).</summary>
    [TestMethod]
    public void Every_other_name_of_a_type_is_the_type()
    {
        using LiveDatabase database = new();
        var names = SqlServerValueGrid.Columns.Value.Where(column => column.Twin is null).SelectMany(column => SqlServerValueGrid.OtherNames(column).Select(name => (Own: Bare(column.Store), Other: Bare(name)))).Distinct().ToList();
        Assert.IsGreaterThan(60, names.Count, "The premise: the names of a grid.");
        Assert.AreEqual("", string.Join("\n", names.Where(name => database.Column($"SELECT CASE WHEN TYPE_ID('{name.Own}') = TYPE_ID('{name.Other}') THEN 'the type' ELSE 'none' END").Single() is not "the type")));

        static string Bare(string store) => System.Text.RegularExpressions.Regex.Replace(store, @"\(.*\)", "");
    }

    /// <summary>
    /// <c>ValueGrid.2022.txt</c> has every cell that is not right, and no other: one that goes wrong is a new line, and
    /// one that a fix makes right is a line that has to go, and its entry of <c>ValueGridTests</c> with the last.
    /// With <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    public void The_file_has_every_cell_that_is_not_right()
    {
        // Asked here and not by a worker, whose word that there is no server would be a failure.
        using (SqlServerInstance.Open()) { }

        var clock = Stopwatch.StartNew();
        ConcurrentDictionary<string, List<string>> lines = [];
        ConcurrentQueue<ValueGrid.Column> columns = new(SqlServerValueGrid.Columns.Value);
        ConcurrentBag<string> failures = [];
        var asked = 0;
        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() => ValueGrid.Invariant(() =>
        {
            using LiveDatabase database = new();
            using var connection = database.Open();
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

        var written = string.Join("\n", SqlServerValueGrid.Columns.Value.SelectMany(column => lines[column.Name])) + "\n";
        TestContext.WriteLine($"{asked} statements over {SqlServerValueGrid.Columns.Value.Count} columns in {clock.Elapsed.TotalSeconds:0} s");
        Assert.IsGreaterThan(1000, asked, "The premise: a grid.");

        ValueGrid.HoldFile(SqlServerValueGrid.JudgedPath, written, "SQL Server 2022", TestContext.WriteLine);
        Assert.IsTrue(failures.IsEmpty, string.Join("\n", failures));
    }

    /// <summary>One column: its table with a row for each value, and each index on it in a transaction that is rolled back.</summary>
    internal sealed class Judge(SqlConnection connection, ValueGrid.Column column)
    {
        private IReadOnlyList<object> _rows = [];

        /// <summary>
        /// Each condition over a column no list has, beside EF Core's query for its lambda: the rows the column holds, how many were compared, how many
        /// have no query and how many the server rejects.
        /// </summary>
        public (string Rows, int Compared, int NoQuery, int Rejected) AgainstTheQuery(Action<string> differ, Action<ValueGrid.Answered>? answered = null)
        {
            using var context = SqlServerValueGrid.Of(modelBuilder => SqlServerValueGrid.Instance.Configure(column, modelBuilder), connection);
            Create(context);
            var (compared, noQuery, rejected) = (0, 0, 0);
            foreach (var ((cell, kind), written) in ValueGrid.Write(SqlServerValueGrid.Instance, column).Where(answer => !answer.Key.Cell.IsKey && !answer.Value.IsRefused))
            {
                List<string> found;
                connection.Execute("BEGIN TRANSACTION");
                try
                {
                    connection.Execute(written.Statement!);
                    found = Found(written.Statement!);
                }
                catch (SqlException)
                {
                    rejected++;
                    continue;
                }
                finally
                {
                    connection.Execute("IF @@TRANCOUNT > 0 ROLLBACK");
                }

                var (queried, _) = column.Queried(cell, context);
                if (queried is null) noQuery++;
                else compared++;
                var (wanted, thrown) = column.True(cell, _rows);
                string Without(IEnumerable<string> rows) => string.Join(" ", rows.Where(id => !thrown.Contains(int.Parse(id, CultureInfo.InvariantCulture))));
                string? InOrder(string? rows) => rows is null ? null : Without(rows.Split(' ', StringSplitOptions.RemoveEmptyEntries));
                if (ValueGrid.AgainstTheQuery(column, cell, kind, Without(found), InOrder(queried), wanted) is { } line) differ(line);
                answered?.Invoke(new ValueGrid.Answered(column, cell, kind, Without(found), InOrder(queried), InOrder(column.Queried(cell, context, inAVariable: true).Rows), wanted));
            }

            return (string.Join(" ", _rows.Select(column.IdOf)), compared, noQuery, rejected);
        }

        // The rows the index covers, as the server holds its filter.
        private List<string> Found(string statement)
        {
            var filter = connection.Column($"SELECT filter_definition FROM sys.indexes WHERE name = '{SqlServerValueGrid.Instance.NameIn(statement)}'").Single();
            return [.. connection.Column($"SELECT CAST([Id] AS varchar(9)) FROM dbo.rows WHERE {filter} ORDER BY [Id]")];
        }

        private IModel Create(DbContext context)
        {
            connection.Execute("DROP TABLE IF EXISTS dbo.rows");
            var model = context.GetService<IDesignTimeModel>().Model;
            foreach (var command in context.GetService<IMigrationsSqlGenerator>().Generate(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, model.GetRelationalModel()), model))
                connection.Execute(command.CommandText);

            List<object> rows = [];
            for (var id = 1; id <= column.Values.Count + 1; id++)
            {
                try
                {
                    context.Add(column.Row(id));
                    context.SaveChanges();
                    rows.Add(column.Read(context, id));
                }
                catch (Exception refused) when (refused is not AssertFailedException)
                {
                    // A value the column does not take, or none SqlClient reads out of it again, which is no row.
                    connection.Execute($"DELETE FROM dbo.rows WHERE [Id] = {id}");
                }
                finally
                {
                    context.ChangeTracker.Clear();
                }
            }

            _rows = rows;
            return model;
        }

        public (List<string> Lines, int Asked) Run()
        {
            var answers = ValueGrid.Answers(SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value)[column.Name];
            if (answers.Values.All(answer => answer.IsRefused)) return ([ValueGrid.Refused(column)], 0);

            using var context = SqlServerValueGrid.Of(modelBuilder => SqlServerValueGrid.Instance.Configure(column, modelBuilder), connection);
            var model = Create(context);
            var held = _rows.Select(column.IdOf).Where(id => id <= column.Values.Count).ToList();
            List<string> lines = [ValueGrid.Holds(column, held)];

            var asked = 0;
            foreach (var cell in column.Cells.Where(cell => !cell.IsKey))
            {
                if (answers[(cell, "index")] is not { Statement: { } statement }) continue;
                asked++;
                if (Ask(cell, statement) is { } word) lines.Add(new ValueGrid.Judged(column.Name, cell.Name, "index", word).ToString());
            }

            var mapping = (RelationalTypeMapping)model.GetEntityTypes().Single().FindProperty("C")!.GetTypeMapping();
            foreach (var (cell, value, literal) in ValueGrid.LiteralsOf(SqlServerValueGrid.Instance, column, answers))
                if (Literal(literal, mapping, column.Values[value - 1]) is { } word)
                    lines.Add(new ValueGrid.Judged(column.Name, cell, "select", word).ToString());

            // Without a row nothing would be told from anything, and without a null no compensation.
            Assert.IsTrue(held.Count > 0 && _rows.Any(row => column.IdOf(row) > column.Values.Count), $"{column.Name}: the rows are {string.Join(", ", _rows.Select(column.IdOf))}.");
            return (lines, asked);
        }

        /// <summary>What is wrong with one index, or nothing.</summary>
        private string? Ask(ValueGrid.Cell cell, string statement)
        {
            connection.Execute("BEGIN TRANSACTION");
            try
            {
                connection.Execute(statement);
                var found = Found(statement);
                var (wanted, thrown) = column.True(cell, _rows);
                return ValueGrid.Wrong(string.Join(" ", found.Where(id => !thrown.Contains(int.Parse(id, CultureInfo.InvariantCulture)))), wanted);
            }
            catch (SqlException refused)
            {
                return refused.Number.ToString(CultureInfo.InvariantCulture);
            }
            finally
            {
                connection.Execute("IF @@TRANCOUNT > 0 ROLLBACK");
            }
        }

        /// <summary>The literal by itself: read back it is the value, or, where it cannot be read, the value sent as a parameter.</summary>
        private string? Literal(string literal, RelationalTypeMapping mapping, object value)
        {
            // Without the facets a cast would cut the literal by. A decimal has them by itself, and money is one with four.
            var type = SqlServerValueGrid.Unfaceted(column.Store) switch
            {
                "decimal" or "money" or "smallmoney" => "decimal(38,10)",
                "char" or "varchar"                     => "varchar(max)",
                "nchar" or "nvarchar"                   => "nvarchar(max)",
                "binary" or "varbinary" => "varbinary(max)",
                var other                               => other,
            };
            var parameter = Said($"SELECT CASE WHEN CAST(@p AS {type}) IS NULL THEN 'false' ELSE 'true' END");
            object? read = null;
            try
            {
                using var command = new SqlCommand($"SELECT CAST({literal} AS {type})", connection);
                using var reader = command.ExecuteReader();
                reader.Read();
                read = column.Read(reader);
            }
            catch (SqlException refused)
            {
                // Refused both ways, it is no value of the type.
                return parameter is "true" or "false" ? refused.Number.ToString(CultureInfo.InvariantCulture) : null;
            }
            catch (Exception unread) when (unread is not SqlException)
            {
                // The value is stored through a converter: the two on the server are compared alone.
            }

            if (read is not null && ValueGrid.Same(read, value)) return null;

            // Another value than the one that was meant, or one nothing here can read: what the parameter is says which.
            var alike = Said($"SELECT CASE WHEN CAST({literal} AS {type}) = CAST(@p AS {type}) THEN 'true' ELSE 'false' END");
            // Neither can be asked: the provider has no way to read the one or to send the other.
            if (read is null && alike.EndsWith("Exception", StringComparison.Ordinal)) return null;

            var differs = read is not null ? $"is {ValueGrid.Show(read)}, " : "";
            return alike is "true"
                ? differs is "" ? null : differs + "as the parameter is"
                : differs + (alike is "false" ? "and not the parameter" : $"and the parameter is refused with {alike}");

            string Said(string sql)
            {
                using var command = new SqlCommand(sql, connection);
                try
                {
                    command.Parameters.Add(mapping.CreateParameter(command, "p", value, nullable: true));
                    return command.ExecuteScalar()?.ToString() ?? "";
                }
                catch (SqlException refused)
                {
                    return refused.Number.ToString(CultureInfo.InvariantCulture);
                }
                catch (Exception refused) when (refused is InvalidCastException or ArgumentException or OverflowException or NotSupportedException or System.Data.SqlTypes.SqlTypeException)
                {
                    return refused.GetType().Name;
                }
            }
        }
    }
}
