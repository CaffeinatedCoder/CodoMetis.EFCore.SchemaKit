using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// What Npgsql's generator does with an operation is the package's dialect's to say (#116, #198),
/// and each of its rules is held here against the generator itself: a patch of the provider that
/// changes the SQL fails this before a consumer's migration meets it.
/// </summary>
[TestClass]
public sealed class NpgsqlOperationEffectTests
{
    private static (OperationEffect Effect, string Sql) Asked(MigrationOperation operation)
    {
        using var context = Contexts.Of<Models.Scheduling>();

        // Asked first, as the planner asks at diff time: Npgsql's generator rewrites the operation
        // it is handed (it turns the tsvector annotations into a computation).
        var effect = context.GetService<ISchemaDialect>().EffectOf(operation);
        var sql = string.Join("\n", context.GetService<IMigrationsSqlGenerator>()
            .Generate([operation], context.GetService<IDesignTimeModel>().Model)
            .Select(command => command.CommandText));
        return (effect, sql);
    }

    private static AlterColumnOperation Alter(Action<AlterColumnOperation>? now = null, Action<AddColumnOperation>? before = null)
    {
        var old = new AddColumnOperation { ClrType = typeof(string), IsNullable = false };
        before?.Invoke(old);
        var alter = new AlterColumnOperation { Table = "role_grants", Name = "Note", ClrType = typeof(string), IsNullable = false, OldColumn = old };
        now?.Invoke(alter);
        return alter;
    }

    private static void Vector(ColumnOperation column, params string[] over)
    {
        column.ColumnType = "tsvector";
        column.AddAnnotation("Npgsql:TsVectorConfig", "english");
        column.AddAnnotation("Npgsql:TsVectorProperties", over);
    }

    public static IEnumerable<object[]> Alterations =>
    [
        ["becomes a generated tsvector", Alter(now: a => Vector(a, "Id"))],
        ["a tsvector over other columns", Alter(now: a => Vector(a, "Id"), before: a => Vector(a, "RoleId"))],
        ["a tsvector as it was", Alter(now: a => { Vector(a, "Id"); a.IsNullable = true; }, before: a => Vector(a, "Id"))],
        ["becomes computed", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; })],
        ["stops being computed", Alter(before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; })],
        ["computed otherwise", Alter(now: a => { a.ComputedColumnSql = "'y'"; a.IsStored = true; }, before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; })],
        ["computed the same", Alter(now: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; a.IsNullable = true; }, before: a => { a.ComputedColumnSql = "'x'"; a.IsStored = true; })],
        ["another type", Alter(now: a => a.ColumnType = "character varying(50)")],
        ["nullable", Alter(now: a => a.IsNullable = true)],
        ["a default", Alter(now: a => a.DefaultValue = "x")],
        ["a default by SQL", Alter(now: a => a.DefaultValueSql = "'x'")],
        ["a comment", Alter(now: a => a.Comment = "c")],
        ["a collation", Alter(now: a => a.Collation = "C")],
    ];

    /// <summary>
    /// Which alterations Npgsql writes as <c>DROP COLUMN</c> and <c>ADD COLUMN</c>: where it drops
    /// the column, PostgreSQL drops an index and an exclusion constraint with it without a word,
    /// and the dialect has to have said a dropped column. Both rules are the dialect's: the
    /// generated <c>tsvector</c>, and the computed column (#116, #377).
    /// </summary>
    /// <remarks>
    /// The rule is asked by itself as well, <c>NpgsqlSchemaDialect.DroppedAndAdded</c>. The
    /// kernel's own dialect reads a changed computation as a dropped column too, as its default
    /// for a provider nobody measured
    /// (<c>The_kernels_reading_of_a_changed_computation_is_what_the_measured_generators_write</c>),
    /// so the dialect's answer for those rows would be the same without the package's rule.
    /// Asked by itself, the rule fails here when it loses the computation, and the package does
    /// not rest on a default the kernel may change.
    /// </remarks>
    [TestMethod, DynamicData(nameof(Alterations))]
    public void The_dialect_says_a_dropped_column_where_the_generator_drops_one(string what, AlterColumnOperation operation)
    {
        // Before the generator has seen the operation, which it rewrites.
        var own = NpgsqlSchemaDialect.DroppedAndAdded(operation);

        var (effect, sql) = Asked(operation);
        Assert.AreEqual(sql.Contains("DROP COLUMN", StringComparison.Ordinal), own, $"The package's rule by itself, {what}:\n{sql}");

        var change = ((OperationEffect.Changes)effect).List.Single();
        Assert.AreEqual(sql.Contains("DROP COLUMN", StringComparison.Ordinal), change is BaseChange.ColumnDropped, $"{what}:\n{sql}");
        Assert.IsTrue(change is BaseChange.ColumnDropped or BaseChange.ColumnAltered, what);
    }

    /// <summary>
    /// A table that moves into a schema is moved by a statement, and so is one that moves to a
    /// schema the operation names. For one that moves back to the default schema, which the
    /// operation says as no schema, the generator writes no move (#105), and the dialect writes the
    /// one it leaves out, for the name the table has by then (#544). A table already in the default
    /// schema under its name is where it is to be, and that is no move to write.
    /// </summary>
    /// <remarks>
    /// The move is in the generator's SQL exactly where the dialect has nothing to add. When Npgsql
    /// begins to write the move back itself, this fails, and the dialect's statement goes.
    /// </remarks>
    [TestMethod]
    public void The_dialect_writes_the_move_back_to_the_default_schema_where_the_generator_writes_none()
    {
        AssertMoves(from: null, to: "grants", npgsql: "ALTER TABLE role_grants SET SCHEMA grants;", dialect: null);
        AssertMoves(from: "grants", to: "public", npgsql: "ALTER TABLE grants.role_grants SET SCHEMA public;", dialect: null);
        AssertMoves(from: "grants", to: null, npgsql: null, dialect: "ALTER TABLE IF EXISTS grants.role_grants SET SCHEMA public;");
        AssertMoves(from: "grants", to: null, npgsql: null, dialect: "ALTER TABLE IF EXISTS grants.role_holdings SET SCHEMA public;", name: "role_holdings");
        AssertMoves(from: "public", to: null, npgsql: null, dialect: null);

        static void AssertMoves(string? from, string? to, string? npgsql, string? dialect, string name = "role_grants")
        {
            RenameTableOperation move = new() { Name = "role_grants", Schema = from, NewName = name, NewSchema = to };
            var (effect, written) = Asked(move);

            Assert.IsInstanceOfType<BaseChange.TableMoved>(((OperationEffect.Changes)effect).List[^1]);
            if (npgsql is null) Assert.IsFalse(written.Contains("SET SCHEMA", StringComparison.Ordinal), $"Npgsql writes the move back: the dialect's own statement can go.\n{written}");
            else StringAssert.Contains(written, npgsql);
            CollectionAssert.AreEqual(dialect is null ? [] : new[] { dialect }, Completed(move));
        }
    }

    private static List<string> Completed(MigrationOperation operation)
    {
        using var context = Contexts.Of<Models.Scheduling>();
        return Completions.Of(context.GetService<ISchemaDialect>(), operation);
    }

    /// <summary>Every operation type Npgsql brings is answered: one it gains fails this before a consumer's migration is refused for it.</summary>
    [TestMethod]
    public void Every_operation_type_of_Npgsql_is_described()
    {
        using var context = Contexts.Of<Models.Scheduling>();
        var dialect = context.GetService<ISchemaDialect>();

        var types = typeof(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(MigrationOperation).IsAssignableFrom(type))
            .ToList();

        Assert.IsTrue(types.Count >= 2, "Npgsql's operation types were not found.");
        foreach (var type in types)
            Assert.IsNotInstanceOfType<OperationEffect.Unknown>(dialect.EffectOf((MigrationOperation)Activator.CreateInstance(type)!), type.FullName);
    }

    /// <summary>
    /// The planner puts the statement right behind the rename where an object is on the table,
    /// whichever of the two models declares it: the object would be kept or created where the table
    /// is not. A table nothing is declared on stays Npgsql's, as it is without SchemaKit.
    /// </summary>
    [TestMethod]
    public void A_move_back_is_written_under_an_object_of_the_table_and_no_other()
    {
        const string move = "ALTER TABLE IF EXISTS grants.role_grants SET SCHEMA public;";

        CollectionAssert.AreEqual(new[] { nameof(RenameTableOperation), move }, Contexts.Diff<Models.SchedulingMoved, Models.Scheduling>().Shape());
        CollectionAssert.AreEqual(new[] { nameof(RenameTableOperation) }, Contexts.Diff<Models.GrantsMovedUndeclared, Models.GrantsUndeclared>().Shape());

        var declared = Contexts.Diff<Models.GrantsMovedUndeclared, Models.Scheduling>().Shape();
        CollectionAssert.AreEqual(new[] { nameof(RenameTableOperation), move }, declared.SkipWhile(statement => statement.StartsWith("CREATE EXTENSION", StringComparison.Ordinal)).Take(2).ToList());
        StringAssert.StartsWith(declared[^1], "ALTER TABLE role_grants ADD CONSTRAINT");

        var dropped = Contexts.Diff<Models.SchedulingMoved, Models.GrantsUndeclared>().Shape();
        CollectionAssert.AreEqual(new[] { nameof(RenameTableOperation), move }, dropped.Skip(1).ToList());
        StringAssert.StartsWith(dropped[0], "ALTER TABLE grants.role_grants DROP CONSTRAINT");

        // With the default schema named Npgsql writes the move, and taking the name off again is none.
        CollectionAssert.AreEqual(
            new[] { nameof(EnsureSchemaOperation), nameof(RenameTableOperation) },
            Contexts.Diff<Models.SchedulingMoved, Models.SchedulingInPublic>().Shape());
        CollectionAssert.AreEqual(new[] { nameof(RenameTableOperation) }, Contexts.Diff<Models.SchedulingInPublic, Models.Scheduling>().Shape());
    }
}
