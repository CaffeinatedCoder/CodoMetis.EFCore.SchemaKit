using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Documentation;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The contributor of <c>docs/write-your-own-package.md</c> (#628) on PostgreSQL. A reader copies
/// the page's <c>ImpactOf</c>, so each of its answers is asked of the server here, for a
/// <c>bloom</c> index and not taken over from the package's own, and so is what the page takes for
/// a column and for a length.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class PackageOfThePageLiveTests
{
    private const string Index =
        """public.products | CREATE INDEX "IX_products_Brand_Color_Size" ON public.products USING bloom ("Brand", "Color", "Size") WITH (length='96') WHERE ("RetiredOn" IS NULL)""";

    [TestMethod]
    public void The_first_migration_and_EnsureCreated_leave_the_index_the_page_declares()
    {
        using var migrated = new LiveDatabase();
        Migrate(migrated, from: null, to: "Page");

        CollectionAssert.AreEqual(new[] { Index }, migrated.Indexes());
        CollectionAssert.AreEqual(new[] { Index }, Created("Page"));
    }

    /// <summary>Whatever changes, the index is the one a new database has: the page's answers of <c>Plan</c> and <c>ImpactOf</c>, there and back.</summary>
    [TestMethod]
    [DataRow("WithoutTheIndex")]
    [DataRow("AnotherName")]
    [DataRow("AnotherLength")]
    [DataRow("BuiltConcurrently")]
    [DataRow("RenamedColumns")]
    [DataRow("RenamedTable")]
    [DataRow("MovedTable")]
    [DataRow("AnotherTypeOfAKey")]
    [DataRow("AnotherDefaultOfAKey")]
    [DataRow("AnotherTypeInTheCondition")]
    [DataRow("WithoutAKeysColumn")]
    public void After_each_change_the_index_is_the_one_a_new_database_has(string variant)
    {
        using var database = new LiveDatabase();
        Migrate(database, from: null, to: "Page");

        Migrate(database, from: "Page", to: variant);
        CollectionAssert.AreEqual(Created(variant), database.Indexes(), $"Page to {variant}:\n{string.Join("\n", database.Indexes())}");

        // Back: an integer cannot be made of a text without being told how, which is EF Core's statement and the server's to refuse.
        if (variant == "AnotherTypeOfAKey") return;

        Migrate(database, from: variant, to: "Page");
        CollectionAssert.AreEqual(new[] { Index }, database.Indexes(), $"{variant} to Page:\n{string.Join("\n", database.Indexes())}");
    }

    /// <summary>In a schema of its own the index is found by the drop and the rename the page writes.</summary>
    [TestMethod]
    public void In_a_schema_the_index_is_renamed_and_dropped()
    {
        using var database = new LiveDatabase();
        Migrate(database, from: null, to: "MovedTable");

        Migrate(database, from: "MovedTable", to: "MovedTableAndAnotherName");
        CollectionAssert.AreEqual(Created("MovedTableAndAnotherName"), database.Indexes());

        Migrate(database, from: "MovedTableAndAnotherName", to: "MovedTableWithoutTheIndex");
        Assert.IsEmpty(database.Indexes());
    }

    /// <summary>An index over SQL written by hand is built again around a rename, where the server would have carried the new name into it.</summary>
    [TestMethod]
    public void A_condition_by_hand_is_rebuilt_around_the_rename_of_its_column()
    {
        using var database = new LiveDatabase();
        Migrate(database, from: null, to: "ByHand");
        var before = database.IndexOid("ix_catalog");

        Migrate(database, from: "ByHand", to: "ByHandOverARenamedColumn");

        CollectionAssert.AreEqual(Created("ByHandOverARenamedColumn"), database.Indexes());
        Assert.AreNotEqual(before, database.IndexOid("ix_catalog"));
    }

    // ── The server's own word for each answer, with nothing of the package run ──

    private static LiveDatabase Table()
    {
        var database = new LiveDatabase();
        database.Execute(
            """
            CREATE EXTENSION bloom;
            CREATE EXTENSION citext;
            CREATE TABLE products ("Id" int PRIMARY KEY, "Brand" text, "Size" int, "State" text);
            CREATE INDEX ix_bloom ON products USING bloom ("Brand", "Size") WHERE "State" = 'open';
            """);
        return database;
    }

    /// <summary><c>Follows</c>: the server carries a rename and a move into the index.</summary>
    [TestMethod]
    public void The_server_carries_each_rename_into_a_bloom_index()
    {
        using var database = Table();
        database.Execute(
            """
            ALTER TABLE products RENAME COLUMN "Brand" TO "Maker";
            ALTER TABLE products RENAME COLUMN "State" TO "Status";
            ALTER TABLE products RENAME TO articles;
            CREATE SCHEMA shop;
            ALTER TABLE articles SET SCHEMA shop;
            """);

        CollectionAssert.AreEqual(
            new[] { """shop.articles | CREATE INDEX ix_bloom ON shop.articles USING bloom ("Maker", "Size") WHERE ("Status" = 'open'::text)""" },
            database.Indexes());
    }

    /// <summary><c>Unaffected</c>: an altered key leaves the index a new one would be.</summary>
    [TestMethod]
    public void The_server_leaves_a_bloom_index_as_it_was_when_a_key_is_altered()
    {
        using var database = Table();
        var before = database.Indexes();
        database.Execute(
            """
            ALTER TABLE products ALTER COLUMN "Size" TYPE text;
            ALTER TABLE products ALTER COLUMN "Brand" SET DEFAULT 'none';
            ALTER TABLE products ALTER COLUMN "Brand" SET NOT NULL;
            """);

        CollectionAssert.AreEqual(before, database.Indexes());
    }

    /// <summary><c>RebuildAround</c>: a condition goes on comparing the type its column had.</summary>
    [TestMethod]
    public void The_server_keeps_a_bloom_indexs_condition_over_the_type_its_column_had()
    {
        using var database = Table();
        database.Execute(
            """
            ALTER TABLE products ALTER COLUMN "State" TYPE citext;
            CREATE INDEX ix_new ON products USING bloom ("Brand", "Size") WHERE "State" = 'open';
            """);

        CollectionAssert.AreEqual(
            new[]
            {
                """public.products | CREATE INDEX ix_bloom ON public.products USING bloom ("Brand", "Size") WHERE (("State")::text = 'open'::text)""",
                """public.products | CREATE INDEX ix_new ON public.products USING bloom ("Brand", "Size") WHERE ("State" = 'open'::citext)""",
            },
            database.Indexes());
    }

    /// <summary><c>Lost</c>: a dropped column takes the index with it, a key's and the condition's, and the statement succeeds.</summary>
    [TestMethod]
    [DataRow("Brand")]
    [DataRow("State")]
    public void The_server_drops_a_bloom_index_with_any_column_it_reads(string column)
    {
        using var database = Table();
        database.Execute($"ALTER TABLE products DROP COLUMN \"{column}\"");

        Assert.IsEmpty(database.Indexes());
    }

    [TestMethod]
    public void The_columns_and_the_lengths_the_page_takes_are_the_servers()
    {
        using var database = Table();
        database.Execute("""CREATE TABLE typed (a integer, b text, c character varying(20), d bigint, e date, f uuid)""");

        string? Refused(string statement)
        {
            try
            {
                database.Execute(statement);
                return null;
            }
            catch (PostgresException refused)
            {
                return refused.SqlState;
            }
        }

        foreach (var taken in new[] { "a", "b", "c" })
            Assert.IsNull(Refused($"CREATE INDEX ON typed USING bloom ({taken})"), taken);
        foreach (var refused in new[] { "d", "e", "f" })
            Assert.AreEqual(PostgresErrorCodes.UndefinedObject, Refused($"CREATE INDEX ON typed USING bloom ({refused})"), refused);

        Assert.IsNull(Refused("CREATE INDEX ON typed USING bloom (a) WITH (length = 1)"));
        Assert.IsNull(Refused("CREATE INDEX ON typed USING bloom (a) WITH (length = 4096)"));
        Assert.IsNotNull(Refused("CREATE INDEX ON typed USING bloom (a) WITH (length = 0)"));
        Assert.IsNotNull(Refused("CREATE INDEX ON typed USING bloom (a) WITH (length = 4097)"));
    }

    /// <summary>The page's probe says what it compared and no more: never <c>Present</c>.</summary>
    [TestMethod]
    public void The_pages_probe_says_what_it_did_not_compare()
    {
        using var database = new LiveDatabase();
        Migrate(database, from: null, to: "Page");
        Assert.IsInstanceOfType<CatalogFinding.Unverifiable>(Finding(database));

        database.Execute("""DROP INDEX "IX_products_Brand_Color_Size"; CREATE INDEX "IX_products_Brand_Color_Size" ON products ("Brand");""");
        var different = Assert.IsInstanceOfType<CatalogFinding.Different>(Finding(database));
        Assert.AreEqual(new CatalogDifference("access method", "bloom", "btree"), different.Facets.Single());

        database.Execute("""DROP INDEX "IX_products_Brand_Color_Size";""");
        Assert.IsInstanceOfType<CatalogFinding.Missing>(Finding(database));
    }

    private static CatalogFinding Finding(LiveDatabase database)
    {
        using var context = PackageOfThePage.Context("Page", database.ConnectionString);
        return context.Database.VerifySchemaKitAsync().GetAwaiter().GetResult().Objects.Single().Finding;
    }

    private static List<string> Created(string variant)
    {
        using var database = new LiveDatabase();
        using (var context = PackageOfThePage.Context(variant, database.ConnectionString)) context.Database.EnsureCreated();
        return database.Indexes();
    }

    private static void Migrate(LiveDatabase database, string? from, string to)
    {
        using var source = from is null ? null : PackageOfThePage.Context(from);
        using var target = PackageOfThePage.Context(to, database.ConnectionString);

        var operations = target.GetService<IMigrationsModelDiffer>().GetDifferences(source?.Relational(), target.Relational());
        var commands = target.GetService<IMigrationsSqlGenerator>().Generate(operations, target.GetService<IDesignTimeModel>().Model);
        target.GetService<IMigrationCommandExecutor>().ExecuteNonQuery(commands, target.GetService<IRelationalConnection>());
    }
}
