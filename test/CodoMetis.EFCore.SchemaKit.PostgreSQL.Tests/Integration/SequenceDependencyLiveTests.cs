using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// An object that needs a sequence of EF Core's (#383), on the server: what PostgreSQL says of
/// each operation while a view reads the sequence, and that each migration leaves what
/// <c>EnsureCreated()</c> builds, up and down.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SequenceDependencyLiveTests
{
    /// <summary>
    /// The model's sequence with its schema, type, start and increment, and the view as the server
    /// writes it. The table's identity column has a sequence of its own, which is no part of this.
    /// </summary>
    private static List<string> Catalog(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column(
            """
            SELECT 'sequence ' || schemaname || '.' || sequencename || ' ' || data_type::text || ' from ' || start_value || ' by ' || increment_by FROM pg_catalog.pg_sequences WHERE sequencename = 'numbers'
            UNION ALL
            SELECT 'view ' || schemaname || '.' || viewname || ' ' || definition FROM pg_catalog.pg_views WHERE viewname = 'last_number'
            ORDER BY 1
            """);
    }

    private static string ViewOid(LiveDatabase database)
    {
        using var connection = database.Open();
        return connection.Column("SELECT oid::text FROM pg_catalog.pg_class WHERE relname = 'last_number'").Single();
    }

    /// <summary>Applies the first migration of one model and the migration to the other, and returns whether the view is still the one that was created.</summary>
    private static bool Migrates<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var created = new LiveDatabase();
        using (var context = Contexts.Of<TTo>(created.ConnectionString)) context.Database.EnsureCreated();

        using var migrated = new LiveDatabase();
        migrated.Create<TFrom>();
        var before = ViewOid(migrated);
        migrated.Migrate<TFrom, TTo>();

        CollectionAssert.AreEqual(Catalog(created), Catalog(migrated));
        Assert.AreEqual(2, Catalog(migrated).Count, "A sequence and a view.");
        return before == ViewOid(migrated);
    }

    /// <summary>
    /// The server's word, statement by statement: a drop is refused while the view is there
    /// (2BP01); a move is followed, and the view reads the sequence where it is; an alteration and
    /// a restart leave the view alone.
    /// </summary>
    [TestMethod]
    public void The_server_refuses_a_drop_and_follows_a_move_under_what_reads_the_sequence()
    {
        using var database = new LiveDatabase();
        database.Create<SequenceModels.Viewed>();
        database.Execute("CREATE SCHEMA stock");
        var view = ViewOid(database);

        var refused = Assert.ThrowsExactly<PostgresException>(() => database.Execute("DROP SEQUENCE sales.numbers"));
        Assert.AreEqual(PostgresErrorCodes.DependentObjectsStillExist, refused.SqlState);

        database.Execute("ALTER SEQUENCE sales.numbers INCREMENT BY 5");
        database.Execute("ALTER SEQUENCE sales.numbers RESTART WITH 9");
        database.Execute("ALTER SEQUENCE sales.numbers SET SCHEMA stock");

        Assert.AreEqual(view, ViewOid(database));
        StringAssert.Contains(Catalog(database).Single(row => row.StartsWith("view ", StringComparison.Ordinal)), "stock.numbers");
    }

    [TestMethod]
    public void Each_migration_over_the_sequence_leaves_what_EnsureCreated_builds()
    {
        // Dropped and created under its name, both ways: the view is out of the way.
        Assert.IsFalse(Migrates<SequenceModels.Viewed, SequenceModels.ViewedOfAnotherType>());
        Assert.IsFalse(Migrates<SequenceModels.ViewedOfAnotherType, SequenceModels.Viewed>());

        // Moved, both ways, and to the default schema, by its name and without one (#544).
        Migrates<SequenceModels.Viewed, SequenceModels.ViewedInAnotherSchema>();
        Migrates<SequenceModels.ViewedInAnotherSchema, SequenceModels.Viewed>();
        Migrates<SequenceModels.Viewed, SequenceModels.ViewedInPublic>();
        Migrates<SequenceModels.Viewed, SequenceModels.ViewedInTheDefaultSchema>();
        Migrates<SequenceModels.ViewedInTheDefaultSchema, SequenceModels.Viewed>();

        // Altered and restarted, both ways: the view is the one it was.
        Assert.IsTrue(Migrates<SequenceModels.Viewed, SequenceModels.ViewedInFives>());
        Assert.IsTrue(Migrates<SequenceModels.ViewedInFives, SequenceModels.Viewed>());
        Assert.IsTrue(Migrates<SequenceModels.Viewed, SequenceModels.ViewedFromNine>());

        // The view says public, and EF Core's operation says no schema.
        Assert.IsFalse(Migrates<SequenceModels.ViewSaysPublic, SequenceModels.ViewSaysPublicOfAnotherType>());
    }
}
