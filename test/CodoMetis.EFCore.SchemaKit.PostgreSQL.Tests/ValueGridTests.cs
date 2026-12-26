using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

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
        // A value beside the column.
        new("an interval has the sign on its days alone", "#665", (cell, column, value) => column.Store is "interval" && HasTwoSigns(value) && cell.IsSilent),
        // Decided on 2026-12-26: refused, and 24:00 is written as what it is.
        new("a time of day has no sign and no days", "#686", (cell, column, value) => IsTimeOfDay(column) && IsNoTimeOfDay(value) && cell.IsSilent),
        new("a value the column cuts is compared as what is left of it", "#696", (cell, column, value) => IsCut(column, value) && !HasTwoSigns(value) && !(IsTimeOfDay(column) && IsNoTimeOfDay(value)) && (cell.IsSilent || cell.Code is "22003")),
        new("a double or a float beside a numeric is another number", "#697", (cell, column, value) => IsFloatInNumeric(column) && !IsNaN(value) && cell.IsSilent),
        new("a NaN or an infinity beside a numeric is the name of a column", "#697", (cell, column, _) => IsFloatInNumeric(column) && cell.Code is "42703"),
        new("a negative amount of money", "#687", (cell, column, value) => column.Store is "money" && !IsPlain(cell) && value is < 0m && cell.Code is "42883"),
        new("an amount of money in the condition of an index", "#689", (cell, column, value) => column.Store is "money" && value is decimal && cell.Code is "42P17"),
        new("a plain number beside money", "#690", (cell, column, value) => column.Store is "money" && IsPlain(cell) && cell.Code is "42883" or "42846"),
        new("a plain number beside a transaction's id", "#701", (cell, column, _) => column.Store is "xid" or "xid8" or "cid" && cell.Code is "42883" or "42804" or "42846"),
        new("a value the type of the column does not read", "#699", (cell, _, value) => value is string or string[] or PhysicalAddress && cell.Code is "22P02" or "42601" or "2200N"),
        new("a shape is equal to another of its size", "#700", (cell, column, _) => column.Store is "path" or "box" or "circle" && cell.IsSilent),
        new("the type has an equality of its own", "#702", (cell, column, value) => HasItsOwnEquality(column) && !IsCut(column, value) && !cell.IsJoined && cell.IsSilent),
        new("a type without an equality", "#560", (cell, column, _) => HasNoEquality(column.Store) && !cell.IsJoined && cell.Code is "42883" or "42704" or "0A000"),
        new("a NaN is equal to itself and above every number", Page, (cell, column, value) => cell.IsSilent && (column.Store is "real" or "double precision" || IsFloatInNumeric(column) && IsNaN(value))),
        new("a char is ordered by its collation", Page, (cell, column, _) => column.Clr == typeof(char) && cell.Place[^1] is '<' or '>' && cell.IsSilent),

        // The column beside another operand.
        new("the blanks behind a character(n) are lost", "#702", (cell, column, _) => column.Store is "character(5)" && cell.IsJoined && cell.IsSilent),
        new("a string that is no text to PostgreSQL", "#673", (cell, column, _) => column.Clr == typeof(string) && cell.IsJoined && (cell.Code is "42883" || cell.Code is "22P02" or "42601" && IsNullable(cell))),
        // Decided on 2026-12-26: refused in a condition, and a key keeps the text of EF Core's query, one the server rejects for both included.
        new("a string joined by the operator of a jsonb or an ltree, in a condition", "#688", (cell, column, _) => IsStringWithItsOwnOperator(column) && cell.IsJoined && !cell.IsKey && (cell.IsSilent || cell.Code is "22P02" && !IsNullable(cell))),
        new("a literal that is no JSON beside a jsonb, in a key and in its query", "#688", (cell, column, _) => IsStringWithItsOwnOperator(column) && cell.IsJoined && cell.IsKey && cell.Word is "22P02, as the query is" && !IsNullable(cell)),
        new("a key over a type with an operator of its own that is no string's", "#705", (cell, column, _) => column.Clr != typeof(string) && cell.IsJoined && !IsAnotherQuery(cell, column) && (cell.IsSilent || cell.Code is "22P02" or "42883" or "42601") && column.Clr != typeof(char)),
        new("a key whose query EF Core writes otherwise", "#706", (cell, column, _) => cell.IsJoined && IsAnotherQuery(cell, column)),
        new("a text that no index holds", "#698", (cell, column, _) => !IsOnesOwn(column) && cell.IsJoined && cell.Code is "42P17"),
        new("the text of an enum or a composite type", "#673", (cell, column, _) => IsOnesOwn(column) && cell.IsJoined && cell.Code is "42P17"),
    ];

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    private static bool IsTimeOfDay(ValueGrid.Column column) => column.Store is "time without time zone" && column.Clr == typeof(TimeSpan);

    private static bool IsNoTimeOfDay(object? value) => value is TimeSpan span && (span < TimeSpan.Zero || span >= TimeSpan.FromDays(1));

    // More than a day below zero, with hours.
    private static bool HasTwoSigns(object? value) => value is TimeSpan { Days: < 0 } span && span != TimeSpan.FromDays(span.Days);

    private static bool IsFloatInNumeric(ValueGrid.Column column) => column.Store.StartsWith("numeric", StringComparison.Ordinal) && (column.Clr == typeof(float) || column.Clr == typeof(double));

    private static bool IsNaN(object? value) => value is float.NaN or double.NaN;

    /// <summary>A member and a <c>??</c>, whose value the package writes and not Npgsql's mapping.</summary>
    private static bool IsPlain(ValueGrid.Judged cell) => cell.Place.StartsWith("member", StringComparison.Ordinal) || cell.Place.Contains("??", StringComparison.Ordinal);

    /// <summary>The column that can be null, which is written with an empty text for a null.</summary>
    private static bool IsNullable(ValueGrid.Judged cell) => Regex.IsMatch(cell.Cell, @"\bC\b");

    private static bool IsStringWithItsOwnOperator(ValueGrid.Column column) => column.Store is "jsonb" or "ltree" && column.Clr == typeof(string);

    // The key is C#'s text. That of a JsonElement is not, and there the query is right.
    private static bool IsAnotherQuery(ValueGrid.Judged cell, ValueGrid.Column column)
        => column.Clr != typeof(JsonElement) && (cell.Word.EndsWith("in the query", StringComparison.Ordinal) || cell.Word.StartsWith("serves no query", StringComparison.Ordinal));

    private static bool IsOnesOwn(ValueGrid.Column column) => column.Store is "mood" or "pair";

    private static bool HasNoEquality(string store) => store is "json" or "json[]" or "xml" or "jsonpath" or "lquery" or "ltxtquery" or "point" or "line" or "box" or "path" or "polygon" or "point[]" or "pair";

    // A jsonb without its blanks, a jsonpath with its quotes, a citext, a character(n) with blanks behind, an address of six bytes in eight, a range of days or integers, which ends before its end, and a multirange, whose ranges are one where they meet.
    private static bool HasItsOwnEquality(ValueGrid.Column column)
        => column.Store is "jsonb" or "jsonpath" or "citext" or "citext[]" or "character(5)" or "macaddr8" or "int4range" or "int8range" or "daterange" or "daterange[]" or "int4multirange" or "int8multirange" or "datemultirange" or "nummultirange" or "tsmultirange" or "tstzmultirange";

    // The day of a moment or its time, a microsecond, a cent and the 63 bytes of a name.
    private static bool IsCut(ValueGrid.Column column, object? value) => value switch
    {
        DateTime moment when column.Store is "date" => moment.TimeOfDay != TimeSpan.Zero,
        DateTime moment                             => moment.Ticks % 10 != 0,
        DateTimeOffset moment                       => moment.Ticks % 10 != 0 || column.Store is "time with time zone" && moment.Year != 1,
        TimeOnly time                               => time.Ticks % 10 != 0,
        TimeSpan span                               => span.Ticks % 10 != 0,
        decimal amount when column.Store is "money" => decimal.Round(amount, 2) != amount || amount > 92233720368547758.07m,
        string text when column.Store is "name"     => text.Length > 63,
        NpgsqlRange<DateTime> range                 => range.UpperBound.Ticks % 10 != 0,
        NpgsqlRange<DateTime>[] ranges              => ranges.Any(range => IsCut(column, range)),
        _                                           => false,
    };

    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// <c>ValueGrid.txt</c> has the text of each cell, or what refuses it. A text that moves is asked of the server by
    /// <c>ValueGridLiveTests</c>, and with <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    public void The_text_of_each_cell_is_the_one_the_server_was_asked_about()
        => ValueGrid.HoldFile(PgValueGrid.WrittenPath, ValueGrid.WriteAll(PgValueGrid.Instance, PgValueGrid.Columns.Value), "The package", TestContext.WriteLine);

    /// <summary>
    /// Every cell the server rejects or reads otherwise than C# is on <see cref="Known" />, once, and nothing is on it that no cell needs.
    /// </summary>
    [TestMethod]
    public void Every_cell_that_is_not_right_is_on_the_list_with_its_issue()
        => ValueGrid.HoldTo(Known, [.. TakenGrid.Majors.SelectMany(major => ValueGrid.Read(PgValueGrid.JudgedPath(major)))], PgValueGrid.Columns.Value, TestContext.WriteLine);

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(PgValueGrid.Mapped.Value, PgValueGrid.Columns.Value, PgValueGrid.Aliases, PgValueGrid.LeftOut, PgValueGrid.Unfaceted);
}
