using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Integration;

/// <summary>
/// The server's word for each row of <c>HnswContributor.ImpactOf</c>: what PostgreSQL with
/// pgvector does to an hnsw index when the table under it changes, written as EF Core's
/// generator writes each change. A row of the contributor is added with its test here.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class HnswImpactLiveTests
{
    private static LiveDatabase Table()
    {
        var database = new LiveDatabase();
        database.Execute(
            """
            CREATE EXTENSION vector;
            CREATE TABLE documents ("Id" int PRIMARY KEY, "Embedding" vector(3), "Title" text);
            CREATE INDEX ix_key ON documents USING hnsw ("Embedding" vector_l2_ops);
            CREATE INDEX ix_where ON documents USING hnsw ("Embedding" vector_l2_ops) WHERE "Title" IS NOT NULL;
            """);
        return database;
    }

    private static List<string> Indexes(LiveDatabase database) => [.. database.Indexes().Select(index => index[(index.IndexOf("CREATE", StringComparison.Ordinal))..])];

    /// <summary>Follows: the index reads the column under its new name.</summary>
    [TestMethod]
    public void A_renamed_column_is_carried_into_the_index()
    {
        using var database = Table();
        database.Execute("""ALTER TABLE documents RENAME COLUMN "Embedding" TO "Vec"; ALTER TABLE documents RENAME COLUMN "Title" TO "Name";""");

        CollectionAssert.AreEqual(
            new[]
            {
                """CREATE INDEX ix_key ON public.documents USING hnsw ("Vec" vector_l2_ops)""",
                """CREATE INDEX ix_where ON public.documents USING hnsw ("Vec" vector_l2_ops) WHERE ("Name" IS NOT NULL)""",
            },
            Indexes(database));
    }

    /// <summary>Follows: a renamed table and one moved to another schema keep their indexes.</summary>
    [TestMethod]
    public void A_renamed_and_moved_table_keeps_its_indexes()
    {
        using var database = Table();
        database.Execute("""ALTER TABLE documents RENAME TO passages; CREATE SCHEMA library; ALTER TABLE passages SET SCHEMA library;""");

        CollectionAssert.AreEqual(
            new[]
            {
                """library.passages | CREATE INDEX ix_key ON library.passages USING hnsw ("Embedding" vector_l2_ops)""",
                """library.passages | CREATE INDEX ix_where ON library.passages USING hnsw ("Embedding" vector_l2_ops) WHERE ("Title" IS NOT NULL)""",
            },
            database.Indexes());
    }

    /// <summary>
    /// Unaffected: the server builds the index again under the altered column, by the definition
    /// it has, for a type the class takes and for whether the column takes a null. A condition
    /// that only asks for a null says nothing of its column's type.
    /// </summary>
    [TestMethod]
    public void An_altered_column_keeps_the_index()
    {
        using var database = Table();
        var before = Indexes(database);
        database.Execute(
            """
            ALTER TABLE documents ALTER COLUMN "Embedding" TYPE vector(4);
            ALTER TABLE documents ALTER COLUMN "Embedding" SET NOT NULL;
            ALTER TABLE documents ALTER COLUMN "Embedding" SET DEFAULT '[0,0,0,0]';
            ALTER TABLE documents ALTER COLUMN "Title" TYPE varchar(40);
            ALTER TABLE documents ALTER COLUMN "Title" SET NOT NULL;
            """);

        CollectionAssert.AreEqual(before, Indexes(database));
    }

    /// <summary>
    /// Rebuilt around: a condition that compares its column goes on comparing the old type. The
    /// column gets a cast to it, and an index made over the new type has none.
    /// </summary>
    [TestMethod]
    public void A_column_of_the_condition_whose_type_changes_leaves_a_condition_over_the_old_type()
    {
        using var database = Table();
        database.Execute(
            """
            CREATE EXTENSION citext;
            CREATE INDEX ix_open ON documents USING hnsw ("Embedding" vector_l2_ops) WHERE "Title" = 'open';
            ALTER TABLE documents ALTER COLUMN "Title" TYPE citext;
            CREATE INDEX ix_open_anew ON documents USING hnsw ("Embedding" vector_l2_ops) WHERE "Title" = 'open';
            """);

        var indexes = Indexes(database);
        CollectionAssert.Contains(indexes, """CREATE INDEX ix_open ON public.documents USING hnsw ("Embedding" vector_l2_ops) WHERE (("Title")::text = 'open'::text)""");
        CollectionAssert.Contains(indexes, """CREATE INDEX ix_open_anew ON public.documents USING hnsw ("Embedding" vector_l2_ops) WHERE ("Title" = 'open'::citext)""");
    }

    /// <summary>
    /// A type the class does not take is refused while the index is there, which is why the
    /// contributor refuses such a model where the migration is scaffolded.
    /// </summary>
    [TestMethod]
    public void A_type_the_class_does_not_take_is_refused_under_the_index()
    {
        using var database = Table();

        var refused = Assert.ThrowsExactly<PostgresException>(() => database.Execute("""ALTER TABLE documents ALTER COLUMN "Embedding" TYPE halfvec(3)"""));
        StringAssert.Contains(refused.MessageText, "does not accept data type halfvec");
    }

    /// <summary>Lost: the key column goes and takes both indexes with it, in silence.</summary>
    [TestMethod]
    public void A_dropped_key_column_takes_the_index()
    {
        using var database = Table();
        database.Execute("""ALTER TABLE documents DROP COLUMN "Embedding";""");

        Assert.IsEmpty(database.Indexes());
    }

    /// <summary>Lost: a column only the condition reads goes and takes that index with it, in silence.</summary>
    [TestMethod]
    public void A_dropped_column_of_the_condition_takes_the_index()
    {
        using var database = Table();
        database.Execute("""ALTER TABLE documents DROP COLUMN "Title";""");

        CollectionAssert.AreEqual(new[] { """CREATE INDEX ix_key ON public.documents USING hnsw ("Embedding" vector_l2_ops)""" }, Indexes(database));
    }
}
