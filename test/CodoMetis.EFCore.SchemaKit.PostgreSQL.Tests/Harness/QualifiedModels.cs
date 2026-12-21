using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// An operator class and a collation named with their schema (#212): <c>pg_trgm</c> created in a
/// schema of its own, <c>extensions</c>, which is not on the search path, and a collation created
/// there beside it. Each index has a twin that names the same class or collation without its
/// schema, which no database has under that name alone.
/// </summary>
public static class QualifiedModels
{
    public const string Extensions = "extensions";

    public const string NoteCollation = "note_c";

    public const string Trigram = "ix_note_trgm";

    public const string Collated = "ix_note_coll";

    private static EntityTypeBuilder<RoleGrant> Grants(ModelBuilder modelBuilder)
        => modelBuilder.Entity<RoleGrant>().ToTable("role_grants");

    // The extension and the collation are the model's, in the schema the model names, so that
    // EnsureCreated() and a first migration build them as they build the table.
    private static EntityTypeBuilder<RoleGrant> Prepared(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension(Extensions, "pg_trgm");
        modelBuilder.HasCollation(Extensions, NoteCollation, locale: "C", provider: "libc");
        return Grants(modelBuilder);
    }

    /// <summary>The extension in its schema and the collation beside it, and no index.</summary>
    public sealed class InTheirSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Prepared(modelBuilder);
    }

    /// <summary>A GIN index on the note under <c>pg_trgm</c>'s class, named with the schema the extension is in.</summary>
    public sealed class TrigramInItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops") { Schema = Extensions })], name: Trigram)]);
    }

    /// <summary>A GIN index on the note in lower case under <c>pg_trgm</c>'s class, named with its schema: an index 5.x's own generator wrote (#471).</summary>
    public sealed class LowerTrigramInItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg =>
                [pg.Gin([pg.Key(x => Sql.Raw<string>("lower(\"Note\")")).Ops(new GinOpClass("gin_trgm_ops") { Schema = Extensions })], name: Trigram)]);
    }

    /// <summary>The same class named without its schema, which the search path does not find.</summary>
    public sealed class TrigramWithoutItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops"))], name: Trigram)]);
    }

    /// <summary>The same index without a name: its key is over what the index is, the class's schema included.</summary>
    public sealed class UnnamedTrigramInItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops") { Schema = Extensions })])]);
    }

    /// <summary>The class's schema and name as one name with a dot in it: one name, which no schema has.</summary>
    public sealed class TrigramNamedWithADot : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("extensions.gin_trgm_ops"))], name: Trigram)]);
    }

    /// <summary>A B-tree index on the note under the collation of <see cref="Extensions" />, named with its schema.</summary>
    public sealed class CollatedInItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate(NoteCollation, schema: Extensions)], name: Collated)]);
    }

    /// <summary>The same collation named without its schema, which the search path does not find.</summary>
    public sealed class CollatedWithoutItsSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate(NoteCollation)], name: Collated)]);
    }

    /// <summary>Both, in one index: the collation and the class each with its schema.</summary>
    public sealed class BothInTheirSchema : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Prepared(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Collate(NoteCollation, schema: Extensions).Ops(new GinOpClass("gin_trgm_ops") { Schema = Extensions })], name: Trigram)]);
    }

    // ── PostgreSQL's own, named with the catalog's schema and without ──

    /// <summary>The note under <c>text_pattern_ops</c>, named as the search path finds it.</summary>
    public sealed class PatternOps : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Ops(BTreeOpClass.TextPatternOps)], name: "ix_n")]);
    }

    /// <summary>The same class named with <c>pg_catalog</c>, the schema it is in.</summary>
    public sealed class PatternOpsInTheCatalog : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Ops(BTreeOpClass.TextPatternOps with { Schema = "pg_catalog" })], name: "ix_n")]);
    }

    /// <summary>The note under <c>C</c>, named as the search path finds it.</summary>
    public sealed class CollatedC : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate("C")], name: "ix_n")]);
    }

    /// <summary>The same collation named with <c>pg_catalog</c>, the schema it is in.</summary>
    public sealed class CollatedCInTheCatalog : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: "pg_catalog")], name: "ix_n")]);
    }

    private static EntityTypeBuilder<RoleGrant> CollatedGrants(ModelBuilder modelBuilder)
    {
        var grants = Grants(modelBuilder);
        grants.Property(x => x.Note).UseCollation("C");
        return grants;
    }

    /// <summary>The note's column states <c>C</c>, and the key states <c>C</c> in <c>pg_catalog</c>: not folded into the column's own (#285).</summary>
    public sealed class CollatedColumnInTheCatalogsC : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => CollatedGrants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: "pg_catalog")], name: "ix_n")]);
    }

    /// <summary>The note's column states <c>C</c>, and the key none.</summary>
    public sealed class CollatedColumn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => CollatedGrants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!)], name: "ix_n")]);
    }

    /// <summary>The grantee, an integer, under a class of PostgreSQL's own for text, in the catalog's schema: refused.</summary>
    public sealed class GranteeUnderTheCatalogsPatternOps : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.GranteeId).Ops(new BTreeOpClass("text_pattern_ops") { Schema = "pg_catalog" })], name: "ix_n")]);
    }

    /// <summary>The same name in another schema: not PostgreSQL's own, and the server's to judge.</summary>
    public sealed class GranteeUnderAnotherPatternOps : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.GranteeId).Ops(new BTreeOpClass("text_pattern_ops") { Schema = Extensions })], name: "ix_n")]);
    }

    // ── How the names are written ──

    /// <summary>A schema that is a word PostgreSQL reserves, and one that is not lower case.</summary>
    public sealed class InSchemasThatAreDelimited : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg =>
            [
                pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops") { Schema = "user" })], name: "ix_reserved"),
                pg.BTree([pg.Key(x => x.Note!).Collate("Note C", schema: "Collations")], name: "ix_upper"),
            ]);
    }

    /// <summary>A schema of 64 bytes, which PostgreSQL would cut to 63.</summary>
    public sealed class InASchemaTooLong : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.Gin([pg.Key(x => x.Note!).Ops(new GinOpClass("gin_trgm_ops") { Schema = new string('s', 64) })], name: "ix_n")]);
    }

    /// <summary>A collation in a schema of 64 bytes.</summary>
    public sealed class CollatedInASchemaTooLong : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Note!).Collate("C", schema: new string('s', 64))], name: "ix_n")]);
    }
}
