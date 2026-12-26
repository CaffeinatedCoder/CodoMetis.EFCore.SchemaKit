using System.Data.SqlTypes;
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
        new("a value with more digits than the column is compared as what is left of it", "#696", (cell, column, value) => IsCut(column, value) && cell.IsSilent && (cell.IsLiteral || cell.TakesMore || value is TimeSpan span && ValueGrid.IsComparedWith(cell, column, TimeOf(column, span), held => Held(column, held)))),
        new("a member of a value object in a column of another code page", "#690", (cell, column, _) => IsAnsi(column) && cell.Place.StartsWith("member", StringComparison.Ordinal) && cell.Code is "10611"),
        new("a letter the code page of the column lacks is another one", Page, (cell, column, value) => IsAnsi(column) && value is string text && !System.Text.Ascii.IsValid(text) && cell.IsSilent && (cell.IsLiteral || cell.TakesMore)),
        new("a binary passes over zeros at the end", "#702", (cell, column, _) => column.Clr == typeof(byte[]) && cell.TakesMore),
        new("a text passes over case and over blanks at the end", Page, (cell, column, value) => (column.Clr == typeof(string) || column.Clr == typeof(char)) && !(IsAnsi(column) && value is string text && !System.Text.Ascii.IsValid(text)) && cell.TakesMore),
        new("a uniqueidentifier is ordered from its last group", "#708", (cell, column, value) => column.Clr == typeof(Guid) && cell.Operator is "<" or ">" && value is Guid guid && cell.Differing.Count > 0 && cell.DiffersIn(row => row <= column.Values.Count && IsOrderedOtherwise(guid, (Guid)column.Values[row - 1]))),
    ];

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    private static bool IsAnsi(ValueGrid.Column column) => column.Store.StartsWith("char", StringComparison.Ordinal) || column.Store.StartsWith("varchar", StringComparison.Ordinal);

    // Its hours, minutes and seconds, whose fraction EF Core cuts to the column's and the server rounds when a row is stored.
    private static TimeSpan TimeOf(ValueGrid.Column column, TimeSpan span)
        => new TimeSpan(Math.Abs(span.Ticks % TimeSpan.TicksPerDay)) is var time && column.Store is "time(0)" ? new TimeSpan(time.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond) : time;

    private static object Held(ValueGrid.Column column, object value)
        => column.Store is "time(0)" && value is TimeSpan span ? TimeSpan.FromSeconds(Math.Round(span.TotalSeconds, MidpointRounding.AwayFromZero)) : value;

    // SqlGuid is .NET's copy of the server's order.
    private static bool IsOrderedOtherwise(Guid left, Guid right) => Math.Sign(left.CompareTo(right)) != Math.Sign(new SqlGuid(left).CompareTo(new SqlGuid(right)));

    // A fraction where the column holds none.
    private static bool IsCut(ValueGrid.Column column, object? value) => (column.Store, value) switch
    {
        ("datetime2(0)", DateTime moment)             => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("datetimeoffset(0)", DateTimeOffset moment)  => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("time(0)", TimeOnly time)                    => time.Ticks % TimeSpan.TicksPerSecond != 0,
        ("time(0)", TimeSpan span)                    => span.Ticks % TimeSpan.TicksPerSecond != 0,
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
    /// Every cell the server rejects or reads otherwise than C# is on <see cref="Known" />, once, and nothing is on it that no cell needs. An error nobody knows of is taken by no entry.
    /// </summary>
    [TestMethod]
    public void Every_cell_that_is_not_right_is_on_the_list_with_its_issue()
        => ValueGrid.HoldTo(Known, SqlServerValueGrid.JudgedPath, SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value, TestContext.WriteLine);

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(SqlServerValueGrid.Mapped.Value, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.Aliases, SqlServerValueGrid.LeftOut, SqlServerValueGrid.Unfaceted);
}
