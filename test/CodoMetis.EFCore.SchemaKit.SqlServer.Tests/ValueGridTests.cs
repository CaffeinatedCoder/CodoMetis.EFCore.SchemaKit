using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The cells of <see cref="ValueGrid" /> without a server (#691): the texts the package writes are the ones the
/// server was asked about, so what the server said of them holds, and every cell that is not right is
/// on <see cref="Known" />.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class ValueGridTests
{
    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// <c>ValueGrid.txt</c> has the text of each cell, or what refuses it. A text that moves is asked of the server by
    /// <c>ValueGridLiveTests</c>, and with <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    public void The_text_of_each_cell_is_the_one_the_server_was_asked_about()
        => ValueGrid.HoldFile(SqlServerValueGrid.WrittenPath, ValueGrid.WriteAll(SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value), "The package", TestContext.WriteLine);

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(SqlServerValueGrid.Mapped.Value, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.Aliases, SqlServerValueGrid.LeftOut, SqlServerValueGrid.Unfaceted);
}
