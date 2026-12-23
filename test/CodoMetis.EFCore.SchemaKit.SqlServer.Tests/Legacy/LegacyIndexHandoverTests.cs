using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;

/// <summary>
/// A project that comes from 5.x with indexes on SQL Server (#380): the snapshot the published
/// 5.6.0 scaffolded against the same model declared with SchemaKit. Offline both sides go through
/// one resolver, so this says the readers and the declarations agree; that they agree on what 5.x
/// built is <c>LegacyIndexHandoverLiveTests</c>, which applies the script 5.x's migration was.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LegacyIndexHandoverTests
{
    [TestMethod]
    public void The_fixture_is_what_5x_wrote()
    {
        var snapshot = File.ReadAllText(Path.Combine(LegacyFixture.Folder, "IndexesContextModelSnapshot.cs"));

        Assert.AreEqual(4, snapshot.Split("\"CustomIndex:CompositeIndexes\"").Length - 1);
        Assert.AreEqual(3, snapshot.Split("\"CustomIndex:IsIndexed\"").Length - 1);
        StringAssert.Contains(snapshot, "\"CustomIndex:RenderingVersion\", 3");
        Assert.HasCount(29, LegacyFixture.IndexStatements);
    }

    /// <summary>
    /// What #380 set out to measure: no operation 5.6.0 scaffolded for SQL Server carries an
    /// annotation only 5.x's own generator wrote, and 5.x had none on SQL Server. Each index is EF
    /// Core's <c>CreateIndex</c> with SQL Server's annotations, which EF Core's generator writes,
    /// so the migration applies as it is under SchemaKit and needs no rewriter.
    /// </summary>
    [TestMethod]
    public void The_migration_5x_scaffolded_carries_only_what_EF_Cores_generator_writes()
    {
        var (up, down) = LegacyFixture.Migration;
        var annotations = up.Concat(down).SelectMany(operation => operation.GetAnnotations().Select(annotation => annotation.Name)).Distinct().Order(StringComparer.Ordinal).ToList();

        CollectionAssert.AreEqual(
            new[]
            {
                "SqlServer:Clustered", "SqlServer:DataCompression", "SqlServer:FillFactor", "SqlServer:Include",
                "SqlServer:Online", "SqlServer:SortInTempDb",
            },
            annotations,
            string.Join(", ", annotations));
        Assert.HasCount(29, up.OfType<CreateIndexOperation>());
        Assert.IsFalse(up.OfType<CreateIndexOperation>().Any(index => index.Columns.Any(column => column.StartsWith("__", StringComparison.Ordinal))));
    }

    /// <summary>And SchemaKit's generator writes it, the indexes as the script 5.x's generator wrote them.</summary>
    [TestMethod]
    public void SchemaKits_generator_writes_the_migration_as_5xs_script_has_it()
    {
        // With the migration's target model, as the migrator hands it: without one, EF Core's
        // generator takes every key of a unique index for one that can be null, and writes
        // IS NOT NULL for each.
        using var context = Contexts.Of<MovedIndexes.Declared>();
        var commands = context.GetService<IMigrationsSqlGenerator>().Generate(LegacyFixture.Migration.Up, LegacyFixture.TargetModel(context));
        List<string> created =
        [
            .. commands.SelectMany(command => command.CommandText.Split('\n'))
                .Select(line => line.Trim())
                .Where(line => line.StartsWith("CREATE ", StringComparison.Ordinal) && line.Contains(" INDEX ", StringComparison.Ordinal)),
        ];

        Assert.AreEqual(string.Join("\n", LegacyFixture.IndexStatements), string.Join("\n", created));
    }

    /// <summary>
    /// Every index 5.x stored is read as the declaration that is the same object, on every table
    /// it is in: nothing to do, from the snapshot to the model and back.
    /// </summary>
    [TestMethod]
    public void The_5x_snapshot_against_the_same_model_declared_here_is_no_operations()
    {
        using var context = Contexts.Of<MovedIndexes.Declared>();
        var differ = context.GetService<IMigrationsModelDiffer>();
        var (snapshot, model) = (LegacyFixture.Snapshot(context), context.Relational());

        Assert.AreEqual("", string.Join("\n", differ.GetDifferences(snapshot, model).Shape()));
        Assert.AreEqual("", string.Join("\n", differ.GetDifferences(model, snapshot).Shape()));
        Assert.IsFalse(differ.HasDifferences(snapshot, model));
    }

    /// <summary>
    /// The way back, which EF Core scaffolds as Down: from a model that declares nothing to the
    /// snapshot, each index is created as 5.x declared it, the filter <c>IS NOT NULL</c> of its
    /// third rendering version and how an index is built among it, which no comparison of two
    /// indexes shows.
    /// </summary>
    [TestMethod]
    public void The_way_back_creates_each_index_as_5x_declared_it()
    {
        using var context = Contexts.Of<MovedIndexes.NothingDeclared>();
        var creates = context.GetService<IMigrationsModelDiffer>().GetDifferences(context.Relational(), LegacyFixture.Snapshot(context)).Sql();

        Assert.AreEqual(29, creates.Count(sql => sql.Contains(" INDEX ", StringComparison.Ordinal)), string.Join("\n", creates));
        CollectionAssert.Contains(creates, "CREATE UNIQUE CLUSTERED INDEX [cx_ledger] ON [fin].[ledgers] ([BookedAt], [Number] DESC) WITH (FILLFACTOR = 90, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE);");
        CollectionAssert.Contains(creates, "CREATE NONCLUSTERED INDEX [IX_accounts_Title_Nick] ON [accounts] ([Title], [Nick]) INCLUDE ([Rank], [Contact_City], [Contact_Phone]) WITH (FILLFACTOR = 70, ONLINE = ON, SORT_IN_TEMPDB = ON, DATA_COMPRESSION = PAGE);");
        StringAssert.Contains(Single(creates, "[IX_accounts_Kind_Nick_Score]"), "WHERE ([Nick] IS NOT NULL AND [Score] IS NOT NULL)");
        StringAssert.Contains(Single(creates, "[ux_account_fax]"), "WHERE [Contact_Fax] IS NOT NULL");
        StringAssert.Contains(Single(creates, "[IX_members_TeamId_Handle]"), "WHERE ([TeamId] > 0) AND ([LeftOn] IS NULL)");
        StringAssert.Contains(Single(creates, "[IX_boats_Vin]"), "WHERE [Vin] IS NOT NULL");
        Assert.IsFalse(Single(creates, "[ux_vehicle_plate] ON [boats]").Contains("WHERE", StringComparison.Ordinal));
    }

    private static string Single(IEnumerable<string> statements, string part)
        => statements.Single(statement => statement.Contains(part, StringComparison.Ordinal));

    /// <summary>
    /// The control: every index of the snapshot is seen and, once the drops are confirmed (#479),
    /// dropped under the name the script of 5.x created it by, in its table.
    /// </summary>
    [TestMethod]
    public void Against_a_model_that_declares_nothing_every_index_of_the_snapshot_is_dropped_by_its_name()
    {
        using var context = LegacyFixture.Confirmed<MovedIndexes.NothingDeclared>(LegacyFixture.Snapshot);
        var drops = context.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Snapshot(context), context.Relational()).Shape();

        // "CREATE … INDEX [name] ON [table] (" and "DROP INDEX [name] ON [table];"
        var created = LegacyFixture.IndexStatements
            .Select(statement => statement[statement.IndexOf(" INDEX ", StringComparison.Ordinal)..].Split(" (")[0]["INDEX ".Length..].Trim())
            .Order(StringComparer.Ordinal)
            .ToList();

        CollectionAssert.AreEqual(
            created,
            drops.Select(drop => drop["DROP INDEX ".Length..].TrimEnd(';')).Order(StringComparer.Ordinal).ToList(),
            string.Join("\n", drops));
    }

    /// <summary>
    /// The filter 5.x gave a unique index over columns that can be null is the index's, and the
    /// model without it is another index: each of the six is rebuilt, and nothing else is.
    /// </summary>
    [TestMethod]
    public void Without_the_filter_IS_NOT_NULL_the_indexes_5x_gave_it_are_rebuilt()
    {
        using var context = Contexts.Of<MovedIndexes.WithoutTheNullFilters>();
        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(LegacyFixture.Snapshot(context), context.Relational()).Sql();

        CollectionAssert.AreEqual(
            new[]
            {
                "DROP INDEX [IX_accounts_Kind_Nick_Score] ON [accounts];", "DROP INDEX [IX_boats_Vin] ON [boats];", "DROP INDEX [IX_cars_Vin] ON [cars];",
                "DROP INDEX [IX_vehicles_Vin] ON [vehicles];", "DROP INDEX [ux_account_fax] ON [accounts];", "DROP INDEX [ux_account_nick] ON [accounts];",
            },
            operations.Where(sql => sql.StartsWith("DROP", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList(),
            string.Join("\n", operations));
        Assert.AreEqual(6, operations.Count(sql => sql.StartsWith("CREATE", StringComparison.Ordinal)), string.Join("\n", operations));
    }
}
