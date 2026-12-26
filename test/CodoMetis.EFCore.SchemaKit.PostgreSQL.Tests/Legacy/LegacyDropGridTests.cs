using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Legacy;

/// <summary>Everything the published 5.6.0 stored on PostgreSQL, and what the first migration after the move does with it (#479).</summary>
[TestClass]
public sealed class LegacyDropGridTests
{
    private static readonly LegacyDropGrid Grid = new(
        // The native key of a temporal constraint needs the version stated.
        options => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit().SetPostgresVersion(18, 0)),
        LegacyFixture.All,
        LegacyFixture.SnapshotOf,
        new Dictionary<string, LegacyFolder>
        {
            ["Scaffolded"] = new(MovedModels.NothingDeclared.Build, MovedModels.Declared.Build),
            ["ScaffoldedConvention"] = new(MovedConvention.Tables, MovedConvention.Declared.Build),
            ["ScaffoldedIndexes"] = new(MovedIndexes.NothingDeclared.Build, MovedIndexes.Declared.Build),
            ["ScaffoldedOtherKinds"] = new(OtherKindsTables, TemporalHandoverTests.Native.Build),
            ["ScaffoldedTpc"] = new(MovedModels.TpcNothingDeclared.Build, MovedModels.TpcDeclared.Build),

            // What a declaration here is refused for, and a snapshot that is there for its migrations.
            ["ScaffoldedLeaving"] = new(Legacy5x.Leaving.LeavingTables.Build),
            ["ScaffoldedReplay"] = new(Legacy5x.Replay.ReplayTables.Build),
            // The snapshot after 5.6.0 took its foreign key out; what is in place of the rest is EF Core's alone (TemporalForeignKeyTests).
            ["ScaffoldedForeignKey"] = new(TemporalForeignKeyTests.Tables),
        },
        type =>
        {
            var at = 0;
            type.Redeclare<PgIndex>(index => index with { Name = $"renamed_{type.GetTableName()}_{at++}" });
            type.Redeclare<PgExclusion>(exclusion => exclusion with { Name = $"renamed_{type.GetTableName()}_{at++}" });
        });

    private static void OtherKindsTables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Legacy5x.Customer>().ToTable("Customer").ComplexProperty(x => x.Address);
        modelBuilder.Entity<Legacy5x.Supplier>().ToTable("Supplier").ComplexProperty(x => x.Address);
        modelBuilder.Entity<Legacy5x.Tariff>().ToTable("Tariff");
    }

    public static IEnumerable<object[]> Folders => Grid.Folders;

    [TestMethod]
    public void Every_folder_5x_scaffolded_has_a_model_of_its_tables() => Grid.Every_folder_has_a_model();

    [TestMethod]
    public void Every_reader_of_the_package_has_a_row() => Grid.Every_reader_has_a_row(typeof(PgIndex).Assembly);

    [TestMethod, DynamicData(nameof(Folders))]
    public void With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go(string folder)
        => Grid.With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go(folder);

    [TestMethod, DynamicData(nameof(Folders))]
    public void With_something_in_its_place_nothing_is_refused(string folder) => Grid.With_something_in_its_place_nothing_is_refused(folder);

    [TestMethod]
    public void Two_entity_types_of_one_short_name_are_let_go_by_a_line_each() => Grid.Two_entity_types_of_one_short_name_are_let_go_by_a_line_each();
}
