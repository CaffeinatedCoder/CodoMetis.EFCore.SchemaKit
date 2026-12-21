using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// An operator class and a collation named with their schema, on a live server (#212):
/// <c>pg_trgm</c> created in <c>extensions</c>, a schema that is not on the search path, and a
/// collation created beside it. A migration creates each index, the catalog holds what
/// <c>EnsureCreated()</c> builds, and the verifier calls both databases clean. The same
/// declarations without the schema are the control: the server finds no such class or
/// collation (42704), which is what every declaration of such a class came to before.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PgQualifiedNameLiveTests
{
    private static SchemaVerificationReport Verify<TModel>(LiveDatabase database) where TModel : ITestModel
    {
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        return context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult();
    }

    private static LiveDatabase Created<TModel>() where TModel : ITestModel
    {
        var database = new LiveDatabase();
        using var context = Contexts.Of<TModel>(database.ConnectionString);
        context.Database.EnsureCreated();
        return database;
    }

    /// <summary>
    /// The first migration of the model, and a migration from the model without the index, each
    /// leave the index <c>EnsureCreated()</c> builds, named in the catalog with the schema the
    /// search path does not find. <c>LiveDatabase</c> asks the verifier after each migration.
    /// </summary>
    private static void Built<TModel>(string schemaQualified) where TModel : ITestModel
    {
        using var created = Created<TModel>();
        var expected = created.Indexes();
        Assert.AreEqual(1, expected.Count, string.Join("\n", expected));
        StringAssert.Contains(expected[0], schemaQualified);

        var report = Verify<TModel>(created);
        Assert.IsTrue(report.IsClean, $"{typeof(TModel).Name} built by EnsureCreated():\n{string.Join("\n", report.NotPresent)}");

        using (var first = new LiveDatabase())
        {
            first.Create<TModel>();
            CollectionAssert.AreEqual(expected, first.Indexes(), "The first migration.");
        }

        using (var later = new LiveDatabase())
        {
            later.Create<QualifiedModels.InTheirSchema>();
            later.Migrate<QualifiedModels.InTheirSchema, TModel>();
            CollectionAssert.AreEqual(expected, later.Indexes(), "A later migration.");
        }
    }

    [TestMethod]
    public void A_class_of_an_extension_in_its_own_schema_is_created_by_a_migration()
        => Built<QualifiedModels.TrigramInItsSchema>("extensions.gin_trgm_ops");

    [TestMethod]
    public void A_collation_in_a_schema_off_the_search_path_is_created_by_a_migration()
        => Built<QualifiedModels.CollatedInItsSchema>("COLLATE extensions.note_c");

    [TestMethod]
    public void A_key_with_both_in_their_schema_is_created_by_a_migration()
        => Built<QualifiedModels.BothInTheirSchema>("COLLATE extensions.note_c extensions.gin_trgm_ops");

    /// <summary>The control: named without its schema, the class and the collation are nothing the server finds, and nothing is created.</summary>
    [TestMethod]
    public void Without_the_schema_the_server_finds_no_such_class_or_collation()
    {
        Refused(new LiveDatabase(), static database => database.Migrate<QualifiedModels.InTheirSchema, QualifiedModels.TrigramWithoutItsSchema>());
        Refused(new LiveDatabase(), static database => database.Migrate<QualifiedModels.InTheirSchema, QualifiedModels.CollatedWithoutItsSchema>());

        // And the name with a dot in it, which is one name, as it was before.
        Refused(new LiveDatabase(), static database => database.Migrate<QualifiedModels.InTheirSchema, QualifiedModels.TrigramNamedWithADot>());

        static void Refused(LiveDatabase database, Action<LiveDatabase> migrate)
        {
            using (database)
            {
                database.Create<QualifiedModels.InTheirSchema>();
                var refusal = Assert.ThrowsExactly<PostgresException>(() => migrate(database));
                Assert.AreEqual(PostgresErrorCodes.UndefinedObject, refusal.SqlState, refusal.Message);
                Assert.AreEqual(0, database.Indexes().Count, string.Join("\n", database.Indexes()));
            }
        }
    }

    /// <summary>
    /// Asked against a database that holds the index in the schema, the model that names the
    /// class or the collation without it names another object, which the search path does not
    /// find: the verifier says the key differs.
    /// </summary>
    [TestMethod]
    public void The_same_name_without_its_schema_is_different_to_the_verifier()
    {
        using (var database = Created<QualifiedModels.TrigramInItsSchema>())
        {
            var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<QualifiedModels.TrigramWithoutItsSchema>(database).Objects.Single().Finding);
            Assert.AreEqual("keys: Note gin_trgm_ops / Note extensions.gin_trgm_ops", string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
        }

        using (var database = Created<QualifiedModels.CollatedInItsSchema>())
        {
            var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Verify<QualifiedModels.CollatedWithoutItsSchema>(database).Objects.Single().Finding);
            Assert.AreEqual("keys: Note COLLATE note_c / Note COLLATE extensions.note_c", string.Join(" | ", different.Facets.Select(f => $"{f.Facet}: {f.Declared} / {f.Found}")));
        }
    }

    /// <summary>
    /// The two forms of a name, bare and delimited, where a class and a collation stand: a
    /// schema that is a word PostgreSQL reserves, and a schema and a collation that are not
    /// lower case. The server takes both, and the verifier finds each in its schema.
    /// </summary>
    [TestMethod]
    public void A_schema_written_delimited_is_taken_where_a_class_and_a_collation_stand()
    {
        using var database = new LiveDatabase();
        database.Create<Models.Bare>();
        database.Execute(
            """
            CREATE SCHEMA "user";
            CREATE EXTENSION pg_trgm WITH SCHEMA "user";
            CREATE SCHEMA "Collations";
            CREATE COLLATION "Collations"."Note C" (provider = libc, locale = 'C');
            """);

        database.Migrate<Models.Bare, QualifiedModels.InSchemasThatAreDelimited>();

        var indexes = database.Indexes();
        Assert.AreEqual(2, indexes.Count, string.Join("\n", indexes));
        StringAssert.Contains(indexes.Single(i => i.Contains("ix_reserved", StringComparison.Ordinal)), "\"user\".gin_trgm_ops");
        StringAssert.Contains(indexes.Single(i => i.Contains("ix_upper", StringComparison.Ordinal)), "COLLATE \"Collations\".\"Note C\"");
    }

    /// <summary>
    /// PostgreSQL's own class and collation named with <c>pg_catalog</c> are the ones the search
    /// path finds without it: one index to the server, which the verifier calls present against
    /// either model. The planner keeps the two apart (<see cref="PgQualifiedNameTests" />).
    /// </summary>
    [TestMethod]
    public void The_catalogs_own_named_with_its_schema_is_the_index_named_without_it()
    {
        using (var database = Created<QualifiedModels.PatternOpsInTheCatalog>())
        {
            Assert.IsTrue(Verify<QualifiedModels.PatternOps>(database).IsClean);
            Assert.IsTrue(Verify<QualifiedModels.PatternOpsInTheCatalog>(database).IsClean);
        }

        using (var database = Created<QualifiedModels.CollatedC>())
        {
            Assert.IsTrue(Verify<QualifiedModels.CollatedC>(database).IsClean);
            Assert.IsTrue(Verify<QualifiedModels.CollatedCInTheCatalog>(database).IsClean);
        }
    }
}
