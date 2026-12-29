using System.Collections.Concurrent;
using System.Diagnostics;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// What a migration leaves is what a new database has, for every object the package declares, under
/// every change EF Core makes to what the object reads and under every two of them in one
/// migration, there and back (<see cref="ImpactGrid" />, issue 552).
/// </summary>
/// <remarks>
/// <para>
/// A cell is right when the migration is scaffolded and applies, the catalog is the one the same
/// model gives a new database, the verifier says so too, and an object that refuses a row refuses
/// the rows the new database's refuses. Nothing is said about a cell by hand: neither which there
/// are, nor what each has to come to.
/// </para>
/// <para>
/// The impact tables had been held by chosen cases, a change at a time. What went wrong were two
/// changes in one migration, where one operation names a column as it was and the other as it will
/// be (issues 516 and 533), and one of them left a unique index that took what it had to refuse.
/// </para>
/// </remarks>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class ImpactGridLiveTests
{
    // Two databases each. Sixteen workers ran a server as it is installed out of the memory it
    // has for locks (53200), which read as a model the server does not take.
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
            Assert.AreEqual(declared.Refuses, rows.Contains("23", StringComparison.Ordinal), $"{declared.Name}: {rows}");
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

        /// <summary>The database is what a new one is, and the verifier says it is not.</summary>
        Verifier,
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
            using NpgsqlConnection migrated = one.Open(), fresh = other.Open();
            while (queue.TryDequeue(out var cell))
                foreach (var result in Judge(cell, migrated, fresh, created)) results.Add(result);
        }, TaskCreationOptions.LongRunning))]);

        // The table alone is the control. EF Core and Npgsql make every change of the grid but one,
        // the move back to the default schema, which Npgsql writes no statement for and SchemaKit
        // writes under a declared object (#544). So nothing excuses a cell of a declared object.
        var control = results.Where(result => result.Object == ImpactGrid.Nothing.Name && result.IsBad).Select(result => result.Migration).ToList();
        var judged  = results.Where(result => result.Object != ImpactGrid.Nothing.Name).ToList();
        var bad     = judged.Where(result => result.IsBad).Select(result => result.ToString()).Order(StringComparer.Ordinal).ToList();

        TestContext.WriteLine($"{cells.Count * 2} cells in {clock.Elapsed.TotalSeconds:0} s: "
            + string.Join(", ", results.GroupBy(result => result.Verdict).OrderBy(group => group.Key).Select(group => $"{group.Count()} {group.Key}")));
        TestContext.WriteLine($"The table alone is left elsewhere: {string.Join(", ", control.Order(StringComparer.Ordinal))}");
        foreach (var none in results.Where(result => result.Verdict is Verdict.NoModel).GroupBy(result => (result.Object, Reason: result.Detail[..Math.Min(result.Detail.Length, 34)])))
            TestContext.WriteLine($"No model: {none.Key.Object}, {none.Count()} cells, {none.Key.Reason}");

        Assert.AreEqual(0, bad.Count, $"{bad.Count} of {judged.Count} cells do not leave what a new database has:\n{string.Join("\n", bad.Take(60))}");

        var unexplained = control.Where(migration => !((migration.Contains("from unsaid", StringComparison.Ordinal) || migration.Contains("t:default schema", StringComparison.Ordinal)) && migration.EndsWith("(back)", StringComparison.Ordinal))).ToList();
        Assert.AreEqual(0, unexplained.Count, string.Join("\n", unexplained));

        // A cell without a model says nothing, so one must not become many without a word: the
        // package refuses the model for what is in it (#560), and the server refuses none.
        var unexpected = results.Where(result => result.Verdict is Verdict.NoModel && !result.Detail.StartsWith("SK4006: ", StringComparison.Ordinal)).ToList();
        Assert.AreEqual(0, unexpected.Count, string.Join("\n", unexpected.Take(20)));
    }

    /// <summary>One migration applied, and its way back on the database it left.</summary>
    private static IEnumerable<Result> Judge(ImpactGrid.Cell cell, NpgsqlConnection migrated, NpgsqlConnection fresh, ConcurrentDictionary<(string, ImpactGrid.Side), State> created)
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
        catch (Exception refused) when (refused is PostgresException or SchemaValidationException)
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
            catch (PostgresException failed)
            {
                return (Verdict.Fails, FirstLine(failed) + shape);
            }

            var has = new State(Catalog(migrated), Rows(side, migrated));
            if (has != wanted) return (Verdict.Silent, $"has {has}, a new database {wanted}" + shape);

            var report = target.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            return report.IsClean ? (Verdict.Same, shape) : (Verdict.Verifier, string.Join(" & ", report.NotPresent) + shape);
        }
    }

    private static string FirstLine(Exception thrown)
        => thrown is SchemaValidationException own ? string.Join(" ", own.Diagnostics.Select(finding => finding.Message))
            : thrown is PostgresException refused ? $"{refused.SqlState} {refused.MessageText}" : $"{thrown.GetType().Name}: {thrown.Message.Split('\n')[0]}";

    /// <summary>What the differ scaffolds for a new database, which is what <c>EnsureCreated()</c> runs.</summary>
    private static void Create(ImpactGrid.Context context, NpgsqlConnection connection)
        => Execute(context, context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()), connection);

    // As the migrator does: a transaction for what runs in one, and none for what does not.
    private static void Execute(ImpactGrid.Context context, IReadOnlyList<MigrationOperation> operations, NpgsqlConnection connection)
    {
        NpgsqlTransaction? transaction = null;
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

                using var statement = new NpgsqlCommand(command.CommandText, connection, transaction);
                statement.ExecuteNonQuery();
            }

            transaction?.Commit();
        }
        finally
        {
            transaction?.Dispose();
        }
    }

    /// <summary>
    /// The database as it was made, but for the extensions, which take longer to create than
    /// everything a cell does. Both models of a cell declare them.
    /// </summary>
    private static void Clear(NpgsqlConnection connection) => connection.Execute(
        """
        DROP SCHEMA IF EXISTS elsewhere CASCADE;
        DO $$
        DECLARE made regclass;
        BEGIN
            FOR made IN SELECT oid::regclass FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relkind = 'r' LOOP
                EXECUTE 'DROP TABLE ' || made || ' CASCADE';
            END LOOP;
        END $$;
        DROP FUNCTION IF EXISTS public.codometis_row_constraint();
        """);

    /// <summary>Every index but a primary key's, every exclusion constraint and every trigger, as the server writes them.</summary>
    private static string Catalog(NpgsqlConnection connection)
    {
        return "[" + string.Join(" & ", connection.Column(
            """
            SELECT n.nspname || '.' || t.relname || ' | ' || pg_get_indexdef(i.indexrelid) || CASE WHEN i.indisvalid THEN '' ELSE ' INVALID' END
            FROM pg_index i JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE NOT i.indisprimary AND n.nspname IN ('public', 'elsewhere')
            UNION ALL
            SELECT 'constraint ' || c.conrelid::regclass::text || ' | ' || c.conname || ' | ' || pg_get_constraintdef(c.oid) FROM pg_constraint c WHERE c.contype = 'x'
            UNION ALL
            SELECT 'trigger ' || g.tgenabled::text || ' ' || pg_get_triggerdef(g.oid) FROM pg_trigger g WHERE NOT g.tgisinternal
            ORDER BY 1
            """)) + "]";
    }

    /// <summary>
    /// What becomes of two equal rows, of two that differ in case alone, which is what a column's
    /// type decides, and of a delete: the error each is refused with, or that it is taken.
    /// </summary>
    private static string Rows(ImpactGrid.Side side, NpgsqlConnection connection)
    {
        List<(string Column, string Value)> values = [(side.B.Name, "'x'"), (side.N.Name, "7"), (side.R.Name, "'[2026-01-01,2026-02-01)'"), (side.G.Name, "'{x}'"), (side.DocName, """'{"Title":"x","Rank":1}'""")];
        if (side.A is { Dropped: false, Computed: null }) values.Add((side.A.Name, "'x'"));

        var table  = ((side.Schema ?? side.DefaultSchema) is { } schema ? $"\"{schema}\"." : "") + $"\"{side.Table}\"";
        var insert = $"INSERT INTO {table} ({string.Join(", ", values.Select(value => $"\"{value.Column}\""))}) VALUES ({string.Join(", ", values.Select(value => value.Value))})";
        var upper  = $"({string.Join(", ", values.Select(value => value.Value == "'x'" ? "'X'" : value.Value))})";

        return $"equal rows {Outcome($"{insert}, ({string.Join(", ", values.Select(value => value.Value))})")}, rows of another case {Outcome($"{insert}, {upper}")}, a delete {Outcome($"{insert}; DELETE FROM {table};")}";

        string Outcome(string statement)
        {
            using var transaction = connection.BeginTransaction();
            try
            {
                using var command = new NpgsqlCommand(statement, connection, transaction);
                command.ExecuteNonQuery();
                return "taken";
            }
            catch (PostgresException refused)
            {
                return refused.SqlState;
            }
        }
    }
}
