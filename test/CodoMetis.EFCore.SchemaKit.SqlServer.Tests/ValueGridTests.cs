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
    /// <summary>
    /// The cells that are not right, by their cause: an issue, or the page that says it to a consumer.
    /// </summary>
    private static readonly ValueGrid.Known[] Known =
    [
        new("a time of day has no sign and no days", "#686", (cell, column, value) => column.Store is "time" && value is TimeSpan span && (span < TimeSpan.Zero || span >= TimeSpan.FromDays(1)) && cell.IsSilent),
        new("a value the column cuts is compared as what is left of it", "#696", (cell, column, value) => IsCut(column, value) && cell.IsSilent),
        new("a moment the type of the column does not reach", "#703", (cell, column, _) => column.Store is "datetime" or "smalldatetime" && cell.Code is "10612" or "242"),
        new("a double below the least normal one is zero", "#704", (cell, column, value) => column.Store is "float" && value is double.Epsilon && cell.IsSilent),
        new("a member of a value object in a column of another code page", "#690", (cell, column, _) => IsAnsi(column) && cell.Place.StartsWith("member", StringComparison.Ordinal) && cell.Code is "10611"),
        new("a binary passes over zeros at the end", "#702", (cell, column, _) => column.Clr == typeof(byte[]) && cell.IsSilent),
        new("a text passes over case and over blanks at the end", Page, (cell, column, value) => (column.Clr == typeof(string) || column.Clr == typeof(char)) && !IsCut(column, value) && cell.IsSilent),
    ];

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    private static bool IsAnsi(ValueGrid.Column column) => column.Store.StartsWith("char", StringComparison.Ordinal) || column.Store.StartsWith("varchar", StringComparison.Ordinal);

    // The day of a moment, a third of a hundredth of a second, a minute, and a letter the code page does not have.
    private static bool IsCut(ValueGrid.Column column, object? value) => (column.Store, value) switch
    {
        ("date", DateTime moment)          => moment.TimeOfDay != TimeSpan.Zero,
        ("datetime", DateTime moment)      => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("smalldatetime", DateTime moment) => moment.Ticks % TimeSpan.TicksPerMinute != 0,
        (_, string text)                   => IsAnsi(column) && text.Any(letter => !char.IsAscii(letter)),
        _                                  => false,
    };

    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// <c>ValueGrid.txt</c> has the text of each cell, or what refuses it. A text that moves is asked of the server by
    /// <c>ValueGridLiveTests</c>, and with <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    public void The_text_of_each_cell_is_the_one_the_server_was_asked_about()
        => ValueGrid.HoldFile(SqlServerValueGrid.WrittenPath, ValueGrid.WriteAll(SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value), "The package", TestContext.WriteLine);

    /// <summary>
    /// Every cell the server rejects or reads otherwise than C# is on <see cref="Known" />, once, and nothing is on it that no cell needs.
    /// </summary>
    [TestMethod]
    public void Every_cell_that_is_not_right_is_on_the_list_with_its_issue()
        => ValueGrid.HoldTo(Known, ValueGrid.Read(SqlServerValueGrid.JudgedPath), SqlServerValueGrid.Columns.Value, TestContext.WriteLine);

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(SqlServerValueGrid.Mapped.Value, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.Aliases, SqlServerValueGrid.LeftOut, SqlServerValueGrid.Unfaceted);
}
