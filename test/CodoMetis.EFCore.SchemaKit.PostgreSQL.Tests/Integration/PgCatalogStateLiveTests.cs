using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>Models whose objects a change by hand leaves in the catalog and no longer doing what they are there for.</summary>
public static class StateModels
{
    public const string Name = "o";

    // The grants' table with one declaration, which every index and constraint here is called o.
    private static void Declare(ModelBuilder modelBuilder, Func<PgSchema<RoleGrant>, IPgDeclaration<RoleGrant>> declared)
        => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [declared(pg)]);

    public sealed class Unique : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.Unique(x => x.GranteeId, name: Name));
    }

    public sealed class AtOnce : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), name: Name));
    }

    public sealed class Deferred : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, pg => pg.Exclusion(pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), deferral: Deferral.InitiallyDeferred, name: Name));
    }

    public sealed class Guarded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Dossier>(dossier =>
            {
                dossier.ToTable("dossiers").Ignore(x => x.Entries);
                dossier.DeclarePostgres(pg => [pg.DeleteGuard(CatalogColumns.Guard, when: x => x.Locked)]);
            });
        }
    }

    // A note that is compared without regard to case, and what the key or the element says of it.
    private static void Collated(ModelBuilder modelBuilder, Func<PgSchema<RoleGrant>, IPgDeclaration<RoleGrant>> declared, bool stated = true)
    {
        modelBuilder.HasCollation("ci", locale: "und-u-ks-level2", provider: "icu", deterministic: false);
        if (stated) modelBuilder.Entity<RoleGrant>().Property(x => x.Note).UseCollation("ci");
        Declare(modelBuilder, declared);
    }

    /// <summary>The key states the collation its column has: one key with <see cref="InItsColumns" /> to the planner (#285).</summary>
    public sealed class InTheStated : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Unique([pg.Key(x => x.Note!).Collate("ci")], name: Name));
    }

    public sealed class InItsColumns : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Unique(x => x.Note, name: Name));
    }

    public sealed class ConstraintInItsColumns : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Exclusion(pg.Equal(x => x.Note).Overlaps(x => x.Period), name: Name));
    }

    /// <summary>The key states <c>default</c>, which is what a column that states none has.</summary>
    public sealed class InTheDefault : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Unique([pg.Key(x => x.Note!).Collate("default")], name: Name), stated: false);
    }

    public sealed class AlwaysTrueByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("true"), name: Name));
    }

    public sealed class AlwaysTrue : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.BTree(x => x.GranteeId, where: x => true, name: Name));
    }

    public sealed class ConstraintAlwaysTrue : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.Exclusion(pg.Overlaps(x => x.Period), where: x => Sql.Raw<bool>("true"), name: Name));
    }

    public sealed class OverAReal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RoleId} > '0.1234567'::real"), name: Name));
    }

    /// <summary>
    /// A condition on an instant. Moscow kept the name MSK when it went from four hours to three on
    /// 26 October 2014: half past one in the morning was twice.
    /// </summary>
    public sealed class OverAnInstant : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Declare(modelBuilder, pg => pg.BTree(x => x.GranteeId, where: x => Sql.Raw<bool>("{RevokedOn}::timestamp > ('2014-10-26 01:30:00+04'::timestamptz AT TIME ZONE 'UTC')"), name: Name));
    }

    /// <summary>The guard that keeps a dossier of more pages than a <c>real</c> says.</summary>
    public sealed class GuardedOverAReal : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Dossier>(dossier =>
            {
                dossier.ToTable("dossiers").Ignore(x => x.Entries);
                dossier.DeclarePostgres(pg => [pg.DeleteGuard(CatalogColumns.Guard, when: x => Sql.Raw<bool>("{Pages} > '0.1234567'::real"))]);
            });
        }
    }
}

/// <summary>
/// The verifier over a database in which an object is there under every column a declaration
/// states, and does not do what it is there for (#593, #594, #596), and over one it called
/// different although the server built it (#595). Each change by hand comes with the statement it
/// lets through.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgCatalogStateLiveTests
{
    private static SchemaVerificationReport Verify<TModel>(string connection, bool readOnly = false) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(connection);
        return context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();
    }

    private static LiveDatabase Created<TModel>() where TModel : ITestModel
    {
        var database = new LiveDatabase();
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database;
    }

    private static void AssertClean<TModel>(LiveDatabase database, string when) where TModel : ITestModel
    {
        var report = Verify<TModel>(database.ConnectionString);
        Assert.IsTrue(report.IsClean, $"{when}: {string.Join("\n", report.NotPresent)}");
    }

    private static string Differences<TModel>(LiveDatabase database, string session = "") where TModel : ITestModel
    {
        var report = Verify<TModel>(database.ConnectionString + session);
        Assert.IsFalse(report.IsClean, $"The report is clean:\n{string.Join("\n", report.Objects)}");
        return string.Join(" | ", report.NotPresent.SelectMany(o => Assert.IsInstanceOfType<CatalogFinding.Different>(o.Finding, o.ToString()).Facets));
    }

    /// <summary>
    /// As prepared, the report is clean and the statement refused. After the change the statement
    /// is taken, and the report says what differs.
    /// </summary>
    private static void NoLongerHeld<TModel>(string prepared, string change, string statement, string refusal, string expected) where TModel : ITestModel
    {
        using var database = Created<TModel>();
        if (prepared.Length > 0) database.Execute(prepared);
        AssertClean<TModel>(database, "The control, as prepared");
        Assert.AreEqual(refusal, Assert.ThrowsExactly<PostgresException>(() => database.Execute(statement), "The control: as prepared the statement is refused.").SqlState);

        database.Execute(change);
        database.Execute(statement);

        Assert.AreEqual(expected, Differences<TModel>(database));
    }

    private const string Columns = """INSERT INTO role_grants ("Id", "GranteeId", "RoleId", "Period", "Note") """;
    private const string TwoAlike = Columns + "OVERRIDING SYSTEM VALUE VALUES (1, 7, 1, '[2026-01-01,2026-02-01)', 'A'), (2, 7, 1, '[2026-01-01,2026-02-01)', 'a')";
    private const string DeleteOne = """INSERT INTO dossiers ("Id", "Locked", "Pages") OVERRIDING SYSTEM VALUE VALUES (1, true, 1); DELETE FROM dossiers""";

    // ── A partition ──

    // The partition a row goes to is two tables down.
    private const string PartitionedDossiers =
        $"""
        ALTER TABLE dossiers RENAME TO before; CREATE TABLE dossiers (LIKE before) PARTITION BY LIST ("Pages");
        CREATE TABLE dossiers_few PARTITION OF dossiers FOR VALUES IN (1, 2) PARTITION BY LIST ("Pages");
        CREATE TABLE dossiers_1 PARTITION OF dossiers_few FOR VALUES IN (1);
        CREATE TRIGGER {CatalogColumns.Guard} BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Locked") EXECUTE FUNCTION codometis_row_constraint();
        """;

    /// <summary>
    /// A partition's rows are guarded by the partition's own copy of the trigger. Disabled there, as
    /// a restore with <c>--disable-triggers</c> leaves it, the guarded row goes, and the table's own
    /// trigger says what it said.
    /// </summary>
    [TestMethod]
    [DataRow("ALTER TABLE dossiers_1 DISABLE TRIGGER ALL", "disabled")]
    [DataRow($"ALTER TABLE dossiers_1 ENABLE REPLICA TRIGGER {CatalogColumns.Guard}", "enabled on a replica only")]
    public void A_guard_that_is_not_enabled_on_a_partition_is_different(string change, string state)
        => NoLongerHeld<StateModels.Guarded>(PartitionedDossiers, change, """INSERT INTO dossiers ("Id", "Locked", "Pages") VALUES (1, true, 1); DELETE FROM dossiers""", "23514",
            $"enabled is {state} on dossiers_1, declared enabled");

    private const string PartitionedGrants =
        """
        ALTER TABLE role_grants RENAME TO before; ALTER TABLE before DROP CONSTRAINT o; CREATE TABLE role_grants (LIKE before) PARTITION BY LIST ("GranteeId");
        CREATE TABLE role_grants_some PARTITION OF role_grants FOR VALUES IN (7, 8) PARTITION BY LIST ("GranteeId");
        CREATE TABLE role_grants_7 PARTITION OF role_grants_some FOR VALUES IN (7);
        ALTER TABLE role_grants ADD CONSTRAINT o EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED;
        """;

    /// <summary>
    /// The same for the trigger a deferred constraint is checked through, which is one of each
    /// partition's constraint and no copy of the table's. PostgreSQL 16 has no exclusion
    /// constraint on a partitioned table.
    /// </summary>
    [TestMethod]
    public void A_deferred_constraint_whose_trigger_is_not_enabled_on_a_partition_is_different()
    {
        if (RefusedBefore17()) return;

        NoLongerHeld<StateModels.Deferred>(PartitionedGrants, "ALTER TABLE role_grants_7 DISABLE TRIGGER ALL",
            Columns + "VALUES (1, 7, 1, '[2026-01-01,2026-02-01)', 'A'), (2, 7, 1, '[2026-01-01,2026-02-01)', 'a')", "23P01",
            "trigger is disabled on role_grants_7, declared enabled");
    }

    /// <summary>
    /// PostgreSQL takes a constraint that is checked at once for a partition's copy of a deferred
    /// one, when a table that has one is attached: a transaction that is right at its end is refused
    /// in that partition alone.
    /// </summary>
    [TestMethod]
    public void A_partition_attached_with_a_constraint_that_is_not_deferred_is_different()
    {
        if (RefusedBefore17()) return;

        using var database = Created<StateModels.Deferred>();
        database.Execute(PartitionedGrants);
        AssertClean<StateModels.Deferred>(database, "The control, in partitions");

        database.Execute(
            """
            CREATE TABLE role_grants_9 (LIKE role_grants); ALTER TABLE role_grants_9 ADD CONSTRAINT o9 EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&);
            ALTER TABLE role_grants ATTACH PARTITION role_grants_9 FOR VALUES IN (9);
            """);

        Assert.AreEqual(
            "catalog is condeferrable=false on role_grants_9, condeferred=false on role_grants_9, declared condeferrable=true, condeferred=true",
            Differences<StateModels.Deferred>(database));
    }

    // Says what the server says instead, so that the test is no pass on nothing there.
    private static bool RefusedBefore17()
    {
        using var database = Created<StateModels.Deferred>();
        using var connection = database.Open();
        if (connection.PostgreSqlVersion.Major >= 17) return false;

        Assert.AreEqual("0A000", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(PartitionedGrants)).SqlState);
        return true;
    }

    private const string PartitionedUnique =
        """
        DROP INDEX o; ALTER TABLE role_grants RENAME TO before; CREATE TABLE role_grants (LIKE before) PARTITION BY LIST ("GranteeId");
        CREATE TABLE role_grants_7 PARTITION OF role_grants FOR VALUES IN (7); CREATE UNIQUE INDEX o ON role_grants ("GranteeId");
        """;

    /// <summary>A partition's own index is what its rows are checked by.</summary>
    [TestMethod]
    public void A_unique_index_the_server_does_not_maintain_on_a_partition_is_different()
        => NoLongerHeld<StateModels.Unique>(
            PartitionedUnique,
            "UPDATE pg_catalog.pg_index SET indisready = false WHERE indrelid = 'role_grants_7'::regclass",
            Columns + "VALUES (1, 7, 1, 'empty', 'A'), (2, 7, 1, 'empty', 'a')", "23505",
            "catalog is indisready=false on role_grants_7, declared indisready=true");

    /// <summary>
    /// What else is read of a partition's copy, and of the trigger a deferred constraint is checked
    /// through, each changed by itself in a transaction that is rolled back.
    /// </summary>
    [TestMethod]
    public void Each_column_read_of_a_copy_and_of_a_recheck_is_said_when_it_is_changed()
    {
        const string index = "UPDATE pg_catalog.pg_index SET {0} WHERE indrelid = 'role_grants_7'::regclass";
        Each<StateModels.Unique>(PartitionedUnique, index,
            ("indisvalid = false", "catalog is indisvalid=false on role_grants_7, declared indisvalid=true"),
            ("indisunique = false", "catalog is indisunique=false on role_grants_7, declared indisunique=true"),
            ("indnullsnotdistinct = true", "catalog is indnullsnotdistinct=true on role_grants_7, declared indnullsnotdistinct=false"));

        const string recheck = "UPDATE pg_catalog.pg_trigger SET {0} WHERE tgconstraint = (SELECT oid FROM pg_catalog.pg_constraint WHERE conname = 'o')";
        Each<StateModels.Deferred>("", recheck,
            ("tgtype = 5", "catalog is tgtype=5, declared tgtype=21"),
            ("tgfoid = 'pg_catalog.suppress_redundant_updates_trigger'::regproc", "catalog is tgfoid=suppress_redundant_updates_trigger, declared tgfoid=unique_key_recheck"),
            ("tgqual = (SELECT adbin FROM pg_catalog.pg_attrdef LIMIT 1)", "catalog is tgqual=a condition, declared tgqual=none"));

        const string copy = "UPDATE pg_catalog.pg_trigger SET {0} WHERE tgrelid = 'dossiers_1'::regclass";
        Each<StateModels.Guarded>(PartitionedDossiers, copy,
            ("tgtype = 7", "catalog is tgtype=7 on dossiers_1, declared tgtype=11"),
            ("tgfoid = 'pg_catalog.suppress_redundant_updates_trigger'::regproc", "catalog is tgfoid=suppress_redundant_updates_trigger on dossiers_1, declared tgfoid=codometis_row_constraint"),
            ("tgnargs = 1", "catalog is tgnargs=1 on dossiers_1, declared tgnargs=0"));

        if (RefusedBefore17()) return;

        Each<StateModels.Deferred>(PartitionedGrants, "UPDATE pg_catalog.pg_constraint SET {0} WHERE conrelid = 'role_grants_7'::regclass AND contype = 'x'",
            // The recheck's own word for it is another column, and it goes by that.
            ("condeferred = false", "catalog is condeferred=false on role_grants_7, tginitdeferred=true on role_grants_7, declared condeferred=true, tginitdeferred=false"),
            ("conexclop = conexclop[2:2] || conexclop[1:1]", null));

        static void Each<TModel>(string prepared, string change, params (string Set, string? Expected)[] changes) where TModel : ITestModel
        {
            using var database = Created<TModel>();
            // A default, for the tree of an expression the catalog takes where a condition stands.
            database.Execute("CREATE TABLE aside (a integer DEFAULT 1); " + prepared);
            using var context = Contexts.Of<TModel>(database.ConnectionString);
            context.Database.OpenConnection();
            foreach (var (set, expected) in changes)
            {
                using var transaction = context.Database.BeginTransaction();
                ((NpgsqlConnection)context.Database.GetDbConnection()).Execute(string.Format(System.Globalization.CultureInfo.InvariantCulture, change, set));

                var found = string.Join(" | ", context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent
                    .SelectMany(o => o.Finding is CatalogFinding.Different different ? different.Facets.Select(facet => facet.ToString()) : [o.ToString()]));

                if (expected is not null) Assert.AreEqual(expected, found, set);
                else StringAssert.StartsWith(found, "catalog is conexclop=", set);
            }
        }
    }

    // ── What the server maintains and checks by ──

    [TestMethod]
    [DataRow("UPDATE pg_catalog.pg_index SET indisready = false WHERE indexrelid = 'o'::regclass", "catalog is indisready=false, declared indisready=true")]
    [DataRow("UPDATE pg_catalog.pg_index SET indislive = false WHERE indexrelid = 'o'::regclass", "catalog is indislive=false, declared indislive=true")]
    [DataRow("UPDATE pg_catalog.pg_index SET indimmediate = false WHERE indexrelid = 'o'::regclass", "catalog is indimmediate=false, declared indimmediate=true")]
    [DataRow("UPDATE pg_catalog.pg_class SET relhasindex = false WHERE oid = 'role_grants'::regclass", "catalog is relhasindex=false, declared relhasindex=true")]
    public void A_unique_index_the_server_does_not_check_rows_by_is_different(string change, string expected)
        => NoLongerHeld<StateModels.Unique>("", change, TwoAlike, "23505", expected);

    [TestMethod]
    [DataRow("UPDATE pg_catalog.pg_index SET indisready = false WHERE indexrelid = 'o'::regclass", "catalog is indisready=false, declared indisready=true")]
    [DataRow("UPDATE pg_catalog.pg_index SET indisexclusion = false WHERE indexrelid = 'o'::regclass", "catalog is indisexclusion=false, declared indisexclusion=true")]
    public void A_constraint_the_server_does_not_check_rows_by_is_different(string change, string expected)
        => NoLongerHeld<StateModels.AtOnce>("", change, TwoAlike, "23P01", expected);

    [TestMethod]
    [DataRow("UPDATE pg_catalog.pg_class SET relhastriggers = false WHERE oid = 'role_grants'::regclass", "catalog is relhastriggers=false, declared relhastriggers=true")]
    [DataRow("DELETE FROM pg_catalog.pg_trigger WHERE tgconstraint = (SELECT oid FROM pg_catalog.pg_constraint WHERE conname = 'o')", "trigger is not there, declared enabled")]
    public void A_deferred_constraint_without_a_trigger_is_different(string change, string expected)
        => NoLongerHeld<StateModels.Deferred>("", change, TwoAlike, "23P01", expected);

    [TestMethod]
    public void A_guard_on_a_table_marked_as_without_triggers_is_different()
        => NoLongerHeld<StateModels.Guarded>("", "UPDATE pg_catalog.pg_class SET relhastriggers = false WHERE oid = 'dossiers'::regclass", DeleteOne, "23514",
            "catalog is relhastriggers=false, declared relhastriggers=true");

    // ── An operator ──

    /// <summary>
    /// An operator of the declared name in another schema is another operator, as a class and a
    /// collation are (#293): here one that is never true, so that no two rows overlap.
    /// </summary>
    [TestMethod]
    public void A_constraint_over_an_operator_of_the_name_in_another_schema_is_different()
        => NoLongerHeld<StateModels.AtOnce>("",
            """
            ALTER TABLE role_grants DROP CONSTRAINT o; CREATE SCHEMA other;
            CREATE FUNCTION other.never(daterange, daterange) RETURNS boolean LANGUAGE sql IMMUTABLE AS 'SELECT false';
            CREATE OPERATOR other.&& (LEFTARG = daterange, RIGHTARG = daterange, FUNCTION = other.never, COMMUTATOR = OPERATOR(other.&&));
            ALTER OPERATOR FAMILY range_ops USING gist ADD OPERATOR 1 other.&& (daterange, daterange);
            ALTER TABLE role_grants ADD CONSTRAINT o EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH OPERATOR(other.&&));
            """,
            TwoAlike, "23P01",
            "keys is GranteeId WITH =, Period WITH OPERATOR(other.&&), declared GranteeId WITH =, Period WITH &&");

    // ── A collation ──

    private const string InAnother = """ALTER TABLE role_grants ALTER COLUMN "Note" TYPE text COLLATE "C" """;

    /// <summary>
    /// An index takes its column's collation and follows it (#594). The key is held to the collation
    /// it has in the model: the one it states, also where that is its column's and so no part of what
    /// is created, and its column's where it states none.
    /// </summary>
    [TestMethod]
    public void A_key_whose_column_was_given_another_collation_is_different()
    {
        const string expected = "keys is Note COLLATE C, declared Note COLLATE ci";
        NoLongerHeld<StateModels.InTheStated>("", InAnother, TwoAlike, "23505", expected);
        NoLongerHeld<StateModels.InItsColumns>("", InAnother, TwoAlike, "23505", expected);
        NoLongerHeld<StateModels.ConstraintInItsColumns>("", InAnother, TwoAlike, "23P01", "keys is Note COLLATE C WITH =, Period WITH &&, declared Note COLLATE ci WITH =, Period WITH &&");
    }

    [TestMethod]
    public void A_key_that_states_the_default_over_a_column_given_another_collation_is_different()
    {
        using var database = Created<StateModels.InTheDefault>();
        AssertClean<StateModels.InTheDefault>(database, "The control, as created");

        database.Execute("""ALTER TABLE role_grants ALTER COLUMN "Note" TYPE text COLLATE "ci" """);

        Assert.AreEqual("keys is Note COLLATE ci, declared Note COLLATE default", Differences<StateModels.InTheDefault>(database));
        Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => database.Execute(TwoAlike)).SqlState, "Two rows the declared index takes.");
    }

    /// <summary>The index is what was declared, whatever became of its column: the other side of the same rule.</summary>
    [TestMethod]
    public void An_index_in_the_models_collation_is_present_over_a_column_that_has_another()
    {
        using var database = Created<StateModels.InItsColumns>();

        database.Execute(InAnother + """; DROP INDEX o; CREATE UNIQUE INDEX o ON role_grants ("Note" COLLATE "ci")""");

        AssertClean<StateModels.InItsColumns>(database, "In the model's collation");
        AssertClean<StateModels.InTheStated>(database, "In the model's collation, stated");
    }

    // ── A condition that is always true ──

    /// <summary>
    /// PostgreSQL keeps no condition that is the constant true, so an index declared with one has none
    /// from the day it is created (#595). That is the server's to say, and with the write forbidden
    /// nobody can.
    /// </summary>
    [TestMethod]
    public void An_object_whose_condition_is_always_true_is_present_as_created()
    {
        AsCreated<StateModels.AlwaysTrue>();
        AsCreated<StateModels.AlwaysTrueByHand>();
        AsCreated<StateModels.ConstraintAlwaysTrue>();

        static void AsCreated<TModel>() where TModel : ITestModel
        {
            using var database = Created<TModel>();
            AssertClean<TModel>(database, typeof(TModel).Name);

            var unverifiable = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<TModel>(database.ConnectionString, readOnly: true).Objects.Single().Finding);
            StringAssert.Contains(unverifiable.Reason, "its condition was not compared");
        }
    }

    // ── The session's settings ──

    /// <summary>
    /// The server writes a constant the way the session says, and two of its ways leave out what
    /// tells two apart (#596): the last digits of a number under <c>extra_float_digits = 0</c>, and
    /// the offset of an instant under a <c>DateStyle</c> that writes the zone's abbreviation. The
    /// control is the server's text in that session, which is one for both.
    /// </summary>
    [TestMethod]
    public void A_condition_on_another_constant_is_different_whatever_the_session_writes()
    {
        const string real = "'0.1234567'::real", another = "'0.1234568'::real";
        const string instant = "'2014-10-26 01:30:00+04'::timestamptz", later = "'2014-10-26 01:30:00+03'::timestamptz";
        const string digits = "SET extra_float_digits = 0", moscow = "SET DateStyle = 'SQL, DMY'; SET TimeZone = 'Europe/Moscow'";

        Compare<StateModels.OverAReal>(real, another, digits, ";Options=-c extra_float_digits=0",
            condition => $"""DROP INDEX o; CREATE INDEX o ON role_grants ("GranteeId") WHERE "RoleId" > {condition}""");
        Compare<StateModels.OverAnInstant>(instant, later, moscow, ";Options=-c DateStyle=SQL,DMY -c TimeZone=Europe/Moscow",
            condition => $"""DROP INDEX o; CREATE INDEX o ON role_grants ("GranteeId") WHERE "RevokedOn"::timestamp > ({condition} AT TIME ZONE 'UTC')""");
        Compare<StateModels.GuardedOverAReal>(real, another, digits, ";Options=-c extra_float_digits=0",
            condition => $"""DROP TRIGGER {CatalogColumns.Guard} ON dossiers; CREATE TRIGGER {CatalogColumns.Guard} BEFORE DELETE ON dossiers FOR EACH ROW WHEN (OLD."Pages" > {condition}) EXECUTE FUNCTION codometis_row_constraint()""");

        static void Compare<TModel>(string declared, string other, string settings, string session, Func<string, string> built) where TModel : ITestModel
        {
            using var database = Created<TModel>();
            using (var connection = database.Open())
            {
                connection.Execute(settings);
                Assert.AreEqual("true", connection.Column($"SELECT ({declared}::text = {other}::text AND {declared} <> {other})::text").Single(), "The premise: two constants, and one text of the session's.");
            }

            Assert.IsTrue(Verify<TModel>(database.ConnectionString + session).IsClean, "The control: as created, in that session.");

            database.Execute(built(other));

            StringAssert.StartsWith(Differences<TModel>(database), "condition is ", "The control: in a session as it is.");
            StringAssert.StartsWith(Differences<TModel>(database, session), "condition is ");
        }
    }

    /// <summary>Inside a transaction of the caller's each setting is what it was after a reading, for each reader.</summary>
    [TestMethod]
    public void The_sessions_settings_are_what_they_were()
    {
        using var database = Created<StateModels.OverAReal>();
        using var context = Contexts.Of<StateModels.OverAReal>(database.ConnectionString);
        context.Database.OpenConnection();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        using var transaction = context.Database.BeginTransaction();
        connection.Execute("SET jit = on; SET extra_float_digits = 0; SET DateStyle = 'SQL, DMY'");

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);
        // A savepoint takes the settings back with it, so the reader is asked by itself.
        Internal.PgCatalog.ReadAsync(connection, null, [(null, "role_grants", "o")], constraints: false, CancellationToken.None).GetAwaiter().GetResult();

        CollectionAssert.AreEqual(
            new[] { "on", "0", "SQL, DMY" },
            connection.Column("SELECT current_setting(s) FROM unnest(ARRAY['jit', 'extra_float_digits', 'datestyle']) WITH ORDINALITY u(s, at) ORDER BY at"));
        CollectionAssert.AreEqual(
            new[] { "on", "0", "SQL, DMY" },
            connection.Column("SELECT current_setting('schemakit.' || s) FROM unnest(ARRAY['jit', 'extra_float_digits', 'datestyle']) WITH ORDINALITY u(s, at) ORDER BY at"),
            "The reader put them aside.");
    }
}
