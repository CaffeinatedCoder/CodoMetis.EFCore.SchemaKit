using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>
/// A key of the PostgreSQL package's own index that joins a vector to a literal (#705). pgvector's <c>||</c> reads the literal as a
/// vector, and one that is none is rejected: the vector is cast, as a <c>bytea</c> is.
/// </summary>
[TestClass]
public sealed class VectorKeyTests
{
    public sealed class Shelf
    {
        public int Id { get; set; }
        public Vector Embedding { get; set; } = null!;
        public HalfVector Half { get; set; } = null!;
        public string Stored { get; set; } = "";
        public string Title { get; set; } = "";
    }

    private sealed class Joined : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasPostgresExtension("vector");
            modelBuilder.Entity<Shelf>(shelf =>
            {
                shelf.ToTable("shelves").Property(x => x.Id).ValueGeneratedNever();
                shelf.Property(x => x.Embedding).HasColumnType("vector(2)");
                shelf.Property(x => x.Half).HasColumnType("halfvec(2)");
                shelf.Property(x => x.Stored).HasColumnType("vector(2)");
                shelf.DeclarePostgres(pg =>
                [
                    pg.BTree(x => x.Embedding + "[7]", name: "ix_a"), pg.BTree(x => "a" + (x.Half + x.Title), name: "ix_b"), pg.BTree(x => x.Embedding + x.Stored, name: "ix_c"),
                    pg.BTree(x => x.Embedding + x.Title, name: "ix_d"),
                ]);
            });
        }
    }

    [TestMethod]
    public void A_vector_beside_a_literal_or_a_string_of_its_type_is_a_text()
        => CollectionAssert.AreEqual(
            new[]
            {
                "CREATE INDEX ix_a ON shelves (((\"Embedding\"::text || '[7]')));", "CREATE INDEX ix_b ON shelves (((('a' || \"Half\"::text) || \"Title\")));",
                "CREATE INDEX ix_c ON shelves (((\"Embedding\"::text || \"Stored\")));", "CREATE INDEX ix_d ON shelves (((\"Embedding\" || \"Title\")));",
            },
            Contexts.Initial<Joined>().Sql().Order(StringComparer.Ordinal).ToArray());

    /// <summary>PostgreSQL takes each of them into an index, and each is a text.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void PostgreSQL_takes_each_into_an_index()
    {
        using var database = new LiveDatabase();
        using (var context = Contexts.Of<Joined>(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();
        connection.Execute("INSERT INTO shelves (\"Id\", \"Embedding\", \"Half\", \"Stored\", \"Title\") VALUES (1, '[1,2]', '[3,4]', '[5,6]', 'z')");

        foreach (var (index, holds) in new[] { ("ix_a", "[1,2][7]"), ("ix_b", "a[3,4]z"), ("ix_c", "[1,2][5,6]"), ("ix_d", "[1,2]z") })
        {
            var stored = connection.Column($"SELECT pg_get_indexdef('{index}'::regclass, 1, true)").Single();
            Assert.AreEqual("text " + holds, connection.Column($"SELECT concat(pg_typeof({stored}), ' ', {stored}) FROM shelves").Single(), index);
        }

        // What the first held without the cast.
        Assert.AreEqual("vector [1,2,7]", connection.Column("SELECT concat(pg_typeof(\"Embedding\" || '[7]'), ' ', \"Embedding\" || '[7]') FROM shelves").Single());
    }
}
