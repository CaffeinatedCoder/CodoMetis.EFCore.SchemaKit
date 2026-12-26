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
        // #686 is PostgreSQL's half and closed. This half is told on #696 until it has an issue of its own.
        new("a time of day has no sign and no days", "#696", (cell, column, value) => value is TimeSpan span && IsNoTimeOfDay(column, value) && (cell.IsLiteral || ValueGrid.IsComparedWith(cell, column, TimeOf(column, span), held => Held(column, held)))),
        new("a value the column cuts is compared as what is left of it", "#696", (cell, column, value) => IsCut(column, value) && cell.IsSilent && (cell.IsLiteral || cell.TakesMore || value is TimeSpan span && ValueGrid.IsComparedWith(cell, column, TimeOf(column, span), held => Held(column, held)))),
        new("a moment the type of the column does not reach", "#703", (cell, column, _) => column.Store is "datetime" or "smalldatetime" && cell.Code is "10612" or "242"),
        new("a double below the least normal one is zero", "#704", (cell, column, value) => column.Store is "float" && value is double.Epsilon && (cell.IsLiteral || ValueGrid.IsComparedWith(cell, column, 0d))),
        // Decided with #690: without its N the letter would be another one, and a rejected index a silent one.
        new("a letter of another code page beside a member of a value object", "SqlServerCodePageTextTests", (cell, column, value) => IsAnsi(column) && IsCut(column, value) && cell.Place.StartsWith("member", StringComparison.Ordinal) && cell.Code is "10611"),
        new("a binary passes over zeros at the end", "#702", (cell, column, _) => column.Clr == typeof(byte[]) && cell.TakesMore),
        new("a text passes over case and over blanks at the end", Page, (cell, column, value) => (column.Clr == typeof(string) || column.Clr == typeof(char)) && !IsCut(column, value) && cell.TakesMore),
        new("a uniqueidentifier is ordered from its last group", "#708", (cell, column, value) => column.Clr == typeof(Guid) && cell.Operator is "<" or ">" && value is Guid guid && cell.Differing.Count > 0 && cell.DiffersIn(row => row <= column.Values.Count && IsOrderedOtherwise(guid, (Guid)column.Values[row - 1]))),
    ];

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    private static bool IsAnsi(ValueGrid.Column column) => column.Store.StartsWith("char", StringComparison.Ordinal) || column.Store.StartsWith("varchar", StringComparison.Ordinal);

    private static bool IsNoTimeOfDay(ValueGrid.Column column, object? value)
        => column.Store.StartsWith("time", StringComparison.Ordinal) && value is TimeSpan span && (span < TimeSpan.Zero || span >= TimeSpan.FromDays(1));

    // Its hours, minutes and seconds, whose fraction EF Core cuts to the column's and the server rounds when a row is stored.
    private static TimeSpan TimeOf(ValueGrid.Column column, TimeSpan span)
        => new TimeSpan(Math.Abs(span.Ticks % TimeSpan.TicksPerDay)) is var time && column.Store is "time(0)" ? new TimeSpan(time.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond) : time;

    private static object Held(ValueGrid.Column column, object value)
        => column.Store is "time(0)" && value is TimeSpan span ? TimeSpan.FromSeconds(Math.Round(span.TotalSeconds, MidpointRounding.AwayFromZero)) : value;

    // SqlGuid is .NET's copy of the server's order.
    private static bool IsOrderedOtherwise(Guid left, Guid right) => Math.Sign(left.CompareTo(right)) != Math.Sign(new SqlGuid(left).CompareTo(new SqlGuid(right)));

    // The day of a moment, a fraction where the column holds none, a third of a hundredth of a second, a minute, and a letter the code page does not have.
    private static bool IsCut(ValueGrid.Column column, object? value) => (column.Store, value) switch
    {
        ("date", DateTime moment)          => moment.TimeOfDay != TimeSpan.Zero,
        ("datetime", DateTime moment)      => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("smalldatetime", DateTime moment) => moment.Ticks % TimeSpan.TicksPerMinute != 0,
        ("datetime2(0)", DateTime moment)             => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("datetimeoffset(0)", DateTimeOffset moment)  => moment.Ticks % TimeSpan.TicksPerSecond != 0,
        ("time(0)", TimeOnly time)                    => time.Ticks % TimeSpan.TicksPerSecond != 0,
        ("time(0)", TimeSpan span)                    => !IsNoTimeOfDay(column, value) && span.Ticks % TimeSpan.TicksPerSecond != 0,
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
    /// Every cell the server rejects or reads otherwise than C# is on <see cref="Known" />, once, and nothing is on it that no cell needs. An error nobody knows of is taken by no entry.
    /// </summary>
    [TestMethod]
    public void Every_cell_that_is_not_right_is_on_the_list_with_its_issue()
        => ValueGrid.HoldTo(Known, SqlServerValueGrid.JudgedPath, SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value, TestContext.WriteLine);

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(SqlServerValueGrid.Mapped.Value, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.Aliases, SqlServerValueGrid.LeftOut, SqlServerValueGrid.Unfaceted);
}
