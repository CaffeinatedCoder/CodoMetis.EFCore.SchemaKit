using System.Linq.Expressions;
using System.Data.SqlTypes;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;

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
    private static readonly ValueGrid.Known[] Known = ValueGrid.Known.WithRefused(
    [
        // Decided with #690: without its N the letter would be another one, and a rejected index a silent one.
        new("a letter of another code page beside a member of a value object", "SqlServerCodePageTextTests", (cell, column, value) => IsAnsi(column) && value is string text && !System.Text.Ascii.IsValid(text) && cell.Place.StartsWith("member", StringComparison.Ordinal) && cell.Code is "10611"),
        new("a letter the code page of the column lacks is another one", Page, (cell, column, value) => IsAnsi(column) && value is string text && !System.Text.Ascii.IsValid(text) && cell.IsSilent && (cell.IsLiteral || cell.TakesMore)),
        new("a binary passes over zeros at the end", Page, (cell, column, _) => column.Clr == typeof(byte[]) && cell.TakesMore),
        new("a text passes over case and over blanks at the end", Page, (cell, column, value) => (column.Clr == typeof(string) || column.Clr == typeof(char)) && !(IsAnsi(column) && value is string text && !System.Text.Ascii.IsValid(text)) && cell.TakesMore),
        new("a uniqueidentifier is ordered from its last group", Page, (cell, column, value) => column.Clr == typeof(Guid) && cell.Operator is "<" or ">" && value is Guid guid && cell.Differing.Count > 0 && cell.DiffersIn(row => row <= column.Values.Count && IsOrderedOtherwise(guid, (Guid)column.Values[row - 1]))),
    ], "a number the column does not hold, of a pair that is refused by default", SqlServerValueGrid.IsCut);

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    private static bool IsAnsi(ValueGrid.Column column) => column.Store.StartsWith("char", StringComparison.Ordinal) || column.Store.StartsWith("varchar", StringComparison.Ordinal);

    // SqlGuid is .NET's copy of the server's order.
    private static bool IsOrderedOtherwise(Guid left, Guid right) => Math.Sign(left.CompareTo(right)) != Math.Sign(new SqlGuid(left).CompareTo(new SqlGuid(right)));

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

    /// <summary>
    /// The pairs the package takes a value beside are the grid's, both ways (#715), and nobody edits the list without it: a new
    /// line of the list is a new column first, with the server's word.
    /// </summary>
    [TestMethod]
    public void Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it()
        => ValueGrid.HoldList([.. SqlServerSpelling.MeasuredPairs], SqlServerValueGrid.Columns.Value, column => SqlServerStoreTypes.Read(column.Store)!.Value.Name,
            ["decimal", "char", "varchar", "nchar", "nvarchar", "binary", "varbinary", "datetime2", "datetimeoffset", "time"], Known, [SqlServerValueGrid.JudgedPath]);

    /// <summary>
    /// A built-in type in brackets, in quotes or with the schema <c>sys</c> is the type of its bare name to every rule (#715). EF Core knows it by the bare name
    /// alone, so a pair it maps in a way of its own there is on the list under that name and under no other.
    /// </summary>
    [TestMethod]
    public void A_type_under_another_name_is_written_as_under_its_own_or_is_on_no_list()
        => ValueGrid.HoldNames(SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.OtherNames,
            (store, clr) => SqlServerSchema.Spelling.IsMeasured(new SpelledOperand("[C]", clr, CanBeNull: false, HasDefaultStoreType: false, store)), store => store);

    /// <summary>Without <c>Sql.Unchecked</c> a value beside a column of the grid is written as inside it, and refused beside one that does not hold what the C# type does.</summary>
    [TestMethod]
    public void Each_measured_column_is_taken_without_the_marker_and_no_other()
        => Assert.AreEqual("", ValueGrid.HoldUnmarked(SqlServerValueGrid.Instance, SqlServerValueGrid.Columns.Value, column => !SqlServerValueGrid.IsCut(column)));

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(SqlServerValueGrid.Mapped.Value, SqlServerValueGrid.Columns.Value, SqlServerValueGrid.Aliases, SqlServerValueGrid.LeftOut, SqlServerValueGrid.Unfaceted);

    /// <summary>What EF Core maps by itself on SQL Server and nobody has asked the server about.</summary>
    private static readonly (string What, Func<Type, string, bool> Is, string Reason)[] NotMeasuredByDefault = [];

    /// <summary>
    /// A property with nothing configured is no pair a consumer thinks of: each C# type EF Core maps by itself is taken without the marker, a list of it
    /// too, which is one text of JSON here, or is one nobody has measured, with the reason.
    /// </summary>
    [TestMethod]
    public void Every_type_the_provider_maps_by_itself_is_measured_or_is_on_a_list_with_its_reason()
    {
        using var context = SqlServerValueGrid.Instance.Context(_ => { });
        var types = MappedByDefault.Of(context, [typeof(ValueGrid.Level), .. SqlServerValueGrid.Mapped.Value.Values.SelectMany(mapped => mapped)])
            // A vector is mapped with its dimensions stated and never by itself.
            .Where(pair => pair.Store is not "vector").ToList();
        var refused = MappedByDefault.Refused(types, SqlServerValueGrid.Instance.Context, asKey: false,
            (row, condition) => row.DeclareSqlServerUnchecked([new SqlServerIndex.Nonclustered([new SqlServerKey("Id")]) { Where = PredicateOf(condition), Name = "o1" }]));
        MappedByDefault.Hold(types, refused, NotMeasuredByDefault);
    }

    private static Predicate PredicateOf(LambdaExpression condition)
        => (Predicate)typeof(Predicate).GetMethod(nameof(Predicate.Of))!.MakeGenericMethod(condition.Parameters[0].Type).Invoke(null, [condition, SqlServerSchema.Spelling])!;
}
