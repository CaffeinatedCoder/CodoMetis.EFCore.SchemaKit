using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>The models the verifier is asked about: the grants of <see cref="Models" />, with objects that hold no SQL text.</summary>
public static class VerifiedModels
{
    public const string Unique = "ux_verify";
    public const string ByNote = "ix_verify_note";
    public const string Hashed = "hx_verify";
    public const string Excluded = "ex_verify";

    private static readonly PgSchema<RoleGrant> Pg = PgSchema.For<RoleGrant>();

    private static readonly IPgDeclaration<RoleGrant>[] Indexes =
    [
        Pg.Unique([Pg.Key(x => x.GranteeId), Pg.Key(x => x.RoleId).Desc()], include: [x => x.Note], nullsDistinct: false, fillFactor: 70, name: Unique),
        Pg.BTree([Pg.Key(x => x.Note!).Collate("C").Ops(BTreeOpClass.TextPatternOps)], deduplicateItems: false, name: ByNote),
        Pg.Hash(Pg.Key(x => x.GranteeId), name: Hashed),
    ];

    private static readonly PgDeclaration<RoleGrant, PgExclusion.Gist> Constraint =
        Pg.Exclusion(Pg.Equal(x => x.GranteeId).Overlaps(x => x.Period), deferral: Deferral.InitiallyDeferred, name: Excluded);

    /// <summary>Three indexes and an exclusion constraint, none with an expression or a condition.</summary>
    public sealed class Plain : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(_ => Indexes).DeclarePostgres(_ => [Constraint]);
    }

    /// <summary>The note as a <c>varchar</c>, whose default operator class is <c>text</c>'s, and an index on it that states none.</summary>
    public sealed class OnAVarchar : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>(grant =>
            {
                grant.ToTable("role_grants").Property(x => x.Note).HasMaxLength(40);
                grant.DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!)], name: ByNote)]);
            });
    }

    /// <summary>A key that is SQL written by hand and nothing but a column.</summary>
    public sealed class AColumnByHand : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.BTree(x => Sql.Raw<int>("\"GranteeId\""), name: "ix_by_hand")]);
    }

    /// <summary>An index of EF Core's own on the role, under the name EF Core gives it.</summary>
    public sealed class ANativeIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").HasIndex(x => x.RoleId);
    }

    /// <summary>The same, and beside it a declared index on the role without a name: both are <c>IX_role_grants_RoleId</c>.</summary>
    public sealed class BesideANativeIndex : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            ANativeIndex.Build(modelBuilder);
            modelBuilder.Entity<RoleGrant>().DeclarePostgres(pg => [pg.BTree(x => x.RoleId)]);
        }
    }

    /// <summary>A GiST index with its buffering stated.</summary>
    public sealed class Buffered : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.Gist(x => x.Period, buffering: GistBuffering.Auto, name: "gx_verify")]);
    }

    /// <summary>A BRIN index over ten pages a range, and a GIN index with its flag stated.</summary>
    public sealed class InRangesOfTen : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.Brin(x => x.GranteeId, pagesPerRange: 10, autosummarize: true, name: "bx_verify")]);
    }

    /// <summary><see cref="Plain" /> in a model whose default schema is <c>app</c>.</summary>
    public sealed class InADefaultSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasDefaultSchema("app");
            Plain.Build(modelBuilder);
        }
    }

    /// <summary>The exclusion constraint on a table in the schema of one tenant.</summary>
    public sealed class ForATenant : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants", "tenant_a").DeclarePostgres(_ => [Constraint]);
    }

    /// <summary>A GiST index on the words of the note, an expression: its operator class can take a parameter the declaration cannot state.</summary>
    public sealed class Searched : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg => [pg.Gist([pg.Key(x => Sql.Raw<string>("to_tsvector('simple', {Note})"))], name: "gx_words")]);
    }

    /// <summary><see cref="Plain" />'s index on the note, with its collation and its class each named in the schema <c>other</c> (#212).</summary>
    public sealed class InOtherSchemas : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
                [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: "other").Ops(new BTreeOpClass("text_pattern_ops") { Schema = "other" })], deduplicateItems: false, name: ByNote)]);
    }

    /// <summary>The same index with PostgreSQL's own collation and class named in <c>pg_catalog</c>, the schema they are in.</summary>
    public sealed class InTheCatalog : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
                [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: "pg_catalog").Ops(BTreeOpClass.TextPatternOps with { Schema = "pg_catalog" })], deduplicateItems: false, name: ByNote)]);
    }

    /// <summary><see cref="Plain" />'s unique index on a table in a schema of its own.</summary>
    public sealed class InASchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants", "grants").DeclarePostgres(_ => [Indexes[0]]);
    }
}

/// <summary>
/// The verifier's probes of this package on a live server (#256): what the catalog says of an
/// index and of an exclusion constraint, compared with what the model declares.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgCatalogProbeLiveTests
{
    private static SchemaVerificationReport Verify<TModel>(LiveDatabase database, bool readOnly = false) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        return context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();
    }

    private static LiveDatabase Created<TModel>() where TModel : ITestModel
    {
        var database = new LiveDatabase();
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database;
    }

    private static VerifiedObject Named(SchemaVerificationReport report, string name) => report.Objects.Single(o => o.Name == name);

    private static List<string> Lines(SchemaVerificationReport report) => [.. report.Objects.Select(o => o.ToString())];

    // ── There, or not ──

    [TestMethod]
    public void What_EnsureCreated_built_is_present()
    {
        using var database = Created<VerifiedModels.Plain>();

        var report = Verify<VerifiedModels.Plain>(database);

        CollectionAssert.AreEquivalent(
            new[]
            {
                "Pg.Index 'ux_verify' on role_grants of RoleGrant: present",
                "Pg.Index 'ix_verify_note' on role_grants of RoleGrant: present",
                "Pg.Index 'hx_verify' on role_grants of RoleGrant: present",
                "Pg.Exclusion 'ex_verify' on role_grants of RoleGrant: present",
            },
            Lines(report));
        Assert.IsTrue(report.IsClean);
    }

    [TestMethod]
    public void What_a_migration_built_is_present()
    {
        using var database = Created<Models.Bare>();
        database.Migrate<Models.Bare, VerifiedModels.Plain>();

        Assert.IsTrue(Verify<VerifiedModels.Plain>(database).IsClean);
    }

    /// <summary>
    /// What #30 is for: the tables are there, as a differ that knows nothing of SchemaKit builds
    /// them, and each declared object is reported by its name.
    /// </summary>
    [TestMethod]
    public void A_database_built_without_the_declarations_reports_each_object_as_missing()
    {
        using var database = Created<Models.Bare>();

        var report = Verify<VerifiedModels.Plain>(database);

        Assert.AreEqual(4, report.Objects.Count);
        Assert.IsTrue(report.Objects.All(o => o.Finding is CatalogFinding.Missing), string.Join("\n", Lines(report)));
        Assert.IsFalse(report.IsClean);
    }

    [TestMethod]
    public void A_database_without_the_table_reports_the_object_as_missing()
    {
        using var database = new LiveDatabase();

        var report = Verify<VerifiedModels.Plain>(database);

        Assert.IsTrue(report.Objects.All(o => o.Finding is CatalogFinding.Missing), string.Join("\n", Lines(report)));
    }

    // ── Altered by hand: each facet the catalog states in a column of its own ──

    private const string UniqueKeys = """("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""";

    [TestMethod]
    // The index, as the server holds it, with one thing changed; the facets, each with what the model declares and what was found.
    [DataRow(VerifiedModels.Unique, """CREATE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") WITH (fillfactor = 70)""",
        "uniqueness: unique / not unique | nulls: not distinct / distinct")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") WITH (fillfactor = 70)""",
        "nulls: not distinct / distinct")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "Id" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / GranteeId, Id DESC")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / GranteeId, RoleId")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC NULLS LAST) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / GranteeId, RoleId DESC NULLS LAST")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("RoleId" DESC, "GranteeId") INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / RoleId DESC, GranteeId")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId") INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / GranteeId")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC, "Id") INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "keys: GranteeId, RoleId DESC / GranteeId, RoleId DESC, Id")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", abs("RoleId") DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        """keys: GranteeId, RoleId DESC / GranteeId, (abs("RoleId")) DESC""")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "included columns: Note / none")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note", "Id") NULLS NOT DISTINCT WITH (fillfactor = 70)""",
        "included columns: Note / Note, Id")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 50)""",
        "storage parameters: fillfactor=70 / fillfactor=50")]
    // A zero in front is octal to the server and 0x hexadecimal: the fill factor of these two is 56 and 80 (#295).
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = '070')""",
        "storage parameters: fillfactor=70 / fillfactor=56 (written 070)")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = '0x50')""",
        "storage parameters: fillfactor=70 / fillfactor=80 (written 0x50)")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT""",
        "storage parameters: fillfactor=70 / none")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70, deduplicate_items = off)""",
        "storage parameters: fillfactor=70 / deduplicate_items=off, fillfactor=70")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = 70) WHERE "RevokedOn" IS NULL""",
        """condition: none / ("RevokedOn" IS NULL)""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C") WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note COLLATE C""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" varchar_pattern_ops) WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note COLLATE C varchar_pattern_ops""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" text_pattern_ops) WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note text_pattern_ops""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "POSIX" text_pattern_ops) WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note COLLATE POSIX text_pattern_ops""")]
    // A collation and an operator class of the declared name in another schema, which the search path does not find under that name (#293).
    [DataRow(VerifiedModels.ByNote, """CREATE SCHEMA other; CREATE COLLATION other."C" (provider = libc, locale = 'C'); CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE other."C" text_pattern_ops) WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note COLLATE other.C text_pattern_ops""")]
    [DataRow(VerifiedModels.ByNote, """CREATE SCHEMA other; CREATE OPERATOR CLASS other.text_pattern_ops FOR TYPE text USING btree AS OPERATOR 1 ~<~, OPERATOR 2 ~<=~, OPERATOR 3 =, OPERATOR 4 ~>=~, OPERATOR 5 ~>~, FUNCTION 1 bttext_pattern_cmp(text, text); CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" other.text_pattern_ops) WITH (deduplicate_items = off)""",
        """keys: Note COLLATE C text_pattern_ops / Note COLLATE C other.text_pattern_ops""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items = on)""",
        "storage parameters: deduplicate_items=off / deduplicate_items=on")]
    [DataRow(VerifiedModels.Hashed, """CREATE INDEX hx_verify ON role_grants ("GranteeId")""",
        "access method: hash / btree")]
    [DataRow(VerifiedModels.Hashed, """CREATE TABLE other ("GranteeId" integer); CREATE INDEX hx_verify ON other USING hash ("GranteeId")""",
        "table: role_grants / public.other")]
    [DataRow(VerifiedModels.Hashed, """ALTER TABLE role_grants ADD CONSTRAINT hx_verify UNIQUE ("GranteeId")""",
        "kind: an index / the index of a unique constraint | access method: hash / btree | uniqueness: not unique / unique")]
    public void An_index_altered_by_hand_is_different_with_the_facet_named(string name, string replacement, string expected)
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute($"DROP INDEX {name}");
        database.Execute(replacement);

        var report = Verify<VerifiedModels.Plain>(database);

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, name).Finding, Named(report, name).ToString());
        Assert.AreEqual(expected, string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
        Assert.IsTrue(report.Objects.Where(o => o.Name != name).All(o => o.Finding is CatalogFinding.Present), "The other objects are as they were.");
        Assert.IsFalse(report.IsClean);
    }

    private const string OtherSchema =
        """CREATE SCHEMA other; CREATE COLLATION other."C" (provider = libc, locale = 'C'); CREATE OPERATOR CLASS other.text_pattern_ops FOR TYPE text USING btree AS OPERATOR 1 ~<~, OPERATOR 2 ~<=~, OPERATOR 3 =, OPERATOR 4 ~>=~, OPERATOR 5 ~>~, FUNCTION 1 bttext_pattern_cmp(text, text); """;

    /// <summary>
    /// A collation and a class the model names with their schema are the ones in that schema,
    /// whether the search path finds them under their name or not (#212): <c>other</c> is not on
    /// it, and <c>pg_catalog</c> is searched first. The ones of the same name in another schema
    /// are other objects. The model that names them without a schema is #293's rows above.
    /// </summary>
    [TestMethod]
    [DataRow(nameof(VerifiedModels.InOtherSchemas), OtherSchema + """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE other."C" other.text_pattern_ops) WITH (deduplicate_items = off)""",
        null)]
    [DataRow(nameof(VerifiedModels.InOtherSchemas), OtherSchema + """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items = off)""",
        "keys: Note COLLATE other.C other.text_pattern_ops / Note COLLATE C text_pattern_ops")]
    [DataRow(nameof(VerifiedModels.InOtherSchemas), OtherSchema + """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE other."C" text_pattern_ops) WITH (deduplicate_items = off)""",
        "keys: Note COLLATE other.C other.text_pattern_ops / Note COLLATE other.C text_pattern_ops")]
    [DataRow(nameof(VerifiedModels.InOtherSchemas), OtherSchema + """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" other.text_pattern_ops) WITH (deduplicate_items = off)""",
        "keys: Note COLLATE other.C other.text_pattern_ops / Note COLLATE C other.text_pattern_ops")]
    [DataRow(nameof(VerifiedModels.InTheCatalog), """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items = off)""",
        null)]
    [DataRow(nameof(VerifiedModels.InTheCatalog), OtherSchema + """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE other."C" other.text_pattern_ops) WITH (deduplicate_items = off)""",
        "keys: Note COLLATE pg_catalog.C pg_catalog.text_pattern_ops / Note COLLATE other.C other.text_pattern_ops")]
    public void A_class_and_a_collation_named_with_their_schema_are_the_ones_in_that_schema(string model, string replacement, string? expected)
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute($"DROP INDEX {VerifiedModels.ByNote}");
        database.Execute(replacement);

        var found = Named(model == nameof(VerifiedModels.InOtherSchemas) ? Verify<VerifiedModels.InOtherSchemas>(database) : Verify<VerifiedModels.InTheCatalog>(database), VerifiedModels.ByNote);

        if (expected is null)
        {
            Assert.IsInstanceOfType<CatalogFinding.Present>(found.Finding, found.ToString());
            return;
        }

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(found.Finding, found.ToString());
        Assert.AreEqual(expected, string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
    }

    private const string Elements = """("GranteeId" WITH =, "Period" WITH &&)""";

    [TestMethod]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH <>, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED""",
        "keys: GranteeId WITH =, Period WITH && / GranteeId WITH <>, Period WITH &&")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("RoleId" WITH =, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED""",
        "keys: GranteeId WITH =, Period WITH && / RoleId WITH =, Period WITH &&")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("Period" WITH &&) DEFERRABLE INITIALLY DEFERRED""",
        "keys: GranteeId WITH =, Period WITH && / Period WITH &&")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&)""",
        "deferral: deferrable, initially deferred / not deferrable")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) DEFERRABLE""",
        "deferral: deferrable, initially deferred / deferrable")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) WHERE ("RevokedOn" IS NULL) DEFERRABLE INITIALLY DEFERRED""",
        """condition: none / ("RevokedOn" IS NULL)""")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) INCLUDE ("RoleId") DEFERRABLE INITIALLY DEFERRED""",
        "included columns: none / RoleId")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) WITH (fillfactor = 70) DEFERRABLE INITIALLY DEFERRED""",
        "storage parameters: none / fillfactor=70")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify CHECK ("GranteeId" > 0)""",
        "kind: an exclusion constraint / a check constraint")]
    [DataRow("""ALTER TABLE role_grants ADD CONSTRAINT ex_verify UNIQUE ("GranteeId", "Period") DEFERRABLE INITIALLY DEFERRED""",
        "kind: an exclusion constraint / a unique constraint | access method: gist / btree | keys: GranteeId WITH =, Period WITH && / GranteeId, Period")]
    public void A_constraint_altered_by_hand_is_different_with_the_facet_named(string replacement, string expected)
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute("ALTER TABLE role_grants DROP CONSTRAINT ex_verify");
        database.Execute(replacement);

        var report = Verify<VerifiedModels.Plain>(database);

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, VerifiedModels.Excluded).Finding, Named(report, VerifiedModels.Excluded).ToString());
        Assert.AreEqual(expected, string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
    }

    /// <summary>
    /// A deferrable exclusion constraint is checked through triggers of its own. Disabled, as a
    /// restore with <c>--disable-triggers</c> or a bulk load leaves them, two overlapping rows
    /// commit, while every other column of the catalog says what it said (#293). On a replica
    /// alone they do not fire in a session as it is either.
    /// </summary>
    [TestMethod]
    [DataRow("DISABLE TRIGGER", "disabled")]
    [DataRow("ENABLE REPLICA TRIGGER", "enabled on a replica only")]
    public void A_deferred_constraint_whose_trigger_is_not_enabled_is_different(string alter, string found)
    {
        using var database = Created<VerifiedModels.Plain>();
        Assert.IsTrue(Verify<VerifiedModels.Plain>(database).IsClean, "as created");

        OnEachTrigger(database, alter);
        // What the facet stands for: the constraint checks nothing.
        database.Execute(
            """
            INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (1, 1, '[2026-01-01,2026-02-01)'), (1, 2, '[2026-01-15,2026-03-01)');
            DELETE FROM role_grants;
            """);

        var report = Verify<VerifiedModels.Plain>(database);

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, VerifiedModels.Excluded).Finding, Named(report, VerifiedModels.Excluded).ToString());
        Assert.AreEqual($"trigger: enabled / {found}", string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));

        OnEachTrigger(database, "ENABLE ALWAYS TRIGGER");
        Assert.IsTrue(Verify<VerifiedModels.Plain>(database).IsClean, "a trigger that always fires checks what one on the origin does");
    }

    /// <summary>
    /// <c>ALTER TABLE … {alter} name</c> for each trigger of the constraint: <c>ALL</c> is taken by
    /// <c>DISABLE</c> and a plain <c>ENABLE</c> alone, not with <c>REPLICA</c> or <c>ALWAYS</c>.
    /// </summary>
    private static void OnEachTrigger(LiveDatabase database, string alter)
        => database.Execute(
            $$"""
            DO $$
            DECLARE t text;
            BEGIN
                FOR t IN SELECT tgname FROM pg_trigger WHERE tgconstraint = (SELECT oid FROM pg_constraint WHERE conname = 'ex_verify') LOOP
                    EXECUTE format('ALTER TABLE role_grants {{alter}} %I', t);
                END LOOP;
            END $$
            """);

    /// <summary>
    /// An operator class's parameter is kept on the index's column, apart from the class, and no
    /// declaration states one: <c>tsvector_ops (siglen = 64)</c> is set by hand (#293).
    /// </summary>
    [TestMethod]
    public void An_operator_class_with_a_parameter_set_by_hand_is_different()
    {
        using var database = Created<VerifiedModels.Searched>();
        Assert.IsTrue(Verify<VerifiedModels.Searched>(database).IsClean, "as created");

        database.Execute("""DROP INDEX gx_words; CREATE INDEX gx_words ON role_grants USING gist ((to_tsvector('simple', "Note")) tsvector_ops (siglen = 64))""");

        var report = Verify<VerifiedModels.Searched>(database);

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, "gx_words").Finding, Named(report, "gx_words").ToString());
        Assert.AreEqual("operator class parameters: none / siglen=64", string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
    }

    /// <summary>
    /// A concurrent build that fails leaves its index in the catalog, invalid: no query uses it
    /// and a unique one checks nothing. It has every column of the declared index, and it is
    /// not the declared index.
    /// </summary>
    [TestMethod]
    public void An_index_a_failed_concurrent_build_left_is_not_present()
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute("DROP INDEX ux_verify");
        database.Execute("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (1, 1, '[2026-01-01,2026-01-02)'), (1, 1, '[2026-02-01,2026-02-02)')""");
        var refused = Assert.ThrowsExactly<PostgresException>(() => database.Execute($"CREATE UNIQUE INDEX CONCURRENTLY ux_verify ON role_grants {UniqueKeys}"));
        Assert.AreEqual("23505", refused.SqlState);

        var report = Verify<VerifiedModels.Plain>(database);

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, VerifiedModels.Unique).Finding);
        CollectionAssert.AreEqual(new[] { new CatalogDifference("validity", "valid", "invalid") }, different.Facets.ToList());
    }

    // ── The same object, said otherwise ──

    [TestMethod]
    // 5.x wrote false where this package writes off, and the catalog keeps each as written.
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items=false)""")]
    // An operator class that is the default of the key's type, stated.
    [DataRow(VerifiedModels.Hashed, """CREATE INDEX hx_verify ON role_grants USING hash ("GranteeId" int4_ops)""")]
    // The order a descending key has anyway.
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId" ASC NULLS LAST, "RoleId" DESC NULLS FIRST) INCLUDE ("Note") NULLS NOT DISTINCT WITH (FILLFACTOR = 70)""")]
    // A flag in capitals, and one cut short: the catalog keeps each as written.
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items='OFF')""")]
    [DataRow(VerifiedModels.ByNote, """CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C" text_pattern_ops) WITH (deduplicate_items='F')""")]
    // A number as the server reads it (#295): 0106 is octal and 0x46 hexadecimal, both 70, and a sign and blanks are passed over.
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = '0106')""")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = '0x46')""")]
    [DataRow(VerifiedModels.Unique, """CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = ' +70 ')""")]
    public void The_same_index_written_otherwise_is_present(string name, string replacement)
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute($"DROP INDEX {name}");
        database.Execute(replacement);

        var report = Verify<VerifiedModels.Plain>(database);

        Assert.IsInstanceOfType<CatalogFinding.Present>(Named(report, name).Finding, Named(report, name).ToString());
    }

    /// <summary>
    /// Issue 291: PostgreSQL reads <c>!=</c> as <c>&lt;&gt;</c> and the catalog holds the
    /// operator under that name alone, so the constraint the declaration built was reported as
    /// different from the declaration. It is the constraint either spelling declares: built by
    /// <c>EnsureCreated()</c> or by a migration, it is present for both models, it refuses the
    /// row it is there to refuse, and the migration from one spelling to the other leaves it
    /// where it is.
    /// </summary>
    [TestMethod]
    public void A_constraint_declared_with_a_bang_is_the_one_the_catalog_holds_under_the_operators_name()
    {
        const string held = """public.role_grants | ex_ne | index ex_ne | EXCLUDE USING gist ("GranteeId" WITH <>)""";

        using var database = Created<Models.GranteesDifferWrittenWithABang>();
        CollectionAssert.AreEqual(new[] { held }, database.Exclusions());

        var report = Verify<Models.GranteesDifferWrittenWithABang>(database);
        Assert.AreEqual("Pg.Exclusion 'ex_ne' on role_grants of RoleGrant: present", string.Join("\n", Lines(report)));
        Assert.IsTrue(report.IsClean);
        Assert.IsTrue(Verify<Models.GranteesDiffer>(database).IsClean, "The model that names the operator as the catalog does describes the same database.");

        database.Execute("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (1, 1, '[2026-01-01,2026-01-02)')""");
        var refused = Assert.ThrowsExactly<PostgresException>(
            () => database.Execute("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (2, 1, '[2026-01-01,2026-01-02)')"""));
        Assert.AreEqual("23P01", refused.SqlState);

        var constraint = database.ConstraintOid("ex_ne");
        database.Migrate<Models.GranteesDifferWrittenWithABang, Models.GranteesDiffer>();
        database.Migrate<Models.GranteesDiffer, Models.GranteesDifferWrittenWithABang>();
        Assert.AreEqual(constraint, database.ConstraintOid("ex_ne"), "A rebuilt constraint has another OID.");

        // The migration's statement, which the verifier is asked about where it is applied.
        using var migrated = Created<Models.Bare>();
        migrated.Migrate<Models.Bare, Models.GranteesDifferWrittenWithABang>();
        CollectionAssert.AreEqual(new[] { held }, migrated.Exclusions());
    }

    /// <summary>
    /// Issue 295, as it has it: PostgreSQL reads a parameter's number by the base its text
    /// states, so <c>pages_per_range = '010'</c> is eight pages a range and not the ten the
    /// model declares. The control is the index's own first page, which says what it was
    /// built with. Read as a decimal number, the index was called the declared one.
    /// </summary>
    [TestMethod]
    public void A_number_with_a_zero_in_front_is_the_octal_number_the_server_reads()
    {
        using var database = Created<VerifiedModels.InRangesOfTen>();
        database.Execute("""CREATE EXTENSION pageinspect; DROP INDEX bx_verify; CREATE INDEX bx_verify ON role_grants USING brin ("GranteeId") WITH (pages_per_range = '010', autosummarize = on)""");

        using (var connection = database.Open())
        {
            CollectionAssert.AreEqual(new[] { "pages_per_range=010", "autosummarize=on" }, connection.Column("SELECT unnest(reloptions) FROM pg_class WHERE relname = 'bx_verify'"));
            Assert.AreEqual("8", connection.Column("SELECT pagesperrange::text FROM brin_metapage_info(get_raw_page('bx_verify', 0))").Single());
        }

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<VerifiedModels.InRangesOfTen>(database).Objects.Single().Finding);
        Assert.AreEqual(
            "storage parameters is autosummarize=on, pages_per_range=8 (written 010), declared autosummarize=on, pages_per_range=10",
            different.Facets.Single().ToString());

        // Octal twelve is ten: the declared index, written another way.
        database.Execute("""DROP INDEX bx_verify; CREATE INDEX bx_verify ON role_grants USING brin ("GranteeId") WITH (pages_per_range = '012', autosummarize = 'y')""");
        using (var connection = database.Open())
            Assert.AreEqual("10", connection.Column("SELECT pagesperrange::text FROM brin_metapage_info(get_raw_page('bx_verify', 0))").Single());
        Assert.IsTrue(Verify<VerifiedModels.InRangesOfTen>(database).IsClean);
    }

    /// <summary>
    /// The server takes texts no rule here reads: a fraction, which it rounds, is one. What
    /// it made of such a text is not known, so the index is neither the declared one nor
    /// another: unverifiable with the parameter named, and never present (#295). A difference
    /// elsewhere still decides.
    /// </summary>
    [TestMethod]
    public void A_parameter_the_server_took_and_nothing_here_reads_is_unverifiable_and_never_present()
    {
        using var database = Created<VerifiedModels.Plain>();
        database.Execute($"""DROP INDEX ux_verify; CREATE UNIQUE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") NULLS NOT DISTINCT WITH (fillfactor = '69.6')""");

        var report = Verify<VerifiedModels.Plain>(database);

        var unverifiable = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, VerifiedModels.Unique).Finding, Named(report, VerifiedModels.Unique).ToString());
        StringAssert.Contains(unverifiable.Reason, "the storage parameter fillfactor=69.6 was not compared");
        Assert.IsFalse(report.IsClean);

        database.Execute($"""DROP INDEX ux_verify; CREATE INDEX ux_verify ON role_grants ("GranteeId", "RoleId" DESC) INCLUDE ("Note") WITH (fillfactor = '69.6')""");
        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(Verify<VerifiedModels.Plain>(database), VerifiedModels.Unique).Finding);
        Assert.AreEqual("uniqueness, nulls", string.Join(", ", different.Facets.Select(f => f.Facet)));
    }

    /// <summary>
    /// What is read of a parameter's text against the server (#295), for every parameter the
    /// package declares. A number: each text the reader reads is taken by the server exactly
    /// when the number is within the parameter's bounds, which says what the server read where
    /// the bound is, and a BRIN index says on its first page how many pages a range it was
    /// built with. A flag: the server takes exactly the spellings the reader reads, and an
    /// index built with one does what the reader says it means, with posting lists in a
    /// B-tree and the pending list of a GIN index as the two that can be seen. The texts the
    /// server takes and the reader does not read are a fraction, an exponent and what the
    /// server's C library reads beyond those, and no other.
    /// </summary>
    [TestMethod]
    public void What_is_read_of_a_storage_parameter_is_what_the_server_makes_of_it()
    {
        int[] numbers = [8, 9, 10, 11, 63, 64, 65, 100, 101, 131072, 131073];
        List<string> spelled =
        [
            .. numbers.SelectMany(number => new[]
            {
                $"{number}", $"0{Convert.ToString(number, 8)}", $"00{Convert.ToString(number, 8)}", $"0x{number:x}", $"0X{number:X}",
            }),
        ];
        List<string> forms =
        [
            .. spelled,
            .. spelled.Select(form => "+" + form),
            .. spelled.SelectMany(form => new[] { " " + form, form + " ", "\t" + form, form + "\n", " +" + form + " " }),
            "9.5", "10.4", "10.5", "1e1", "6.4e1", "0b1010", "-10", "08", "0x", "0X", "", "+", " ", "+ 10", "++10", "1 0", "1_0", "10kB", "0o12", "ten", "0x1g",
        ];

        string[] words = ["true", "false", "yes", "no", "on", "off"];
        List<string> flags =
        [
            .. words.SelectMany(word => Enumerable.Range(1, word.Length).Select(length => word[..length]))
                .SelectMany(text => new[] { text, text.ToUpperInvariant(), char.ToUpperInvariant(text[0]) + text[1..] }).Distinct(),
            "1", "0", "", " on", "on ", "01", "00", "2", "10", "auto", "onn", "offf", "truee", "nope", "yess",
        ];

        List<string> buffering = ["on", "off", "auto", "ON", "Off", "AUTO", "Auto", "", " on", "on ", "true", "false", "1", "0", "yes", "a", "au", "of", "o"];

        using var database = new LiveDatabase();
        using var connection = database.Open();
        connection.Execute(
            """
            CREATE EXTENSION pageinspect;
            CREATE TABLE probe (c int, r int4range, a int[]);
            INSERT INTO probe SELECT 1, int4range(g, g + 1), ARRAY[g] FROM generate_series(1, 2000) g;
            CREATE TABLE asked (kind text, form text);
            CREATE TABLE answered (parameter text, form text, taken boolean, read text);
            """);
        using (var insert = new NpgsqlCommand("INSERT INTO asked SELECT 'number', unnest(@numbers) UNION ALL SELECT 'flag', unnest(@flags) UNION ALL SELECT 'buffering', unnest(@buffering)", connection))
        {
            insert.Parameters.Add(new NpgsqlParameter<string[]>("numbers", [.. forms]));
            insert.Parameters.Add(new NpgsqlParameter<string[]>("flags", [.. flags]));
            insert.Parameters.Add(new NpgsqlParameter<string[]>("buffering", [.. buffering]));
            insert.ExecuteNonQuery();
        }

        connection.Execute(
            """
            DO $do$
            DECLARE p record; f record; taken boolean; read text; pending bigint;
            BEGIN
                FOR p IN SELECT * FROM (VALUES
                    ('number', 'btree fillfactor', 'CREATE INDEX probed ON probe USING btree (c) WITH (fillfactor = %L)'),
                    ('number', 'hash fillfactor', 'CREATE INDEX probed ON probe USING hash (c) WITH (fillfactor = %L)'),
                    ('number', 'gist fillfactor', 'CREATE INDEX probed ON probe USING gist (r) WITH (fillfactor = %L)'),
                    ('number', 'spgist fillfactor', 'CREATE INDEX probed ON probe USING spgist (r) WITH (fillfactor = %L)'),
                    ('number', 'brin pages_per_range', 'CREATE INDEX probed ON probe USING brin (c) WITH (pages_per_range = %L)'),
                    ('number', 'gin gin_pending_list_limit', 'CREATE INDEX probed ON probe USING gin (a) WITH (gin_pending_list_limit = %L)'),
                    ('flag', 'btree deduplicate_items', 'CREATE INDEX probed ON probe USING btree (c) WITH (deduplicate_items = %L)'),
                    ('flag', 'gin fastupdate', 'CREATE INDEX probed ON probe USING gin (a) WITH (fastupdate = %L)'),
                    ('flag', 'brin autosummarize', 'CREATE INDEX probed ON probe USING brin (c) WITH (autosummarize = %L)'),
                    ('buffering', 'gist buffering', 'CREATE INDEX probed ON probe USING gist (r) WITH (buffering = %L)')) v(kind, parameter, statement) LOOP
                    FOR f IN SELECT form FROM asked WHERE kind = p.kind LOOP
                        taken := true; read := NULL;
                        BEGIN
                            EXECUTE format(p.statement, f.form);
                        EXCEPTION WHEN invalid_parameter_value THEN taken := false;
                        END;

                        IF taken THEN
                            IF p.parameter = 'brin pages_per_range' THEN
                                SELECT pagesperrange::text INTO read FROM brin_metapage_info(get_raw_page('probed', 0));
                            ELSIF p.parameter = 'btree deduplicate_items' THEN
                                -- Two thousand equal keys: with deduplication the first leaf page holds posting lists.
                                SELECT CASE WHEN count(*) FILTER (WHERE tids IS NOT NULL) > 0 THEN 'on' ELSE 'off' END INTO read FROM bt_page_items('probed', 1);
                            ELSIF p.parameter = 'gin fastupdate' THEN
                                -- With fast update a new row waits in the pending list.
                                INSERT INTO probe VALUES (1, int4range(1, 2), ARRAY[1]);
                                SELECT n_pending_tuples INTO pending FROM gin_metapage_info(get_raw_page('probed', 0));
                                read := CASE WHEN pending > 0 THEN 'on' ELSE 'off' END;
                            ELSIF p.parameter = 'gist buffering' THEN
                                SELECT lower(split_part(reloptions[1], '=', 2)) INTO read FROM pg_class WHERE relname = 'probed';
                            END IF;
                            DROP INDEX probed;
                        END IF;

                        INSERT INTO answered VALUES (p.parameter, f.form, taken, read);
                    END LOOP;
                END LOOP;
            END $do$;
            """);

        Dictionary<string, (long Low, long High)> bounds = new()
        {
            ["fillfactor"] = (10, 100), ["pages_per_range"] = (1, 131072), ["gin_pending_list_limit"] = (64, int.MaxValue),
        };

        List<string> disagreements = [];
        List<string> takenAndNotRead = [];
        var (asked, seen) = (0, 0);
        using (var answers = new NpgsqlCommand("SELECT parameter, form, taken, read FROM answered", connection).ExecuteReader())
        {
            while (answers.Read())
            {
                var (parameter, form, taken, made) = (answers.GetString(0), answers.GetString(1), answers.GetBoolean(2), answers.IsDBNull(3) ? null : answers.GetString(3));
                var name = parameter.Split(' ')[1];
                var read = Internal.PgStorageParameters.Read(name, form);
                var shown = $"{parameter} = '{form.Replace("\t", "\\t").Replace("\n", "\\n")}'";
                asked++;

                if (bounds.TryGetValue(name, out var bound))
                {
                    if (read is null)
                    {
                        if (taken) takenAndNotRead.Add(form);
                        continue;
                    }

                    if (!long.TryParse(read, out var number))
                        disagreements.Add($"{shown}: read as {read}, which is no number");
                    else if (number >= bound.Low && number <= bound.High != taken)
                        disagreements.Add($"{shown}: read as {read}, and the server {(taken ? "takes" : "refuses")} it");
                }
                else if (read is not null != taken)
                {
                    disagreements.Add($"{shown}: {(read is null ? "not read" : "read as " + read)}, and the server {(taken ? "takes" : "refuses")} it");
                }

                if (made is null) continue;
                seen++;
                if (made != read) disagreements.Add($"{shown}: read as {read}, and the server made {made} of it");
            }
        }

        Assert.AreEqual("", string.Join("\n", disagreements));
        Assert.IsTrue(asked > 1500 && seen > 150, $"{asked} texts were asked and {seen} seen in an index: the rules were asked little.");

        // What the server takes beyond what is read: a fraction, an exponent, a binary number.
        Assert.AreEqual(
            "",
            string.Join(", ", takenAndNotRead.Distinct().Where(form => !form.Contains('.') && !form.Contains('e') && !form.StartsWith("0b", StringComparison.Ordinal))));
        CollectionAssert.IsSubsetOf(new[] { "9.5", "10.4", "1e1" }, takenAndNotRead);
    }

    /// <summary>A storage parameter that is a word: compared by what it says, in whatever case the catalog keeps it.</summary>
    [TestMethod]
    public void A_storage_parameter_that_is_a_word_is_compared_by_what_it_says()
    {
        using var database = Created<VerifiedModels.Buffered>();
        Assert.IsTrue(Verify<VerifiedModels.Buffered>(database).IsClean);

        database.Execute("""DROP INDEX gx_verify; CREATE INDEX gx_verify ON role_grants USING gist ("Period") WITH (BUFFERING = 'AUTO')""");
        using (var connection = database.Open())
            CollectionAssert.AreEqual(new[] { "buffering=AUTO" }, connection.Column("SELECT unnest(reloptions) FROM pg_class WHERE relname = 'gx_verify'"));
        Assert.IsTrue(Verify<VerifiedModels.Buffered>(database).IsClean);

        database.Execute("""DROP INDEX gx_verify; CREATE INDEX gx_verify ON role_grants USING gist ("Period") WITH (buffering = on)""");
        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<VerifiedModels.Buffered>(database).Objects.Single().Finding);
        Assert.AreEqual("storage parameters is buffering=on, declared buffering=auto", different.Facets.Single().ToString());
    }

    /// <summary>
    /// A <c>varchar</c> has no operator class of its own and takes <c>text</c>'s: the index that
    /// states none is the declared one, and one that states another class is not.
    /// </summary>
    [TestMethod]
    public void The_default_operator_class_of_a_varchar_is_texts()
    {
        using var database = Created<VerifiedModels.OnAVarchar>();
        Assert.IsTrue(Verify<VerifiedModels.OnAVarchar>(database).IsClean);

        database.Execute("""DROP INDEX ix_verify_note; CREATE INDEX ix_verify_note ON role_grants ("Note" varchar_pattern_ops)""");

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<VerifiedModels.OnAVarchar>(database).Objects.Single().Finding);
        Assert.AreEqual("keys is Note varchar_pattern_ops, declared Note", different.Facets.Single().ToString());
    }

    /// <summary>A key that states no collation has its column's: an index under another one is another index.</summary>
    [TestMethod]
    public void The_collation_of_a_key_that_states_none_is_its_columns()
    {
        using var database = Created<VerifiedModels.OnAVarchar>();
        database.Execute("""DROP INDEX ix_verify_note; CREATE INDEX ix_verify_note ON role_grants ("Note" COLLATE "C")""");

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<VerifiedModels.OnAVarchar>(database).Objects.Single().Finding);
        Assert.AreEqual("keys is Note COLLATE C, declared Note", different.Facets.Single().ToString());
    }

    /// <summary>
    /// What a declared expression is, only the server says. SQL written by hand that is one
    /// column in parentheses is a column in the catalog, so a column where an expression is
    /// declared is no difference by itself: the shadow decides. With the write forbidden
    /// nobody can say, and the object is not verified: never present, and never different for
    /// that alone.
    /// </summary>
    [TestMethod]
    public void A_column_where_an_expression_is_declared_is_the_servers_to_judge()
    {
        using var byHand = Created<VerifiedModels.AColumnByHand>();
        Assert.IsTrue(Verify<VerifiedModels.AColumnByHand>(byHand).IsClean);
        var same = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<VerifiedModels.AColumnByHand>(byHand, readOnly: true).Objects.Single().Finding);
        StringAssert.Contains(same.Reason, "its expression was not compared");

        using var database = Created<IndexModels.WithByNote>();
        database.Execute("""DROP INDEX ix_role_grant_note; CREATE INDEX ix_role_grant_note ON role_grants ("Note", "RevokedOn" DESC NULLS LAST)""");

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<IndexModels.WithByNote>(database).Objects.Single().Finding);
        Assert.AreEqual("""keys is Note, RevokedOn DESC NULLS LAST, declared (lower("Note")) text_ops, RevokedOn DESC NULLS LAST""", different.Facets.Single().ToString());

        var other = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<IndexModels.WithByNote>(database, readOnly: true).Objects.Single().Finding);
        StringAssert.Contains(other.Reason, "the expression of its key 1 was not compared");
    }

    /// <summary>
    /// SQL written by hand that is one column in parentheses is a column in the catalog, which is
    /// how 5.x's indexes on such SQL are held. The declaration cannot know; the server does.
    /// </summary>
    [TestMethod]
    public void SQL_by_hand_that_is_one_column_is_the_column_the_catalog_has()
    {
        using var database = Created<VerifiedModels.AColumnByHand>();
        Assert.IsTrue(Verify<VerifiedModels.AColumnByHand>(database).IsClean);

        database.Execute("""DROP INDEX ix_by_hand; CREATE INDEX ix_by_hand ON role_grants ("RoleId")""");

        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<VerifiedModels.AColumnByHand>(database).Objects.Single().Finding);
        Assert.AreEqual("keys is RoleId, declared GranteeId", different.Facets.Single().ToString());
    }

    /// <summary>
    /// The oracle for that rule is a database 5.x built: its script holds an index on SQL that is
    /// one column in parentheses (<c>ux_account_kind_title</c>), which the catalog has as a
    /// column. Of the 32 indexes the model declared here says, none is different and none is
    /// missing, in the database 5.x's script builds and in the one EnsureCreated() builds,
    /// with the write forbidden too: each is present, or then not verified for an expression
    /// or a condition.
    /// </summary>
    [TestMethod]
    [DataRow(true, false)]
    [DataRow(false, false)]
    [DataRow(true, true)]
    public void No_index_of_the_5x_fixture_is_different_or_missing(bool builtBy5x, bool readOnly)
    {
        using var database = new LiveDatabase();
        using var context = LegacyFixture.Context<MovedIndexes.Declared>(database.ConnectionString);
        if (builtBy5x)
        {
            using var connection = database.Open();
            foreach (var statement in LegacyFixture.IndexesScript) connection.Execute(statement);
        }
        else
        {
            context.Database.EnsureCreated();
        }

        var report = context.Database.VerifySchemaKitAsync(new SchemaVerificationOptions { ReadOnly = readOnly }).GetAwaiter().GetResult();

        Assert.AreEqual(32, report.Objects.Count);
        var wrong = report.Objects.Where(o => o.Finding is CatalogFinding.Different or CatalogFinding.Missing).ToList();
        Assert.AreEqual(0, wrong.Count, string.Join("\n", wrong));
        Assert.IsTrue(report.Objects.Any(o => o.Finding is CatalogFinding.Present), "None is present: nothing was compared.");
        Assert.AreEqual(readOnly, report.Objects.Any(o => o.Finding is CatalogFinding.Unverifiable), "Without the write some are not verified, and with it none.");
        Assert.IsTrue(report.Objects.Where(o => o.Finding is CatalogFinding.Unverifiable).All(o => ((CatalogFinding.Unverifiable)o.Finding).Reason.Contains("was not compared")));
    }

    /// <summary>
    /// Whether a class is the one PostgreSQL takes unasked is the server's rule, repeated in the
    /// reader's query, and held here against the server: for every type the package knows, a
    /// domain, an enum and a type of an extension, under every access method and every operator
    /// class the server takes for it, the reader says "default" exactly where
    /// <c>pg_get_indexdef</c> writes no class.
    /// </summary>
    /// <remarks>
    /// One clause of the rule is held by nothing here: that a type counts as read without a
    /// conversion only where the cast is implicit. No type PostgreSQL brings shows it, since an
    /// index under a class reached by another cast is one the server refuses to make. It is in
    /// the query because it is in the server's rule, and a cast of a consumer's own could show it.
    /// </remarks>
    [TestMethod]
    public void Whether_an_operator_class_is_the_default_is_the_servers_word()
    {
        using var database = new LiveDatabase();
        var types = PgOperatorClasses.KnownTypes.Where(type => type is not ("varchar" or "bpchar"))
            .Concat(["integer[]", "text[]", "daterange[]", "character varying(40)", "character(3)", "citext", "probe_domain", "probe_domain_of_domain", "probe_enum", "name", "oid", "money", "regclass", "regtype"])
            .ToList();
        database.Execute(
            $"""
            CREATE EXTENSION btree_gist; CREATE EXTENSION btree_gin; CREATE EXTENSION citext;
            CREATE DOMAIN probe_domain AS character varying(10); CREATE DOMAIN probe_domain_of_domain AS probe_domain; CREATE TYPE probe_enum AS ENUM ('a');
            CREATE TABLE probe ({string.Join(", ", types.Select((type, index) => $"c{index} {type}"))});
            DO $$
            DECLARE method record; class record; made int := 0;
            BEGIN
                FOR method IN SELECT oid, amname FROM pg_am WHERE amname IN ('btree', 'hash', 'gist', 'spgist', 'gin', 'brin') LOOP
                    FOR class IN SELECT DISTINCT opcname FROM pg_opclass WHERE opcmethod = method.oid UNION ALL SELECT NULL LOOP
                        FOR col IN 0..{types.Count - 1} LOOP
                            BEGIN
                                EXECUTE format('CREATE INDEX p_%s ON probe USING %I (c%s %s)', made, method.amname, col, coalesce(quote_ident(class.opcname), ''));
                                made := made + 1;
                            EXCEPTION WHEN OTHERS THEN NULL;
                            END;
                        END LOOP;
                    END LOOP;
                END LOOP;
            END $$;
            """);

        using var connection = database.Open();
        var names = connection.Column("SELECT c.relname::text FROM pg_class c JOIN pg_index i ON i.indexrelid = c.oid WHERE i.indrelid = 'probe'::regclass ORDER BY 1");
        var definitions = connection.Column("SELECT pg_get_indexdef(i.indexrelid) FROM pg_class c JOIN pg_index i ON i.indexrelid = c.oid WHERE i.indrelid = 'probe'::regclass ORDER BY c.relname::text");
        var read = PgCatalog.ReadAsync(connection, null, [.. names.Select(name => ((string?)null, "probe", name))], constraints: false, CancellationToken.None).GetAwaiter().GetResult();

        Assert.IsTrue(names.Count > 300, $"Only {names.Count} indexes were made.");

        List<string> disagreements = [];
        var stated = 0;
        for (var index = 0; index < names.Count; index++)
        {
            // "… USING btree (c3)" where the class is the default, "… (c3 text_pattern_ops)" where it is not.
            var writesAClass = Regex.IsMatch(definitions[index], @"\(c\d+ [^)]+\)$");
            if (writesAClass) stated++;

            var key = read[index].Index!.Keys.Single();
            if (key.OpClassIsDefault != !writesAClass)
                disagreements.Add($"{definitions[index]}: the reader says the class {key.OpClass} is {(key.OpClassIsDefault == true ? "the default" : "not the default")}");
        }

        Assert.AreEqual(0, disagreements.Count, string.Join("\n", disagreements));
        Assert.IsTrue(stated > 50, $"Only {stated} indexes have a class that is not the default: the rule was asked little.");
    }

    /// <summary>
    /// One oracle for the reader and the tests (#268). The live tests judge a database by what
    /// <c>pg_get_indexdef</c> writes; the verifier judges it by what <see cref="PgCatalog" />
    /// reads. Here the second is held to the first: for every index whose keys are columns, in
    /// a database 5.x's script built and in those the models of the other tests build, the
    /// statement written from the reader's answer is the server's own, character for character.
    /// A key's order, whether its class and its collation are the ones PostgreSQL takes
    /// unasked, the included columns, uniqueness, the nulls of a unique index, the storage
    /// parameters and the condition are each a part of that statement.
    /// </summary>
    [TestMethod]
    public void What_the_reader_says_of_an_index_is_the_statement_the_server_writes_for_it()
    {
        List<LiveDatabase> databases = [Created<VerifiedModels.Plain>(), Created<IndexModels.WithBoth>(), Created<JsonModels.Documents>(), Created<VerifiedModels.Buffered>(), new LiveDatabase()];
        try
        {
            using (var connection = databases[^1].Open())
                foreach (var statement in LegacyFixture.IndexesScript) connection.Execute(statement);

            // What no model here declares, by hand: every order a key can have, a class and a collation that are not the defaults, each method.
            databases[0].Execute(
                """
                CREATE TABLE shapes (a integer, b text, c character varying(20), d integer[], e daterange);
                CREATE INDEX s1 ON shapes (a NULLS FIRST, b DESC, c DESC NULLS LAST);
                CREATE INDEX s2 ON shapes (b COLLATE "POSIX" text_pattern_ops, c varchar_pattern_ops);
                CREATE UNIQUE INDEX s3 ON shapes (a) INCLUDE (b, c) NULLS NOT DISTINCT WITH (fillfactor = 55, deduplicate_items = off) WHERE (a > 0);
                CREATE INDEX s4 ON shapes USING hash (b);
                CREATE INDEX s5 ON shapes USING gin (d) WITH (fastupdate = off);
                CREATE INDEX s6 ON shapes USING brin (a) WITH (pages_per_range = 8, autosummarize = on);
                CREATE INDEX s7 ON shapes USING spgist (e);
                """);

            var compared = 0;
            List<string> disagreements = [];
            foreach (var database in databases)
            {
                using var connection = database.Open();
                var names = connection.Column(
                    """
                    SELECT n.nspname || '|' || t.relname || '|' || c.relname
                    FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace
                    WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND NOT i.indisprimary
                    ORDER BY 1
                    """);
                var definitions = connection.Column(
                    """
                    SELECT pg_get_indexdef(i.indexrelid)
                    FROM pg_index i JOIN pg_class c ON c.oid = i.indexrelid JOIN pg_class t ON t.oid = i.indrelid JOIN pg_namespace n ON n.oid = t.relnamespace
                    WHERE n.nspname NOT IN ('pg_catalog', 'information_schema', 'pg_toast') AND NOT i.indisprimary
                    ORDER BY n.nspname || '|' || t.relname || '|' || c.relname
                    """);
                var asked = names.Select(name => name.Split('|')).Select(parts => ((string?)parts[0], parts[1], parts[2])).ToList();
                var read = PgCatalog.ReadAsync(connection, null, asked, constraints: false, CancellationToken.None).GetAwaiter().GetResult();

                for (var index = 0; index < asked.Count; index++)
                {
                    var found = read[index].Index!;

                    // An expression's own collation and the default class of its type are not read: only the server knows them.
                    if (found.Keys.Any(key => key.Column is null)) continue;

                    compared++;
                    var written = Statement(asked[index].Item3, found);
                    var servers = WithoutQuotesInItsParameters(definitions[index]);
                    if (written != servers) disagreements.Add($"the reader: {written}\nthe server: {servers}");
                }
            }

            Assert.AreEqual(0, disagreements.Count, string.Join("\n", disagreements));
            Assert.IsTrue(compared >= 30, $"Only {compared} indexes were compared.");
        }
        finally
        {
            foreach (var database in databases) database.Dispose();
        }

        // pg_get_indexdef, written from the reader's answer.
        static string Statement(string name, PgCatalogIndex index)
        {
            var table = index.Table.Split('.');
            var keys = index.Keys.Select(key =>
                key.Text
                + (key.CollationIsTheColumns == false ? $" COLLATE {Quoted(key.Collation!)}" : "")
                + (key.OpClassIsDefault == false ? $" {key.OpClass}" : "")
                + (key.Descending ? " DESC" : "")
                + (key.Descending == key.NullsFirst ? "" : key.NullsFirst ? " NULLS FIRST" : " NULLS LAST"));

            return $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX {Quoted(name)} ON {Quoted(table[0])}.{Quoted(table[1])} USING {index.Method} ({string.Join(", ", keys)})"
                   + (index.Included.Count > 0 ? $" INCLUDE ({string.Join(", ", index.Included.Select(Quoted))})" : "")
                   + (index.NullsNotDistinct ? " NULLS NOT DISTINCT" : "")
                   + (index.Options.Count > 0 ? $" WITH ({string.Join(", ", index.Options)})" : "")
                   + (index.Condition is null ? "" : $" WHERE {index.Condition}");
        }

        // The server writes a name bare when it is lower case, and delimited otherwise.
        static string Quoted(string name) => Regex.IsMatch(name, "^[a-z_][a-z0-9_]*$") ? name : $"\"{name}\"";

        // It writes a parameter's value in quotes where the value is no plain word: fillfactor='55'.
        static string WithoutQuotesInItsParameters(string definition)
            => Regex.Replace(definition, @"WITH \(([^)]*)\)", match => match.Value.Replace("'", ""));
    }

    // ── What is text in the catalog ──

    /// <summary>
    /// An expression and a condition are compared through a shadow, which is a write
    /// (<c>PgShadowLiveTests</c>). Where the options forbid it, everything else of these objects
    /// agrees, and they are not reported as present: a condition altered by hand would pass.
    /// </summary>
    [TestMethod]
    public void Where_the_write_is_forbidden_an_object_with_an_expression_or_a_condition_is_unverifiable_and_never_present()
    {
        using var database = Created<IndexModels.WithBoth>();

        var report = Verify<IndexModels.WithBoth>(database, readOnly: true);

        var active = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, IndexModels.ActiveName).Finding);
        StringAssert.Contains(active.Reason, "its condition was not compared");
        StringAssert.Contains(active.Reason, "the options forbid (ReadOnly)");
        var byNote = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Named(report, IndexModels.ByNoteName).Finding);
        StringAssert.Contains(byNote.Reason, "the expression of its key 1 was not compared");
        Assert.IsFalse(report.IsClean);
    }

    [TestMethod]
    public void Where_the_write_is_forbidden_a_constraint_with_a_condition_is_unverifiable_and_never_present()
    {
        using var database = Created<Models.Scheduling>();

        var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<Models.Scheduling>(database, readOnly: true).Objects.Single().Finding);

        StringAssert.Contains(finding.Reason, "its condition was not compared");
    }

    /// <summary>What has no expression and no condition is read from the catalog's columns alone, and is as clean with the write forbidden as without.</summary>
    [TestMethod]
    public void Where_the_write_is_forbidden_an_object_without_text_is_present()
    {
        using var database = Created<VerifiedModels.Plain>();

        Assert.IsTrue(Verify<VerifiedModels.Plain>(database, readOnly: true).IsClean);
    }

    /// <summary>One that is gone is a difference, with the declared one as the server writes it: it is the server that says the declared one leaves a condition (#595).</summary>
    [TestMethod]
    public void A_condition_that_is_gone_is_different()
    {
        using var database = Created<IndexModels.WithActive>();
        database.Execute("""DROP INDEX ux_role_grant_active; CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") NULLS NOT DISTINCT""");
        var index = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<IndexModels.WithActive>(database).Objects.Single().Finding);
        Assert.AreEqual("""condition is none, declared ("RevokedOn" IS NULL)""", index.Facets.Single().ToString());
        // With the write forbidden nobody can say whether the declared one leaves a condition.
        Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Verify<IndexModels.WithActive>(database, readOnly: true).Objects.Single().Finding);

        using var scheduled = Created<Models.Scheduling>();
        scheduled.Execute("""ALTER TABLE role_grants DROP CONSTRAINT ex_role_grant_active_period; ALTER TABLE role_grants ADD CONSTRAINT ex_role_grant_active_period EXCLUDE USING gist ("GranteeId" WITH =, "RoleId" WITH =, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED""");
        var constraint = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<Models.Scheduling>(scheduled).Objects.Single().Finding);
        Assert.AreEqual("""condition is none, declared ("RevokedOn" IS NULL)""", constraint.Facets.Single().ToString());
    }

    /// <summary>What the catalog does state is compared for such an object too, and a difference there is one.</summary>
    [TestMethod]
    public void An_object_with_a_condition_that_differs_in_a_column_of_the_catalog_is_different()
    {
        using var database = Created<IndexModels.WithBoth>();
        database.Execute("""DROP INDEX ux_role_grant_active; CREATE UNIQUE INDEX ux_role_grant_active ON role_grants ("GranteeId", "RoleId") INCLUDE ("Note") WHERE "RevokedOn" IS NULL""");
        database.Execute("""DROP INDEX ix_role_grant_note; CREATE INDEX ix_role_grant_note ON role_grants (lower("Note"), "RevokedOn")""");

        var report = Verify<IndexModels.WithBoth>(database);

        var active = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, IndexModels.ActiveName).Finding);
        Assert.AreEqual("nulls", active.Facets.Single().Facet);
        var byNote = Assert.IsInstanceOfType<CatalogFinding.Different>(Named(report, IndexModels.ByNoteName).Finding);
        Assert.AreEqual("""keys is (lower("Note")), RevokedOn, declared (lower("Note")), RevokedOn DESC NULLS LAST""", byNote.Facets.Single().ToString());
    }

    // ── Whose catalog ──

    /// <summary>Every finding of a model, read on a session the test prepares first.</summary>
    private static List<string> VerifiedOn<TModel>(LiveDatabase database, params string[] prepared) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.OpenConnection();
        var connection = (NpgsqlConnection)context.Database.GetDbConnection();
        foreach (var statement in prepared) connection.Execute(statement);

        return Lines(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
    }

    /// <summary>The catalog's tables the reader and the shadow name.</summary>
    private static readonly string[] CatalogTables =
        ["pg_class", "pg_namespace", "pg_attribute", "pg_index", "pg_constraint", "pg_am", "pg_opclass", "pg_type", "pg_cast", "pg_collation", "pg_operator", "pg_inherits", "pg_trigger"];

    // An empty temporary table with the catalog table's name and columns, but the one column of a pseudo-type no table can have.
    private static string TemporaryTableNamedLike(string catalogTable)
        => $"""
            DO $do$
            BEGIN
                EXECUTE (SELECT pg_catalog.format('CREATE TEMPORARY TABLE %I AS SELECT %s FROM pg_catalog.%I WITH NO DATA', '{catalogTable}', pg_catalog.string_agg(pg_catalog.quote_ident(attname), ', ' ORDER BY attnum), '{catalogTable}')
                         FROM pg_catalog.pg_attribute
                         WHERE attrelid = 'pg_catalog.{catalogTable}'::pg_catalog.regclass AND attnum > 0 AND atttypid <> 'pg_catalog.anyarray'::pg_catalog.regtype);
            END $do$
            """;

    private static readonly string[] PlainAsItIs =
    [
        "Pg.Index 'ux_verify' on role_grants of RoleGrant: present",
        "Pg.Index 'ix_verify_note' on role_grants of RoleGrant: present",
        "Pg.Index 'hx_verify' on role_grants of RoleGrant: present",
        "Pg.Exclusion 'ex_verify' on role_grants of RoleGrant: present",
    ];

    /// <summary>
    /// Issue 292, as it has it. PostgreSQL looks for a relation in the session's temporary
    /// schema first, ahead of <c>pg_catalog</c>, so a temporary table named like one of the
    /// catalog's was what the reader read: with an empty <c>pg_constraint</c> in the session
    /// the constraint was reported missing. Each of the tables the reader and the shadow name
    /// is tried by itself, and then all at once, on a model the catalog's columns decide and on
    /// one that needs a shadow.
    /// </summary>
    [TestMethod]
    public void A_temporary_table_named_like_one_of_the_catalogs_is_not_read_in_its_place()
    {
        using var database = Created<VerifiedModels.Plain>();
        CollectionAssert.AreEquivalent(PlainAsItIs, VerifiedOn<VerifiedModels.Plain>(database));

        // What the reader made of each, where it is not the four lines above: a finding that is not "present", or what it threw.
        string Misread(string table)
        {
            try
            {
                var lines = VerifiedOn<VerifiedModels.Plain>(database, TemporaryTableNamedLike(table));
                return string.Join("; ", lines.Where(line => !line.EndsWith(": present", StringComparison.Ordinal)).Select(line => line.Replace(" on role_grants of RoleGrant", "")));
            }
            catch (Exception thrown) when (thrown is not AssertFailedException)
            {
                return $"{thrown.GetType().Name}: {thrown.Message.Split('\n')[0]}";
            }
        }

        Assert.AreEqual("", string.Join("\n", CatalogTables.Select(table => (table, misread: Misread(table))).Where(read => read.misread.Length > 0).Select(read => $"with a temporary {read.table}: {read.misread}")));

        using var withText = Created<IndexModels.WithBoth>();
        var asItIs = VerifiedOn<IndexModels.WithBoth>(withText);
        Assert.IsTrue(asItIs.Count == 2 && asItIs.All(line => line.EndsWith(": present", StringComparison.Ordinal)), string.Join("\n", asItIs));
        CollectionAssert.AreEqual(asItIs, VerifiedOn<IndexModels.WithBoth>(withText, [.. CatalogTables.Select(TemporaryTableNamedLike)]));
    }

    /// <summary>
    /// A temporary table brings a type of its name, and a type is looked for in the temporary
    /// schema first as a relation is: with a table named <c>text</c> in the session, a cast to
    /// <c>text</c> was a cast to that table's row (#292). So the statements name their types'
    /// schema too.
    /// </summary>
    [TestMethod]
    public void A_temporary_table_named_like_a_type_of_the_catalogs_is_not_cast_to()
    {
        string[] types = ["text", "regtype", "regproc", "regclass", "regcollation", "oid", "int4", "bool", "name"];
        string[] named = [.. types.Select(type => $"CREATE TEMPORARY TABLE {type} (a pg_catalog.int4)")];

        using var database = Created<VerifiedModels.Plain>();
        CollectionAssert.AreEquivalent(PlainAsItIs, VerifiedOn<VerifiedModels.Plain>(database, named));

        using var withText = Created<IndexModels.WithBoth>();
        var read = VerifiedOn<IndexModels.WithBoth>(withText, named);
        Assert.IsTrue(read.Count == 2 && read.All(line => line.EndsWith(": present", StringComparison.Ordinal)), string.Join("\n", read));
    }

    /// <summary>
    /// A function is found by the search path, where a schema can stand ahead of
    /// <c>pg_catalog</c> (#292, read there and run here). With functions of the catalog's names
    /// in such a schema, the reader asked them: a table that is not visible is a missing
    /// object, and a condition that reads otherwise a different one. Operators are still the
    /// search path's: a session that has its own <c>=</c> ahead of the catalog's has it for
    /// every statement it sends.
    /// </summary>
    [TestMethod]
    public void A_function_ahead_of_the_catalogs_on_the_search_path_is_not_called_in_its_place()
    {
        string[] ahead =
        [
            """
            CREATE SCHEMA ahead;
            CREATE FUNCTION ahead.pg_table_is_visible(pg_catalog.oid) RETURNS pg_catalog.bool LANGUAGE sql AS 'SELECT false';
            CREATE FUNCTION ahead.pg_get_expr(pg_catalog.pg_node_tree, pg_catalog.oid) RETURNS pg_catalog.text LANGUAGE sql AS $$SELECT 'something else'::pg_catalog.text$$;
            CREATE FUNCTION ahead.pg_get_indexdef(pg_catalog.oid, pg_catalog.int4, pg_catalog.bool) RETURNS pg_catalog.text LANGUAGE sql AS $$SELECT 'something else'::pg_catalog.text$$;
            CREATE FUNCTION ahead.format_type(pg_catalog.oid, pg_catalog.int4) RETURNS pg_catalog.text LANGUAGE sql AS $$SELECT 'pg_catalog.bool'::pg_catalog.text$$;
            CREATE FUNCTION ahead.pg_my_temp_schema() RETURNS pg_catalog.oid LANGUAGE sql AS 'SELECT 0::pg_catalog.oid';
            CREATE FUNCTION ahead.generate_series(pg_catalog.int4, pg_catalog.int4) RETURNS SETOF pg_catalog.int4 LANGUAGE sql AS 'SELECT 1 WHERE false';
            CREATE FUNCTION ahead.generate_series(pg_catalog.int4, pg_catalog.int2) RETURNS SETOF pg_catalog.int4 LANGUAGE sql AS 'SELECT 1 WHERE false';
            CREATE FUNCTION ahead.current_setting(pg_catalog.text) RETURNS pg_catalog.text LANGUAGE sql AS $$SELECT 'on'::pg_catalog.text$$;
            """,
            "SET search_path = ahead, pg_catalog, public",
        ];

        using var database = Created<VerifiedModels.Plain>();
        Assert.AreEqual(string.Join("\n", PlainAsItIs.Order()), string.Join("\n", VerifiedOn<VerifiedModels.Plain>(database, ahead).Order()));

        using var withText = Created<IndexModels.WithBoth>();
        var read = VerifiedOn<IndexModels.WithBoth>(withText, ahead);
        Assert.IsTrue(read.Count == 2 && read.All(line => line.EndsWith(": present", StringComparison.Ordinal)), string.Join("\n", read));
    }

    // ── Where it looks ──

    [TestMethod]
    public void A_copy_in_each_table_of_a_TPC_hierarchy_is_a_row_of_its_own()
    {
        using var database = Created<Models.ReservationsInThreeTablesDeclaredOnTheRoot>();
        database.Execute("ALTER TABLE stays DROP CONSTRAINT ex_reservation_stays");

        var report = Verify<Models.ReservationsInThreeTablesDeclaredOnTheRoot>(database);

        CollectionAssert.AreEqual(
            new[]
            {
                "Pg.Exclusion 'ex_reservation' on reservations of Reservation: present",
                "Pg.Exclusion 'ex_reservation_holds' on holds of Reservation: present",
                "Pg.Exclusion 'ex_reservation_stays' on stays of Reservation: missing",
            },
            Lines(report));
    }

    /// <summary>An index is looked for in its table's schema: one of its name in another schema is another index.</summary>
    [TestMethod]
    public void An_index_is_looked_for_in_the_schema_of_its_table()
    {
        using var database = Created<VerifiedModels.InASchema>();
        Assert.AreEqual("Pg.Index 'grants.ux_verify' on grants.role_grants of RoleGrant: present", Verify<VerifiedModels.InASchema>(database).Objects.Single().ToString());

        database.Execute($"""DROP INDEX grants.ux_verify; CREATE TABLE public.role_grants ("GranteeId" integer, "RoleId" integer, "Note" text); CREATE UNIQUE INDEX ux_verify ON public.role_grants {UniqueKeys}""");

        Assert.IsInstanceOfType<CatalogFinding.Missing>(Verify<VerifiedModels.InASchema>(database).Objects.Single().Finding);
    }

    /// <summary>
    /// A table the model gives no schema is where the session's search path finds it, which is
    /// where the statements SchemaKit writes for it put it and look for it.
    /// </summary>
    [TestMethod]
    public void A_table_without_a_schema_is_the_one_the_session_finds()
    {
        using var database = new LiveDatabase();
        database.Execute("CREATE SCHEMA tenant");
        var elsewhere = new NpgsqlConnectionStringBuilder(database.ConnectionString) { SearchPath = "tenant" }.ToString();

        using (var context = Contexts.Of<VerifiedModels.Plain>(elsewhere))
        {
            context.Database.EnsureCreated();
            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
            Assert.IsTrue(report.IsClean, report.ToString());
        }

        using var connection = database.Open();
        CollectionAssert.AreEqual(new[] { "tenant" }, connection.Column("SELECT DISTINCT schemaname::text FROM pg_indexes WHERE indexname = 'ux_verify'"));
        Assert.IsTrue(Verify<VerifiedModels.Plain>(database).Objects.All(o => o.Finding is CatalogFinding.Missing), "On the default path nothing of it is found.");
    }

    /// <summary>A model's default schema is the table's schema like one stated for the table: the objects are looked for there.</summary>
    [TestMethod]
    public void A_models_default_schema_is_where_its_tables_are_looked_for()
    {
        using var database = Created<VerifiedModels.InADefaultSchema>();

        var report = Verify<VerifiedModels.InADefaultSchema>(database);

        Assert.IsTrue(report.IsClean, report.ToString());
        Assert.AreEqual("Pg.Index 'app.ux_verify' on app.role_grants of RoleGrant: present", Named(report, "app.ux_verify").ToString());

        database.Execute("ALTER TABLE app.role_grants SET SCHEMA public");
        Assert.IsTrue(Verify<VerifiedModels.InADefaultSchema>(database).Objects.All(o => o.Finding is CatalogFinding.Missing));
    }

    /// <summary>
    /// A constraint is its table's: one of the declared name on the table of that name in another
    /// schema, as a database with a schema for each tenant has it, is not the declared one.
    /// </summary>
    [TestMethod]
    public void A_constraint_of_the_name_on_another_schemas_table_is_not_the_declared_one()
    {
        using var database = Created<VerifiedModels.ForATenant>();
        Assert.IsTrue(Verify<VerifiedModels.ForATenant>(database).IsClean);

        database.Execute(
            """
            CREATE SCHEMA tenant_b;
            CREATE TABLE tenant_b.role_grants (LIKE tenant_a.role_grants);
            ALTER TABLE tenant_b.role_grants ADD CONSTRAINT ex_verify EXCLUDE USING gist ("GranteeId" WITH =, "Period" WITH &&) DEFERRABLE INITIALLY DEFERRED;
            ALTER TABLE tenant_a.role_grants DROP CONSTRAINT ex_verify;
            """);

        Assert.IsInstanceOfType<CatalogFinding.Missing>(Verify<VerifiedModels.ForATenant>(database).Objects.Single().Finding);
    }

    /// <summary>
    /// A partitioned table is a table, and the index on it an index: it is found and compared
    /// like any other. EF Core makes no partitioned table; a database is given one by hand.
    /// </summary>
    [TestMethod]
    public void An_index_on_a_partitioned_table_is_found()
    {
        using var database = Created<VerifiedModels.OnAVarchar>();
        database.Execute(
            """
            ALTER TABLE role_grants RENAME TO role_grants_before;
            CREATE TABLE role_grants (LIKE role_grants_before) PARTITION BY HASH ("Id");
            CREATE TABLE role_grants_0 PARTITION OF role_grants FOR VALUES WITH (MODULUS 1, REMAINDER 0);
            DROP TABLE role_grants_before;
            CREATE INDEX ix_verify_note ON role_grants ("Note");
            """);

        var report = Verify<VerifiedModels.OnAVarchar>(database);

        Assert.AreEqual("Pg.Index 'ix_verify_note' on role_grants of RoleGrant: present", report.Objects.Single().ToString());
    }

    // ── What a reading costs ──

    /// <summary>
    /// The planner prices the reader's query far above the cost from which PostgreSQL compiles
    /// a query, and the compilation takes two hundred times what the query does. So the reader
    /// turns it off for its own statement alone. Held on a session that would compile anything
    /// (<c>jit_above_cost = 0</c>): the statement by itself is compiled, which is the control,
    /// and wrapped as the reader wraps it, it is not. That the reader's two statements are
    /// wrapped is read from the session and not from a clock; and the session's setting is
    /// what it was, inside a transaction of the caller's too.
    /// </summary>
    [TestMethod]
    public void The_readers_statement_is_not_compiled_by_the_server()
    {
        using var database = Created<VerifiedModels.Plain>();
        using var connection = database.Open();
        connection.Execute("SET jit = on; SET jit_above_cost = 0");

        string Explained(string statement)
        {
            using var command = new NpgsqlCommand(statement, connection);
            command.Parameters.Add(new NpgsqlParameter<string?[]>("schemas", [null]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("tables", ["role_grants"]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("names", [VerifiedModels.Unique]));
            command.Parameters.Add(new NpgsqlParameter<bool>("constraints", false));

            List<string> lines = [];
            using var reader = command.ExecuteReader();
            do
            {
                while (reader.Read()) lines.Add(reader.GetValue(0)?.ToString() ?? "");
            }
            while (reader.NextResult());

            return string.Join("\n", lines);
        }

        var byItself = Explained("EXPLAIN (ANALYZE) " + PgCatalog.Query);
        if (!byItself.Contains("JIT:", StringComparison.Ordinal)) Assert.Inconclusive("This server compiles nothing: it was built without JIT.");

        var throughTheReader = Explained(PgCatalog.UnderItsOwnSettings("EXPLAIN (ANALYZE) " + PgCatalog.Query));
        StringAssert.Contains(throughTheReader, "Execution Time");
        Assert.IsFalse(throughTheReader.Contains("JIT:", StringComparison.Ordinal), throughTheReader);
        CollectionAssert.AreEqual(new[] { "on" }, connection.Column("SHOW jit"));

        // Both of the reader's statements go through it. Each puts the session's setting aside
        // under a name nothing else writes, and the name keeps its value to the end of the
        // transaction: that it is there says the statement was wrapped, on any machine and
        // under any load, where a stopwatch would say it of a quiet one alone.
        (string?, string, string)[] asked = [(null, "role_grants", VerifiedModels.Unique)];
        (string?, string)[] tables = [(null, "role_grants")];

        string PutAside(NpgsqlTransaction inside)
        {
            using var show = new NpgsqlCommand("SELECT coalesce(current_setting('schemakit.jit', true), '')", connection, inside);
            return (string)show.ExecuteScalar()!;
        }

        using (var transaction = connection.BeginTransaction())
        {
            Assert.AreEqual("", PutAside(transaction));
            PgCatalog.ReadAsync(connection, transaction, asked, constraints: false, CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual("on", PutAside(transaction));

            using var show = new NpgsqlCommand("SHOW jit", connection, transaction);
            Assert.AreEqual("on", show.ExecuteScalar());
        }

        using (var transaction = connection.BeginTransaction())
        {
            Assert.AreEqual("", PutAside(transaction));
            PgCatalog.ShadowTablesAsync(connection, transaction, tables, CancellationToken.None).GetAwaiter().GetResult();
            Assert.AreEqual("on", PutAside(transaction));

            using var show = new NpgsqlCommand("SHOW jit", connection, transaction);
            Assert.AreEqual("on", show.ExecuteScalar());
        }

        // And outside a transaction the session's setting is what it was.
        PgCatalog.ReadAsync(connection, null, asked, constraints: false, CancellationToken.None).GetAwaiter().GetResult();
        CollectionAssert.AreEqual(new[] { "on" }, connection.Column("SHOW jit"));
    }

    // ── A model no migration can be made of ──

    /// <summary>
    /// A declared index without a name and an index of EF Core's own on the same column take
    /// one name, <c>IX_role_grants_RoleId</c>: <c>SK1001</c> to the planner. In a database EF
    /// Core built alone that name is EF Core's index, on the same table and column, which the
    /// declared one would be found in. The verifier refuses the model, as a migration would.
    /// </summary>
    [TestMethod]
    public void A_declaration_under_the_name_of_an_index_of_EF_Cores_own_is_refused_and_not_found_in_it()
    {
        using var database = Created<VerifiedModels.ANativeIndex>();
        using var connection = database.Open();
        CollectionAssert.AreEqual(new[] { "IX_role_grants_RoleId" }, connection.Column("SELECT indexname::text FROM pg_indexes WHERE tablename = 'role_grants' AND indexname LIKE 'IX%'"));

        using var context = Contexts.Of<VerifiedModels.BesideANativeIndex>(database.ConnectionString);
        var error = Assert.ThrowsExactly<SchemaValidationException>(() => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());

        Assert.AreEqual("SK1001", error.Diagnostics.Single().Id);
        StringAssert.Contains(error.Message, "IX_role_grants_RoleId");
    }

    // ── A failure inside a transaction of the caller's ──

    /// <summary>
    /// Whatever fails the reading inside a transaction of the caller's is undone to a savepoint,
    /// and not the refusal of the catalog alone. Here the read waits behind a migration that
    /// holds the table and gives up (55P03); the caller catches that, and its transaction goes
    /// on: the row it wrote is there. Without the rollback every statement after it is 25P02.
    /// </summary>
    [TestMethod]
    public void A_read_that_fails_inside_a_transaction_leaves_the_callers_transaction_usable()
    {
        using var database = Created<IndexModels.WithActive>();
        database.Execute("CREATE TABLE callers_work (id integer)");
        using var context = Contexts.Of<IndexModels.WithActive>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();
        context.Database.ExecuteSqlRaw("INSERT INTO callers_work VALUES (7)");
        context.Database.ExecuteSqlRaw("SET LOCAL lock_timeout = 300");

        // The index's condition is read through its table, so a lock on the table is what the
        // reading waits for.
        using var migration = database.Open();
        using var held = migration.BeginTransaction();
        using (var take = new NpgsqlCommand("LOCK TABLE role_grants IN ACCESS EXCLUSIVE MODE", migration, held)) take.ExecuteNonQuery();

        var failure = Assert.ThrowsExactly<PostgresException>(() => context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult());
        held.Rollback();

        Assert.AreEqual("55P03", failure.SqlState);
        Assert.AreEqual(1, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM callers_work""").AsEnumerable().Single());

        // And no savepoint of the verifier's is left in the caller's transaction.
        var gone = Assert.ThrowsExactly<PostgresException>(() => context.Database.ExecuteSqlRaw("ROLLBACK TO SAVEPOINT schemakit_verify"));
        Assert.AreEqual("3B001", gone.SqlState);
    }

    /// <summary>
    /// When the way back to the savepoint fails too, what failed the reading is what the caller
    /// catches. Here the read waits behind a migration that holds the table, and its session is
    /// ended while it waits (57P01): the connection is gone, and the rollback to the savepoint
    /// fails on it. The caller hears the reason, and not what the rollback says of a connection
    /// that is closed. A command the caller cancelled and whose connection broke over it is the
    /// same case: the caller catches its cancellation.
    /// </summary>
    [TestMethod]
    public void When_the_way_back_fails_too_what_failed_the_reading_is_what_the_caller_catches()
    {
        using var database = Created<IndexModels.WithActive>();
        using var context = Contexts.Of<IndexModels.WithActive>(database.ConnectionString);
        using var transaction = context.Database.BeginTransaction();
        var session = context.Database.SqlQueryRaw<int>("""SELECT pg_backend_pid() AS "Value" """).AsEnumerable().Single();

        using var migration = database.Open();
        using var held = migration.BeginTransaction();
        using (var take = new NpgsqlCommand("LOCK TABLE role_grants IN ACCESS EXCLUSIVE MODE", migration, held)) take.ExecuteNonQuery();

        var reading = Task.Run(() => context.Database.VerifySchemaKitAsync());
        Backend.EndWhenItWaits(database, session);

        var failure = Assert.ThrowsExactly<PostgresException>(() => reading.GetAwaiter().GetResult());
        Assert.AreEqual("57P01", failure.SqlState);
    }

    // ── A role that may not read the catalog ──

    /// <summary>
    /// With the catalog's tables taken from the role, nothing is read, and nothing is reported as
    /// there. Inside a transaction of the caller's the refusal is undone to a savepoint: the
    /// caller's work goes on.
    /// </summary>
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void A_role_that_may_not_read_the_catalog_is_unverifiable_for_every_object(bool known)
    {
        using var database = Created<VerifiedModels.Plain>();
        var role = $"sk_verify_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}; GRANT ALL ON role_grants TO {role}; REVOKE SELECT ON pg_catalog.pg_index FROM PUBLIC");
        try
        {
            using var context = Contexts.Of<VerifiedModels.Plain>(database.ConnectionString);
            context.Database.OpenConnection();
            ((NpgsqlConnection)context.Database.GetDbConnection()).Execute($"SET ROLE {role}");

            // A transaction EF Core began, or one it holds no object for: the savepoint is taken in both.
            using var transaction = known ? context.Database.BeginTransaction() : null;
            if (!known) context.Database.ExecuteSqlRaw("BEGIN");
            context.Database.ExecuteSqlRaw("""INSERT INTO role_grants ("GranteeId", "RoleId", "Period") VALUES (7, 7, '[2026-01-01,2026-01-02)')""");

            var report = context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();

            Assert.AreEqual(4, report.Objects.Count);
            foreach (var verified in report.Objects)
            {
                var finding = Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(verified.Finding, verified.ToString());
                StringAssert.Contains(finding.Reason, "may not read the catalog");
                StringAssert.Contains(finding.Reason, "pg_index");
            }

            Assert.IsFalse(report.IsClean);
            Assert.AreEqual(1, context.Database.SqlQueryRaw<int>("""SELECT count(*)::int AS "Value" FROM role_grants WHERE "GranteeId" = 7""").AsEnumerable().Single());
            if (known) transaction!.Rollback();
            else context.Database.ExecuteSqlRaw("ROLLBACK");
        }
        finally
        {
            database.Execute($"GRANT SELECT ON pg_catalog.pg_index TO PUBLIC; DROP OWNED BY {role}; DROP ROLE {role}");
        }
    }

    /// <summary>The catalog is readable to a role with no right on the table: the application's role needs nothing more to verify.</summary>
    [TestMethod]
    public void A_role_with_no_right_on_the_table_reads_the_catalog()
    {
        using var database = Created<VerifiedModels.Plain>();
        var role = $"sk_verify_{Guid.NewGuid():N}";
        database.Execute($"CREATE ROLE {role}");
        try
        {
            using var context = Contexts.Of<VerifiedModels.Plain>(database.ConnectionString);
            context.Database.OpenConnection();
            ((NpgsqlConnection)context.Database.GetDbConnection()).Execute($"SET ROLE {role}");

            Assert.IsTrue(context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().IsClean);
        }
        finally
        {
            database.Execute($"DROP ROLE {role}");
        }
    }
}

/// <summary>Ends a session of the server's from outside, as an administrator or a failover does.</summary>
internal static class Backend
{
    /// <summary>
    /// Waits until the session waits for a lock, and ends it there: its statement fails with
    /// 57P01 and its connection is closed by the server.
    /// </summary>
    public static void EndWhenItWaits(LiveDatabase database, int session)
    {
        using var connection = database.Open();

        var until = DateTime.UtcNow.AddSeconds(30);
        while (connection.Column($"SELECT 'waits' FROM pg_stat_activity WHERE pid = {session} AND wait_event_type = 'Lock'").Count == 0)
        {
            if (DateTime.UtcNow > until) Assert.Fail("The session did not come to wait for the lock.");
            Thread.Sleep(20);
        }

        connection.Execute($"SELECT pg_terminate_backend({session})");
    }
}
