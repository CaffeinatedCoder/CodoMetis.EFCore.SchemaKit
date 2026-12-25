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

    /// <summary>The same with a fill factor.</summary>
    public sealed class Filled : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.Unique(x => x.GranteeId, fillFactor: 70, name: Name));
    }

    /// <summary>The same in the other order.</summary>
    public sealed class Descending : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Declare(modelBuilder, pg => pg.Unique([pg.Key(x => x.GranteeId).Desc()], name: Name));
    }

    /// <summary>An index of each access method, each with the storage parameters it has.</summary>
    public sealed class EachWithParameters : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
            [
                pg.Unique([pg.Key(x => x.GranteeId).Desc(), pg.Key(x => x.RoleId)], fillFactor: 70, name: "o_unique"),
                pg.BTree([pg.Key(x => x.Note).NullsFirst()], fillFactor: 55, deduplicateItems: false, name: "o_btree"),
                pg.Hash(x => x.RoleId, fillFactor: 65, name: "o_hash"),
                pg.Gist(x => x.Period, fillFactor: 60, name: "o_gist"),
                pg.SpGist(x => x.Period, fillFactor: 75, name: "o_spgist"),
                pg.Gin(x => Sql.Raw<string>("to_tsvector('simple', {Note})"), fastUpdate: false, pendingListLimit: 128, name: "o_gin"),
                pg.Brin(x => x.Id, pagesPerRange: 32, autosummarize: true, name: "o_brin"),
            ]);
    }

    /// <summary>An index whose fill factor is stated, beside one whose condition only a write compares.</summary>
    public sealed class FilledBesideACondition : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
            [
                pg.BTree(x => x.GranteeId, fillFactor: 90, name: Name),
                pg.BTree(x => x.RoleId, where: x => x.RevokedOn == null, name: "p"),
            ]);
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

    /// <summary>The same three with something only the server's text says: a condition, and a key that is an expression.</summary>
    public sealed class InTheStatedWithACondition : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Unique([pg.Key(x => x.Note!).Collate("ci")], where: x => x.RevokedOn == null, name: Name));
    }

    public sealed class InItsColumnsWithACondition : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Unique(x => x.Note, where: x => x.RevokedOn == null, name: Name));
    }

    public sealed class InItsColumnsBesideAnExpression : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.BTree([pg.Key(x => x.Note), pg.Key(x => Sql.Raw<int>("{GranteeId} + {RoleId}"))], name: Name));
    }

    public sealed class ConstraintInItsColumnsWithACondition : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Collated(modelBuilder, pg => pg.Exclusion(pg.Equal(x => x.Note).Overlaps(x => x.Period), where: x => x.RevokedOn == null, name: Name));
    }

    /// <summary>A column that states the collation the database has, under its own name.</summary>
    public sealed class InTheDatabasesOwn : ITestModel
    {
        public static string Collation { get; set; } = "";

        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<RoleGrant>().Property(x => x.Note).UseCollation(Collation);
            Declare(modelBuilder, pg => pg.BTree(x => x.Note, name: Name));
        }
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
    /// Every flag that is read of a partition's copy, changed by itself on the partition in a
    /// transaction that is rolled back. <c>PgCatalogStatementTests</c> holds the table to the flags
    /// the two statements ask for.
    /// </summary>
    [TestMethod]
    public void Each_flag_read_of_a_partitions_copy_is_said_when_it_is_changed_there()
    {
        Each<StateModels.Unique>(PartitionedUnique, CatalogColumns.CopiesOfAnIndex);
        Each<StateModels.Guarded>(PartitionedDossiers, CatalogColumns.CopiesOfAGuard);
        if (!RefusedBefore17()) Each<StateModels.Deferred>(PartitionedGrants, CatalogColumns.CopiesOfAConstraint);

        // The trigger a deferred constraint of the table's own is checked through.
        const string recheck = "UPDATE pg_catalog.pg_trigger SET {0} WHERE tgconstraint = (SELECT oid FROM pg_catalog.pg_constraint WHERE conname = 'o')";
        Each<StateModels.Deferred>("",
        [
            new("tgtype", string.Format(System.Globalization.CultureInfo.InvariantCulture, recheck, "tgtype = 5"), "catalog is tgtype=5, declared tgtype=21"),
            new("tgfoid", string.Format(System.Globalization.CultureInfo.InvariantCulture, recheck, "tgfoid = 'pg_catalog.suppress_redundant_updates_trigger'::regproc"), "catalog is tgfoid=suppress_redundant_updates_trigger, declared tgfoid=unique_key_recheck"),
            new("tgqual", string.Format(System.Globalization.CultureInfo.InvariantCulture, recheck, "tgqual = (SELECT adbin FROM pg_catalog.pg_attrdef LIMIT 1)"), "catalog is tgqual=a condition, declared tgqual=none"),
        ]);

        static void Each<TModel>(string prepared, CatalogColumns.OfACopy[] changes) where TModel : ITestModel
        {
            using var database = Created<TModel>();
            // A default, for the tree of an expression the catalog takes where a condition stands.
            database.Execute("CREATE TABLE aside (a integer DEFAULT 1); " + prepared);
            AssertClean<TModel>(database, "The control, as prepared");
            using var context = Contexts.Of<TModel>(database.ConnectionString);
            context.Database.OpenConnection();
            List<string> wrong = [];
            foreach (var change in changes)
            {
                using var transaction = context.Database.BeginTransaction();
                ((NpgsqlConnection)context.Database.GetDbConnection()).Execute(change.ByHand);

                var found = string.Join(" | ", context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent
                    .SelectMany(o => o.Finding is CatalogFinding.Different different ? different.Facets.Select(facet => facet.ToString()) : [o.ToString()]));
                if (found != change.Finding) wrong.Add($"{change.Flag}: expected '{change.Finding}', found '{found}'");
            }

            Assert.AreEqual("", string.Join("\n", wrong));
        }
    }

    /// <summary>
    /// PostgreSQL takes an index the partition has for its copy, a key's included, whether the
    /// partition is made with it or attached with it. A primary key and a unique constraint refuse
    /// what the declared index refuses, so the index is what was declared.
    /// </summary>
    [TestMethod]
    [DataRow("PRIMARY KEY")]
    [DataRow("UNIQUE")]
    public void A_unique_index_whose_copy_is_a_key_of_the_partitions_own_is_present(string key)
    {
        using var database = Created<StateModels.Unique>();
        database.Execute(PartitionedWith($"""{key} ("GranteeId")""") + $"""
            CREATE TABLE role_grants_10 (LIKE role_grants); ALTER TABLE role_grants_10 ADD {key} ("GranteeId");
            ALTER TABLE role_grants ATTACH PARTITION role_grants_10 FOR VALUES IN (10);
            """);

        AssertIsACopy(database, "role_grants_9", "role_grants_10");
        AssertClean<StateModels.Unique>(database, $"With a {key} of the partitions' own");
        foreach (var grantee in new[] { 9, 10 })
            Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => database.Execute(TwoOf(grantee))).SqlState);
    }

    /// <summary>One that can be deferred is another matter: a transaction holds two rows of one key until its end.</summary>
    [TestMethod]
    public void A_unique_index_whose_copy_is_a_constraint_that_can_be_deferred_is_different()
    {
        using var database = Created<StateModels.Unique>();
        database.Execute(PartitionedWith("""UNIQUE ("GranteeId") DEFERRABLE INITIALLY DEFERRED"""));

        AssertIsACopy(database, "role_grants_9");
        database.Execute($"BEGIN; {TwoOf(9)}; ROLLBACK");
        Assert.AreEqual("catalog is indimmediate=false on role_grants_9, declared indimmediate=true", Differences<StateModels.Unique>(database));
    }

    /// <summary>
    /// What the server does not compare when it takes an index of the partition's for the copy: the
    /// order of its keys, its storage parameters and the parameters of its operator classes. The
    /// parameters are compared by what the server reads them as, as the index's own are (#295).
    /// </summary>
    [TestMethod]
    [DataRow("""("GranteeId") WITH (fillfactor = 70)""", null)]
    [DataRow("""("GranteeId") WITH (fillfactor = '0x46')""", null)]
    [DataRow("""("GranteeId") WITH (fillfactor = 20)""", "storage parameters is fillfactor=20 on role_grants_9, declared fillfactor=70")]
    [DataRow("""("GranteeId")""", "storage parameters is none on role_grants_9, declared fillfactor=70")]
    [DataRow("""("GranteeId") WITH (fillfactor = 70, deduplicate_items = off)""", "storage parameters is deduplicate_items=off, fillfactor=70 on role_grants_9, declared fillfactor=70")]
    [DataRow("""("GranteeId" DESC) WITH (fillfactor = 70)""", "catalog is indoption=3 on role_grants_9, declared indoption=0")]
    public void A_copy_that_is_an_index_of_the_partitions_own_is_compared(string own, string? expected)
    {
        using var database = Created<StateModels.Filled>();
        database.Execute(PartitionedWith("CHECK (true)", $"CREATE UNIQUE INDEX ON role_grants_9 {own};", " WITH (fillfactor = 70)"));
        AssertIsACopy(database, "role_grants_9");

        if (expected is null) AssertClean<StateModels.Filled>(database, own);
        else Assert.AreEqual(expected, Differences<StateModels.Filled>(database));
    }

    /// <summary>
    /// PostgreSQL gives each index it makes on a partition the declared one's storage parameters and
    /// order, whichever way the partition comes to the table, so nothing is said of a table whose
    /// copies are the server's own. Of each access method, since the parameters are the method's.
    /// </summary>
    [TestMethod]
    public void The_copies_the_server_makes_have_the_declared_parameters_for_every_access_method()
    {
        using var database = Created<StateModels.EachWithParameters>();
        using var connection = database.Open();
        var definitions = connection.Column("SELECT pg_get_indexdef(indexrelid) FROM pg_index WHERE indrelid = 'role_grants'::regclass AND NOT indisprimary");
        CollectionAssert.AreEquivalent(
            typeof(PgIndex).GetNestedTypes().Where(type => type.IsSubclassOf(typeof(PgIndex))).Select(type => type.Name.ToLowerInvariant()).ToList(),
            connection.Column("SELECT DISTINCT a.amname::text FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am a ON a.oid = c.relam WHERE i.indrelid = 'role_grants'::regclass AND c.reloptions IS NOT NULL"),
            "The premise: an index of every access method, each with a parameter.");

        connection.Execute($"""
            ALTER TABLE role_grants RENAME TO before; DROP INDEX {string.Join(", ", connection.Column("SELECT indexrelid::regclass::text FROM pg_index WHERE indrelid = 'role_grants'::regclass AND NOT indisprimary"))};
            CREATE TABLE role_grants (LIKE before) PARTITION BY LIST ("GranteeId");
            CREATE TABLE role_grants_1 PARTITION OF role_grants FOR VALUES IN (1);
            CREATE TABLE role_grants_some PARTITION OF role_grants FOR VALUES IN (2, 3) PARTITION BY LIST ("GranteeId");
            CREATE TABLE role_grants_2 PARTITION OF role_grants_some FOR VALUES IN (2);
            {string.Join(";", definitions)};
            CREATE TABLE role_grants_3 PARTITION OF role_grants_some FOR VALUES IN (3);
            CREATE TABLE role_grants_4 PARTITION OF role_grants FOR VALUES IN (4);
            CREATE TABLE role_grants_5 (LIKE role_grants); ALTER TABLE role_grants ATTACH PARTITION role_grants_5 FOR VALUES IN (5);
            CREATE TABLE role_grants_6 (LIKE role_grants INCLUDING ALL); ALTER TABLE role_grants ATTACH PARTITION role_grants_6 FOR VALUES IN (6);
            CREATE TABLE role_grants_rest PARTITION OF role_grants DEFAULT;
            """);
        Assert.AreEqual(
            $"{8 * definitions.Count}",
            connection.Column("SELECT count(*)::text FROM pg_index i JOIN pg_inherits h ON h.inhrelid = i.indexrelid WHERE i.indrelid::regclass::text LIKE 'role_grants_%'").Single(),
            "The premise: a copy of each index on each of the eight tables below.");

        AssertClean<StateModels.EachWithParameters>(database, "With the copies the server made");

        var gin = connection.Column("SELECT c.oid::regclass::text FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_am a ON a.oid = c.relam WHERE i.indrelid = 'role_grants_4'::regclass AND a.amname = 'gin'").Single();
        connection.Execute($"ALTER INDEX {gin} SET (gin_pending_list_limit = 256)");
        Assert.AreEqual(
            "storage parameters is fastupdate=off, gin_pending_list_limit=256 on role_grants_4, declared fastupdate=off, gin_pending_list_limit=128",
            Differences<StateModels.EachWithParameters>(database),
            "The control: one copy changed by hand.");
    }

    /// <summary>
    /// A record: a primary key of the partition's own is the copy of a declared index with a fill
    /// factor or another order too, and is not that index. It refuses the same rows. The fill factor
    /// can be given to it; a primary key has no order to give.
    /// </summary>
    [TestMethod]
    public void A_partitions_own_primary_key_is_different_from_an_index_with_a_parameter_or_another_order()
    {
        Of<StateModels.Filled>("""("GranteeId")""", " WITH (fillfactor = 70)", "storage parameters is none on role_grants_9, declared fillfactor=70", cleared: "ALTER INDEX role_grants_9_pkey SET (fillfactor = 70)");
        Of<StateModels.Descending>("""("GranteeId" DESC)""", "", "catalog is indoption=0 on role_grants_9, declared indoption=3", cleared: null);

        static void Of<TModel>(string keys, string options, string expected, string? cleared) where TModel : ITestModel
        {
            using var database = Created<TModel>();
            database.Execute(PartitionedWith("""PRIMARY KEY ("GranteeId")""", options: options, keys: keys));
            AssertIsACopy(database, "role_grants_9");
            Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => database.Execute(TwoOf(9))).SqlState);

            Assert.AreEqual(expected, Differences<TModel>(database));

            if (cleared is null) return;
            database.Execute(cleared);
            AssertClean<TModel>(database, cleared);
        }
    }

    /// <summary>The same comparison for a constraint, whose declaration states no parameter: PostgreSQL takes one that has for the copy.</summary>
    [TestMethod]
    public void A_partitions_own_constraint_with_a_storage_parameter_is_different()
    {
        if (RefusedBefore17()) return;

        using var database = Created<StateModels.Deferred>();
        database.Execute(PartitionedGrants);
        Attach(9, "");
        AssertClean<StateModels.Deferred>(database, "The control, with a constraint of its own that has none");

        Attach(10, "WITH (fillfactor = 20)");

        Assert.AreEqual("storage parameters is fillfactor=20 on role_grants_10, declared none", Differences<StateModels.Deferred>(database));

        void Attach(int grantee, string options)
        {
            database.Execute($"""
                CREATE TABLE role_grants_{grantee} (LIKE role_grants);
                ALTER TABLE role_grants_{grantee} ADD CONSTRAINT o{grantee} EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) {options} DEFERRABLE INITIALLY DEFERRED;
                ALTER TABLE role_grants ATTACH PARTITION role_grants_{grantee} FOR VALUES IN ({grantee});
                """);
            AssertIsACopy(database, $"role_grants_{grantee}");
        }
    }

    [TestMethod]
    public void A_copy_whose_storage_parameter_is_not_read_is_unverifiable()
    {
        using var database = Created<StateModels.Filled>();
        database.Execute(PartitionedWith("CHECK (true)", """CREATE UNIQUE INDEX ON role_grants_9 ("GranteeId") WITH (fillfactor = '7e1');""", " WITH (fillfactor = 70)"));

        var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<StateModels.Filled>(database.ConnectionString).Objects.Single().Finding);
        StringAssert.Contains(finding.Reason, "fillfactor=7e1");
    }

    /// <summary>A name can hold any character: here the one that once stood between the parts of what the reader is told.</summary>
    [TestMethod]
    public void A_partition_is_named_in_full_whatever_its_name_holds()
    {
        using var guarded = Created<StateModels.Guarded>();
        guarded.Execute(PartitionedDossiers + """ALTER TABLE dossiers_1 RENAME TO "a|b, c|d"; ALTER TABLE "a|b, c|d" DISABLE TRIGGER ALL""");
        Assert.AreEqual("enabled is disabled on \"a|b, c|d\", declared enabled", Differences<StateModels.Guarded>(guarded));

        guarded.Execute("""
            ALTER TABLE "a|b, c|d" ENABLE TRIGGER ALL; ALTER TABLE "a|b, c|d" RENAME TO dossiers_1;
            CREATE FUNCTION "f|g"() RETURNS trigger LANGUAGE plpgsql AS 'BEGIN RETURN OLD; END';
            UPDATE pg_catalog.pg_trigger SET tgfoid = '"f|g"'::regproc WHERE tgrelid = 'dossiers_1'::regclass
            """);
        Assert.AreEqual("catalog is tgfoid=\"f|g\" on dossiers_1, declared tgfoid=codometis_row_constraint", Differences<StateModels.Guarded>(guarded));

        using var unique = Created<StateModels.Unique>();
        unique.Execute(PartitionedUnique + """
            ALTER TABLE role_grants_7 RENAME TO "a|b";
            UPDATE pg_catalog.pg_index SET indisready = false WHERE indrelid = '"a|b"'::regclass
            """);
        Assert.AreEqual("catalog is indisready=false on \"a|b\", declared indisready=true", Differences<StateModels.Unique>(unique));
    }

    /// <summary>A table that inherits is no partition: PostgreSQL gives it no copy, and the report is about the table alone.</summary>
    [TestMethod]
    public void A_table_that_inherits_has_no_copy_and_is_not_looked_at()
    {
        using var database = Created<StateModels.Unique>();
        database.Execute("CREATE TABLE role_grants_before () INHERITS (role_grants); " + TwoOf(7).Replace("role_grants", "role_grants_before", StringComparison.Ordinal));

        AssertClean<StateModels.Unique>(database, "With two rows of one key in the table that inherits");
        Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => database.Execute(TwoOf(7))).SqlState, "The control: the table itself.");
    }

    // The grants in partitions, one of which has a constraint or an index before the declared one is created.
    private static string PartitionedWith(string constraint, string index = "", string options = "", string keys = "(\"GranteeId\")")
        => $"""
            DROP INDEX o; ALTER TABLE role_grants RENAME TO before; CREATE TABLE role_grants (LIKE before) PARTITION BY LIST ("GranteeId");
            CREATE TABLE role_grants_9 PARTITION OF role_grants ({constraint}) FOR VALUES IN (9); {index}
            CREATE UNIQUE INDEX o ON role_grants {keys}{options};

            """;

    private static string TwoOf(int grantee) => Columns + $"VALUES (1, {grantee}, 1, 'empty', 'A'), (2, {grantee}, 1, 'empty', 'a')";

    // The premise: the server took the index the partition had, and made none.
    private static void AssertIsACopy(LiveDatabase database, params string[] partitions)
    {
        using var connection = database.Open();
        foreach (var partition in partitions)
            Assert.AreEqual("1", connection.Column($"SELECT count(*)::text FROM pg_index i JOIN pg_inherits h ON h.inhrelid = i.indexrelid AND h.inhparent = 'o'::regclass WHERE i.indrelid = '{partition}'::regclass AND (SELECT count(*) FROM pg_index a WHERE a.indrelid = i.indrelid) = 1").Single(), partition);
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

    /// <summary>
    /// The same where a condition or an expression is left for the server to write: on the shadow the
    /// key has the collation the database's column has now, and the columns have judged it already.
    /// </summary>
    [TestMethod]
    public void An_index_in_the_models_collation_is_present_also_where_its_text_is_compared()
    {
        const string where = """ WHERE "RevokedOn" IS NULL""", unique = """DROP INDEX o; CREATE UNIQUE INDEX o ON role_grants ("Note" COLLATE "ci")""" + where;
        Holds<StateModels.InItsColumnsWithACondition>(unique, "keys is Note COLLATE C, declared Note COLLATE ci", unique.Replace("IS NULL", "IS NOT NULL"), """condition is ("RevokedOn" IS NOT NULL), declared ("RevokedOn" IS NULL)""");
        Holds<StateModels.InTheStatedWithACondition>(unique, "keys is Note COLLATE C, declared Note COLLATE ci", unique.Replace("IS NULL", "IS NOT NULL"), """condition is ("RevokedOn" IS NOT NULL), declared ("RevokedOn" IS NULL)""");

        const string beside = """DROP INDEX o; CREATE INDEX o ON role_grants ("Note" COLLATE "ci", ("GranteeId" + "RoleId"))""";
        Holds<StateModels.InItsColumnsBesideAnExpression>(beside, """keys is Note COLLATE C, ((("GranteeId" + "RoleId"))), declared Note COLLATE ci, ("GranteeId" + "RoleId")""",
            beside.Replace("+", "-"), """keys is Note COLLATE ci, ((("GranteeId" - "RoleId"))) int4_ops, declared Note COLLATE ci, ((("GranteeId" + "RoleId"))) int4_ops""");

        const string excluded = """ALTER TABLE role_grants DROP CONSTRAINT o, ADD CONSTRAINT o EXCLUDE USING gist ("Note" COLLATE "ci" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL)""";
        Holds<StateModels.ConstraintInItsColumnsWithACondition>(excluded, "keys is Note COLLATE C WITH =, Period WITH &&, declared Note COLLATE ci WITH =, Period WITH &&",
            excluded.Replace("IS NULL", "IS NOT NULL"), """condition is ("RevokedOn" IS NOT NULL), declared ("RevokedOn" IS NULL)""");

        static void Holds<TModel>(string inTheModels, string followed, string other, string otherwise) where TModel : ITestModel
        {
            using var database = Created<TModel>();
            AssertClean<TModel>(database, "The control, as created");
            database.Execute(InAnother);
            Assert.AreEqual(followed, Differences<TModel>(database), "The index followed its column.");

            database.Execute(inTheModels);
            AssertClean<TModel>(database, "In the model's collation");

            database.Execute(other);
            Assert.AreEqual(otherwise, Differences<TModel>(database), "The control: what is left for the text is still compared.");
        }
    }

    /// <summary>A collation of the model's name in another schema is another collation, as a class and an operator are (#293).</summary>
    [TestMethod]
    public void A_key_whose_column_was_given_the_collation_of_the_name_in_another_schema_is_different()
        => NoLongerHeld<StateModels.InItsColumns>("",
            """CREATE SCHEMA other; CREATE COLLATION other.ci (provider = icu, locale = 'und'); ALTER TABLE role_grants ALTER COLUMN "Note" TYPE text COLLATE other.ci""",
            TwoAlike, "23505", "keys is Note COLLATE other.ci, declared Note COLLATE ci");

    /// <summary>
    /// A record of what is meant: the database's own collation under its name is not
    /// <c>default</c>. They sort alike in this database, and they are two to the catalog and to the
    /// planner (#285); restored into a database with another collation, the index sorts by that one
    /// and the model still names this.
    /// </summary>
    [TestMethod]
    public void A_key_in_the_default_where_the_model_names_the_databases_own_collation_is_different()
    {
        using (var any = new LiveDatabase())
        using (var connection = any.Open())
            StateModels.InTheDatabasesOwn.Collation = connection.Column("SELECT l.collname::text FROM pg_collation l, pg_database d WHERE d.datname = current_database() AND l.collname = d.datcollate AND l.collencoding IN (-1, d.encoding)").Single();

        using var database = Created<StateModels.InTheDatabasesOwn>();
        AssertClean<StateModels.InTheDatabasesOwn>(database, "The control, as created");

        database.Execute("""ALTER TABLE role_grants ALTER COLUMN "Note" TYPE text COLLATE "default" """);

        Assert.AreEqual($"keys is Note COLLATE default, declared Note COLLATE {StateModels.InTheDatabasesOwn.Collation}", Differences<StateModels.InTheDatabasesOwn>(database));
    }

    // ── What the reader does not read ──

    /// <summary>
    /// An index that agrees but for a storage parameter nothing here reads is not known to be the
    /// declared one, also where the write another object needs is forbidden.
    /// </summary>
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void A_parameter_that_is_not_read_is_unverifiable_beside_an_object_that_needs_a_write(bool readOnly)
    {
        using var database = Created<StateModels.FilledBesideACondition>();
        database.Execute("""DROP INDEX o; CREATE INDEX o ON role_grants ("GranteeId") WITH (fillfactor = '7e1')""");

        var report = Verify<StateModels.FilledBesideACondition>(database.ConnectionString, readOnly);

        var filled = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(report.Objects.Single(o => o.Name == StateModels.Name).Finding);
        StringAssert.Contains(filled.Reason, "fillfactor=7e1");
        var beside = report.Objects.Single(o => o.Name == "p").Finding;
        if (readOnly) StringAssert.Contains(Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(beside).Reason, "its condition was not compared");
        else Assert.IsInstanceOfType<CatalogFinding.Present>(beside);
    }

    // ── What a reading costs ──

    /// <summary>
    /// The reader finds the triggers and the partitions by an index of the catalog's: told to use no
    /// other way where there is one, the server reads neither table whole. <c>pg_trigger</c> has no
    /// index on <c>tgparentid</c>, and asked by that alone each guard read every trigger there is.
    /// </summary>
    [TestMethod]
    public void No_reading_goes_through_every_trigger_of_the_database()
    {
        using var database = Created<StateModels.Guarded>();
        using var connection = database.Open();
        connection.Execute("SET enable_seqscan = off");

        foreach (var query in new[] { Internal.PgCatalog.Query, Internal.PgTriggerCatalog.Query })
        {
            var plan = Plan(query);
            StringAssert.Contains(plan, "using pg_trigger_", "The premise: the plan says how it reads the table.");
            StringAssert.Contains(plan, "using pg_inherits_", "The premise: the plan says how it reads the table.");
            Assert.IsFalse(plan.Contains("Seq Scan on pg_trigger", StringComparison.Ordinal) || plan.Contains("Seq Scan on pg_inherits", StringComparison.Ordinal), plan);
        }

        string Plan(string query)
        {
            using var command = new NpgsqlCommand("EXPLAIN " + query, connection);
            command.Parameters.Add(new NpgsqlParameter<string?[]>("schemas", [null]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("tables", ["dossiers"]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("names", [CatalogColumns.Guard]));
            if (query.Contains("@constraints", StringComparison.Ordinal)) command.Parameters.Add(new NpgsqlParameter<bool>("constraints", true));
            using var reader = command.ExecuteReader();
            List<string> lines = [];
            while (reader.Read()) lines.Add(reader.GetString(0));
            return string.Join("\n", lines);
        }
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
        connection.Execute("SET jit = on; SET extra_float_digits = 0; SET DateStyle = 'SQL, DMY'; SET standard_conforming_strings = off");

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);
        // A savepoint takes the settings back with it, so the reader is asked by itself.
        Internal.PgCatalog.ReadAsync(connection, null, [(null, "role_grants", "o")], constraints: false, CancellationToken.None).GetAwaiter().GetResult();

        CollectionAssert.AreEqual(
            new[] { "on", "0", "SQL, DMY", "off" },
            connection.Column("SELECT current_setting(s) FROM unnest(ARRAY['jit', 'extra_float_digits', 'datestyle', 'standard_conforming_strings']) WITH ORDINALITY u(s, at) ORDER BY at"));
        CollectionAssert.AreEqual(
            new[] { "on", "0", "SQL, DMY", "off" },
            connection.Column("SELECT current_setting('schemakit.' || s) FROM unnest(ARRAY['jit', 'extra_float_digits', 'datestyle', 'standard_conforming_strings']) WITH ORDINALITY u(s, at) ORDER BY at"),
            "The reader put them aside.");
    }
}
