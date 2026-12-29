using System.Collections.Concurrent;
using System.Diagnostics;
using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// What a migration leaves is what a new database has, for every object the package declares, under
/// every change EF Core makes to what the object reads and under every two of them in one
/// migration, there and back (<see cref="ImpactGrid" />, issue 552).
/// </summary>
/// <remarks>
/// <para>
/// A cell is right when the migration is scaffolded and applies, the catalog is the one the same
/// model gives a new database, and an object that refuses a row refuses the rows the new
/// database's refuses. The package has no probe for the verifier. Nothing is said about a cell by
/// hand: neither which there are, nor what each has to come to.
/// </para>
/// <para>
/// A rebuild that was not needed leaves the same database, so no cell shows one. That a migration
/// asks for no more than the same in two steps is <c>ImpactGridTests</c>', which needs no server.
/// </para>
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ImpactGridLiveTests
{
    // Two databases each.
    private const int Workers = 5;

    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public void Every_change_alone_leaves_what_a_new_database_has()
        => Run([.. ImpactGrid.Cells().Where(cell => cell.Between is null)], atLeast: 100);

    /// <summary>
    /// The rest of the grid, the nightly run's (#814). What a pull request has of it is offline:
    /// <c>ImpactGridTests</c> judges every pair without a server.
    /// </summary>
    [TestMethod]
    [TestCategory("Nightly")]
    public void Every_two_changes_in_one_migration_leave_what_a_new_database_has()
        => Run([.. ImpactGrid.Cells().Where(cell => cell.Between is not null)], atLeast: 1000);

    /// <summary>The control of what a cell compares: on the side the grid starts from, an object that refuses a row does.</summary>
    [TestMethod]
    public void Every_object_that_refuses_a_row_refuses_one_in_a_new_database()
    {
        using var own = new LiveDatabase();
        using var database = own.Open();
        foreach (var declared in ImpactGrid.Objects.Prepend(ImpactGrid.Nothing))
        {
            using var context = ImpactGrid.Of(new ImpactGrid.Side(), declared, database);
            Clear(database);
            Create(context, database);

            var rows = Rows(new ImpactGrid.Side(), database);
            Assert.AreEqual(declared.Refuses, rows.Contains("Msg", StringComparison.Ordinal), $"{declared.Name}: {rows}");
        }
    }

    private enum Verdict
    {
        /// <summary>What a new database has.</summary>
        Same,

        /// <summary>One of the two sides is no model the server takes, so there is no migration to judge.</summary>
        NoModel,

        /// <summary>The migration cannot be scaffolded.</summary>
        Refused,

        /// <summary>The migration does not apply.</summary>
        Fails,

        /// <summary>The migration applies, and the database is another than a new one.</summary>
        Silent,
    }

    private sealed record Result(string Object, string Migration, Verdict Verdict, string Detail)
    {
        public bool IsBad => Verdict is not (Verdict.Same or Verdict.NoModel);

        public override string ToString() => $"{Verdict}\t{Object}\t{Migration}\t{Detail}";
    }

    /// <summary>What a database holds of what is declared, and which rows it refuses.</summary>
    private sealed record State(string Catalog, string Rows);

    private void Run(List<ImpactGrid.Cell> cells, int atLeast)
    {
        Assert.IsGreaterThan(atLeast, cells.Count, "The premise: a grid.");

        var clock = Stopwatch.StartNew();
        ConcurrentBag<Result> results = [];
        ConcurrentQueue<ImpactGrid.Cell> queue = new(cells);

        // What a new database has for a side. Every way back leads to the side the grid starts from.
        ConcurrentDictionary<(string, ImpactGrid.Side), State> created = new();

        Task.WaitAll([.. Enumerable.Range(0, Workers).Select(_ => Task.Factory.StartNew(() =>
        {
            // A connection for each and not one for each statement: a grid would use up the ports
            // of the machine it runs on.
            using LiveDatabase one = new(), other = new();
            using SqlConnection migrated = one.Open(), fresh = other.Open();
            while (queue.TryDequeue(out var cell))
                foreach (var result in Judge(cell, migrated, fresh, created)) results.Add(result);
        }, TaskCreationOptions.LongRunning))]);

        // What fails for the table alone is EF Core's or the server's: a change neither can make.
        var notOurs = results.Where(result => result.Object == ImpactGrid.Nothing.Name && result.Verdict is Verdict.Fails).Select(result => result.Migration).ToHashSet();
        var judged  = results.Where(result => result.Object != ImpactGrid.Nothing.Name && !notOurs.Contains(result.Migration)).ToList();
        var bad     = judged.Where(result => result.IsBad).Select(result => result.ToString()).Order(StringComparer.Ordinal).ToList();

        TestContext.WriteLine($"{cells.Count * 2} cells in {clock.Elapsed.TotalSeconds:0} s: "
            + string.Join(", ", results.GroupBy(result => result.Verdict).OrderBy(group => group.Key).Select(group => $"{group.Count()} {group.Key}")));
        TestContext.WriteLine($"Not possible without a declared object either: {string.Join(", ", notOurs.Order(StringComparer.Ordinal))}");
        foreach (var none in results.Where(result => result.Verdict is Verdict.NoModel).GroupBy(result => (result.Object, Reason: result.Detail[..Math.Min(result.Detail.Length, 34)])))
            TestContext.WriteLine($"No model: {none.Key.Object}, {none.Count()} cells, {none.Key.Reason}");

        Assert.AreEqual(0, bad.Count, $"{bad.Count} of {judged.Count} cells do not leave what a new database has:\n{string.Join("\n", bad.Take(60))}");

        // A cell without a model says nothing, so one must not become many without a word. The
        // server refuses a default on a sparse column (1791), a filter on a computed column (10609)
        // or against a constant of a type that ranks higher (10611), by hand here, since a lambda's
        // is refused at the diff, as such a column is as a clustered key (#559); and a key that can
        // be null is none to EF Core.
        string[] expected = ["Msg 1791 ", "Msg 10609 ", "Msg 10611 ", "SchemaValidationException: ", "InvalidOperationException: The property 'Item.B' cannot be marked as nullable"];
        var unexpected = results.Where(result => result.Verdict is Verdict.NoModel && !expected.Any(known => result.Detail.StartsWith(known, StringComparison.Ordinal))).ToList();
        Assert.AreEqual(0, unexpected.Count, string.Join("\n", unexpected.Take(20)));
    }

    /// <summary>One migration applied, and its way back on the database it left.</summary>
    private static IEnumerable<Result> Judge(ImpactGrid.Cell cell, SqlConnection migrated, SqlConnection fresh, ConcurrentDictionary<(string, ImpactGrid.Side), State> created)
    {
        using var from = ImpactGrid.Of(cell.From, cell.Declared, migrated);
        using var to = ImpactGrid.Of(cell.To, cell.Declared, migrated);

        var wayBack = cell.Changes + " (back)";
        State before, after;
        try
        {
            before = Fresh(cell.From, from);
            after = Fresh(cell.To, to);
        }
        catch (Exception refused) when (refused is SqlException or InvalidOperationException)
        {
            return [Of(cell.Changes, Verdict.NoModel, FirstLine(refused)), Of(wayBack, Verdict.NoModel, FirstLine(refused))];
        }

        Clear(migrated);
        Create(from, migrated);
        var there = Migrated(from.Relational(), to, cell.To, after);

        if (there.Verdict is not Verdict.Same)
        {
            Clear(migrated);
            Create(to, migrated);
        }

        var back = Migrated(to.Relational(), from, cell.From, before);
        return [Of(cell.Changes, there.Verdict, there.Detail), Of(wayBack, back.Verdict, back.Detail)];

        Result Of(string migration, Verdict verdict, string detail) => new(cell.Declared.Name, migration, verdict, detail);

        State Fresh(ImpactGrid.Side side, ImpactGrid.Context context) => created.GetOrAdd((cell.Declared.Name, side), _ =>
        {
            Clear(fresh);
            Create(context, fresh);
            return new State(Catalog(fresh), Rows(side, fresh));
        });

        (Verdict Verdict, string Detail) Migrated(IRelationalModel source, ImpactGrid.Context target, ImpactGrid.Side side, State wanted)
        {
            IReadOnlyList<MigrationOperation> operations;
            try
            {
                operations = target.GetService<IMigrationsModelDiffer>().GetDifferences(source, target.Relational());
            }
            catch (InvalidOperationException refused)
            {
                return (Verdict.Refused, FirstLine(refused));
            }

            var shape = " <<< " + string.Join(" ; ", operations.Select(operation
                => operation is SqlOperation sql ? sql.Sql.ReplaceLineEndings(" ").Trim() : operation.GetType().Name.Replace("Operation", "", StringComparison.Ordinal)));
            try
            {
                Execute(target, operations, migrated);
            }
            catch (Exception failed) when (failed is SqlException or NotSupportedException)
            {
                return (Verdict.Fails, FirstLine(failed) + shape);
            }

            var has = new State(Catalog(migrated), Rows(side, migrated));
            return has == wanted ? (Verdict.Same, shape) : (Verdict.Silent, $"has {has}, a new database {wanted}" + shape);
        }
    }

    private static string FirstLine(Exception thrown)
        => thrown is SqlException refused ? $"Msg {refused.Number} {refused.Message.ReplaceLineEndings(" ")}" : $"{thrown.GetType().Name}: {thrown.Message.Split('\n')[0]}";

    /// <summary>What the differ scaffolds for a new database, which is what <c>EnsureCreated()</c> runs.</summary>
    private static void Create(ImpactGrid.Context context, SqlConnection connection)
        => Execute(context, context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()), connection);

    // As the migrator does: a transaction for what runs in one, and none for what does not.
    private static void Execute(ImpactGrid.Context context, IReadOnlyList<MigrationOperation> operations, SqlConnection connection)
    {
        SqlTransaction? transaction = null;
        try
        {
            foreach (var command in context.GetService<IMigrationsSqlGenerator>().Generate(operations, context.GetService<IDesignTimeModel>().Model))
            {
                if (command.TransactionSuppressed)
                {
                    transaction?.Commit();
                    transaction?.Dispose();
                    transaction = null;
                }
                else
                {
                    transaction ??= connection.BeginTransaction();
                }

                using var statement = new SqlCommand(command.CommandText, connection, transaction);
                statement.ExecuteNonQuery();
            }

            transaction?.Commit();
        }
        finally
        {
            transaction?.Dispose();
        }
    }

    /// <summary>The database as it was made.</summary>
    private static void Clear(SqlConnection connection) => connection.Execute(
        """
        DECLARE @sql nvarchar(max) = N'';
        SELECT @sql += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N' SET (SYSTEM_VERSIONING = OFF);' FROM sys.tables WHERE temporal_type = 2;
        SELECT @sql += N'DROP TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.tables;
        SELECT @sql += N'DROP SCHEMA elsewhere;' FROM sys.schemas WHERE name = N'elsewhere';
        EXEC(@sql);
        """);

    /// <summary>Every index, a key's among them, as the catalog has it.</summary>
    private static string Catalog(SqlConnection connection) => "[" + string.Join(" & ", LiveDatabase.Indexes(connection)) + "]";

    /// <summary>What becomes of two equal rows and of two that differ in case alone, which is what a collation decides: the number each is refused with, or that it is taken.</summary>
    private static string Rows(ImpactGrid.Side side, SqlConnection connection)
    {
        List<(string Column, string Value)> values = [(side.B.Name, "N'x'"), (side.N.Name, "7")];
        if (side.A is { Dropped: false, Computed: null }) values.Add((side.A.Name, "N'x'"));

        var table  = $"[{side.Schema ?? "dbo"}].[{side.Table}]";
        var insert = $"INSERT INTO {table} ([Id], {string.Join(", ", values.Select(value => $"[{value.Column}]"))}) VALUES ({Row(1, "N'x'")}), ";

        return $"equal rows {Outcome($"{insert}({Row(2, "N'x'")})")}, rows of another case {Outcome($"{insert}({Row(2, "N'X'")})")}";

        string Row(int id, string x) => $"{id}, {string.Join(", ", values.Select(value => value.Value == "7" ? "7" : x))}";

        string Outcome(string statement)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                using var command = new SqlCommand(statement, connection, transaction);
                command.ExecuteNonQuery();
                return "taken";
            }
            catch (SqlException refused)
            {
                return $"Msg {refused.Number}";
            }
        }
    }
}
