using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// An operator class and a collation named with their schema (#212). The schema is a name of its
/// own beside the class's or the collation's, written before it with a dot, each as the dialect
/// writes a name the database defines. Without it, a class of an extension created in a schema
/// the search path does not find could not be named: <c>extensions.gin_trgm_ops</c> was one
/// delimited name, and the migration failed when it was applied (42704). What the server says of
/// each statement is <see cref="Integration.PgQualifiedNameLiveTests" />'s.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgQualifiedNameTests
{
    private static IRelationalModel Snapshot(DbContext context)
    {
        var (snapshot, _) = Snapshots.Of(context);
        return context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();
    }

    /// <summary>Every diff between the two, from each model and from each snapshot, both ways.</summary>
    private static IEnumerable<(string Diff, IReadOnlyList<MigrationOperation> Operations)> Diffs<TOne, TOther>()
        where TOne : ITestModel
        where TOther : ITestModel
    {
        using var one = Contexts.Of<TOne>();
        using var other = Contexts.Of<TOther>();
        var differ = other.GetService<IMigrationsModelDiffer>();

        var sides = new (string Name, IRelationalModel Model, DbContext Context)[]
        {
            ($"{typeof(TOne).Name}", one.Relational(), one),
            ($"the snapshot of {typeof(TOne).Name}", Snapshot(one), one),
            ($"{typeof(TOther).Name}", other.Relational(), other),
            ($"the snapshot of {typeof(TOther).Name}", Snapshot(other), other),
        };

        foreach (var from in sides)
        foreach (var to in sides)
        {
            if (from.Context == to.Context) continue;
            yield return ($"{from.Name} to {to.Name}", differ.GetDifferences(from.Model, to.Model));
        }
    }

    private static void None<TOne, TOther>()
        where TOne : ITestModel
        where TOther : ITestModel
    {
        foreach (var (diff, operations) in Diffs<TOne, TOther>())
            Assert.AreEqual(0, operations.Count, $"{diff}: {string.Join(" | ", operations.Shape())}");
    }

    private static void Rebuilt<TOne, TOther>(string index)
        where TOne : ITestModel
        where TOther : ITestModel
    {
        foreach (var (diff, operations) in Diffs<TOne, TOther>())
        {
            var shape = operations.Shape();
            Assert.AreEqual(2, shape.Count, $"{diff}: {string.Join(" | ", shape)}");
            Assert.AreEqual($"DROP INDEX {index};", shape[0], diff);
            StringAssert.StartsWith(shape[1], $"CREATE INDEX {index} ON role_grants ", diff);
        }
    }

    // ── What is written ──

    /// <summary>The class and the collation each after its schema, both written bare where they are lower-case words.</summary>
    [TestMethod]
    public void A_class_and_a_collation_are_written_after_their_schema()
    {
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_note_trgm ON role_grants USING gin ("Note" extensions.gin_trgm_ops);""" },
            Contexts.Diff<QualifiedModels.InTheirSchema, QualifiedModels.TrigramInItsSchema>().Sql());
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_note_coll ON role_grants ("Note" COLLATE extensions.note_c);""" },
            Contexts.Diff<QualifiedModels.InTheirSchema, QualifiedModels.CollatedInItsSchema>().Sql());
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_note_trgm ON role_grants USING gin ("Note" COLLATE extensions.note_c extensions.gin_trgm_ops);""" },
            Contexts.Diff<QualifiedModels.InTheirSchema, QualifiedModels.BothInTheirSchema>().Sql());
    }

    /// <summary>
    /// The control the issue began with, as it stays: a name with a dot in it is one name, and
    /// nothing splits it. The server finds no class of that name (42704).
    /// </summary>
    [TestMethod]
    public void A_name_with_a_dot_in_it_is_one_name()
        => CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_note_trgm ON role_grants USING gin ("Note" "extensions.gin_trgm_ops");""" },
            Contexts.Diff<QualifiedModels.InTheirSchema, QualifiedModels.TrigramNamedWithADot>().Sql());

    /// <summary>
    /// The schema is a name the database defines, written by the dialect's rule (#284, #397): a
    /// word PostgreSQL reserves in quotes, a name that is not lower case through Npgsql's helper.
    /// </summary>
    [TestMethod]
    public void A_schema_is_written_as_the_dialect_writes_a_name()
        => CollectionAssert.AreEqual(
            new[]
            {
                """CREATE INDEX ix_reserved ON role_grants USING gin ("Note" "user".gin_trgm_ops);""",
                """CREATE INDEX ix_upper ON role_grants ("Note" COLLATE "Collations"."Note C");""",
            },
            Contexts.Diff<Models.Bare, QualifiedModels.InSchemasThatAreDelimited>().Sql().Order(StringComparer.Ordinal).ToList());

    /// <summary>A schema the server would cut to 63 bytes is refused where the migration is scaffolded, beside a class and beside a collation.</summary>
    [TestMethod]
    public void A_schema_the_server_would_shorten_is_refused()
    {
        StringAssert.Contains(
            Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, QualifiedModels.InASchemaTooLong>()).Message,
            "is 64 bytes long and PostgreSQL keeps 63");
        StringAssert.Contains(
            Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Diff<Models.Bare, QualifiedModels.CollatedInASchemaTooLong>()).Message,
            "is 64 bytes long and PostgreSQL keeps 63");
    }

    // ── What is one object, and what is another ──

    /// <summary>A model against its own snapshot is no migration, both ways.</summary>
    [TestMethod]
    public void A_model_against_its_own_snapshot_is_no_migration()
    {
        None<QualifiedModels.TrigramInItsSchema, QualifiedModels.TrigramInItsSchema>();
        None<QualifiedModels.CollatedInItsSchema, QualifiedModels.CollatedInItsSchema>();
        None<QualifiedModels.BothInTheirSchema, QualifiedModels.BothInTheirSchema>();
        None<QualifiedModels.UnnamedTrigramInItsSchema, QualifiedModels.UnnamedTrigramInItsSchema>();
    }

    /// <summary>A class or a collation named with a schema and one named without are two indexes: the one without is the one the search path finds.</summary>
    [TestMethod]
    public void A_name_with_its_schema_and_without_are_two_indexes()
    {
        Rebuilt<QualifiedModels.TrigramWithoutItsSchema, QualifiedModels.TrigramInItsSchema>(QualifiedModels.Trigram);
        Rebuilt<QualifiedModels.CollatedWithoutItsSchema, QualifiedModels.CollatedInItsSchema>(QualifiedModels.Collated);
    }

    /// <summary>
    /// A record, decided with #212: a class or a collation of PostgreSQL's own named with
    /// <c>pg_catalog</c> and named without are one index to the server, which finds the catalog's
    /// first unless the search path names it after another schema. Which schema the search path
    /// finds a name in, only a connection says, and the descriptor is made without one. So the two
    /// are two descriptors and the diff between them is a rebuild that was not needed, as for an
    /// operator class that is the default of the key's type. It fails when the two become one.
    /// </summary>
    [TestMethod]
    public void The_catalogs_own_named_with_its_schema_and_without_are_still_rebuilt()
    {
        Rebuilt<QualifiedModels.PatternOps, QualifiedModels.PatternOpsInTheCatalog>("ix_n");
        Rebuilt<QualifiedModels.CollatedC, QualifiedModels.CollatedCInTheCatalog>("ix_n");
    }

    /// <summary>
    /// A record beside #285's fold: a key that names its column's collation with a schema is not
    /// folded into the column's own, which the model names without one. The statement says the
    /// collation, and the diff against the key that states none is a rebuild that was not needed.
    /// </summary>
    [TestMethod]
    public void A_collation_named_with_a_schema_is_not_the_columns_own()
    {
        Rebuilt<QualifiedModels.CollatedColumn, QualifiedModels.CollatedColumnInTheCatalogsC>("ix_n");
        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_n ON role_grants ("Note" COLLATE pg_catalog."C");""" },
            Contexts.Diff<IndexModels.CollatedNote, QualifiedModels.CollatedColumnInTheCatalogsC>().Sql());
    }

    // ── PostgreSQL's own classes ──

    /// <summary>
    /// The table of PostgreSQL's own classes answers for a class named in <c>pg_catalog</c> as for
    /// one named without a schema, and for no class in another schema, whatever its name: that is
    /// an extension's, or one made by hand, and the server's to judge.
    /// </summary>
    [TestMethod]
    public void Only_a_class_in_the_catalogs_schema_is_judged_as_PostgreSQLs_own()
    {
        var refusal = Assert.ThrowsExactly<InvalidOperationException>(() => Contexts.Diff<Models.Bare, QualifiedModels.GranteeUnderTheCatalogsPatternOps>());
        StringAssert.Contains(refusal.Message, "the operator class 'pg_catalog.text_pattern_ops' of btree");

        CollectionAssert.AreEqual(
            new[] { """CREATE INDEX ix_n ON role_grants ("GranteeId" extensions.text_pattern_ops);""" },
            Contexts.Diff<Models.Bare, QualifiedModels.GranteeUnderAnotherPatternOps>().Sql());
    }

    [TestMethod]
    [DataRow(null, true)]
    [DataRow("pg_catalog", true)]
    [DataRow("extensions", false)]
    [DataRow("PG_CATALOG", false)]
    public void The_table_of_operator_classes_answers_for_the_catalogs_schema_alone(string? schema, bool refused)
        => Assert.AreEqual(refused, Internal.PgOperatorClasses.Refuses("btree", "text_pattern_ops", schema, "integer"));

    // ── What the verifier takes for the declared class and collation ──

    private static Internal.PgCatalogKey Held(string opClass, string opClassSchema, bool opClassIsVisible, string collation, string collationSchema, bool collationIsVisible)
        => new("Note", "\"Note\"", false, false, opClass, false, collation, false, null, null, opClassSchema, opClassIsVisible, collationSchema, collationIsVisible);

    /// <summary>
    /// A name declared with a schema is the object in that schema, whether the search path finds
    /// it or not; a name declared without one is the object the search path finds under it. The
    /// catalog's side of each is read on the server in <see cref="Integration.PgCatalogProbeLiveTests" />.
    /// </summary>
    [TestMethod]
    [DataRow("gin_trgm_ops", null, "gin_trgm_ops", "extensions", false, false)]
    [DataRow("gin_trgm_ops", null, "gin_trgm_ops", "public", true, true)]
    [DataRow("gin_trgm_ops", "extensions", "gin_trgm_ops", "extensions", false, true)]
    [DataRow("gin_trgm_ops", "extensions", "gin_trgm_ops", "extensions", true, true)]
    [DataRow("gin_trgm_ops", "public", "gin_trgm_ops", "extensions", false, false)]
    [DataRow("gin_trgm_ops", "public", "gin_trgm_ops", "extensions", true, false)]
    [DataRow("gin_trgm_ops", "Extensions", "gin_trgm_ops", "extensions", false, false)]
    [DataRow("extensions.gin_trgm_ops", null, "gin_trgm_ops", "extensions", false, false)]
    [DataRow("gin_trgm_ops", "extensions", "gin_bigm_ops", "extensions", false, false)]
    public void A_name_declared_with_a_schema_is_the_object_in_that_schema(string name, string? schema, string heldName, string heldSchema, bool visible, bool same)
    {
        Assert.AreEqual(same, Held(heldName, heldSchema, visible, "C", "pg_catalog", true).IsOpClass(name, schema), "the class");
        Assert.AreEqual(same, Held("text_ops", "pg_catalog", true, heldName, heldSchema, visible).IsCollation(name, schema), "the collation");
    }

    /// <summary>The catalog's side is written as a person reads it: with its schema where the search path does not find it under its name alone.</summary>
    [TestMethod]
    public void What_the_catalog_holds_is_written_with_its_schema_where_the_search_path_does_not_find_it()
    {
        Assert.AreEqual("extensions.gin_trgm_ops", Held("gin_trgm_ops", "extensions", false, "C", "pg_catalog", true).OpClassText);
        Assert.AreEqual("gin_trgm_ops", Held("gin_trgm_ops", "extensions", true, "C", "pg_catalog", true).OpClassText);
        Assert.AreEqual("other.C", Held("text_ops", "pg_catalog", true, "C", "other", false).CollationText);
        Assert.AreEqual("C", Held("text_ops", "pg_catalog", true, "C", "pg_catalog", true).CollationText);
    }

    /// <summary>
    /// The class of a column key is written where it is not the one PostgreSQL takes unasked, also
    /// where the column's type has no default class of the method, as text under GIN: the reader
    /// says null for that, and the facet read <c>Note</c> for an index under
    /// <c>extensions.gin_trgm_ops</c>, which hid what the index holds. An expression's class is
    /// not written: its type is not read.
    /// </summary>
    [TestMethod]
    [DataRow("Note", false, "extensions.gin_trgm_ops")]
    [DataRow("Note", null, "extensions.gin_trgm_ops")]
    [DataRow("Note", true, null)]
    [DataRow(null, null, null)]
    public void A_column_keys_class_is_written_unless_it_is_the_default(string? column, bool? isDefault, string? written)
        => Assert.AreEqual(
            written,
            new Internal.PgCatalogKey(column, "\"Note\"", false, false, "gin_trgm_ops", isDefault, null, null, null, null, "extensions", false).OpClassWritten);

    // ── The values ──

    /// <summary>A schema is a name: not blank, and never a part of the class's or the collation's name.</summary>
    [TestMethod]
    public void A_schema_needs_a_name()
    {
        var note = new KeyTarget.Column("Note");

        Assert.ThrowsExactly<ArgumentException>(() => new GinOpClass("gin_trgm_ops") { Schema = " " });
        Assert.ThrowsExactly<ArgumentException>(() => new BTreeOpClass("text_pattern_ops") { Schema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => new HashOpClass("x") { Schema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => new GistOpClass("x") { Schema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => new SpGistOpClass("x") { Schema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => new BrinOpClass("x") { Schema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => new BTreeKey(note) { CollationSchema = " " });
        Assert.ThrowsExactly<ArgumentException>(() => new GinKey(note) { CollationSchema = "" });
        Assert.ThrowsExactly<ArgumentException>(() => PgSchema.For<RoleGrant>().Key(x => x.Note!).Collate("C", schema: " "));
        Assert.ThrowsExactly<ArgumentException>(() => PgSchema.For<RoleGrant>().Key(x => x.Note!).Collate(" ", schema: "extensions"));

        Assert.AreEqual("extensions.gin_trgm_ops", new GinOpClass("extensions.gin_trgm_ops").Name);
        Assert.IsNull(new GinOpClass("extensions.gin_trgm_ops").Schema);
    }

    /// <summary>A class with a schema is another value than the same class without one.</summary>
    [TestMethod]
    public void A_class_compares_by_its_schema_too()
    {
        Assert.AreNotEqual(GinOpClass.JsonbPathOps, GinOpClass.JsonbPathOps with { Schema = "pg_catalog" });
        Assert.AreEqual(new GinOpClass("gin_trgm_ops") { Schema = "extensions" }, new GinOpClass("gin_trgm_ops") { Schema = "extensions" });
    }

    private sealed class SchemaWithoutACollation : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants")
                .DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Note")) { CollationSchema = "extensions" }]) { Name = "ix_n" }]);
    }

    private sealed class SchemaLeftBehindByAWith : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<RoleGrant>().ToTable("role_grants").DeclarePostgres(pg =>
                [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: "pg_catalog")], name: "ix_n").Map(d => d with { Keys = [d.Keys[0] with { Collation = null }] })]);
    }

    /// <summary>
    /// A record's collation and its schema are set one by one, so a schema without a collation
    /// can be written, by an initializer or by a <c>with</c> that takes the collation away. It is
    /// refused where it is declared, before anything is stored.
    /// </summary>
    [TestMethod]
    public void A_collations_schema_without_the_collation_is_refused_where_it_is_declared()
    {
        foreach (var refusal in new[]
                 {
                     Assert.Throws<Exception>(() => Contexts.Of<SchemaWithoutACollation>().Relational()),
                     Assert.Throws<Exception>(() => Contexts.Of<SchemaLeftBehindByAWith>().Relational()),
                 })
        {
            var message = refusal.ToString();
            StringAssert.Contains(message, "states the schema of a collation and no collation");
        }
    }
}
