using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Legacy;

/// <summary>Everything the published 5.6.0 stored on SQL Server, and what the first migration after the move does with it (#479).</summary>
[TestClass]
public sealed class LegacyDropGridTests
{
    private static readonly LegacyDropGrid Grid = new(
        options => options.UseSqlServer(Contexts.Offline, o => o.UseSchemaKit()),
        Path.GetDirectoryName(LegacyFixture.Folder)!,
        LegacyFixture.SnapshotOf,
        new Dictionary<string, LegacyFolder>
        {
            ["ScaffoldedIndexes"] = new(MovedIndexes.NothingDeclared.Build, MovedIndexes.Declared.Build),

            // What a declaration here is refused for.
            ["ScaffoldedLeaving"] = new(Legacy5xSqlServer.Leaving.LeavingTables.Build),
        },
        type =>
        {
            var at = 0;
            type.Redeclare<SqlServerIndex>(index => index with { Name = $"renamed_{at++}" });
        });

    public static IEnumerable<object[]> Folders => Grid.Folders;

    [TestMethod]
    public void Every_folder_5x_scaffolded_has_a_model_of_its_tables() => Grid.Every_folder_has_a_model();

    [TestMethod]
    public void Every_reader_of_the_package_has_a_row() => Grid.Every_reader_has_a_row(typeof(SqlServerIndex).Assembly);

    [TestMethod, DynamicData(nameof(Folders))]
    public void With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go(string folder)
        => Grid.With_nothing_in_its_place_each_object_is_refused_and_can_be_let_go(folder);

    [TestMethod, DynamicData(nameof(Folders))]
    public void With_something_in_its_place_nothing_is_refused(string folder) => Grid.With_something_in_its_place_nothing_is_refused(folder);

    [TestMethod]
    public void Two_entity_types_of_one_short_name_are_let_go_by_a_line_each() => Grid.Two_entity_types_of_one_short_name_are_let_go_by_a_line_each();
}
