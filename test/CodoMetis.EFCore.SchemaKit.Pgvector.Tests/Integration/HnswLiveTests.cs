using Microsoft.EntityFrameworkCore;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Integration;

/// <summary>
/// The satellite's index on PostgreSQL with pgvector, judged by the catalog: what a migration
/// leaves is what <c>EnsureCreated()</c> builds for the target model, and the verifier reports it
/// through the satellite's own probe.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class HnswLiveTests
{
    private static void Clean(SchemaVerificationReport report)
        => Assert.IsTrue(report.IsClean, "The verifier reports:\n" + report);

    private static void BuiltAlike<TModel>(LiveDatabase migrated) where TModel : ITestModel
    {
        using var created = new LiveDatabase();
        created.EnsureCreated<TModel>();
        CollectionAssert.AreEqual(created.Indexes(), migrated.Indexes(), "Migrated:\n" + string.Join("\n", migrated.Indexes()));
    }

    [TestMethod]
    public void The_first_migration_creates_the_index_EnsureCreated_creates_and_it_verifies_clean()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();

        CollectionAssert.AreEqual(
            new[] { """public.documents | CREATE INDEX "IX_documents_Embedding" ON public.documents USING hnsw ("Embedding" vector_cosine_ops) WITH (m='16', ef_construction='64')""" },
            database.Indexes());
        BuiltAlike<Indexed>(database);
        Clean(database.Verify<Indexed>());
    }

    /// <summary>
    /// A condition by hand that ends with a line comment, ahead of another statement, and one with
    /// a terminator at its end leave the indexes the same conditions said plainly leave (#546): by
    /// <c>EnsureCreated()</c>, by the create script and by the migration.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_that_ends_with_a_comment_or_a_terminator_leaves_its_index()
    {
        using var plainly = new LiveDatabase();
        plainly.EnsureCreated<ConditionedPlainly>();
        Assert.HasCount(2, plainly.Indexes());

        using var created = new LiveDatabase();
        created.EnsureCreated<ConditionedByHand>();
        CollectionAssert.AreEqual(plainly.Indexes(), created.Indexes(), "EnsureCreated()");

        using var scripted = new LiveDatabase();
        using (var context = Contexts.Of<ConditionedByHand>())
            scripted.Execute(context.Database.GenerateCreateScript());
        CollectionAssert.AreEqual(plainly.Indexes(), scripted.Indexes(), "The create script");

        using var migrated = new LiveDatabase();
        migrated.Create<ConditionedByHand>();
        CollectionAssert.AreEqual(plainly.Indexes(), migrated.Indexes(), "The migration");
    }

    [TestMethod]
    public void A_renamed_key_column_is_followed_the_index_is_not_built_again_and_it_verifies_clean()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();
        var before = database.Storage("IX_documents_Embedding");

        database.Migrate<Indexed, IndexedColumnRenamed>();

        BuiltAlike<IndexedColumnRenamed>(database);
        Assert.AreEqual(before, database.Storage("IX_documents_embedding_v2"), "The index was built again.");
        Clean(database.Verify<IndexedColumnRenamed>());
    }

    /// <summary>
    /// A column of the condition gets another type, alone and with another name in one migration,
    /// under a condition a lambda wrote and one written by hand: the index a new database has.
    /// </summary>
    [TestMethod]
    public void A_condition_over_a_column_of_another_type_is_the_one_a_new_database_has()
    {
        After<Titled, TitledInCitext>();
        After<Titled, TitledInCitextRenamed>();
        After<TitledByHand, TitledByHandInCitext>();

        static void After<TFrom, TTo>() where TFrom : ITestModel where TTo : ITestModel
        {
            using var database = new LiveDatabase();
            database.Create<TFrom>();
            database.Migrate<TFrom, TTo>();
            BuiltAlike<TTo>(database);
        }
    }

    [TestMethod]
    public void A_renamed_table_is_followed_and_it_verifies_clean()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();
        var before = database.Storage("IX_documents_Embedding");

        database.Migrate<Indexed, IndexedTableRenamed>();

        BuiltAlike<IndexedTableRenamed>(database);
        Assert.AreEqual(before, database.Storage("IX_passages_Embedding"), "The index was built again.");
        Clean(database.Verify<IndexedTableRenamed>());
    }

    [TestMethod]
    public void A_changed_build_parameter_builds_the_index_again()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();

        database.Migrate<Indexed, IndexedWiderGraph>();

        BuiltAlike<IndexedWiderGraph>(database);
        Clean(database.Verify<IndexedWiderGraph>());
    }

    [TestMethod]
    public void Back_to_the_table_without_the_index()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();

        database.Migrate<Indexed, Plain>();

        Assert.IsEmpty(database.Indexes());
    }

    // ── The probe ──

    [TestMethod]
    public void An_index_that_is_not_there_is_missing()
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();
        database.Execute("""DROP INDEX "IX_documents_Embedding" """);

        Assert.IsInstanceOfType<CatalogFinding.Missing>(database.Verify<Indexed>().Objects.Single().Finding);
    }

    /// <summary>Each facet the probe compares, altered by hand in turn, is a difference that names it.</summary>
    [TestMethod]
    [DataRow("""USING hnsw ("Embedding" vector_cosine_ops) WITH (m = 8, ef_construction = 64)""", "m")]
    [DataRow("""USING hnsw ("Embedding" vector_cosine_ops) WITH (m = 16)""", "ef_construction")]
    [DataRow("""USING hnsw ("Embedding" vector_l2_ops) WITH (m = 16, ef_construction = 64)""", "operator class")]
    [DataRow("""USING hnsw ("Half" halfvec_cosine_ops) WITH (m = 16, ef_construction = 64)""", "key")]
    [DataRow("""USING hnsw ((l2_normalize("Embedding")::vector(3)) vector_cosine_ops) WITH (m = 16, ef_construction = 64)""", "key")]
    [DataRow("""USING ivfflat ("Embedding" vector_cosine_ops)""", "access method")]
    [DataRow("""USING hnsw ("Embedding" vector_cosine_ops) WITH (m = 16, ef_construction = 64) WHERE "Title" IS NULL""", "condition")]
    public void An_index_altered_by_hand_is_different_in_what_was_altered(string definition, string facet)
    {
        using var database = new LiveDatabase();
        database.Create<Indexed>();
        database.Execute($"""DROP INDEX "IX_documents_Embedding"; CREATE INDEX "IX_documents_Embedding" ON documents {definition}""");

        var finding = database.Verify<Indexed>().Objects.Single().Finding;

        Assert.IsInstanceOfType<CatalogFinding.Different>(finding, finding.ToString());
        CollectionAssert.Contains(((CatalogFinding.Different)finding).Facets.Select(f => f.Facet).ToList(), facet, finding.ToString());
    }

    [TestMethod]
    public void An_index_with_a_condition_is_unverifiable_and_never_present()
    {
        using var database = new LiveDatabase();
        database.Create<HalfAndConditioned>();
        BuiltAlike<HalfAndConditioned>(database);

        var findings = database.Verify<HalfAndConditioned>().Objects.ToDictionary(o => o.Name, o => o.Finding);

        Assert.IsInstanceOfType<CatalogFinding.Present>(findings["IX_documents_Half"]);
        Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(findings["IX_documents_live"]);
        StringAssert.Contains(((CatalogFinding.Unverifiable)findings["IX_documents_live"]).Reason, "condition");
    }

    /// <summary>
    /// A record of the probe's reading of a storage parameter, which is a decimal number. The
    /// server reads <c>m=010</c> as octal, 8, and keeps the text as it was written: the index
    /// built with it is declared with m 10 and called present. The PostgreSQL package's own reader
    /// has the server's rules (<c>PgStorageParameters</c>, #295), and they are internal. When
    /// this fails, the probe reads the parameter as the server does.
    /// </summary>
    [TestMethod]
    public void A_parameter_written_with_a_zero_in_front_is_read_as_a_decimal_number()
    {
        using var database = new LiveDatabase();
        database.Create<Plain>();
        database.Execute("""CREATE INDEX "IX_documents_Embedding" ON documents USING hnsw ("Embedding" vector_cosine_ops) WITH (m = '010')""");

        Assert.IsInstanceOfType<CatalogFinding.Present>(database.Verify<IndexedTenLinks>().Objects.Single().Finding);
    }

    /// <summary>The premise of the refusal of a class for another type: the server refuses it when the migration is applied.</summary>
    [TestMethod]
    public void The_server_refuses_a_class_for_another_type()
    {
        using var database = new LiveDatabase();
        database.Create<Plain>();

        var refused = Assert.ThrowsExactly<PostgresException>(() => database.Execute("""CREATE INDEX ix ON documents USING hnsw ("Half" vector_l2_ops)"""));
        StringAssert.Contains(refused.MessageText, "does not accept data type halfvec");
    }
}

/// <summary>The index with m 10 and nothing else stated.</summary>
public sealed class IndexedTenLinks : ITestModel
{
    public static void Build(Microsoft.EntityFrameworkCore.ModelBuilder modelBuilder)
        => Documents.Table(modelBuilder).DeclarePostgres(pg => [pg.Hnsw(x => x.Embedding, HnswOps.VectorCosine, m: 10)]);
}
