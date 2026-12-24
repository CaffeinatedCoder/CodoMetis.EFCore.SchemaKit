using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;

public sealed class Document
{
    public int Id { get; set; }

    public Vector? Embedding { get; set; }

    public HalfVector? Half { get; set; }

    public string? Title { get; set; }

    public bool Archived { get; set; }
}

/// <summary>A key read through an interface the entity type implements explicitly.</summary>
public interface IEmbedded
{
    Vector? Embedding { get; }
}

public sealed class Passage : IEmbedded
{
    public int Id { get; set; }

    // The interface's member is this one, under another name.
    Vector? IEmbedded.Embedding => Body;

    public Vector? Body { get; set; }

    // A property of the interface member's name that is not the interface's member.
    public Vector? Embedding { get; set; }
}

/// <summary>The table, the extension and the columns every model of these tests has.</summary>
internal static class Documents
{
    public static EntityTypeBuilder<Document> Table(ModelBuilder modelBuilder, string embedding = "Embedding")
    {
        modelBuilder.HasPostgresExtension(HnswContributor.VectorExtension);
        var document = modelBuilder.Entity<Document>();
        document.ToTable("documents");
        document.Property(x => x.Embedding).HasColumnType("vector(3)").HasColumnName(embedding);
        document.Property(x => x.Half).HasColumnType("halfvec(3)");
        return document;
    }
}

/// <summary>The table without an index.</summary>
public sealed class Plain : ITestModel
{
    public static void Build(ModelBuilder modelBuilder) => Documents.Table(modelBuilder);
}

/// <summary>An hnsw index by cosine distance, with both build parameters.</summary>
public sealed class Indexed : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 16, efConstruction: 64)]);
}

/// <summary><see cref="Indexed" /> with the key column renamed.</summary>
public sealed class IndexedColumnRenamed : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder, embedding: "embedding_v2").DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 16, efConstruction: 64)]);
}

/// <summary><see cref="Indexed" /> with the table renamed.</summary>
public sealed class IndexedTableRenamed : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        var document = Documents.Table(modelBuilder);
        document.ToTable("passages");
        document.DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 16, efConstruction: 64)]);
    }
}

/// <summary><see cref="Indexed" /> under a stated name.</summary>
public sealed class IndexedNamed : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 16, efConstruction: 64, name: "IX_documents_nearest")]);
}

/// <summary><see cref="Indexed" /> with another m.</summary>
public sealed class IndexedWiderGraph : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 24, efConstruction: 64)]);
}

/// <summary>An hnsw index over a halfvec, with nothing stated, and one with a condition.</summary>
public sealed class HalfAndConditioned : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg =>
        [
            pg.Hnsw(x => x.Half, HnswOps.HalfvecL2),
            pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => !x.Archived, name: "IX_documents_live"),
        ]);
}

/// <summary>Two indexes whose conditions are SQL written by hand, the first with a line comment at its end, the second with a terminator.</summary>
public sealed class ConditionedByHand : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg =>
        [
            pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => Sql.Raw<bool>("{Title} > 'a' -- don't count drafts"), name: "IX_a"),
            pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => Sql.Raw<bool>("{Title} > 'b';"), name: "IX_b"),
        ]);
}

/// <summary>The indexes of <see cref="ConditionedByHand" />, their conditions said plainly.</summary>
public sealed class ConditionedPlainly : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg =>
        [
            pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => Sql.Raw<bool>("{Title} > 'a'"), name: "IX_a"),
            pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => Sql.Raw<bool>("{Title} > 'b'"), name: "IX_b"),
        ]);
}

/// <summary>The class of a vector on a halfvec column.</summary>
public sealed class ClassForAnotherType : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Half, HnswOps.VectorL2)]);
}

/// <summary>An m whose double is above the server's default for ef_construction, in a record that went around the factory.</summary>
public sealed class EfConstructionBelowTwiceM : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgresUnchecked([new HnswIndex("Embedding", HnswOps.VectorL2) { M = 40 }]);
}

public sealed class Noted
{
    public int Id { get; set; }

    public Notes Notes { get; set; } = new();
}

public sealed class Notes
{
    public string Text { get; set; } = "";
}

/// <summary>A key that is a member of a JSON document.</summary>
public sealed class KeyInADocument : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        WithoutTheIndex(modelBuilder);
        modelBuilder.Entity<Noted>().DeclarePostgresUnchecked([new HnswIndex("Notes.Text", HnswOps.VectorL2) { Name = "ix_notes" }]);
    }

    public static void WithoutTheIndex(ModelBuilder modelBuilder)
        => modelBuilder.HasPostgresExtension(HnswContributor.VectorExtension).Entity<Noted>().ToTable("noted").ComplexProperty(x => x.Notes, notes => notes.ToJson("Notes"));
}

/// <summary><see cref="Indexed" /> with a condition, and with the condition's column dropped.</summary>
public sealed class IndexedWhereTitled : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => x.Title != null)]);
}

/// <summary>An index whose condition compares the title with a value, over a title of a type and under a name.</summary>
public abstract class Titled : ITestModel
{
    protected static void Build(ModelBuilder modelBuilder, string type, string column = "Title", bool byHand = false)
    {
        modelBuilder.HasPostgresExtension("citext");
        var document = Documents.Table(modelBuilder);
        document.Property(x => x.Title).HasColumnType(type).HasColumnName(column);
        document.DeclarePostgres(pg => [byHand
            ? pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => Sql.Raw<bool>("{Title} = 'open'"), name: "IX_documents_open")
            : pg.Hnsw(x => x.Embedding, HnswOps.VectorL2, where: x => x.Title == "open", name: "IX_documents_open")]);
    }

    public static void Build(ModelBuilder modelBuilder) => Build(modelBuilder, "text");
}

/// <summary><see cref="Titled" />, and the title compares without regard to case.</summary>
public sealed class TitledInCitext : Titled, ITestModel
{
    public static new void Build(ModelBuilder modelBuilder) => Build(modelBuilder, "citext");
}

/// <summary><see cref="TitledInCitext" />, and EF Core renames the column in the same migration.</summary>
public sealed class TitledInCitextRenamed : Titled, ITestModel
{
    public static new void Build(ModelBuilder modelBuilder) => Build(modelBuilder, "citext", "Heading");
}

/// <summary><see cref="Titled" /> with the condition written by hand.</summary>
public sealed class TitledByHand : Titled, ITestModel
{
    public static new void Build(ModelBuilder modelBuilder) => Build(modelBuilder, "text", byHand: true);
}

/// <summary><see cref="TitledInCitext" /> with the condition written by hand.</summary>
public sealed class TitledByHandInCitext : Titled, ITestModel
{
    public static new void Build(ModelBuilder modelBuilder) => Build(modelBuilder, "citext", byHand: true);
}

/// <summary>An index named like the one <see cref="Indexed" /> declares, made by EF Core.</summary>
public sealed class CollidingWithANativeIndex : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        var document = Documents.Table(modelBuilder);
        document.HasIndex(x => x.Title).HasDatabaseName("IX_documents_Embedding");
        document.DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine)]);
    }
}

/// <summary>A key made over an interface the entity type implements explicitly.</summary>
public sealed class ThroughAnInterface : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension(HnswContributor.VectorExtension);
        var passage = modelBuilder.Entity<Passage>();
        passage.ToTable("passages");
        passage.Property(x => x.Body).HasColumnType("vector(3)");
        passage.Property(x => x.Embedding).HasColumnType("vector(3)");
        passage.DeclarePostgres(pg => [Over<Passage, IEmbedded>()]);
    }

    // What a helper over the interface writes: the factory of the interface's type.
    private static IPgDeclaration<TEntity> Over<TEntity, TInterface>()
        where TEntity : class, TInterface
        where TInterface : class, IEmbedded
        => (IPgDeclaration<TEntity>)PgSchema.For<TInterface>().Hnsw(x => x.Embedding, HnswOps.VectorL2, name: "IX_passages_body");
}
