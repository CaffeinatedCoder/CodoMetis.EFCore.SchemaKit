using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.Data.SqlClient;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Integration;

/// <summary>
/// An object that needs a sequence of EF Core's (#383), on SQL Server 2022: what the server says
/// of each operation while a default draws from the sequence, and that each migration leaves what
/// <c>EnsureCreated()</c> builds, up and down.
/// </summary>
[TestClass]
[TestCategory("Integration")]
[DoNotParallelize]
public sealed class SequenceDependencyLiveTests
{
    /// <summary>Every sequence with its type and its increment, and every default with what it draws from.</summary>
    private static List<string> Catalog(LiveDatabase database) => database.Column(
        """
        SELECT CONCAT('sequence ', SCHEMA_NAME(s.schema_id), '.', s.name, ' ', TYPE_NAME(s.user_type_id), ' from ', CONVERT(varchar(20), s.start_value), ' by ', CONVERT(varchar(20), s.increment))
        FROM sys.sequences s
        UNION ALL
        SELECT CONCAT('default ', d.name, ' ', d.definition) FROM sys.default_constraints d
        ORDER BY 1
        """);

    /// <summary>Applies the first migration of one model and the migration to the other, and returns whether the default is still the one that was created.</summary>
    private static bool Migrates<TFrom, TTo>(bool fromSnapshot = false)
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var created = new LiveDatabase();
        using (var context = SequenceContexts.Of<TTo>(created.ConnectionString)) context.Database.EnsureCreated();

        using var migrated = new LiveDatabase();
        using (var first = SequenceContexts.Of<TFrom>(migrated.ConnectionString)) migrated.Apply(first, source: null);
        var before = Identity(migrated);

        using (var from = SequenceContexts.Of<TFrom>())
        using (var to = SequenceContexts.Of<TTo>(migrated.ConnectionString))
            migrated.Apply(to, fromSnapshot ? from.Snapshot() : from.Relational());

        CollectionAssert.AreEqual(Catalog(created), Catalog(migrated));
        Assert.AreEqual(2, Catalog(migrated).Count, "A sequence and a default.");
        return before == Identity(migrated);
    }

    private static string Identity(LiveDatabase database) => database.Column("SELECT CONVERT(varchar(20), object_id) FROM sys.default_constraints").Single();

    /// <summary>
    /// The server's word, statement by statement: a drop is refused while the default is there
    /// (Msg 3729) and so is a move (Msg 15348); an alteration and a restart are taken.
    /// </summary>
    [TestMethod]
    public void The_server_refuses_a_drop_and_a_move_under_what_draws_from_the_sequence()
    {
        using var database = new LiveDatabase();
        using (var context = SequenceContexts.Of<SequenceModels.Drawn>(database.ConnectionString)) database.Apply(context, source: null);
        database.Execute("CREATE SCHEMA [stock];");

        Assert.AreEqual(3729, database.Refused("DROP SEQUENCE [sales].[Numbers];"));
        Assert.AreEqual(15348, database.Refused("ALTER SCHEMA [stock] TRANSFER [sales].[Numbers];"));
        Assert.IsNull(database.Refused("ALTER SEQUENCE [sales].[Numbers] INCREMENT BY 5;"));
        Assert.IsNull(database.Refused("ALTER SEQUENCE [sales].[Numbers] RESTART WITH 9;"));

        // The control: without the default both are taken.
        database.Execute("ALTER TABLE [Tickets] DROP CONSTRAINT [DF_Tickets_Number];");
        Assert.IsNull(database.Refused("ALTER SCHEMA [stock] TRANSFER [sales].[Numbers];"));
        Assert.IsNull(database.Refused("DROP SEQUENCE [stock].[Numbers];"));
    }

    [TestMethod]
    public void Each_migration_over_the_sequence_leaves_what_EnsureCreated_builds()
    {
        // Dropped and created under its name, both ways: the default is out of the way.
        Assert.IsFalse(Migrates<SequenceModels.Drawn, SequenceModels.DrawnFromAnotherType>());
        Assert.IsFalse(Migrates<SequenceModels.DrawnFromAnotherType, SequenceModels.Drawn>());
        Assert.IsFalse(Migrates<SequenceModels.Drawn, SequenceModels.DrawnFromAnotherType>(fromSnapshot: true));

        // Moved, both ways.
        Assert.IsFalse(Migrates<SequenceModels.Drawn, SequenceModels.DrawnFromAnotherSchema>());
        Assert.IsFalse(Migrates<SequenceModels.DrawnFromAnotherSchema, SequenceModels.Drawn>());

        // Moved back to the default schema, which this provider writes.
        Assert.IsFalse(Migrates<SequenceModels.Drawn, SequenceModels.DrawnInTheDefaultSchema>());

        // Altered and restarted, both ways: the default is the one it was.
        Assert.IsTrue(Migrates<SequenceModels.Drawn, SequenceModels.DrawnInFives>());
        Assert.IsTrue(Migrates<SequenceModels.DrawnInFives, SequenceModels.Drawn>());
        Assert.IsTrue(Migrates<SequenceModels.Drawn, SequenceModels.DrawnFromNine>());
        Assert.IsTrue(Migrates<SequenceModels.DrawnFromNine, SequenceModels.Drawn>());
    }

    /// <summary>The object says <c>dbo</c> and EF Core's operation says no schema: it is one sequence, and the drop is heard.</summary>
    [TestMethod]
    public void A_sequence_the_operation_names_without_a_schema_is_the_one_in_dbo()
        => Assert.IsFalse(Migrates<SequenceModels.DrawnInDbo, SequenceModels.DrawnInDboOfAnotherType>());

    /// <summary>What the change is for: taken for a sequence that is there as before, since the name is, the migration is refused.</summary>
    [TestMethod]
    public void Answered_as_unaffected_a_sequence_created_again_under_its_name_is_refused()
    {
        DrawnNumberContributor.ImpactOverride = _ => new Impact.Unaffected();
        try
        {
            var refused = Assert.ThrowsExactly<SqlException>(() => Migrates<SequenceModels.Drawn, SequenceModels.DrawnFromAnotherType>());
            Assert.AreEqual(3729, refused.Number);
        }
        finally
        {
            DrawnNumberContributor.ImpactOverride = null;
        }
    }
}
