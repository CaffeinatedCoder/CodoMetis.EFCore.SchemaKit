using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The declared delete guard on a live server (#47): what a delete of a guarded row gets on every
/// way it can come, what the catalog holds after each path that creates the guard and after each
/// change under it, the server's own word for the rows of <c>PgImpact</c>, and what the verifier
/// says of a trigger somebody altered.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgDeleteGuardLiveTests
{
    private const string Closed = DeleteGuardModels.Name;

    /// <summary>Every trigger somebody made: its table, whether it is enabled, and its definition as the server writes it.</summary>
    private static List<string> Triggers(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column(
            """
            SELECT g.tgenabled::text || ' ' || pg_get_triggerdef(g.oid)
            FROM pg_trigger g
            JOIN pg_class t ON t.oid = g.tgrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE NOT g.tgisinternal
            ORDER BY n.nspname, t.relname, g.tgname
            """);
    }

    private static string Oid(LiveDatabase database, string name)
    {
        using var connection = database.Open();
        return connection.Column($"SELECT oid::text FROM pg_trigger WHERE tgname = '{name}'").Single();
    }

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

    private static void AssertGuards(PostgresException refusal, string guard, string table = "dossiers", string schema = "public")
        => Assert.AreEqual(
            (PostgresErrorCodes.CheckViolation, guard, table, schema, $"DELETE on table {table} violates row constraint {guard}"),
            (refusal.SqlState, refusal.ConstraintName, refusal.TableName, refusal.SchemaName, refusal.MessageText));

    private static void Dossier(LiveDatabase database, int id, string? status = null, string? closedOn = null, bool locked = false, string table = "dossiers", string column = "Status")
        => database.Execute($"""INSERT INTO {table} ("Id", "{column}", "ClosedOn", "Locked", "Pages") VALUES ({id}, {Text(status)}, {Text(closedOn)}, {(locked ? "true" : "false")}, 1)""");

    private static string Text(string? value) => value is null ? "NULL" : $"'{value}'";

    private static long Count(LiveDatabase database, string table)
    {
        using var connection = database.Open();
        using var command = new NpgsqlCommand($"SELECT count(*) FROM {table}", connection);
        return (long)command.ExecuteScalar()!;
    }

    private static SchemaVerificationReport Verify<TModel>(LiveDatabase database, bool readOnly = false) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        return context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();
    }

    private static CatalogFinding Guard<TModel>(LiveDatabase database, bool readOnly = false) where TModel : ITestModel
        => Verify<TModel>(database, readOnly).Objects.Single(o => o.Owner == PgRowConstraint.OwnerId).Finding;

    // ---- enforced ------------------------------------------------------------------------------

    /// <summary>
    /// A closed dossier is not deleted by <c>SaveChanges</c>, by <c>ExecuteDelete</c> or by SQL,
    /// each fails with 23514 and the guard's name, as a CHECK constraint does, and the row stays.
    /// An open one is deleted by each.
    /// </summary>
    [TestMethod]
    public void A_guarded_row_is_not_deleted_by_SaveChanges_ExecuteDelete_or_SQL_and_another_is()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        using var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>(database.ConnectionString);
        Dossier closed = new() { ClosedOn = new DateOnly(2026, 12, 21) };
        List<Dossier> open = [new(), new(), new()];
        context.AddRange([closed, .. open]);
        context.SaveChanges();

        context.Remove(closed);
        var saved = Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges());
        AssertGuards(Assert.IsInstanceOfType<PostgresException>(saved.InnerException), Closed);
        context.Entry(closed).State = EntityState.Unchanged;

        AssertGuards(Assert.ThrowsExactly<PostgresException>(() => context.Set<Dossier>().Where(x => x.ClosedOn != null).ExecuteDelete()), Closed);
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);
        Assert.AreEqual(4, Count(database, "dossiers"), "a refused statement deletes nothing, the open ones it met included");

        context.Remove(open[0]);
        Assert.AreEqual(1, context.SaveChanges());
        Assert.AreEqual(1, context.Set<Dossier>().Where(x => x.Id == open[1].Id).ExecuteDelete());
        database.Execute($"DELETE FROM dossiers WHERE \"Id\" = {open[2].Id}");
        Assert.AreEqual(1, Count(database, "dossiers"));

        // The row as it is when it is to be deleted: opened again, it goes.
        closed.ClosedOn = null;
        context.SaveChanges();
        context.Remove(closed);
        Assert.AreEqual(1, context.SaveChanges());
    }

    /// <summary>
    /// The delete of a parent that would cascade to a guarded row is refused, with the child's
    /// table and the child's guard: here one of the two tables' guards of one name.
    /// </summary>
    [TestMethod]
    public void A_cascade_to_a_guarded_row_is_refused_with_the_childs_table_and_guard()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OneNameOnTwoTables>();
        Dossier(database, 1);
        Dossier(database, 2);
        database.Execute("""INSERT INTO entries ("DossierId", "Signed") VALUES (1, true), (2, false)""");
        using var context = Contexts.Of<DeleteGuardModels.OneNameOnTwoTables>(database.ConnectionString);

        context.Remove(new Dossier { Id = 1 });
        AssertGuards(Refusal(() => context.SaveChanges()), Closed, table: "entries");
        AssertGuards(Refusal(() => context.Set<Dossier>().Where(x => x.Id == 1).ExecuteDelete()), Closed, table: "entries");

        Assert.AreEqual(1, context.Set<Dossier>().Where(x => x.Id == 2).ExecuteDelete());
        Assert.AreEqual(1, Count(database, "entries"));
    }

    /// <summary>
    /// The finding the translator's null semantics are for: <c>x.Status != "Draft"</c> is true of a
    /// row without a status in C#, and so is the guard. The control is the same comparison without
    /// them, which is NULL for that row: the trigger does not fire and the row is gone.
    /// </summary>
    [TestMethod]
    public void A_row_whose_column_is_null_is_guarded_where_the_lambda_is_true_of_it()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.UnlessDraft>();
        Dossier(database, 1, status: null);
        Dossier(database, 2, status: "Final");
        Dossier(database, 3, status: "Draft");

        AssertGuards(Refused(database, "DELETE FROM dossiers WHERE \"Id\" = 1"), "rc_dossiers_draft");
        AssertGuards(Refused(database, "DELETE FROM dossiers WHERE \"Id\" = 2"), "rc_dossiers_draft");
        database.Execute("DELETE FROM dossiers WHERE \"Id\" = 3");
        Assert.AreEqual(2, Count(database, "dossiers"));

        database.Execute(
            """
            DROP TRIGGER rc_dossiers_draft ON dossiers;
            CREATE TRIGGER rc_dossiers_draft BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Status" <> 'Draft') EXECUTE FUNCTION public.codometis_row_constraint();
            DELETE FROM dossiers WHERE "Id" = 1
            """);
        Assert.AreEqual(1, Count(database, "dossiers"));
    }

    [TestMethod]
    public void A_guard_without_a_condition_keeps_every_row()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.Always>();
        Dossier(database, 1);

        AssertGuards(Refused(database, "DELETE FROM dossiers"), "rc_dossiers");

        // It is a guard of deletes: a row is changed as ever.
        database.Execute("UPDATE dossiers SET \"Locked\" = true");
    }

    /// <summary>One trigger in each table of a TPC hierarchy, in two schemas neither of which has the function, under one name.</summary>
    [TestMethod]
    public void On_a_TPC_root_each_table_is_guarded_by_the_one_function()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnATpcRoot>();
        database.Execute("""INSERT INTO billing.fees ("Id", "Cents") VALUES (1, 100), (2, 0); INSERT INTO audit.fines ("Id", "Cents") VALUES (3, 200)""");

        AssertGuards(Refused(database, "DELETE FROM billing.fees"), "rc_paid", "fees", "billing");
        AssertGuards(Refused(database, "DELETE FROM audit.fines"), "rc_paid", "fines", "audit");
        database.Execute("DELETE FROM billing.fees WHERE \"Cents\" = 0");

        Assert.HasCount(3, Verify<DeleteGuardModels.OnATpcRoot>(database).Objects);

        database.Migrate<DeleteGuardModels.OnATpcRoot, DeleteGuardModels.TpcAlone>();
        Assert.IsEmpty(Triggers(database));
    }

    /// <summary>
    /// In a table several types share, a guard on the base type holds for every type's rows; under
    /// TPT one on the root holds for the root's row, and with it for the derived type's entity.
    /// </summary>
    [TestMethod]
    public void On_a_base_type_a_guard_holds_for_the_rows_of_every_type()
    {
        using var shared = new LiveDatabase();
        shared.Create<DeleteGuardModels.OnTheBaseOfASharedTable>();
        using (var context = Contexts.Of<DeleteGuardModels.OnTheBaseOfASharedTable>(shared.ConnectionString))
        {
            Stay stay = new() { RoomId = 7, Period = new NpgsqlTypes.NpgsqlRange<DateOnly>(new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 2)) };
            context.Add(stay);
            context.SaveChanges();
            context.Remove(stay);
            AssertGuards(Refusal(() => context.SaveChanges()), "rc_reservations", "reservations");
        }

        using var tpt = new LiveDatabase();
        tpt.Create<DeleteGuardModels.OnATptRoot>();
        using (var context = Contexts.Of<DeleteGuardModels.OnATptRoot>(tpt.ConnectionString))
        {
            Tug tug = new() { Moored = true, Power = 900 };
            context.Add(tug);
            context.SaveChanges();
            context.Remove(tug);
            AssertGuards(Refusal(() => context.SaveChanges()), "rc_moored", "vessels");
        }

        Assert.AreEqual(1, Count(tpt, "tugs"), "the two deletes are one transaction");
    }

    /// <summary>A guard over a column only one derived type has holds for that type's rows, and a sibling's with the same value go.</summary>
    [TestMethod]
    public void A_guard_over_a_derived_types_column_holds_for_that_types_rows_alone()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnADerivedTypesColumn>();
        using var context = Contexts.Of<DeleteGuardModels.OnADerivedTypesColumn>(database.ConnectionString);
        context.AddRange(new Kite { Rating = 5 }, new Kite { Rating = 4 }, new Glider { Rating = 5 });
        context.SaveChanges();

        AssertGuards(Refusal(() => context.Set<Kite>().Where(x => x.Rating == 5).ExecuteDelete()), "rc_crafts", "crafts");
        Assert.AreEqual(1, context.Set<Glider>().ExecuteDelete());
        Assert.AreEqual(1, context.Set<Kite>().Where(x => x.Rating == 4).ExecuteDelete());
        Assert.AreEqual(1, Count(database, "crafts"));
    }

    /// <summary>
    /// A condition over a member of a JSON document, of every kind the dialect writes, a date and
    /// a time among them, which no index takes: the server creates each trigger, the verifier
    /// calls each present, and the guard reads the document of the row.
    /// </summary>
    [TestMethod]
    public void A_condition_reads_every_kind_of_member_of_a_document()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnEveryMember>();
        Assert.HasCount(DeleteGuardModels.OnEveryMember.Members.Count, Triggers(database));

        using var guarded = new LiveDatabase();
        guarded.Create<DeleteGuardModels.OnMembers>();
        using var context = Contexts.Of<DeleteGuardModels.OnMembers>(guarded.ConnectionString);
        context.Add(new Person { Name = "a", Prefs = new Prefs { Letter = 'x', Rank = 5, Active = true } });
        context.Add(new Person { Name = "b", Prefs = new Prefs { Letter = 'x', Rank = 5, Active = false } });
        context.Add(new Person { Name = "c", Prefs = new Prefs { Letter = 'x', Rank = 3, Active = true } });
        context.SaveChanges();

        AssertGuards(Refused(guarded, "DELETE FROM people WHERE \"Name\" = 'a'"), "rc_people", "people");
        guarded.Execute("DELETE FROM people WHERE \"Name\" <> 'a'");
        Assert.AreEqual(1, Count(guarded, "people"));
    }

    // ---- the paths -----------------------------------------------------------------------------

    [TestMethod]
    public void EnsureCreated_and_the_create_script_build_the_guard_a_migration_builds()
    {
        using var migrated = new LiveDatabase();
        using var created = new LiveDatabase();
        using var scripted = new LiveDatabase();
        migrated.Create<DeleteGuardModels.OnClosedDossiers>();
        using (var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>(created.ConnectionString))
        {
            Assert.IsTrue(context.Database.EnsureCreated());
            scripted.Execute(context.Database.GenerateCreateScript());
        }

        CollectionAssert.AreEqual(
            new[] { $"""O CREATE TRIGGER {Closed} BEFORE DELETE ON public.dossiers FOR EACH ROW WHEN ((old."ClosedOn" IS NOT NULL)) EXECUTE FUNCTION codometis_row_constraint()""" },
            Triggers(migrated));
        CollectionAssert.AreEqual(Triggers(migrated), Triggers(created));
        CollectionAssert.AreEqual(Triggers(migrated), Triggers(scripted));

        Dossier(created, 1, closedOn: "2026-12-21");
        AssertGuards(Refused(created, "DELETE FROM dossiers"), Closed);
    }

    private static void Run(LiveDatabase database, string script)
    {
        using var connection = database.Open();
        foreach (var statement in Regex.Split(script, @"\r?\n\s*\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0))
            connection.Execute(statement);
    }

    /// <summary>
    /// The migrator's commands, which a bundle runs, the plain script, and the idempotent script
    /// applied twice: each leaves the one trigger, enforced, and a clean verifier, through a
    /// migration that changes the type of the column the condition reads. And back to nothing.
    /// </summary>
    [TestMethod]
    public void Every_path_leaves_the_guard_enforced_and_the_verifier_clean()
    {
        string Script(MigrationsSqlGenerationOptions options)
        {
            using var context = DeleteGuardSteps.Of();
            return context.GetService<IMigrator>().GenerateScript(options: options);
        }

        void AssertSound(LiveDatabase database, string path)
        {
            CollectionAssert.AreEqual(
                new[] { """O CREATE TRIGGER rc_final BEFORE DELETE ON public.dossiers FOR EACH ROW WHEN (((old."Status")::text = 'Final'::text)) EXECUTE FUNCTION codometis_row_constraint()""" },
                Triggers(database),
                path);
            using var context = DeleteGuardSteps.Of(database.ConnectionString);
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, $"{path}:\n{report}");
            Assert.HasCount(2, report.Objects);

            Dossier(database, 1, status: "Final");
            AssertGuards(Refused(database, "DELETE FROM dossiers"), "rc_final");
        }

        using (var commands = new LiveDatabase())
        {
            using var context = DeleteGuardSteps.Of(commands.ConnectionString);
            context.Database.Migrate();
            AssertSound(commands, "the migrator's commands");

            context.GetService<IMigrator>().Migrate(Migration.InitialDatabase);
            Assert.IsEmpty(Triggers(commands));
        }

        using (var plain = new LiveDatabase())
        {
            Run(plain, Script(MigrationsSqlGenerationOptions.Default));
            AssertSound(plain, "the plain script");
        }

        using (var idempotent = new LiveDatabase())
        {
            var script = Script(MigrationsSqlGenerationOptions.Idempotent);
            Run(idempotent, script);
            Run(idempotent, script);
            AssertSound(idempotent, "the idempotent script, applied twice");
        }
    }

    // ---- a change ------------------------------------------------------------------------------

    /// <summary>What a migration from one model to the other leaves is what <c>EnsureCreated()</c> builds for the other, there and back.</summary>
    private static void AssertBothWays<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var database = new LiveDatabase();
        database.Create<TFrom>();
        database.Migrate<TFrom, TTo>();
        CollectionAssert.AreEqual(Built<TTo>(), Triggers(database), $"to {typeof(TTo).Name}: {string.Join("\n", Triggers(database))}");
        database.Migrate<TTo, TFrom>();
        CollectionAssert.AreEqual(Built<TFrom>(), Triggers(database), $"back to {typeof(TFrom).Name}: {string.Join("\n", Triggers(database))}");

        static List<string> Built<TModel>() where TModel : ITestModel
        {
            using var database = new LiveDatabase();
            using var context = Contexts.Of<TModel>(database.ConnectionString);
            context.Database.EnsureCreated();
            return Triggers(database);
        }
    }

    [TestMethod]
    public void A_migration_over_a_guard_leaves_what_EnsureCreated_builds_both_ways()
    {
        AssertBothWays<DeleteGuardModels.Bare, DeleteGuardModels.OnClosedDossiers>();
        AssertBothWays<DeleteGuardModels.Plain, DeleteGuardModels.OnClosedDossiers>();
        AssertBothWays<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.Renamed>();
        AssertBothWays<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.OnLockedDossiers>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnRenamed>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnShortened>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnCollated>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnRequired>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnGone>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.OtherColumnWidened>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.TableRenamed>();
        AssertBothWays<DeleteGuardModels.ByHand, DeleteGuardModels.ByHandColumnRenamed>();
        AssertBothWays<DeleteGuardModels.FunctionInPublic, DeleteGuardModels.FunctionElsewhere>();
        AssertBothWays<DeleteGuardModels.DefaultPublic, DeleteGuardModels.DefaultLedger>();
        AssertBothWays<DeleteGuardModels.OnStatus, DeleteGuardModels.TableMoved>();
        AssertBothWays<DeleteGuardModels.TwoGuards, DeleteGuardModels.TwoGuardsSwapped>();
    }

    /// <summary>And back, which Npgsql does not write and SchemaKit does (#544).</summary>
    [TestMethod]
    public void A_guard_follows_its_table_to_another_schema_and_the_function_stays_where_it_is()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnStatus>();
        var oid = Oid(database, "rc_final");

        database.Migrate<DeleteGuardModels.OnStatus, DeleteGuardModels.TableMoved>();

        Assert.AreEqual(oid, Oid(database, "rc_final"));
        Dossier(database, 1, status: "Final", table: "archive.dossiers");
        AssertGuards(Refused(database, "DELETE FROM archive.dossiers"), "rc_final", schema: "archive");

        database.Migrate<DeleteGuardModels.TableMoved, DeleteGuardModels.OnStatus>();

        Assert.AreEqual(oid, Oid(database, "rc_final"));
        AssertGuards(Refused(database, "DELETE FROM public.dossiers"), "rc_final");
    }

    /// <summary>A rename is the same trigger under another name, and the error has the new one: the function reads it from the trigger.</summary>
    [TestMethod]
    public void A_renamed_guard_is_the_same_trigger_and_the_error_has_the_new_name()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        var oid = Oid(database, Closed);
        Dossier(database, 1, closedOn: "2026-12-21");

        database.Migrate<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.Renamed>();

        Assert.AreEqual(oid, Oid(database, "rc_dossiers_kept"));
        AssertGuards(Refused(database, "DELETE FROM dossiers"), "rc_dossiers_kept");
    }

    // ---- the server's word for each row of the impact table ------------------------------------

    /// <summary>
    /// Why the guard is out of the way of a changed column (<c>PgImpact</c>): while a trigger's
    /// condition reads it the server refuses a change of its type, of its length alone too, of its
    /// collation, and its drop. It takes the other changes, for which the guard is rebuilt as well,
    /// and every change of a column the condition does not read.
    /// </summary>
    [TestMethod]
    [DataRow("ALTER TABLE dossiers ALTER COLUMN \"Status\" TYPE varchar(20)", PostgresErrorCodes.FeatureNotSupported, DisplayName = "its type")]
    [DataRow("ALTER TABLE dossiers ALTER COLUMN \"Status\" TYPE text COLLATE \"C\"", PostgresErrorCodes.FeatureNotSupported, DisplayName = "its collation")]
    [DataRow("ALTER TABLE dossiers DROP COLUMN \"Status\"", PostgresErrorCodes.DependentObjectsStillExist, DisplayName = "its drop")]
    [DataRow("ALTER TABLE dossiers ALTER COLUMN \"Status\" SET NOT NULL", null, DisplayName = "made required")]
    [DataRow("ALTER TABLE dossiers ALTER COLUMN \"Status\" SET DEFAULT 'open'", null, DisplayName = "its default")]
    [DataRow("ALTER TABLE dossiers ALTER COLUMN \"Pages\" TYPE bigint", null, DisplayName = "another column's type")]
    [DataRow("ALTER TABLE dossiers DROP COLUMN \"Pages\"", null, DisplayName = "another column's drop")]
    public void The_server_refuses_a_change_of_a_column_the_condition_reads(string alter, string? state)
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnStatus>();
        var before = Triggers(database);

        if (state is null) database.Execute(alter);
        else Assert.AreEqual(state, Refused(database, alter).SqlState);

        CollectionAssert.AreEqual(before, Triggers(database));
    }

    /// <summary>A renamed column, a renamed table and a moved one are carried into the trigger by the server, which stays the trigger it was.</summary>
    [TestMethod]
    [DataRow("ALTER TABLE dossiers RENAME COLUMN \"Status\" TO state", "old.state")]
    [DataRow("ALTER TABLE dossiers RENAME TO files", "public.files")]
    [DataRow("CREATE SCHEMA archive; ALTER TABLE dossiers SET SCHEMA archive", "archive.dossiers")]
    public void The_server_carries_a_rename_and_a_move_into_the_trigger(string alter, string expected)
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnStatus>();
        var oid = Oid(database, "rc_final");

        database.Execute(alter);

        Assert.AreEqual(oid, Oid(database, "rc_final"));
        StringAssert.Contains(Triggers(database).Single(), expected);
    }

    // ---- what the server says of a guard's form ------------------------------------------------

    /// <summary>
    /// Why every column is written as <c>OLD</c>'s: a bare one and one qualified by the table are
    /// refused. So SQL written by hand that names its column itself fails the migration, with
    /// nothing left behind.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_that_names_its_column_itself_fails_the_migration()
    {
        using var database = new LiveDatabase();
        Assert.AreEqual(PostgresErrorCodes.AmbiguousColumn, Refusal(() => database.Create<DeleteGuardModels.ByHandWithABareColumn>()).SqlState);

        database.Create<DeleteGuardModels.Bare>();
        Assert.IsEmpty(Triggers(database));
        Assert.AreEqual(
            PostgresErrorCodes.UndefinedTable,
            Refused(database, "CREATE TRIGGER rc BEFORE DELETE ON dossiers FOR EACH ROW WHEN (dossiers.\"Locked\") EXECUTE FUNCTION public.codometis_row_constraint()").SqlState);
    }

    /// <summary>
    /// The server's word for a trigger's name: it is taken once on a table (42710), so a create
    /// replaces nothing; again on another table and by a constraint or an index of the table; and
    /// one of 64 bytes is cut to 63 with no more than a notice. The check constraint is the one
    /// name the package refuses and the server takes: both raise 23514 under it.
    /// </summary>
    [TestMethod]
    public void A_triggers_name_is_its_tables_alone_and_the_server_cuts_a_long_one()
    {
        const string call = "FOR EACH ROW EXECUTE FUNCTION public.codometis_row_constraint()";
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();

        Assert.AreEqual(PostgresErrorCodes.DuplicateObject, Refused(database, $"CREATE TRIGGER {Closed} BEFORE DELETE ON dossiers {call}").SqlState);
        database.Execute($"CREATE TRIGGER {Closed} BEFORE DELETE ON entries {call}");
        database.Execute($"CREATE INDEX {Closed} ON dossiers (\"Pages\")");

        database.Execute($"ALTER TABLE dossiers ADD CONSTRAINT {Closed} CHECK (\"Pages\" >= 0)");
        var check = Refused(database, """INSERT INTO dossiers ("Locked", "Pages") VALUES (false, -1)""");
        Assert.AreEqual((PostgresErrorCodes.CheckViolation, Closed), (check.SqlState, check.ConstraintName));

        var longest = "rc_" + new string('a', 60);
        database.Execute($"CREATE TRIGGER {longest}b BEFORE DELETE ON dossiers {call}");
        Assert.IsTrue(Triggers(database).Any(trigger => trigger.Contains($" {longest} ", StringComparison.Ordinal)), string.Join("\n", Triggers(database)));
    }

    /// <summary>
    /// A second role adds a guard to its own table with the function another role created: nothing
    /// of a guard's migration writes the function. Written with <c>CREATE OR REPLACE</c>, as a
    /// function that came with each guard would have to be, it is refused (42501).
    /// </summary>
    [TestMethod]
    public void A_role_that_does_not_own_the_function_adds_a_guard()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.Bare>();
        var role = $"sk_guard_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}; GRANT USAGE, CREATE ON SCHEMA public TO {role}; ALTER TABLE dossiers OWNER TO {role}");
        try
        {
            using var connection = database.Open();
            connection.Execute($"SET ROLE {role}");
            foreach (var statement in Contexts.Diff<DeleteGuardModels.Bare, DeleteGuardModels.OnClosedDossiers>().Sql())
                connection.Execute(statement);
            Assert.HasCount(1, Triggers(database));

            var replaced = RowConstraintModels.CreateInPublic.Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION", StringComparison.Ordinal);
            Assert.AreEqual(PostgresErrorCodes.InsufficientPrivilege, Assert.ThrowsExactly<PostgresException>(() => connection.Execute(replaced)).SqlState);
        }
        finally
        {
            database.Execute($"DROP OWNED BY {role} CASCADE; DROP ROLE {role}");
        }
    }

    // ---- what a guard does not hold ------------------------------------------------------------

    /// <summary>
    /// Records of what the page says a guard does not hold: a <c>TRUNCATE</c>, one that cascades
    /// from the parent's table among them, and a session that replicates.
    /// </summary>
    [TestMethod]
    public void TRUNCATE_and_a_session_that_replicates_pass_a_guard()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OneNameOnTwoTables>();
        Dossier(database, 1, closedOn: "2026-12-21");
        database.Execute("""INSERT INTO entries ("DossierId", "Signed") VALUES (1, true)""");

        database.Execute("TRUNCATE dossiers CASCADE");
        Assert.AreEqual((0L, 0L), (Count(database, "dossiers"), Count(database, "entries")));

        Dossier(database, 2, closedOn: "2026-12-21");
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);
        database.Execute("SET session_replication_role = replica; DELETE FROM dossiers");
        Assert.AreEqual(0, Count(database, "dossiers"));
    }

    /// <summary>
    /// A table that inherits from a guarded one is a table of its own to PostgreSQL, and a trigger is
    /// not inherited: its rows go with a delete on the guarded table. The guard is what was declared,
    /// and the report says so.
    /// </summary>
    [TestMethod]
    public void The_rows_of_a_table_that_inherits_pass_a_guard()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OneNameOnTwoTables>();
        database.Execute("CREATE TABLE dossiers_before () INHERITS (dossiers)");
        Dossier(database, 1, closedOn: "2026-12-21");
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);

        database.Execute("""INSERT INTO dossiers_before SELECT * FROM dossiers; ALTER TABLE dossiers DISABLE TRIGGER ALL; DELETE FROM ONLY dossiers; ALTER TABLE dossiers ENABLE TRIGGER ALL""");
        Assert.AreEqual(1, Count(database, "dossiers"));
        database.Execute("DELETE FROM dossiers");
        Assert.AreEqual(0, Count(database, "dossiers"));

        using var context = Contexts.Of<DeleteGuardModels.OneNameOnTwoTables>(database.ConnectionString);
        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
        Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
    }

    // ---- a row of HasData ----------------------------------------------------------------------

    /// <summary>
    /// A record of what a guard does to EF Core's own delete (#517): the migration that takes a row
    /// of <c>HasData</c> out of the model is scaffolded, and the server refuses it when the guard's
    /// condition holds for the row. So it does the Down of the migration that added the row. Each
    /// is rolled back: the row, the guard and the history are what they were.
    /// </summary>
    [TestMethod]
    [DataRow(DeleteGuardSeedSteps.RowTakenOut, DisplayName = "Up of the migration that takes the row out")]
    [DataRow(DeleteGuardSeedSteps.Guarded, DisplayName = "Down of the migration that added the row")]
    public void A_migration_that_deletes_a_seeded_row_the_guard_keeps_is_refused_by_the_server(string target)
    {
        using var database = new LiveDatabase();
        using var context = DeleteGuardSeedSteps.Of(database.ConnectionString);
        var migrator = context.GetService<IMigrator>();
        migrator.Migrate(DeleteGuardSeedSteps.RowAdded);
        var guards = Triggers(database);

        AssertGuards(Refusal(() => migrator.Migrate(target)), Closed);

        Assert.AreEqual(1, Count(database, "dossiers"));
        CollectionAssert.AreEqual(guards, Triggers(database));
        CollectionAssert.AreEqual(new[] { DeleteGuardSeedSteps.Guarded, DeleteGuardSeedSteps.RowAdded }, context.Database.GetAppliedMigrations().ToList());
    }

    /// <summary>
    /// The first way round it: a migration changes the row so that the condition no longer holds,
    /// and the next one deletes it. The delete is the migration <c>migrations add</c> scaffolds,
    /// which a refusal at the diff would have taken away.
    /// </summary>
    [TestMethod]
    public void A_seeded_row_the_guard_no_longer_keeps_is_deleted_by_the_next_migration()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.WithAClosedRow>();
        var guards = Triggers(database);
        Assert.HasCount(1, guards);
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);

        database.Migrate<DeleteGuardModels.WithAClosedRow, DeleteGuardModels.WithAnOpenRow>();
        Assert.AreEqual(1, Count(database, "dossiers"));
        database.Migrate<DeleteGuardModels.WithAnOpenRow, DeleteGuardModels.OnClosedDossiers>();

        Assert.AreEqual(0, Count(database, "dossiers"));
        CollectionAssert.AreEqual(guards, Triggers(database));
    }

    /// <summary>
    /// The second way round it: the guard dropped ahead of the delete and created behind it, by two
    /// statements of the consumer's own in the migration. It leaves the guard as it was declared,
    /// which <see cref="LiveDatabase.Migrate{TFrom,TTo}()" /> asks the verifier, and enforced.
    /// </summary>
    [TestMethod]
    public void A_seeded_row_is_deleted_with_the_guard_dropped_around_the_delete()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.WithAClosedRow>();
        var guards = Triggers(database);

        database.Migrate<DeleteGuardModels.WithAClosedRow, DeleteGuardModels.OnClosedDossiers>(scaffolded =>
        [
            new SqlOperation { Sql = DeleteGuardModels.DropOnClosed },
            .. scaffolded,
            new SqlOperation { Sql = DeleteGuardModels.OnClosed },
        ]);

        Assert.AreEqual(0, Count(database, "dossiers"));
        CollectionAssert.AreEqual(guards, Triggers(database));
        Dossier(database, 2, closedOn: "2026-12-21");
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);
    }

    /// <summary>
    /// A guard that goes with the row is dropped ahead of EF Core's operations, so the delete
    /// applies. That is the Down of a migration that brought the guard and the row together.
    /// </summary>
    [TestMethod]
    public void A_seeded_row_is_deleted_by_the_migration_that_drops_its_guard()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.Plain>();
        database.Migrate<DeleteGuardModels.Plain, DeleteGuardModels.WithAClosedRow>();
        AssertGuards(Refused(database, "DELETE FROM dossiers"), Closed);

        database.Migrate<DeleteGuardModels.WithAClosedRow, DeleteGuardModels.Plain>();

        Assert.AreEqual(0, Count(database, "dossiers"));
        Assert.IsEmpty(Triggers(database));
    }

    // ---- the verifier --------------------------------------------------------------------------

    private const string Drop = "DROP TRIGGER rc_dossiers_closed ON dossiers; ";

    private const string Function = "EXECUTE FUNCTION public.codometis_row_constraint()";

    /// <summary>
    /// A guard somebody altered is never present: disabled, enabled on a replica alone or always,
    /// fired by something else, with another condition or none, with an argument, calling another
    /// function, on another table, or gone. Each is a row, with the facet that is named.
    /// </summary>
    [TestMethod]
    [DataRow("ALTER TABLE dossiers DISABLE TRIGGER rc_dossiers_closed", "enabled: declared enabled, found disabled")]
    [DataRow("ALTER TABLE dossiers DISABLE TRIGGER USER", "enabled: declared enabled, found disabled")]
    [DataRow("ALTER TABLE dossiers ENABLE REPLICA TRIGGER rc_dossiers_closed", "enabled: declared enabled, found enabled on a replica only")]
    [DataRow("ALTER TABLE dossiers ENABLE ALWAYS TRIGGER rc_dossiers_closed", "enabled: declared enabled, found enabled always")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed AFTER DELETE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) " + Function, "found AFTER DELETE FOR EACH ROW")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers " + Function, "found BEFORE DELETE FOR EACH STATEMENT")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE UPDATE ON dossiers FOR EACH ROW WHEN (NEW.\"ClosedOn\" IS NOT NULL) " + Function, "found BEFORE UPDATE FOR EACH ROW")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE OR UPDATE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) " + Function, "found BEFORE UPDATE OR DELETE FOR EACH ROW")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE TRUNCATE ON dossiers " + Function, "found BEFORE TRUNCATE FOR EACH STATEMENT")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW " + Function, "condition: declared OLD.\"ClosedOn\" IS NOT NULL, found none")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NULL) " + Function, "condition: declared (\"ClosedOn\" IS NOT NULL), found (\"ClosedOn\" IS NULL)")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) EXECUTE FUNCTION public.codometis_row_constraint('Kept.')", "arguments: declared 0, found 1")]
    [DataRow(Drop + "CREATE FUNCTION public.other() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN OLD; END$$; CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) EXECUTE FUNCTION public.other()", "function: declared public.codometis_row_constraint, found public.other")]
    [DataRow(Drop + "CREATE SCHEMA audit; CREATE FUNCTION audit.codometis_row_constraint() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RETURN OLD; END$$; CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) EXECUTE FUNCTION audit.codometis_row_constraint()", "function: declared public.codometis_row_constraint, found audit.codometis_row_constraint")]
    [DataRow(Drop, "missing")]
    [DataRow(Drop + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON entries FOR EACH ROW " + Function, "missing")]
    [DataRow("ALTER TRIGGER rc_dossiers_closed ON dossiers RENAME TO rc_other", "missing")]
    public void A_guard_altered_by_hand_is_reported_with_what_changed(string alteration, string expected)
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();

        database.Execute(alteration);

        foreach (var readOnly in new[] { false, true })
        {
            var finding = Guard<DeleteGuardModels.OnClosedDossiers>(database, readOnly);
            if (expected == "missing")
            {
                Assert.IsInstanceOfType<CatalogFinding.Missing>(finding);
            }
            else if (readOnly && expected.StartsWith("condition: declared (", StringComparison.Ordinal))
            {
                // Two conditions are told apart by the server alone, and the options forbid asking.
                Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(finding);
            }
            else
            {
                var different = Assert.IsInstanceOfType<CatalogFinding.Different>(finding, finding.ToString());
                var text = string.Join("; ", different.Facets.Select(d => $"{d.Facet}: declared {d.Declared}, found {d.Found}"));
                StringAssert.Contains(text, expected);
            }
        }
    }

    /// <summary>A condition written otherwise that is the same to the server is the declared one, and so is a trigger built anew.</summary>
    [TestMethod]
    public void The_same_condition_written_otherwise_is_present()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();

        database.Execute(Drop + "CREATE OR REPLACE TRIGGER rc_dossiers_closed BEFORE DELETE ON public.dossiers FOR EACH ROW WHEN (((old.\"ClosedOn\") IS NOT NULL)) " + Function);

        Assert.IsInstanceOfType<CatalogFinding.Present>(Guard<DeleteGuardModels.OnClosedDossiers>(database));
    }

    /// <summary>
    /// Without the write the condition is not compared and the guard is not present, and one without
    /// a condition is: everything it is stands in columns of the catalog.
    /// </summary>
    [TestMethod]
    public void Where_the_write_is_forbidden_a_guard_with_a_condition_is_unverifiable_and_one_without_is_present()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Guard<DeleteGuardModels.OnClosedDossiers>(database, readOnly: true));
        StringAssert.Contains(finding.Reason, "its condition was not compared");

        using var always = new LiveDatabase();
        always.Create<DeleteGuardModels.Always>();
        Assert.IsInstanceOfType<CatalogFinding.Present>(Guard<DeleteGuardModels.Always>(always, readOnly: true));
    }

    /// <summary>
    /// Inside a transaction of the caller's, with a role that may not read <c>pg_trigger</c> or has
    /// no <c>TEMP</c>: the guard is unverifiable with the server's word, and the caller's work goes
    /// on.
    /// </summary>
    [TestMethod]
    [DataRow("REVOKE SELECT ON pg_catalog.pg_trigger FROM PUBLIC", "GRANT SELECT ON pg_catalog.pg_trigger TO PUBLIC", "pg_trigger")]
    [DataRow("REVOKE TEMPORARY ON DATABASE \"{0}\" FROM PUBLIC", "GRANT TEMPORARY ON DATABASE \"{0}\" TO PUBLIC", "The role needs TEMP on the database")]
    public void A_role_that_may_not_ask_gets_unverifiable_and_its_transaction_goes_on(string take, string give, string expected)
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        var name = new NpgsqlConnectionStringBuilder(database.ConnectionString).Database;
        var role = $"sk_guard_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}; GRANT ALL ON dossiers TO {role}; " + string.Format(System.Globalization.CultureInfo.InvariantCulture, take, name));
        try
        {
            using var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>(database.ConnectionString);
            context.Database.OpenConnection();
            ((NpgsqlConnection)context.Database.GetDbConnection()).Execute($"SET ROLE {role}");
            using var transaction = context.Database.BeginTransaction();
            context.Database.ExecuteSqlRaw("""INSERT INTO dossiers ("Id", "Locked", "Pages") VALUES (7, false, 1)""");

            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

            var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(report.Objects.Single(o => o.Owner == PgRowConstraint.OwnerId).Finding);
            StringAssert.Contains(finding.Reason, expected);
            Assert.AreEqual(1, context.Set<Dossier>().Count());
        }
        finally
        {
            database.Execute(string.Format(System.Globalization.CultureInfo.InvariantCulture, give, name) + $"; DROP OWNED BY {role}; DROP ROLE {role}");
        }
    }

    /// <summary>The caller's transaction holds its own work and nothing of the verifier's, and the shadow of a guarded table fires nothing.</summary>
    [TestMethod]
    public void Inside_a_transaction_the_verifier_leaves_nothing_and_the_callers_work_goes_on()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        using var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();
        context.Add(new Dossier { ClosedOn = new DateOnly(2026, 12, 21) });
        context.SaveChanges();

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);

        Assert.AreEqual(0, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM pg_class WHERE relpersistence = 't'""").AsEnumerable().Single());
        transaction.Commit();
        Assert.AreEqual(1, Count(database, "dossiers"));
    }

    /// <summary>
    /// A table without a schema is the one the session finds, and no other of its name: were both
    /// read, each guard would be answered twice and the second take the first one's answer. Two
    /// guards, whose tables have a namesake without one in another schema.
    /// </summary>
    [TestMethod]
    public void Tables_of_the_same_name_in_another_schema_are_not_read()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OneNameOnTwoTables>();
        database.Execute("CREATE SCHEMA other; CREATE TABLE other.dossiers (id integer); CREATE TABLE other.entries (id integer)");

        Assert.IsTrue(Verify<DeleteGuardModels.OneNameOnTwoTables>(database).IsClean);
    }

    /// <summary>
    /// The guards' statement runs with the server's compilation off, as the index reader's does:
    /// the setting it puts aside is there to the end of the transaction, on any machine and under
    /// any load.
    /// </summary>
    [TestMethod]
    public void The_guards_statement_is_not_compiled_by_the_server()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.Always>();
        using var context = Contexts.Of<DeleteGuardModels.Always>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();
        string PutAside() => context.Database.SqlQueryRaw<string>("SELECT coalesce(current_setting('schemakit.jit', true), '') AS \"Value\"").AsEnumerable().Single();
        Assert.AreEqual("", PutAside());

        // A savepoint takes the setting back with it, so the reader is asked by itself.
        var guard = new[] { ((string?)null, "dossiers", "rc_dossiers") };
        var session = PgSession.InAsync((NpgsqlConnection)context.Database.GetDbConnection(), (NpgsqlTransaction)Microsoft.EntityFrameworkCore.Storage.DbContextTransactionExtensions.GetDbTransaction(transaction), Task.FromResult, CancellationToken.None).GetAwaiter().GetResult();
        Assert.IsNotNull(PgTriggerCatalog.ReadAsync(session, guard, CancellationToken.None).GetAwaiter().GetResult().Single());

        Assert.AreNotEqual("", PutAside());
    }

    /// <summary>
    /// A guard is looked for on its own table: one of the name on a table of the name in another
    /// schema is not it. And a temporary table named like the catalog's is not read for it (#292).
    /// </summary>
    [TestMethod]
    public void A_guard_is_read_from_the_catalog_and_on_its_own_table()
    {
        using var database = new LiveDatabase();
        database.Create<DeleteGuardModels.OnClosedDossiers>();
        using (var context = Contexts.Of<DeleteGuardModels.OnClosedDossiers>(database.ConnectionString))
        {
            context.Database.OpenConnection();
            context.Database.ExecuteSqlRaw("CREATE TEMPORARY TABLE pg_trigger AS SELECT * FROM pg_catalog.pg_trigger WHERE false");
            Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);
        }

        database.Execute(
            Drop + "CREATE SCHEMA other; CREATE TABLE other.dossiers (\"ClosedOn\" date); "
            + "CREATE TRIGGER rc_dossiers_closed BEFORE DELETE ON other.dossiers FOR EACH ROW WHEN (OLD.\"ClosedOn\" IS NOT NULL) " + Function);
        Assert.IsInstanceOfType<CatalogFinding.Missing>(Guard<DeleteGuardModels.OnClosedDossiers>(database));
    }
}
