using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>Models whose objects hold text the catalog keeps in its own form, for the shadow's tests.</summary>
public static class ShadowModels
{
    private static readonly PgSchema<RoleGrant> Pg = PgSchema.For<RoleGrant>();

    /// <summary>An index without text beside one with a condition: the first is read with no write.</summary>
    public sealed class PlainAndActive : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
            .DeclarePostgres(pg => [pg.Hash(pg.Key(x => x.GranteeId), name: VerifiedModels.Hashed), IndexModels.Active]);
    }

    /// <summary>SQL written by hand that names its table: with the schema in the first index, without it in the second.</summary>
    public sealed class NamingTheTable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
        [
            pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("""public.role_grants."GranteeId" > 0"""), name: "ix_with_the_schema"),
            pg.BTree(x => x.RoleId, where: x => Sql.Raw<bool>("""role_grants."GranteeId" > 0"""), name: "ix_without_it"),
        ]);
    }

    /// <summary>Two tables of one name in two schemas, each with an index that has a condition.</summary>
    public sealed class OneNameInTwoSchemas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(_ => [IndexModels.Active]);
            modelBuilder.Entity<Booking>().ToTable("role_grants", "other")
                .DeclarePostgres(pg => [pg.BTree(x => x.RoomId, where: x => x.RoomId > 0, name: "ix_other_room")]);
        }
    }

    /// <summary>An expression over a column that has a collation of its own.</summary>
    public sealed class OverACollatedColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>(grant =>
        {
            grant.ToTable("role_grants").Property(x => x.Note).UseCollation("C");
            grant.DeclarePostgres(pg => [pg.BTree(x => x.Note!.ToLower(), name: "ix_lower_note")]);
        });
    }

    /// <summary>A constraint with a condition on the root of a TPC hierarchy: a copy in each of three tables.</summary>
    public sealed class ConditionedInThreeTables : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Reservation>().UseTpcMappingStrategy().ToTable("reservations")
                .DeclarePostgres(pg => [pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.Period), where: x => x.RoomId > 0, name: "ex_room")]);
            modelBuilder.Entity<Stay>().ToTable("stays");
            modelBuilder.Entity<Hold>().ToTable("holds");
        }
    }
}

/// <summary>
/// An expression key and a condition, compared through a shadow, on a live server (#259): the
/// declared object is created on a temporary table and read as the real one is, so that the
/// server says what both are.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgShadowLiveTests
{
    private static SchemaVerificationReport Verify<TModel>(string connection) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(connection);
        return context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
    }

    private static SchemaVerificationReport Verify<TModel>(LiveDatabase database) where TModel : ITestModel => Verify<TModel>(database.ConnectionString);

    private static LiveDatabase Created<TModel>() where TModel : ITestModel
    {
        var database = new LiveDatabase();
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database;
    }

    private static VerifiedObject Named(SchemaVerificationReport report, string name) => report.Objects.Single(o => o.Name == name);

    private static string Difference(SchemaVerificationReport report, string name)
    {
        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, name).Finding, Named(report, name).ToString());
        return string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}"));
    }

    private static void AssertClean<TModel>(int objects) where TModel : ITestModel
    {
        using var database = Created<TModel>();
        var report = Verify<TModel>(database);

        Assert.AreEqual(objects, report.Objects.Count, typeof(TModel).Name);
        Assert.IsTrue(report.IsClean, $"{typeof(TModel).Name}:\n{report}");
    }

    // ── The same object ──

    /// <summary>
    /// What <c>EnsureCreated()</c> built is what the model declares, text and all: a lambda's
    /// expression and condition, SQL written by hand, each kind of member of a JSON document,
    /// and an index declared to be built concurrently, whose shadow is not.
    /// </summary>
    [TestMethod]
    public void What_EnsureCreated_built_is_present_with_its_expressions_and_conditions()
    {
        AssertClean<IndexModels.WithBoth>(2);
        AssertClean<IndexModels.Unnamed>(1);
        AssertClean<IndexModels.WithActiveConcurrently>(1);
        AssertClean<Models.Scheduling>(1);
        AssertClean<SqlRawModels.Mixed>(1);
        AssertClean<SqlRawModels.ExclusionByHand>(1);
        AssertClean<JsonModels.EveryMember>(JsonModels.EveryMember.Declared.Length);
        AssertClean<JsonModels.Conditions>(5);
        AssertClean<JsonModels.Unnamed>(4);
        AssertClean<JsonModels.Excluding>(1);
    }

    [TestMethod]
    // An expression in parentheses of its own, as 5.x wrote it.
    [DataRow(IndexModels.ByNoteName, """CREATE INDEX ix_role_grant_note ON role_grants ((lower("Note")), "RevokedOn" DESC NULLS LAST)""")]
    // A cast and parentheses the server adds anyway.
    [DataRow(IndexModels.ActiveName, """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE ((("RevokedOn")::date IS NULL))""")]
    public void The_same_object_written_otherwise_is_present(string name, string replacement)
    {
        using var database = Created<IndexModels.WithBoth>();
        database.Execute($"DROP INDEX {name}");
        database.Execute(replacement);

        Assert.IsTrue(Verify<IndexModels.WithBoth>(database).IsClean);
    }

    /// <summary>
    /// The shadow has what the server's text depends on: a column's own collation, which an
    /// expression over the column takes, and no column the table has dropped.
    /// </summary>
    [TestMethod]
    public void The_shadow_has_the_real_tables_columns_as_they_are()
    {
        AssertClean<ShadowModels.OverACollatedColumn>(1);

        using var database = Created<IndexModels.WithBoth>();
        database.Execute("ALTER TABLE role_grants ADD COLUMN gone integer; ALTER TABLE role_grants DROP COLUMN gone");
        var report = Verify<IndexModels.WithBoth>(database);
        Assert.IsTrue(report.IsClean, report.ToString());
    }

    // ── Altered by hand ──

    /// <summary>#30's own "Done when": a condition altered by hand is another object, and both texts are the server's.</summary>
    [TestMethod]
    [DataRow(IndexModels.ActiveName, """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NOT NULL""",
        """condition: ("RevokedOn" IS NULL) / ("RevokedOn" IS NOT NULL)""")]
    [DataRow(IndexModels.ActiveName, """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NULL AND "GranteeId" > 0""",
        """condition: ("RevokedOn" IS NULL) / (("RevokedOn" IS NULL) AND ("GranteeId" > 0))""")]
    [DataRow(IndexModels.ActiveName, """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" < '2026-01-01'""",
        """condition: ("RevokedOn" IS NULL) / ("RevokedOn" < '2026-01-01'::date)""")]
    // The same rows, said otherwise: the server keeps a condition as it was written.
    [DataRow(IndexModels.ActiveName, """CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE NOT ("RevokedOn" IS NOT NULL)""",
        """condition: ("RevokedOn" IS NULL) / (NOT ("RevokedOn" IS NOT NULL))""")]
    [DataRow(IndexModels.ByNoteName, """CREATE INDEX ix_role_grant_note ON role_grants (upper("Note"), "RevokedOn" DESC NULLS LAST)""",
        """keys: (lower("Note")) text_ops, RevokedOn DESC NULLS LAST / (upper("Note")) text_ops, RevokedOn DESC NULLS LAST""")]
    [DataRow(IndexModels.ByNoteName, """CREATE INDEX ix_role_grant_note ON role_grants (lower("Note") text_pattern_ops, "RevokedOn" DESC NULLS LAST)""",
        """keys: (lower("Note")) text_ops, RevokedOn DESC NULLS LAST / (lower("Note")) text_pattern_ops, RevokedOn DESC NULLS LAST""")]
    [DataRow(IndexModels.ByNoteName, """CREATE INDEX ix_role_grant_note ON role_grants (lower("Note") COLLATE "C", "RevokedOn" DESC NULLS LAST)""",
        """keys: (lower("Note")) text_ops, RevokedOn DESC NULLS LAST / (lower("Note")) COLLATE C text_ops, RevokedOn DESC NULLS LAST""")]
    [DataRow(IndexModels.ByNoteName, """CREATE INDEX ix_role_grant_note ON role_grants (lower("Note" || ''), "RevokedOn" DESC NULLS LAST)""",
        """keys: (lower("Note")) text_ops, RevokedOn DESC NULLS LAST / (lower(("Note" || ''::text))) text_ops, RevokedOn DESC NULLS LAST""")]
    public void An_expression_or_a_condition_altered_by_hand_is_different(string name, string replacement, string expected)
    {
        using var database = Created<IndexModels.WithBoth>();
        database.Execute($"DROP INDEX {name}");
        database.Execute(replacement);

        var report = Verify<IndexModels.WithBoth>(database);

        Assert.AreEqual(expected, Difference(report, name));
        Assert.IsTrue(report.Objects.Where(o => o.Name != name).All(o => o.Finding is CatalogFinding.Present), "The other object is as it was.");
        Assert.IsFalse(report.IsClean);
    }

    [TestMethod]
    public void A_constraints_condition_altered_by_hand_is_different()
    {
        using var database = Created<Models.Scheduling>();
        database.Execute("""ALTER TABLE role_grants DROP CONSTRAINT ex_role_grant_active_period; ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_active_period EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NOT NULL) DEFERRABLE INITIALLY DEFERRED""");

        Assert.AreEqual("""condition: ("RevokedOn" IS NULL) / ("RevokedOn" IS NOT NULL)""", Difference(Verify<Models.Scheduling>(database), Models.Name));
    }

    [TestMethod]
    public void A_copy_in_a_TPC_table_whose_condition_was_altered_is_the_one_that_is_different()
    {
        using var database = Created<ShadowModels.ConditionedInThreeTables>();
        database.Execute("""ALTER TABLE stays DROP CONSTRAINT ex_room_stays; ALTER TABLE stays ADD CONSTRAINT ex_room_stays EXCLUDE USING gist ("RoomId" WITH =, "Period" WITH &&) WHERE ("RoomId" > 1)""");

        var report = Verify<ShadowModels.ConditionedInThreeTables>(database);

        CollectionAssert.AreEqual(
            new[]
            {
                "Pg.Exclusion 'ex_room' on reservations of Reservation: present",
                "Pg.Exclusion 'ex_room_holds' on holds of Reservation: present",
                """Pg.Exclusion 'ex_room_stays' on stays of Reservation: different: condition is ("RoomId" > 1), declared ("RoomId" > 0)""",
            },
            report.Objects.Select(o => o.ToString()).ToList());
    }

    // ── A database 5.x built ──

    /// <summary>
    /// The proof after a move from 5.x: the database its own script built, with 32 indexes of
    /// every kind it stored, holds each index the model declared here says. 5.x wrote its
    /// expressions and its parameters its own way, and the server's text is one.
    /// </summary>
    [TestMethod]
    public void The_indexes_5x_built_are_the_ones_the_model_declares()
    {
        using var built = new LiveDatabase();
        using (var connection = built.Open())
            foreach (var statement in LegacyFixture.IndexesScript) connection.Execute(statement);

        using var context = LegacyFixture.Context<MovedIndexes.Declared>(built.ConnectionString);
        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

        Assert.AreEqual(32, report.Objects.Count);
        Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
    }

    [TestMethod]
    public void The_constraints_5x_built_are_the_ones_the_model_declares()
    {
        using var built = new LiveDatabase();
        using var context = LegacyFixture.Context<MovedModels.Declared>(built.ConnectionString);
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(LegacyFixture.Up, context.GetService<IDesignTimeModel>().Model);
        context.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, context.GetService<IRelationalConnection>());

        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

        Assert.AreEqual(5, report.Objects.Count);
        Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
    }

    /// <summary>
    /// A condition a convention of 5.x added is in the database as one text, and the model says
    /// it with <c>AndWhere</c>. With the convention the database is clean; without it, each of
    /// the nine objects it reached is different in its condition, which is the control.
    /// </summary>
    [TestMethod]
    public void What_5x_built_with_a_conventions_condition_is_what_the_model_with_the_convention_declares()
    {
        using var built = new LiveDatabase();
        using (var connection = built.Open())
            foreach (var statement in LegacyFixture.ConventionScript) connection.Execute(statement);

        using (var context = LegacyFixture.Context<MovedConvention.Declared>(built.ConnectionString))
        {
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, string.Join("\n", report.NotPresent));
        }

        using var without = LegacyFixture.Context<MovedConvention.DeclaredWithoutTheConvention>(built.ConnectionString);
        var differing = without.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().NotPresent.ToList();

        Assert.AreEqual(9, differing.Count, string.Join("\n", differing));
        Assert.IsTrue(differing.All(o => o.Finding is CatalogFinding.Different different && different.Facets.Single().Facet == "condition"), string.Join("\n", differing));
    }

    // ── Where no shadow can be made ──

    /// <summary>
    /// Without <c>TEMP</c> on the database the server refuses the temporary table. The object
    /// with a condition is not verified, with the server's word and what the role needs; the
    /// one without text is read as ever.
    /// </summary>
    [TestMethod]
    public void A_role_without_TEMP_gets_unverifiable_for_what_needs_a_shadow()
    {
        using var database = Created<ShadowModels.PlainAndActive>();
        var role = $"sk_shadow_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}; REVOKE TEMPORARY ON DATABASE \"{new NpgsqlConnectionStringBuilder(database.ConnectionString).Database}\" FROM PUBLIC");
        try
        {
            using var context = Contexts.Of<ShadowModels.PlainAndActive>(database.ConnectionString);
            context.Database.OpenConnection();
            ((NpgsqlConnection)context.Database.GetDbConnection()).Execute($"SET ROLE {role}");

            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

            Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, VerifiedModels.Hashed).Finding);
            var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, IndexModels.ActiveName).Finding);
            StringAssert.Contains(finding.Reason, "its condition was not compared");
            StringAssert.Contains(finding.Reason, "42501");
            StringAssert.Contains(finding.Reason, "The role needs TEMP on the database");
            Assert.IsFalse(report.IsClean);

            // And with the write forbidden nothing is asked of the server: the reason is the option.
            var readOnly = context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = true }).GetAwaiter().GetResult();
            StringAssert.Contains(((CatalogFinding.Unverifiable)Named(readOnly, IndexModels.ActiveName).Finding).Reason, "the options forbid");
        }
        finally
        {
            database.Execute($"DROP ROLE {role}");
        }
    }

    /// <summary>
    /// The shadow's first read, of the tables' columns, can be refused by itself: here the role
    /// may not call <c>format_type</c>, which writes a column's type and which nothing else the
    /// verifier reads calls. No shadow is made, and the object that needed one is unverifiable
    /// with the server's word. Inside a transaction of the caller's the refusal is undone to a
    /// savepoint: the caller's row is there and its transaction goes on.
    /// </summary>
    [TestMethod]
    public void A_refusal_to_read_the_tables_columns_is_unverifiable_and_the_callers_work_goes_on()
    {
        using var database = Created<ShadowModels.PlainAndActive>();
        var role = $"sk_shadow_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}; GRANT ALL ON role_grants TO {role}; REVOKE EXECUTE ON FUNCTION pg_catalog.format_type(oid, integer) FROM PUBLIC");
        try
        {
            using var context = Contexts.Of<ShadowModels.PlainAndActive>(database.ConnectionString);
            context.Database.OpenConnection();
            ((NpgsqlConnection)context.Database.GetDbConnection()).Execute($"SET ROLE {role}");
            using var transaction = context.Database.BeginTransaction();
            context.Database.ExecuteSqlRaw("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (7, 7, '[2026-01-01,2026-01-02)')""");

            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

            Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, VerifiedModels.Hashed).Finding);
            var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, IndexModels.ActiveName).Finding);
            StringAssert.Contains(finding.Reason, "its condition was not compared");
            StringAssert.Contains(finding.Reason, "42501");
            StringAssert.Contains(finding.Reason, "format_type");

            Assert.AreEqual(1, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM role_grants WHERE "GranteeId" = 7""").AsEnumerable().Single());
            var gone = Assert.ThrowsExactly<PostgresException>(() => context.Database.ExecuteSqlRaw("ROLLBACK TO SAVEPOINT schemakit_shadow"));
            Assert.AreEqual("3B001", gone.SqlState);
        }
        finally
        {
            database.Execute($"DROP OWNED BY {role}; DROP ROLE {role}");
        }
    }

    /// <summary>A session that is read only, as every session on a standby is: the catalog is read, the shadow refused (25006).</summary>
    [TestMethod]
    public void A_server_that_takes_no_writes_gets_unverifiable_for_what_needs_a_shadow()
    {
        using var database = Created<ShadowModels.PlainAndActive>();
        var readOnly = new NpgsqlConnectionStringBuilder(database.ConnectionString) { Options = "-c default_transaction_read_only=on" }.ToString();

        var report = Verify<ShadowModels.PlainAndActive>(readOnly);

        Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, VerifiedModels.Hashed).Finding);
        var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, IndexModels.ActiveName).Finding);
        StringAssert.Contains(finding.Reason, "25006");
        StringAssert.Contains(finding.Reason, "as a standby does not");
    }

    /// <summary>
    /// SQL that names its table with the schema finds no such table on the shadow (42P01), and
    /// is not verified. The savepoint is rolled back, so the next object of the table is
    /// compared: the same SQL without the schema, which is present.
    /// </summary>
    [TestMethod]
    public void SQL_that_names_its_table_with_the_schema_is_unverifiable_and_the_next_object_is_compared()
    {
        using var database = Created<ShadowModels.NamingTheTable>();

        var report = Verify<ShadowModels.NamingTheTable>(database);

        var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, "ix_with_the_schema").Finding);
        StringAssert.Contains(finding.Reason, "42P01");
        StringAssert.Contains(finding.Reason, "name the table without the schema");
        Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, "ix_without_it").Finding);
    }

    // ── What it leaves ──

    /// <summary>
    /// Inside a transaction of the caller's everything is undone to a savepoint, a refused
    /// statement included: the caller's row is there, the transaction goes on, and the session
    /// has no temporary relation and sees its real table.
    /// </summary>
    [TestMethod]
    public void Inside_a_transaction_of_the_callers_nothing_is_left_and_the_callers_work_goes_on()
    {
        using var database = Created<ShadowModels.NamingTheTable>();
        using var context = Contexts.Of<ShadowModels.NamingTheTable>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();
        context.Database.ExecuteSqlRaw("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (7, 7, '[2026-01-01,2026-01-02)')""");

        var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

        Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, "ix_with_the_schema").Finding);
        Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, "ix_without_it").Finding);
        Assert.AreEqual(1, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM role_grants WHERE "GranteeId" = 7""").AsEnumerable().Single());
        Assert.AreEqual(0, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM pg_class WHERE relnamespace = pg_my_temp_schema()""").AsEnumerable().Single());
        Assert.AreEqual("public", context.Database.SqlQueryRaw<string>("""SELECT n.nspname::text AS "Value" FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = 'role_grants'::regclass""").AsEnumerable().Single());

        // No savepoint of the verifier's is left in the caller's transaction either.
        var gone = Assert.ThrowsExactly<PostgresException>(() => context.Database.ExecuteSqlRaw("ROLLBACK TO SAVEPOINT schemakit_shadow"));
        Assert.AreEqual("3B001", gone.SqlState);
    }

    [TestMethod]
    public void Outside_a_transaction_nothing_is_left_on_the_connection()
    {
        using var database = Created<IndexModels.WithBoth>();
        using var context = Contexts.Of<IndexModels.WithBoth>(database.ConnectionString);
        context.Database.OpenConnection();

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);

        Assert.AreEqual(0, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM pg_class WHERE relnamespace = pg_my_temp_schema()""").AsEnumerable().Single());
        Assert.IsNull(context.Database.CurrentTransaction);
        // The transaction the shadow was in is over: a statement that needs to be outside one runs.
        context.Database.ExecuteSqlRaw("VACUUM role_grants");
    }

    /// <summary>
    /// Outside a transaction the shadow is in one of the reading's own, and that transaction's
    /// rollback is the way back. When it fails too, what failed the reading is what the caller
    /// catches. Here the shadow table waits to be written into <c>pg_class</c>, which a lock
    /// keeps from being written while every read of it goes through, and the session is ended
    /// while it waits (57P01).
    /// </summary>
    [TestMethod]
    public void Outside_a_transaction_too_what_failed_the_reading_is_what_the_caller_catches()
    {
        using var database = Created<IndexModels.WithActive>();
        using var context = Contexts.Of<IndexModels.WithActive>(database.ConnectionString);
        context.Database.OpenConnection();
        var session = context.Database.SqlQueryRaw<int>("""SELECT pg_backend_pid() AS "Value" """).AsEnumerable().Single();

        using var other = database.Open();
        using var held = other.BeginTransaction();
        using (var take = new NpgsqlCommand("LOCK TABLE pg_catalog.pg_class IN SHARE MODE", other, held)) take.ExecuteNonQuery();

        var reading = Task.Run(() => context.Database.VerifySchemaKitAsync());
        Backend.EndWhenItWaits(database, session);

        var failure = Assert.ThrowsExactly<PostgresException>(() => reading.GetAwaiter().GetResult());
        Assert.AreEqual("57P01", failure.SqlState);
    }

    /// <summary>The shadow is made from the catalog's own columns and locks nothing of the real table.</summary>
    [TestMethod]
    public void The_real_table_is_not_locked()
    {
        using var database = Created<IndexModels.WithActive>();
        using var context = Contexts.Of<IndexModels.WithActive>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();

        Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);

        // In the caller's transaction a lock would still be held now.
        Assert.AreEqual(0, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM pg_locks WHERE pid = pg_backend_pid() AND relation = 'public.role_grants'::regclass AND mode <> 'AccessShareLock'""").AsEnumerable().Single());
    }

    // ── Where it looks ──

    /// <summary>Two tables of one name have shadows of one name, one after the other.</summary>
    [TestMethod]
    public void Two_tables_of_one_name_in_two_schemas_are_each_compared()
    {
        using var database = Created<ShadowModels.OneNameInTwoSchemas>();
        Assert.IsTrue(Verify<ShadowModels.OneNameInTwoSchemas>(database).IsClean);

        database.Execute("""DROP INDEX other.ix_other_room; CREATE INDEX ix_other_room ON other.role_grants ("RoomId") WHERE "RoomId" > 1""");

        var report = Verify<ShadowModels.OneNameInTwoSchemas>(database);
        Assert.AreEqual("""condition: ("RoomId" > 0) / ("RoomId" > 1)""", Difference(report, "other.ix_other_room"));
        Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, IndexModels.ActiveName).Finding);
    }

    [TestMethod]
    public void A_table_the_session_finds_on_its_search_path_is_compared_with_its_shadow()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE SCHEMA tenant");
        var elsewhere = new NpgsqlConnectionStringBuilder(database.ConnectionString) { SearchPath = "tenant" }.ToString();
        using (var context = Contexts.Of<IndexModels.WithBoth>(elsewhere))
            context.Database.EnsureCreated();

        Assert.IsTrue(Verify<IndexModels.WithBoth>(elsewhere).IsClean);

        database.Execute("""DROP INDEX tenant.ux_role_grant_active; CREATE UNIQUE INDEX ux_role_grant_active ON tenant.role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WHERE "RevokedOn" IS NOT NULL""");
        Assert.AreEqual("""condition: ("RevokedOn" IS NULL) / ("RevokedOn" IS NOT NULL)""", Difference(Verify<IndexModels.WithBoth>(elsewhere), IndexModels.ActiveName));
    }
}
