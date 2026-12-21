using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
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
/// The row guard's function on a live server (#446): what each path that creates it leaves, what
/// a guard that calls it refuses, what the verifier says of it, and what the server does where
/// SchemaKit writes nothing of its own: a collision, a drop under a trigger, a move under one.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgRowConstraintFunctionLiveTests
{
    private const string Body = PgRowConstraintFunctionContributor.Body;

    /// <summary>Every routine of the function's name: its schema, its arguments, what it returns and its language.</summary>
    private static List<string> Functions(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column(
            """
            SELECT n.nspname || '.' || p.proname || '(' || pg_get_function_identity_arguments(p.oid) || ') ' || coalesce(pg_get_function_result(p.oid), 'procedure') || ' ' || l.lanname
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            JOIN pg_language l ON l.oid = p.prolang
            WHERE p.proname = 'codometis_row_constraint'
            ORDER BY 1
            """);
    }

    private static string Source(LiveDatabase database, string schema)
    {
        using var connection = database.Open();
        return connection.Column($"SELECT p.prosrc FROM pg_proc p JOIN pg_namespace n ON n.oid = p.pronamespace WHERE p.proname = 'codometis_row_constraint' AND p.pronargs = 0 AND n.nspname = '{schema}'").Single();
    }

    private static void InsertTicket(LiveDatabase database, string table = "tickets") => database.Execute($"""INSERT INTO {table} ("Status") VALUES ('open')""");

    /// <summary>The server's refusal of a statement, wherever EF Core or Npgsql wrapped it.</summary>
    private static PostgresException Refusal(Action action)
    {
        var thrown = Assert.Throws<Exception>(action);
        for (Exception? at = thrown; at is not null; at = at.InnerException)
            if (at is PostgresException refused) return refused;

        Assert.Fail($"No refusal of the server's:\n{thrown}");
        return null!;
    }

    private static PostgresException Refused(LiveDatabase database, string sql) => Refusal(() => database.Execute(sql));

    private static void AssertTheGuardRefuses(LiveDatabase database, string table, string schema, string trigger)
    {
        var refusal = Refused(database, $"DELETE FROM {schema}.{table}");

        Assert.AreEqual(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.AreEqual(trigger, refusal.ConstraintName);
        Assert.AreEqual(table, refusal.TableName);
        Assert.AreEqual(schema, refusal.SchemaName);
        Assert.AreEqual($"DELETE on table {table} violates row constraint {trigger}", refusal.MessageText);
    }

    // ---- created, enforced, dropped ------------------------------------------------------------

    /// <summary>
    /// The function is created, a guard that calls it refuses a delete with its own name, the
    /// table's and the schema's, and both are dropped: the guard first, then the function.
    /// <see cref="LiveDatabase" /> asks the verifier after each migration, and it calls the
    /// database clean.
    /// </summary>
    [TestMethod]
    public void The_function_is_created_a_guard_that_calls_it_refuses_with_its_name_and_both_are_dropped()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.Guarded>();

        CollectionAssert.AreEqual(new[] { "public.codometis_row_constraint() trigger plpgsql" }, Functions(database));
        Assert.AreEqual(Body, Source(database, "public"));

        InsertTicket(database);
        AssertTheGuardRefuses(database, "tickets", "public", "rc_tickets");

        database.Migrate<RowConstraintModels.Guarded, RowConstraintModels.GuardedBare>();
        Assert.IsEmpty(Functions(database));
        database.Execute("DELETE FROM tickets");

        database.Migrate<RowConstraintModels.GuardedBare, RowConstraintModels.Guarded>();
        InsertTicket(database);
        AssertTheGuardRefuses(database, "tickets", "public", "rc_tickets");
    }

    /// <summary><c>EnsureCreated()</c> builds the function a migration builds.</summary>
    [TestMethod]
    public void EnsureCreated_builds_the_function_a_migration_builds()
    {
        using var migrated = new LiveDatabase();
        using var created = new LiveDatabase();
        migrated.Create<RowConstraintModels.Guarded>();
        using (var context = Contexts.Of<RowConstraintModels.Guarded>(created.ConnectionString))
            Assert.IsTrue(context.Database.EnsureCreated());

        CollectionAssert.AreEqual(Functions(migrated), Functions(created));
        Assert.AreEqual(Body, Source(created, "public"));
        InsertTicket(created);
        AssertTheGuardRefuses(created, "tickets", "public", "rc_tickets");
    }

    // ---- the three paths -----------------------------------------------------------------------

    private static void Run(LiveDatabase database, string script)
    {
        using var connection = database.Open();
        foreach (var statement in Regex.Split(script, @"\r?\n\s*\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0))
            connection.Execute(statement);
    }

    private static string Script(MigrationsSqlGenerationOptions options)
    {
        using var context = GuardedSteps.Of();
        return context.GetService<IMigrator>().GenerateScript(options: options);
    }

    private static void AssertTheGuardsFunctionIsPresent(LiveDatabase database, string path)
    {
        Assert.AreEqual(Body, Source(database, "public"), path);

        using var context = GuardedSteps.Of(database.ConnectionString);
        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, $"{path}:\n{report}");
        Assert.IsNull(report.Objects.Single(o => o.Owner == PgRowConstraintFunction.OwnerId).EntityType, path);

        InsertTicket(database);
        AssertTheGuardRefuses(database, "tickets", "public", "rc_tickets");
    }

    /// <summary>
    /// The idempotent script indents every line of a statement, and PostgreSQL keeps a body as it
    /// was sent (spike D): the body is one line, so <c>prosrc</c> is the package's text after the
    /// migrator's commands (which a bundle runs), after the plain script, and after the
    /// idempotent script applied twice, and the verifier calls each <c>Present</c>.
    /// </summary>
    [TestMethod]
    public void Every_path_leaves_the_body_the_package_writes_and_the_verifier_calls_it_present()
    {
        using (var commands = new LiveDatabase())
        {
            using (var context = GuardedSteps.Of(commands.ConnectionString))
                context.Database.Migrate();
            AssertTheGuardsFunctionIsPresent(commands, "the migrator's commands");
        }

        using (var plain = new LiveDatabase())
        {
            Run(plain, Script(MigrationsSqlGenerationOptions.Default));
            AssertTheGuardsFunctionIsPresent(plain, "the plain script");
        }

        using (var idempotent = new LiveDatabase())
        {
            var script = Script(MigrationsSqlGenerationOptions.Idempotent);
            Run(idempotent, script);
            Run(idempotent, script);
            AssertTheGuardsFunctionIsPresent(idempotent, "the idempotent script, applied twice");
        }
    }

    // ---- one object in each schema -------------------------------------------------------------

    /// <summary>
    /// Under TPC with tables in two schemas, the function is one in each schema, and each table's
    /// guard calls its own schema's: the error names the table and the schema it was raised in.
    /// </summary>
    [TestMethod]
    public void Under_TPC_in_two_schemas_each_schema_has_its_function_and_each_guard_refuses()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.GuardedTwoSchemas>();

        CollectionAssert.AreEqual(
            new[] { "audit.codometis_row_constraint() trigger plpgsql", "billing.codometis_row_constraint() trigger plpgsql" },
            Functions(database));

        database.Execute("""INSERT INTO billing.fees ("Id", "Cents") VALUES (1, 100)""");
        database.Execute("""INSERT INTO audit.fines ("Id", "Cents") VALUES (2, 200)""");
        var fee = Refused(database, "DELETE FROM billing.fees");
        Assert.AreEqual(("rc_fees", "fees", "billing"), (fee.ConstraintName, fee.TableName, fee.SchemaName));
        var fine = Refused(database, "DELETE FROM audit.fines");
        Assert.AreEqual(("rc_fines", "fines", "audit"), (fine.ConstraintName, fine.TableName, fine.SchemaName));

        database.Migrate<RowConstraintModels.GuardedTwoSchemas, RowConstraintModels.GuardedChargesAlone>();
        Assert.IsEmpty(Functions(database));
    }

    /// <summary>
    /// A model whose default schema changes moves the function with its table, in place: the
    /// schema EF Core ensures in the same migration is there by then, since a statement in place
    /// runs after EF Core's operations. Both ways.
    /// </summary>
    [TestMethod]
    public void A_function_without_a_schema_moves_with_the_models_default_schema_both_ways()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.DefaultPublic>();
        var oid = Oid(database);

        database.Migrate<RowConstraintModels.DefaultPublic, RowConstraintModels.DefaultLedger>();
        CollectionAssert.AreEqual(new[] { "ledger.codometis_row_constraint() trigger plpgsql" }, Functions(database));
        Assert.AreEqual(oid, Oid(database), "moved, not created again");

        database.Migrate<RowConstraintModels.DefaultLedger, RowConstraintModels.DefaultPublic>();
        CollectionAssert.AreEqual(new[] { "public.codometis_row_constraint() trigger plpgsql" }, Functions(database));
        Assert.AreEqual(oid, Oid(database));
    }

    private static string Oid(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column("SELECT oid::text FROM pg_proc WHERE proname = 'codometis_row_constraint'").Single();
    }

    /// <summary>
    /// A record for #47 and #384, which own the guard's trigger: a trigger names its function by
    /// its object id, so the server's trigger follows the move and raises from the function in
    /// its new schema. A declared trigger names the function's schema too, and that is the
    /// trigger's descriptor to answer for. Here the trigger is written by hand.
    /// </summary>
    [TestMethod]
    public void A_trigger_follows_its_function_to_another_schema_on_the_server()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.DefaultPublic>();
        database.Execute("CREATE TRIGGER rc_by_hand BEFORE DELETE ON public.tickets FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint()");

        database.Migrate<RowConstraintModels.DefaultPublic, RowConstraintModels.DefaultLedger>();

        using (var connection = database.Open())
            CollectionAssert.AreEqual(
                new[] { "ledger.codometis_row_constraint" },
                connection.Column("SELECT n.nspname || '.' || p.proname FROM pg_trigger g JOIN pg_proc p ON p.oid = g.tgfoid JOIN pg_namespace n ON n.oid = p.pronamespace WHERE g.tgname = 'rc_by_hand'"));

        InsertTicket(database, "ledger.tickets");
        AssertTheGuardRefuses(database, "tickets", "ledger", "rc_by_hand");
    }

    /// <summary>The trigger's first argument is the message, as the page says.</summary>
    [TestMethod]
    public void A_triggers_first_argument_is_the_message()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();
        database.Execute("CREATE TRIGGER rc_kept BEFORE DELETE ON public.tickets FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint('Paid tickets are kept.')");
        InsertTicket(database);

        var refusal = Refused(database, "DELETE FROM tickets");

        Assert.AreEqual(PostgresErrorCodes.CheckViolation, refusal.SqlState);
        Assert.AreEqual("rc_kept", refusal.ConstraintName);
        Assert.AreEqual("Paid tickets are kept.", refusal.MessageText);
    }

    // ---- what the server refuses ---------------------------------------------------------------

    /// <summary>
    /// A plain <c>CREATE FUNCTION</c>: a second context on the same database that declares the
    /// function in the same schema fails at apply (42723) and replaces nothing. Each context
    /// declares it in a schema of its own.
    /// </summary>
    [TestMethod]
    public void A_second_create_in_the_same_schema_fails_and_the_first_function_stays()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();
        var oid = Oid(database);

        // A second migration whose one statement is the function's create, as another context's
        // on the same database would be: every context of these tests maps the same tables, so
        // the second one's own tables would collide first (42P07).
        var refusal = Refusal(() => database.Migrate<RowConstraintModels.Bare, RowConstraintModels.InTheDefaultSchema>());

        Assert.AreEqual(PostgresErrorCodes.DuplicateFunction, refusal.SqlState);
        Assert.AreEqual(oid, Oid(database));
        Assert.AreEqual(Body, Source(database, "public"));
    }

    /// <summary>
    /// A function of the name with another body is not the package's: the migration fails at
    /// apply and leaves it as it was, and the verifier says <c>Different</c> for it, with the body
    /// named. 5.x's design adopted any such function without a word.
    /// </summary>
    [TestMethod]
    public void A_function_of_the_name_with_another_body_fails_the_create_and_is_kept()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN OLD; END$$");

        var refusal = Refusal(() => database.Create<RowConstraintModels.InTheDefaultSchema>());

        Assert.AreEqual(PostgresErrorCodes.DuplicateFunction, refusal.SqlState);
        Assert.AreEqual("BEGIN RETURN OLD; END", Source(database, "public"));
    }

    /// <summary>
    /// A record for #384: the drop names no <c>CASCADE</c>, so while a trigger calls the function
    /// the server refuses it (2BP01), and the migration fails and keeps both. The trigger here is
    /// written by hand.
    /// </summary>
    [TestMethod]
    public void A_drop_while_a_trigger_calls_the_function_is_refused_by_the_server()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();
        database.Execute("CREATE TRIGGER rc_by_hand BEFORE DELETE ON public.tickets FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint()");

        var refusal = Refusal(() => database.Migrate<RowConstraintModels.InTheDefaultSchema, RowConstraintModels.Bare>());

        Assert.AreEqual(PostgresErrorCodes.DependentObjectsStillExist, refusal.SqlState);
        CollectionAssert.AreEqual(new[] { "public.codometis_row_constraint() trigger plpgsql" }, Functions(database));
    }

    /// <summary>
    /// The function in a schema no table is in (#115): the migration and the create script create
    /// the schema, and <c>EnsureCreated()</c> does. A line of the consumer's own beside it, which
    /// was the way round the missing one (3F000), is no trouble, and neither is a schema that is
    /// there already.
    /// </summary>
    [TestMethod]
    public void A_function_in_a_schema_no_table_is_in_is_created_with_its_schema()
    {
        string[] expected = ["guards.codometis_row_constraint() trigger plpgsql"];

        using (var migrated = new LiveDatabase())
        {
            migrated.Create<RowConstraintModels.Bare>();
            migrated.Migrate<RowConstraintModels.Bare, RowConstraintModels.InASchemaOfItsOwn>();
            CollectionAssert.AreEqual(expected, Functions(migrated));

            migrated.Migrate<RowConstraintModels.InASchemaOfItsOwn, RowConstraintModels.Bare>();
            Assert.IsEmpty(Functions(migrated));
            migrated.Migrate<RowConstraintModels.Bare, RowConstraintModels.InASchemaOfItsOwn>();
            CollectionAssert.AreEqual(expected, Functions(migrated));
        }

        using (var created = new LiveDatabase())
        using (var context = Contexts.Of<RowConstraintModels.InASchemaOfItsOwn>(created.ConnectionString))
        {
            context.Database.EnsureCreated();
            CollectionAssert.AreEqual(expected, Functions(created));
        }

        using (var scripted = new LiveDatabase())
        using (var context = Contexts.Of<RowConstraintModels.InASchemaOfItsOwn>())
        {
            scripted.Execute(context.Database.GenerateCreateScript());
            CollectionAssert.AreEqual(expected, Functions(scripted));
        }

        using var beside = new LiveDatabase();
        using var own = Contexts.Of<RowConstraintModels.InASchemaOfItsOwn>(beside.ConnectionString);
        IReadOnlyList<MigrationOperation> operations =
            [new EnsureSchemaOperation { Name = "guards" }, .. own.GetService<IMigrationsModelDiffer>().GetDifferences(null, own.Relational())];
        Assert.AreEqual(2, operations.OfType<EnsureSchemaOperation>().Count());
        own.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(
            own.GetService<IMigrationsSqlGenerator>().Generate(operations, own.GetService<IDesignTimeModel>().Model), own.GetService<IRelationalConnection>());
        CollectionAssert.AreEqual(expected, Functions(beside));
    }

    /// <summary>
    /// The server's word for the claim's namespace: a routine of the name without arguments is the
    /// function's, a procedure included (42723); a relation of the name and a routine of the name
    /// with an argument are taken. The second is what a claim without argument types calls a
    /// collision, where the server takes it (<c>Audit:</c> in the contributor).
    /// </summary>
    [TestMethod]
    public void A_routine_of_the_name_without_arguments_collides_and_a_table_or_an_overload_does_not()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();

        Assert.AreEqual(PostgresErrorCodes.DuplicateFunction, Refused(database, "CREATE PROCEDURE public.codometis_row_constraint() LANGUAGE plpgsql AS $$BEGIN END$$").SqlState);

        database.Execute("CREATE TABLE public.codometis_row_constraint (id integer)");
        database.Execute("CREATE FUNCTION public.codometis_row_constraint(integer) RETURNS integer LANGUAGE sql AS $$SELECT 1$$");
        Assert.HasCount(2, Functions(database));
    }

    // ---- the verifier --------------------------------------------------------------------------

    /// <summary>The verifier reports the function as an object of the model: no entity type and no table.</summary>
    [TestMethod]
    public void The_verifier_reports_the_function_with_no_entity_type_and_no_table()
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();

        using var context = Contexts.Of<RowConstraintModels.InTheDefaultSchema>(database.ConnectionString);
        var verified = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().Objects.Single();

        Assert.IsNull(verified.EntityType);
        Assert.IsNull(verified.Table);
        Assert.AreEqual(PgRowConstraintFunction.OwnerId, verified.Owner);
        Assert.AreEqual("function", verified.Kind);
        Assert.IsInstanceOfType<CatalogFinding.Present>(verified.Finding);
    }

    /// <summary>
    /// The function altered or replaced by hand is <c>Different</c>, with each facet that changes
    /// what it does named, or <c>Missing</c>. What does not change it, its estimated cost, leaves
    /// it <c>Present</c>.
    /// </summary>
    [TestMethod]
    [DataRow("CREATE OR REPLACE FUNCTION public.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN OLD; END$$", "body")]
    [DataRow("ALTER FUNCTION public.codometis_row_constraint() STRICT", "strict")]
    [DataRow("ALTER FUNCTION public.codometis_row_constraint() SECURITY DEFINER", "security")]
    [DataRow("ALTER FUNCTION public.codometis_row_constraint() STABLE", "volatility")]
    [DataRow("ALTER FUNCTION public.codometis_row_constraint() SET search_path = public", "settings")]
    [DataRow("DROP FUNCTION public.codometis_row_constraint(); CREATE PROCEDURE public.codometis_row_constraint() LANGUAGE plpgsql AS $$BEGIN END$$", "kind")]
    [DataRow("DROP FUNCTION public.codometis_row_constraint(); CREATE FUNCTION public.codometis_row_constraint() RETURNS void LANGUAGE sql AS $$SELECT$$", "language")]
    [DataRow("DROP FUNCTION public.codometis_row_constraint()", "missing")]
    [DataRow("ALTER FUNCTION public.codometis_row_constraint() COST 5", "present")]
    public void The_function_altered_by_hand_is_reported_with_what_changed(string alteration, string expected)
    {
        using var database = new LiveDatabase();
        database.Create<RowConstraintModels.InTheDefaultSchema>();
        database.Execute(alteration);

        using var context = Contexts.Of<RowConstraintModels.InTheDefaultSchema>(database.ConnectionString);
        var finding = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().Objects.Single().Finding;

        switch (expected)
        {
            case "missing":
                Assert.IsInstanceOfType<CatalogFinding.Missing>(finding);
                break;
            case "present":
                Assert.IsInstanceOfType<CatalogFinding.Present>(finding);
                break;
            default:
                var different = (CatalogFinding.Different)finding;
                Assert.IsTrue(different.Facets.Any(f => f.Facet == expected), finding.ToString());
                break;
        }
    }
}
