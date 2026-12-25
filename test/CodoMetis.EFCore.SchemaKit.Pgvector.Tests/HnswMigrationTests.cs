using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>What <c>migrations add</c> writes for an hnsw index, without a server.</summary>
[TestClass]
public sealed class HnswMigrationTests
{
    private const string Create =
        "CREATE INDEX \"IX_documents_Embedding\" ON documents USING hnsw (\"Embedding\" vector_cosine_ops) WITH (m = 16, ef_construction = 64);";

    [TestMethod]
    public void The_first_migration_creates_the_index_after_the_table()
    {
        var operations = Contexts.Initial<Indexed>();

        // The extension is the model's (HasPostgresExtension): Npgsql writes it, and the
        // dialect writes no CREATE EXTENSION of its own for the index's dependency on it.
        CollectionAssert.AreEqual(
            new[] { nameof(AlterDatabaseOperation), nameof(CreateTableOperation), Create },
            operations.Shape());
    }

    /// <summary>
    /// The end of SQL written by hand is the kernel's to write behind, for a contributor of
    /// another package too (#546): the terminator is in no comment, and there is one of it.
    /// </summary>
    [TestMethod]
    public void A_condition_by_hand_ends_before_the_statements_terminator()
        => CollectionAssert.AreEqual(
            new[]
            {
                "CREATE INDEX \"IX_a\" ON documents USING hnsw (\"Embedding\" vector_l2_ops) WHERE \"Title\" > 'a' -- don't count drafts \n;",
                "CREATE INDEX \"IX_b\" ON documents USING hnsw (\"Embedding\" vector_l2_ops) WHERE \"Title\" > 'b';",
            },
            Contexts.Initial<ConditionedByHand>().Shape().Skip(2).ToArray());

    [TestMethod]
    public void A_model_against_its_own_snapshot_is_no_migration_either_way()
    {
        using var context = Contexts.Of<Indexed>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var (model, snapshot) = (context.Relational(), context.Snapshot());

        Assert.IsEmpty(differ.GetDifferences(snapshot, model), "From the snapshot to the model");
        Assert.IsEmpty(differ.GetDifferences(model, snapshot), "From the model to the snapshot");
        Assert.IsFalse(differ.HasDifferences(snapshot, model));
    }

    [TestMethod]
    public void A_model_with_a_condition_and_a_halfvec_against_its_own_snapshot_is_no_migration_either_way()
    {
        using var context = Contexts.Of<HalfAndConditioned>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var (model, snapshot) = (context.Relational(), context.Snapshot());

        Assert.IsEmpty(differ.GetDifferences(snapshot, model));
        Assert.IsEmpty(differ.GetDifferences(model, snapshot));
    }

    /// <summary>
    /// PostgreSQL carries the rename into the index (<c>HnswImpactLiveTests</c>), so the index
    /// stays. Its default name was built from the old column's, which makes the migration rename
    /// it, as the PostgreSQL package does for its own.
    /// </summary>
    [TestMethod]
    public void A_renamed_key_column_is_followed_and_the_default_name_follows_in_place()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                nameof(RenameColumnOperation),
                "ALTER INDEX \"IX_documents_Embedding\" RENAME TO \"IX_documents_embedding_v2\";",
            },
            Contexts.Diff<Indexed, IndexedColumnRenamed>().Shape());
    }

    [TestMethod]
    public void A_renamed_table_is_followed()
    {
        CollectionAssert.AreEqual(
            new[]
            {
                nameof(DropPrimaryKeyOperation),
                nameof(RenameTableOperation),
                nameof(AddPrimaryKeyOperation),
                "ALTER INDEX \"IX_documents_Embedding\" RENAME TO \"IX_passages_Embedding\";",
            },
            Contexts.Diff<Indexed, IndexedTableRenamed>().Shape());
    }

    [TestMethod]
    public void A_new_name_is_a_rename_in_place()
        => CollectionAssert.AreEqual(
            new[] { "ALTER INDEX \"IX_documents_Embedding\" RENAME TO \"IX_documents_nearest\";" },
            Contexts.Diff<Indexed, IndexedNamed>().Shape());

    [TestMethod]
    public void A_changed_build_parameter_is_a_drop_and_a_create()
        => CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX \"IX_documents_Embedding\";",
                "CREATE INDEX \"IX_documents_Embedding\" ON documents USING hnsw (\"Embedding\" vector_cosine_ops) WITH (m = 24, ef_construction = 64);",
            },
            Contexts.Diff<Indexed, IndexedWiderGraph>().Shape());

    /// <summary>
    /// The type of a column the condition reads: the index is built again around it, also where
    /// the column gets another name in the same migration and where the condition is by hand
    /// (#552). Answered as a key is, the index went on comparing text, in silence. And the
    /// server's word is <c>HnswImpactLiveTests</c>'.
    /// </summary>
    [TestMethod]
    public void A_column_of_the_condition_whose_type_changes_has_the_index_built_again()
    {
        const string drop = "DROP INDEX \"IX_documents_open\";";
        static string Create(string condition) => $"CREATE INDEX \"IX_documents_open\" ON documents USING hnsw (\"Embedding\" vector_l2_ops) WHERE {condition};";

        CollectionAssert.AreEqual(new[] { drop, nameof(AlterColumnOperation), Create("\"Title\" = 'open'") }, Contexts.Diff<Titled, TitledInCitext>().Shape());
        CollectionAssert.AreEqual(
            new[] { drop, nameof(RenameColumnOperation), nameof(AlterColumnOperation), Create("\"Heading\" = 'open'") },
            Contexts.Diff<Titled, TitledInCitextRenamed>().Shape());
        CollectionAssert.AreEqual(new[] { drop, nameof(AlterColumnOperation), Create("\"Title\" = 'open'") }, Contexts.Diff<TitledByHand, TitledByHandInCitext>().Shape());
    }

    /// <summary>
    /// A declaration taken out with the column its condition reads is dropped ahead of EF Core's
    /// operations, as any declaration that goes is. The server would take the index with the
    /// column anyway (<c>HnswImpactLiveTests</c>); the drop first is what makes the migration the
    /// same whichever of the two the server does.
    /// </summary>
    [TestMethod]
    public void A_declaration_taken_out_with_its_conditions_column_is_dropped_first()
        => CollectionAssert.AreEqual(
            new[] { "DROP INDEX \"IX_documents_Embedding\";", nameof(DropColumnOperation) },
            Contexts.Diff<IndexedWhereTitled, IndexedWhereTitledLost>().Shape());

    [TestMethod]
    public void Without_the_index_it_is_dropped_by_its_name()
        => CollectionAssert.AreEqual(new[] { "DROP INDEX \"IX_documents_Embedding\";" }, Contexts.Diff<Indexed, Plain>().Shape());

    [TestMethod]
    public void Each_kind_of_key_and_a_condition_are_written_as_the_server_takes_them()
        => CollectionAssert.AreEqual(
            new[]
            {
                "CREATE INDEX \"IX_documents_live\" ON documents USING hnsw (\"Embedding\" vector_l2_ops) WHERE NOT (\"Archived\");",
                "CREATE INDEX \"IX_documents_Half\" ON documents USING hnsw (\"Half\" halfvec_l2_ops);",
            },
            Contexts.Diff<Plain, HalfAndConditioned>().Sql());

    /// <summary>
    /// What the server would refuse is a finding of the satellite's own, reported of the context's own
    /// model. A snapshot that holds the same index is read (#545, #646): EF Core scaffolds the
    /// migration that takes the index out, whose way back creates it, and <c>migrations remove</c>
    /// finds nothing changed. Thrown in <c>Resolve</c>, as it was, the refusal met the snapshot too, and
    /// none of the three could be asked.
    /// </summary>
    [TestMethod]
    [DataRow(nameof(ClassForAnotherType), "its class vector_l2_ops takes a vector, and 'Half' is a halfvec(3)", """DROP INDEX "IX_documents_Half";""", """CREATE INDEX "IX_documents_Half" ON documents USING hnsw ("Half" vector_l2_ops);""")]
    [DataRow(nameof(EfConstructionBelowTwiceM), "ef_construction (64) must be at least twice m (40), as the server takes it", """DROP INDEX "IX_documents_Embedding";""", """CREATE INDEX "IX_documents_Embedding" ON documents USING hnsw ("Embedding" vector_l2_ops) WITH (m = 40);""")]
    [DataRow(nameof(KeyInADocument), "its key 'Notes.Text' is no column of its own", """DROP INDEX ix_notes;""", """CREATE INDEX ix_notes ON noted USING hnsw (("Notes" ->> 'Text') vector_l2_ops);""")]
    public void What_the_server_would_refuse_is_a_finding_and_a_snapshot_with_it_is_left(string model, string reason, string drop, string create)
    {
        Action<ModelBuilder> refused = model switch
        {
            nameof(ClassForAnotherType)       => ClassForAnotherType.Build,
            nameof(EfConstructionBelowTwiceM) => EfConstructionBelowTwiceM.Build,
            _                                 => KeyInADocument.Build,
        };
        Action<ModelBuilder> without = model == nameof(KeyInADocument) ? KeyInADocument.WithoutTheIndex : Plain.Build;

        using (var own = Leaving.Context(Provider, refused))
        {
            var differ = own.GetService<IMigrationsModelDiffer>();
            foreach (var diff in new Func<object>[] { () => differ.GetDifferences(null, Leaving.Own(own)), () => differ.GetDifferences(Leaving.Own(own), null) })
            {
                var findings = Assert.ThrowsExactly<SchemaValidationException>(diff).Diagnostics;
                CollectionAssert.Contains(findings.Select(finding => finding.Message).ToList(), $"HNSW1001: PostgreSQL would refuse the hnsw index '{Named(drop)}': {reason}.");
            }
        }

        using var now = Leaving.Context(Provider, without);
        var answers = Leaving.Ask(now, Leaving.Written(Provider, refused));
        Assert.IsTrue(answers.All(answer => answer.Refusal is null), string.Join("\n", answers.Select(answer => $"{answer.Way}: {answer.Refusal?.Message}")));
        CollectionAssert.AreEqual(new[] { drop }, answers[0].Shape.ToArray());
        CollectionAssert.AreEqual(new[] { create }, answers[1].Shape.ToArray());

        // And through EF Core's own scaffolder, as dotnet ef migrations add asks.
        var migration = Leaving.MigrationsAdd(Provider, Leaving.Written(Provider, refused), without);
        StringAssert.Contains(migration, "DROP INDEX");
        StringAssert.Contains(migration, "USING hnsw");

        static void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseVector().UseSchemaKitHnsw());
        static string Named(string drop) => drop["DROP INDEX ".Length..^1].Trim('"');
    }

    /// <summary>
    /// The satellite's finding takes no object and no table, so SchemaKit reports it as it was made,
    /// once for each index (issue 652): two of one name in two schemas are two findings that say the same.
    /// </summary>
    [TestMethod]
    public void A_finding_that_takes_no_object_is_reported_once_for_each_index()
    {
        using var context = Leaving.Context(
            options => options.UseNpgsql(Contexts.Offline, o => o.UseVector().UseSchemaKitHnsw()),
            modelBuilder =>
            {
                Documents.Table(modelBuilder).ToTable("documents", "s").DeclarePostgresUnchecked([new HnswIndex("Embedding", HnswOps.VectorL2) { Name = "ix", M = 40 }]);
                modelBuilder.Entity<Noted>().ToTable("noted", "t").Ignore(x => x.Notes).Property<global::Pgvector.Vector>("Embedding").HasColumnType("vector(3)");
                modelBuilder.Entity<Noted>().DeclarePostgresUnchecked([new HnswIndex("Embedding", HnswOps.VectorL2) { Name = "ix", M = 40 }]);
            });

        var findings = Assert.ThrowsExactly<SchemaValidationException>(() => context.GetService<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context))).Diagnostics;
        CollectionAssert.AreEqual(
            Enumerable.Repeat(new HnswNotTaken("ix", "ef_construction (64) must be at least twice m (40), as the server takes it"), 2).ToList(),
            findings.ToList());
    }

    /// <summary>
    /// The claim is the PostgreSQL package's own kind, public for a satellite (#200): an index of
    /// EF Core's own under the same name in the same schema is a collision.
    /// </summary>
    [TestMethod]
    public void A_name_EF_Core_takes_for_its_own_index_is_a_collision()
    {
        var refused = Assert.ThrowsExactly<SchemaValidationException>(() => Contexts.Initial<CollidingWithANativeIndex>());
        Assert.AreEqual("SK1001", refused.Diagnostics.Single().Id, refused.Message);
    }

    /// <summary>
    /// A satellite's declaration made over an interface is refused by <c>DeclarePostgres</c>
    /// (#424): the PostgreSQL package knows which members its own declarations read
    /// (<c>InterfaceMembers</c>) and not which this one does. The key was made over
    /// <see cref="IEmbedded" />, whose member <see cref="Passage" /> implements as <c>Body</c>.
    /// Passed through, it was resolved by the member's name to the column <c>Embedding</c>,
    /// another one, and the migration was scaffolded:
    /// <c>CREATE INDEX "IX_passages_body" ON passages USING hnsw ("Embedding" vector_l2_ops)</c>.
    /// </summary>
    [TestMethod]
    public void A_key_made_over_an_interface_is_refused_by_DeclarePostgres()
    {
        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => Contexts.Initial<ThroughAnInterface>());

        StringAssert.Contains(refused.Message, "HnswIndex was made over the interface IEmbedded, and it is a declaration of another package");
        StringAssert.Contains(refused.Message, "Make it for Passage itself");
    }
}

/// <summary><see cref="IndexedWhereTitled" /> without the column its condition reads, and without the declaration.</summary>
public sealed class IndexedWhereTitledLost : ITestModel
{
    public static void Build(ModelBuilder modelBuilder) => Documents.Table(modelBuilder).Ignore(x => x.Title);
}
