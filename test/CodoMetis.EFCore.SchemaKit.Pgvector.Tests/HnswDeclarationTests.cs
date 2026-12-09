using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>What the factory makes, what is refused where it is written, and the stored form.</summary>
[TestClass]
public sealed class HnswDeclarationTests
{
    private static IEntityType Entity<TModel>() where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>();
        return context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Document))!;
    }

    private static List<IAnnotation> Stored(IEntityType entity)
        => [.. entity.GetAnnotations().Where(a => a.Name.StartsWith("CodoMetis:Pgvector.Hnsw:", StringComparison.Ordinal)).OrderBy(a => a.Name, StringComparer.Ordinal)];

    /// <summary>
    /// The key and the value as they are written into a snapshot: a file format of the
    /// satellite's own, in the kernel's envelope.
    /// </summary>
    [TestMethod]
    public void An_index_is_stored_as_this()
    {
        var annotation = Stored(Entity<Indexed>()).Single();

        Assert.AreEqual("CodoMetis:Pgvector.Hnsw:680b3f791e1ca960", annotation.Name);
        Assert.AreEqual(
            """{"$kind":"hnsw","v":3,"r":1,"key":"Embedding","ops":"vector_cosine_ops","m":16,"efConstruction":64}""",
            annotation.Value);
    }

    [TestMethod]
    public void An_index_with_a_condition_and_one_with_nothing_stated_are_stored_as_this()
    {
        var stored = Stored(Entity<HalfAndConditioned>());

        CollectionAssert.AreEqual(
            new[]
            {
                """CodoMetis:Pgvector.Hnsw:7fe9e1f946f28377 {"$kind":"hnsw","v":3,"r":1,"name":"IX_documents_live","key":"Embedding","ops":"vector_l2_ops","where":["NOT (",{"col":"Archived"},")"]}""",
                """CodoMetis:Pgvector.Hnsw:a7586343252a0430 {"$kind":"hnsw","v":3,"r":1,"key":"Half","ops":"halfvec_l2_ops"}""",
            },
            stored.Select(a => $"{a.Name} {a.Value}").ToArray());
    }

    [TestMethod]
    public void What_is_stored_is_read_back_as_the_declaration()
    {
        var declared = Entity<HalfAndConditioned>().GetDeclarations<HnswIndex>().ToList();

        Assert.HasCount(2, declared);
        Assert.AreEqual(new HnswIndex("Half", HnswOps.HalfvecL2), declared.Single(index => index.Key == "Half"));
        Assert.AreEqual("NOT ({Archived})", declared.Single(index => index.Key == "Embedding").Where!.Template.ToString());
    }

    [TestMethod]
    [DataRow(1, null)]
    [DataRow(101, null)]
    [DataRow(null, 3)]
    [DataRow(null, 1001)]
    public void A_build_parameter_outside_the_servers_bounds_is_refused_where_it_is_written(int? m, int? efConstruction)
        => Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => PgSchema.For<Document>().Hnsw(x => x.Embedding, HnswOps.VectorL2, m: m, efConstruction: efConstruction));

    /// <summary>The server's rule between the two, with its defaults for the one that is not stated.</summary>
    [TestMethod]
    [DataRow(16, 31)]
    [DataRow(40, null)]
    [DataRow(null, 31)]
    public void An_ef_construction_below_twice_m_is_refused_where_it_is_written(int? m, int? efConstruction)
        => Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => PgSchema.For<Document>().Hnsw(x => x.Embedding, HnswOps.VectorL2, m: m, efConstruction: efConstruction));

    [TestMethod]
    public void At_the_servers_bounds_the_parameters_are_taken()
    {
        _ = PgSchema.For<Document>().Hnsw(x => x.Embedding, HnswOps.VectorL2, m: 2, efConstruction: 4);
        _ = PgSchema.For<Document>().Hnsw(x => x.Embedding, HnswOps.VectorL2, m: 100, efConstruction: 1000);
        _ = PgSchema.For<Document>().Hnsw(x => x.Embedding, HnswOps.VectorL2, m: 32, efConstruction: 64);
    }

    [TestMethod]
    public void A_key_that_is_more_than_a_property_is_refused_where_it_is_written()
        => Assert.ThrowsExactly<ArgumentException>(() => PgSchema.For<Document>().Hnsw(x => x.Title + "x", HnswOps.VectorL2));

    [TestMethod]
    public void Every_class_has_the_name_the_server_lists()
        => CollectionAssert.AreEquivalent(
            new[]
            {
                "bit_hamming_ops", "bit_jaccard_ops", "halfvec_cosine_ops", "halfvec_ip_ops", "halfvec_l1_ops", "halfvec_l2_ops",
                "sparsevec_cosine_ops", "sparsevec_ip_ops", "sparsevec_l1_ops", "sparsevec_l2_ops",
                "vector_cosine_ops", "vector_ip_ops", "vector_l1_ops", "vector_l2_ops",
            },
            HnswOperatorClasses.All.Select(HnswOperatorClasses.Name).ToArray());

    /// <summary>What a newer version wrote, or a stored form that lost a property, is refused, never read as something else.</summary>
    [TestMethod]
    [DataRow("""{"$kind":"ivfflat","v":3,"r":1,"key":"Embedding","ops":"vector_l2_ops"}""", "ivfflat")]
    [DataRow("""{"$kind":"hnsw","v":3,"r":1,"ops":"vector_l2_ops"}""", "key")]
    [DataRow("""{"$kind":"hnsw","v":3,"r":1,"key":"Embedding","ops":"vector_l3_ops"}""", "vector_l3_ops")]
    [DataRow("""{"$kind":"hnsw","v":3,"r":1,"key":"Embedding","ops":"vector_l2_ops","lists":4}""", "lists")]
    public void A_stored_form_this_version_does_not_know_is_refused(string value, string named)
    {
        var entity = (IMutableEntityType)new ModelBuilder().Entity<Document>().Metadata;
        entity.SetAnnotation("CodoMetis:Pgvector.Hnsw:0000000000000000", value);

        var refused = Assert.Throws<Exception>(() => entity.GetDeclarations<HnswIndex>().ToList());
        StringAssert.Contains(refused.Message, named);
    }
}
