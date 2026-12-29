using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Pgvector;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>
/// A key of the PostgreSQL package's own index that joins a vector to a literal (#705). pgvector's <c>||</c> reads the literal as a
/// vector, and one that is none is rejected: the vector is cast, as a <c>bytea</c> is. Beside a string that is stored as a vector
/// the key is what EF Core's query has, which merges the two (#740, decided by the maintainer on 2026-12-27).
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
        public string HalfStored { get; set; } = "";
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
                shelf.Property(x => x.HalfStored).HasColumnType("halfvec(2)");
                shelf.DeclarePostgres(pg =>
                [
                    pg.BTree(x => Sql.Unchecked(x.Embedding + "[7]"), name: "ix_a"), pg.BTree(x => Sql.Unchecked("a" + (x.Half + x.Title)), name: "ix_b"), pg.BTree(x => Sql.Unchecked(x.Embedding + x.Stored), name: "ix_c"),
                    pg.BTree(x => Sql.Unchecked(x.Embedding + x.Title), name: "ix_d"),
                ]);
            });
        }
    }

    [TestMethod]
    public void A_vector_beside_a_literal_is_a_text_and_beside_a_string_of_its_type_what_the_query_has()
        => CollectionAssert.AreEqual(
            new[]
            {
                "CREATE INDEX ix_a ON shelves (((\"Embedding\"::text || '[7]')));", "CREATE INDEX ix_b ON shelves (((('a' || \"Half\"::text) || \"Title\")));",
                "CREATE INDEX ix_c ON shelves (((\"Embedding\" || \"Stored\")));", "CREATE INDEX ix_d ON shelves (((\"Embedding\" || \"Title\")));",
            },
            Contexts.Initial<Joined>().Sql().Order(StringComparer.Ordinal).ToArray());

    private sealed class Unmarked : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            Joined.Build(modelBuilder);
            modelBuilder.Entity<Shelf>().DeclarePostgres(pg => [pg.BTree(x => x.Embedding + x.Title, name: "ix_e")]);
        }
    }

    /// <summary>
    /// The satellite's lambdas are PostgreSQL's spelling's, whose package has measured no type of pgvector's (#715): without the marker a vector
    /// beside anything is refused. An index over the vector by itself is not asked.
    /// </summary>
    [TestMethod]
    public void A_vector_beside_anything_is_refused_without_the_marker()
        => StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Contexts.Initial<Unmarked>()).Message, "beside 'Embedding', which is stored as 'vector(2)' and is a Vector in C#");

    /// <summary>PostgreSQL takes each of them into an index, and each is a text but the one beside a stored vector.</summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void PostgreSQL_takes_each_into_an_index()
    {
        using var database = new LiveDatabase();
        using (var context = Contexts.Of<Joined>(database.ConnectionString)) context.Database.EnsureCreated();
        using var connection = database.Open();
        connection.Execute("INSERT INTO shelves (\"Id\", \"Embedding\", \"Half\", \"Stored\", \"HalfStored\", \"Title\") VALUES (1, '[1,2]', '[3,4]', '[5,6]', '[7,8]', 'z')");

        foreach (var (index, holds) in new[] { ("ix_a", "text [1,2][7]"), ("ix_b", "text a[3,4]z"), ("ix_c", "vector [1,2,5,6]"), ("ix_d", "text [1,2]z") })
        {
            var stored = connection.Column($"SELECT pg_get_indexdef('{index}'::regclass, 1, true)").Single();
            Assert.AreEqual(holds, connection.Column($"SELECT concat(pg_typeof({stored}), ' ', {stored}) FROM shelves").Single(), index);
        }

        // What the first held without the cast.
        Assert.AreEqual("vector [1,2,7]", connection.Column("SELECT concat(pg_typeof(\"Embedding\" || '[7]'), ' ', \"Embedding\" || '[7]') FROM shelves").Single());
    }

    private sealed class ShelfContext(Expression<Func<Shelf, string>> key, string connection) : DbContext(
        new DbContextOptionsBuilder<ShelfContext>().ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection, o => { o.UseSchemaKit(); o.UseVector(); }).ReplaceService<IModelCacheKeyFactory, PerContext>().Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.HasPostgresExtension("vector");
            modelBuilder.Entity<Shelf>(shelf =>
            {
                shelf.ToTable("shelves").Property(x => x.Id).ValueGeneratedNever();
                shelf.Property(x => x.Embedding).HasColumnType("vector(2)");
                shelf.Property(x => x.Half).HasColumnType("halfvec(2)");
                shelf.Property(x => x.Stored).HasColumnType("vector(2)");
                shelf.Property(x => x.HalfStored).HasColumnType("halfvec(2)");
                shelf.DeclarePostgres(pg => [pg.BTree(key.InMarker(), name: "ix_key")]);
            });
        }
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context, designTime);
    }

    /// <summary>
    /// A vector and a string stored as one, on either side, with a text behind, and of each of the two types: the
    /// index serves the query EF Core writes with the key's lambda. Cast, the key was another expression and
    /// the index served none.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void Beside_a_string_of_its_type_the_index_serves_the_query_EF_Core_writes()
    {
        foreach (var key in new Expression<Func<Shelf, string>>[]
                 {
                     x => x.Embedding + x.Stored, x => x.Stored + x.Embedding, x => x.Embedding + (x.Stored + x.Title), x => x.Half + x.HalfStored, x => x.HalfStored + x.Half, x => x.Half + (x.HalfStored + x.Title),
                     // Of the two types, which had no cast before.
                     x => x.Embedding + x.HalfStored, x => x.Stored + x.Half,
                 })
        {
            using var database = new LiveDatabase();
            using var context = new ShelfContext(key, database.ConnectionString);
            context.Database.EnsureCreated();
            using var connection = database.Open();
            connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
            var plan = string.Join("\n", connection.Column("EXPLAIN " + context.Set<Shelf>().OrderBy(key).Select(x => x.Id).ToQueryString()));
            StringAssert.Contains(plan, " using ix_key ", $"{key}\n{plan}");
        }
    }

    public sealed class Rack
    {
        public int Id { get; set; }
        public Vector Embedding { get; set; } = null!;
        public Vector Any { get; set; } = null!;
        public string Stored { get; set; } = "";
        public string HalfStored { get; set; } = "";
        public string Title { get; set; } = "";
        public int Number { get; set; }
        public string[] Tags { get; set; } = [];
    }

    private sealed class RackContext(Expression<Func<Rack, string>> key, string connection) : DbContext(
        new DbContextOptionsBuilder<RackContext>().ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection, o => { o.UseSchemaKit(); o.UseVector(); }).ReplaceService<IModelCacheKeyFactory, PerContext>().Options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.HasPostgresExtension("vector").Entity<Rack>(rack =>
        {
            rack.ToTable("racks").Property(x => x.Embedding).HasColumnType("vector(2)");
            rack.Property(x => x.Stored).HasColumnType("vector(2)");
            rack.Property(x => x.HalfStored).HasColumnType("halfvec(2)");
            rack.DeclarePostgres(pg => [pg.BTree(key.InMarker(), name: "ix_key")]);
        });
    }

    /// <summary>
    /// With an array behind, a key inside <c>Sql.Unchecked</c> is what EF Core's query has, a vector's text as an element of the array where it has that,
    /// and PostgreSQL rejects the key where it rejects the query. Where the package knows of no query the key is refused (#756).
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void In_front_of_an_array_a_key_is_what_the_query_has_or_is_rejected_with_it()
    {
        foreach (var (key, code) in new (Expression<Func<Rack, string>>, string?)[]
                 {
                     (x => x.Embedding + (x.Number + x.Title) + x.Tags, null), (x => x.Number + (x.Embedding + x.Title) + x.Tags, null),
                     // A vector without a size, which the query casts the number to, and two the server merges.
                     (x => x.Number + (x.Any + x.Title) + x.Tags, "refused"), (x => x.Any + (x.Number + x.Title) + x.Tags, null), (x => x.Embedding + x.Stored + x.Tags, "refused"),
                     // A string stored as a vector beside a number (#747).
                     (x => x.Stored + x.Number + x.Tags, null), (x => x.Number + x.Stored + x.Tags, null), (x => x.Stored + x.Tags, "42883"),
                 })
        {
            if (code is "refused")
            {
                using var refused = new RackContext(key, "Host=localhost");
                StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => refused.Model, key.ToString()).Message, "SchemaKit knows of no such query");
                continue;
            }

            using var database = new LiveDatabase();
            string query;
            using (var asked = new RackContext(key.InMarker(), database.ConnectionString)) query = asked.Set<Rack>().OrderBy(key).Select(x => x.Id).ToQueryString();
            using (var bare = new RackContext(x => x.Title, database.ConnectionString)) bare.Database.EnsureCreated();
            using var connection = database.Open();
            connection.Execute("INSERT INTO racks (\"Embedding\", \"Any\", \"Stored\", \"HalfStored\", \"Title\", \"Number\", \"Tags\") VALUES ('[1,2]', '[3]', '[5,6]', '[7,8]', 'z', 5, '{p}'); DROP INDEX ix_key; SET enable_seqscan = off; SET enable_bitmapscan = off");

            string statement;
            using (var context = new RackContext(key.InMarker(), database.ConnectionString)) statement = context.Database.GenerateCreateScript().Split('\n').Single(line => line.Contains(" INDEX ix_key ", StringComparison.Ordinal));
            if (code is null)
            {
                connection.Execute(statement);
                StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), " using ix_key ", query);
            }
            else
            {
                Assert.AreEqual(code, Assert.ThrowsExactly<Npgsql.PostgresException>(() => connection.Execute(statement), statement).SqlState, statement);
                Assert.ThrowsExactly<Npgsql.PostgresException>(() => connection.Execute(query), query);
            }
        }
    }

    /// <summary>
    /// A number beside a string that is stored as a vector (issue 747), which PostgreSQL rejected, and such a string the lambda casts to
    /// <c>object</c> (issue 757), which it merged: each has the cast of EF Core's query. With the text each had before.
    /// </summary>
    private static readonly (Expression<Func<Rack, string>> Key, string Written, string Before)[] CastInTheQuery =
    [
        (x => x.Stored + x.Number, "\"Stored\" || \"Number\"::text", "\"Stored\" || \"Number\""), (x => x.Number + (x.Stored + x.Title), "(\"Number\"::text || \"Stored\") || \"Title\"", "(\"Number\" || \"Stored\") || \"Title\""),
        (x => x.Stored + (object)x.Stored, "\"Stored\" || \"Stored\"::text", "\"Stored\" || \"Stored\""), (x => (object)x.Stored + "[7]", "\"Stored\"::text || '[7]'", "\"Stored\" || '[7]'"),
        (x => x.Stored + (object)x.Embedding, "\"Stored\" || \"Embedding\"::text", "\"Stored\" || \"Embedding\""),
        (x => x.HalfStored + x.Number, "\"HalfStored\" || \"Number\"::text", "\"HalfStored\" || \"Number\""), (x => x.Stored + (object)"[7]", "\"Stored\" || '[7]'::text", "\"Stored\" || '[7]'"),
    ];

    [TestMethod]
    public void A_string_stored_as_a_vector_is_joined_as_the_query_joins_it()
    {
        foreach (var (key, written, _) in CastInTheQuery.Append((x => x.Title + (object)x.Stored, "\"Title\" || \"Stored\"", "")))
        {
            using var context = new RackContext(key.InMarker(), "Host=localhost;Database=schemakit_tests");
            StringAssert.EndsWith(context.Database.GenerateCreateScript().Split('\n').Single(line => line.Contains(" INDEX ix_key ", StringComparison.Ordinal)).TrimEnd(), $" ON racks ((({written})));", key.ToString());
        }
    }

    [TestMethod]
    [TestCategory("Integration")]
    public void The_index_over_it_serves_the_query_EF_Core_writes()
    {
        foreach (var (key, _, before) in CastInTheQuery)
        {
            using var database = new LiveDatabase();
            using var context = new RackContext(key.InMarker(), database.ConnectionString);
            context.Database.EnsureCreated();
            using var connection = database.Open();
            connection.Execute("INSERT INTO racks (\"Embedding\", \"Any\", \"Stored\", \"HalfStored\", \"Title\", \"Number\", \"Tags\") VALUES ('[1,2]', '[3]', '[5,6]', '[7,8]', 'z', 5, '{p}'); SET enable_seqscan = off; SET enable_bitmapscan = off");
            var query = context.Set<Rack>().OrderBy(key).Select(x => x.Id).ToQueryString();
            StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), " using ix_key ", query);

            connection.Execute("DROP INDEX ix_key");
            try { connection.Execute($"CREATE INDEX ix_key ON racks (({before}))"); }
            catch (Npgsql.PostgresException rejected) { Assert.AreEqual("42883", rejected.SqlState, before); continue; }
            Assert.DoesNotContain(" using ix_key ", string.Join("\n", connection.Column("EXPLAIN " + query)), before);
        }
    }
}
