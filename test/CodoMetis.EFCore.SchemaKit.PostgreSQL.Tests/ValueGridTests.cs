using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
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
    private static readonly ValueGrid.Known[] Known = ValueGrid.Known.WithRefused(
    [
        // A value beside the column.
        new("an amount of money in the condition of an index", "#689", (cell, column, value) => column.Store is "money" && value is decimal && cell.Code is "42P17"),
        new("a transaction's id or a command's has no order", "#560", (cell, column, _) => column.Store is "xid" or "cid" && (cell.Operator is "<" or ">" && cell.Code is "42883" || cell.IsKey && cell.Code is "42704")),
        new("a command's id has an equality and no operator for the opposite", "#560", (cell, column, _) => column.Store is "cid" && cell.Operator is "!=" && cell.Code is "42883"),
        // PostgreSQL compares an xid with an integer and casts no integer to one, and the literal is asked by a cast.
        new("an integer beside an xid is no xid by itself", "TransactionIdLiteralTests", (cell, column, value) => column.Store is "xid" && cell.IsLiteral && value is <= (uint)int.MaxValue && cell.Code is "42846"),
        new("a value the type of the column does not read", "#699", (cell, _, value) => value is string or string[] or PhysicalAddress && cell.Code is "22P02" or "42601" or "2200N"),
        new("the type has an equality of its own", Page, (cell, column, value) => HasItsOwnEquality(column) && !cell.IsJoined && cell.TakesMore),
        new("a jsonpath is read back with quotes around its names", Page, (cell, column, _) => column.Store is "jsonpath" && cell.IsLiteral && cell.TakesMore),
        new("one moment in two time zones is two times of day", Page, (cell, column, value) => (column.Store is "time with time zone" or "time(3) with time zone") && cell.DiffersIn(row => IsTheSameMoment(value, ValueOf(column, row)))),
        new("a type without an equality", "#560", (cell, column, _) => HasNoEquality(column.Store) && !cell.IsJoined && cell.Code is "42883" or "42704" or "0A000"),
        new("a NaN is equal to itself and above every number", Page, (cell, column, value) => column.Store is "real" or "double precision" && (IsNaN(value) ? cell.TakesMore || cell.Rows is { Found.Count: > 0, Wanted.Count: 0 } : cell.Rows is { Found.Count: > 0 } && cell.DiffersIn(row => IsNaN(ValueOf(column, row))))),
        // Refused without Sql.Unchecked, inside which each cell is.
        new("an enum type is ordered by its labels", Page, (cell, column, _) => column.Clr == typeof(ValueGrid.Priority) && cell.Operator is ("<" or ">") && cell.Rows is not null),
        new("a char is ordered by its collation", Page, (cell, column, _) => column.Clr == typeof(char) && cell.Operator is "<" or ">" && cell.Rows is { Found.Count: > 0 }),

        // The column beside another operand.
        new("the blanks behind a character(n) are lost", Page, (cell, column, _) => column.Store is "character(5)" && cell.IsJoined && cell.Rows is { Found.Count: > 0, Wanted.Count: 0 }),
        // What #673 leaves to the server: a type the package does not know, and a number in front of an ltree, which would be joined with a dot.
        new("a string of a type of one's own, or an ltree behind a number", "#673", (cell, column, _) => cell.IsJoined && (IsOnesOwn(column) && (cell.Code is "42883" || cell.Code is "22P02" && IsNullable(cell)) || column.Store is "ltree" && cell.Place.Contains("number + ", StringComparison.Ordinal) && cell.Code is "42883")),
        // Decided on 2026-12-26: refused in a condition, and a key keeps the text of EF Core's query, one the server rejects for both included.
        new("a literal that is no JSON beside a jsonb, in a key and in its query", "#688", (cell, column, _) => IsStringWithItsOwnOperator(column) && cell.IsJoined && cell.IsKey && cell.Word is "22P02, as the query is" && !IsNullable(cell)),
        // Refused without Sql.Unchecked, inside which each cell is, as EF Core's query has it: an array of no texts takes no text, and one that can be null no empty text.
        new("an array beside a text, in a key and in its query", "#756", (cell, column, _) => column.Store.EndsWith("[]", StringComparison.Ordinal) && cell.IsJoined && cell.IsKey && (cell.Word is "42883, as the query is" or "22P02, as the query is")),
        new("a key whose query EF Core writes otherwise", PackagePage, (cell, column, _) => cell.IsKey && cell.IsJoined && IsAnotherQuery(cell, column)),
        new("a text that no index holds", "#698", (cell, column, _) => !IsOnesOwn(column) && cell.IsJoined && cell.Code is "42P17"),
        new("the text of an enum or a composite type", "#673", (cell, column, _) => IsOnesOwn(column) && cell.IsJoined && cell.Code is "42P17"),
    ], "a number the column does not hold, of a pair that is refused by default", PgValueGrid.IsCut);

    /// <summary>What <c>docs/where-the-database-answers-otherwise.md</c> says to a consumer, each a record of <c>LambdaOverARowLiveTests</c>.</summary>
    private const string Page = "docs/where-the-database-answers-otherwise.md";

    /// <summary>What the package's page says of such a key: it is the text C# makes, and serves no query (#706, <c>ConcatenationStoreTypeLiveTests</c>).</summary>
    private const string PackagePage = "src/CodoMetis.EFCore.SchemaKit.PostgreSQL/README.md";

    private static object? ValueOf(ValueGrid.Column column, int row) => row <= column.Values.Count ? column.Values[row - 1] : null;

    private static bool IsTheSameMoment(object? left, object? right) => left is DateTimeOffset a && right is DateTimeOffset b && a == b && a.Offset != b.Offset;

    private static bool IsNaN(object? value) => value is float.NaN or double.NaN;

    /// <summary>The column that can be null, which is written with an empty text for a null.</summary>
    private static bool IsNullable(ValueGrid.Judged cell) => Regex.IsMatch(cell.Cell, @"\bC\b");

    private static bool IsStringWithItsOwnOperator(ValueGrid.Column column) => column.Store is "jsonb" or "ltree" && column.Clr == typeof(string);

    // What the servers' files say is joined as something else than a text, but for a string.
    private static bool HasItsOwnOperator(ValueGrid.Column column)
        => column.Store is "bytea" or "jsonb" or "bit(4)" or "bit varying(6)" or "bit varying" or "tsvector" or "tsquery" or "hstore" && column.Clr != typeof(string);

    // The key is C#'s text, and Npgsql gives the other operand the column's type: it leaves the null of the first out, writes that of
    // another as an empty value of the type, and joins two of the type before the text. A JsonElement it casts, and there the query is right.
    private static bool IsAnotherQuery(ValueGrid.Judged cell, ValueGrid.Column column)
        => (cell.Word.EndsWith("in the query", StringComparison.Ordinal) || cell.Word.StartsWith("serves no query", StringComparison.Ordinal)) && cell.Place["key ".Length..] switch
        {
            "C + text"                                                 => HasItsOwnOperator(column) && column.Clr != typeof(JsonElement) || column.Store is "bytea" or "macaddr" or "macaddr8" || column.Clr == typeof(IPAddress) || column.Clr == typeof(JsonDocument),
            // An ltree in front of a number was rejected until #673, and holds C#'s text since, where the query joins with a dot.
            "C + (number + text)" or "C + number" or "N + (number + text)" or "N + number" when column.Clr == typeof(string)
                                                                       => column.Store is "ltree" || column.Store is "xml" && IsNullable(cell),
            "text + C" or "C + (number + text)" or "(text + number) + C" => column.Store is "bytea" or "bit(4)" or "bit varying(6)" or "bit varying" or "tsvector" or "tsquery" or "hstore",
            "C + (C + text)" or "N + (N + text)"                       => column.Store is "bytea" or "bit(4)" or "bit varying(6)" or "tsvector" or "hstore",
            "number + (C + text)"                                      => column.Store is "bytea" or "bit(4)" or "bit varying(6)",
            "number + (N + text)"                                      => column.Store is "bytea",
            "\"1\" + (C + text)"                                       => column.Store is "bit(4)" or "bit varying(6)",
            _                                                          => false,
        };

    private static bool IsOnesOwn(ValueGrid.Column column) => column.Store is "mood" or "pair" || column.Clr.IsEnum;

    private static bool HasNoEquality(string store) => store is "json" or "json[]" or "xml" or "jsonpath" or "lquery" or "ltxtquery" or "point" or "line" or "box" or "path" or "polygon" or "point[]" or "pair";

    // A jsonb without its blanks, a citext, a character(n) with blanks behind, an address of six bytes in eight, a range of days or integers, which ends before its end, and a multirange, whose ranges are one where they meet.
    private static bool HasItsOwnEquality(ValueGrid.Column column)
        => column.Store is "jsonb" or "citext" or "citext[]" or "character(5)" or "macaddr8" or "int4range" or "int8range" or "daterange" or "daterange[]" or "int4multirange" or "int8multirange" or "datemultirange" or "nummultirange" or "tsmultirange" or "tstzmultirange";

    public TestContext TestContext { get; set; } = null!;

    /// <summary>
    /// <c>ValueGrid.txt</c> has the text of each cell, or what refuses it. A text that moves is asked of the server by
    /// <c>ValueGridLiveTests</c>, and with <c>SCHEMAKIT_WRITE_VALUE_GRID</c> set the file is written.
    /// </summary>
    [TestMethod]
    public void The_text_of_each_cell_is_the_one_the_server_was_asked_about()
        => ValueGrid.HoldFile(PgValueGrid.WrittenPath, ValueGrid.WriteAll(PgValueGrid.Instance, PgValueGrid.Columns.Value), "The package", TestContext.WriteLine);

    /// <summary>
    /// Every cell the server rejects or reads otherwise than C# is on <see cref="Known" />, once, and nothing is on it that no cell needs. An error nobody knows of is taken by no entry.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(Majors))]
    public void Every_cell_that_is_not_right_is_on_the_list_with_its_issue(int major)
        => ValueGrid.HoldTo(Known, PgValueGrid.JudgedPath(major), PgValueGrid.Instance, PgValueGrid.Columns.Value, TestContext.WriteLine);

    /// <summary>
    /// The pairs the package takes a value and an operand beside are the grid's, both ways (#715), and nobody edits the list
    /// without it: a new line of the list is a new column first, with both servers' word.
    /// </summary>
    [TestMethod]
    public void Each_pair_on_the_list_is_a_column_of_the_grid_and_each_column_is_on_it()
        => ValueGrid.HoldList([.. NpgsqlSpelling.MeasuredPairs], PgValueGrid.Columns.Value,
            column => PgValueGrid.IsOfItsOwn(column) ? null : PgKeyTypes.NameWithArrayOf(column.Store) ?? column.Store,
            ["numeric", "character varying", "character", "bit", "bit varying", "time without time zone", "time with time zone", "timestamp without time zone", "timestamp with time zone", "interval"],
            Known, [.. TakenGrid.Majors.Select(PgValueGrid.JudgedPath)], NpgsqlSpelling.ArrayOf);

    /// <summary>
    /// Without <c>Sql.Unchecked</c> a value beside a column is written as inside it where the pair is on the list, and refused
    /// where it is not: a type that is a consumer's own, and a column that does not hold what the C# type does.
    /// </summary>
    [TestMethod]
    public void A_pair_that_is_not_on_the_list_is_refused_without_the_marker()
    {
        var wrong = ValueGrid.HoldUnmarked(PgValueGrid.Instance, PgValueGrid.Columns.Value, column => column.Store is not ("mood" or "note" or "pair") && !PgValueGrid.IsCut(column),
            isNotJoined: column => column.Store.EndsWith("[]", StringComparison.Ordinal));
        Assert.AreEqual("", wrong);
    }

    /// <summary>
    /// A type in quotes or with its schema is the type of its bare name to every rule (#715): <c>ext.ltree</c>, <c>"jsonb"</c>. Npgsql knows it by the bare name
    /// alone, so a pair it maps in a way of its own there is on the list under that name and under no other.
    /// </summary>
    [TestMethod]
    [TestCategory("Nightly")]
    public void A_type_under_another_name_is_written_as_under_its_own_or_is_on_no_list()
        => ValueGrid.HoldNames(PgValueGrid.Instance, PgValueGrid.Columns.Value, PgValueGrid.OtherNames,
            (store, clr) => PgSchema.Spelling.IsMeasured(new SpelledOperand("\"C\"", clr, CanBeNull: false, HasDefaultStoreType: false, store)),
            store => "::" + (store.EndsWith("[]", StringComparison.Ordinal) ? store[..^2] : store));

    public static IEnumerable<object[]> Majors => TakenGrid.Majors.Select(major => new object[] { major });

    [TestMethod]
    public void Every_type_the_provider_maps_is_in_the_grid_or_left_out_with_a_reason()
        => ValueGrid.HoldToMappings(PgValueGrid.Mapped.Value, PgValueGrid.Columns.Value, PgValueGrid.Aliases, PgValueGrid.LeftOut, PgValueGrid.Unfaceted);

    /// <summary>What Npgsql maps by itself and nobody has asked the servers about, in the words of the page and the changelog. Each goes when it has a column (#767).</summary>
    private static readonly (string What, Func<Type, string, bool> Is, string Reason)[] NotMeasuredByDefault =
    [
        ("an array of a geometric type", (type, store) => store is "line[]" or "lseg[]" or "box[]" or "path[]" or "polygon[]" or "circle[]" or "cube[]" || store is "point[]" && HasNullableElements(type), "PostgreSQL compares some of them by their size, and an array by its elements."),
        ("an array of JSON", (_, store) => store is "jsonb[]", "Nobody has asked what a document in an array is equal to."),
        ("an array of networks or of addresses with one", (type, store) => store is "cidr[]" or "macaddr[]" || store is "inet[]" && ElementOf(type) != typeof(IPAddress), "Nobody has asked."),
        ("an array of bits, of a text search's documents, of places in the log, or of pairs", (_, store) => store is "bit varying[]" or "tsvector[]" or "pg_lsn[]" or "hstore[]", "Nobody has asked."),
        ("an ImmutableDictionary", (type, store) => store is "hstore" && type != typeof(Dictionary<string, string>), "It hands out its pairs in another order in each process, so a value of one is refused inside Sql.Unchecked too (#771, HashOrderTests)."),
        ("an array of ltree whose elements can be null", (type, store) => store is "ltree[]" && HasNullableElements(type), "Nobody has asked."),
        ("a collection EF Core does not track", (type, store) => store.EndsWith("[]", StringComparison.Ordinal) && !type.IsArray && !MappedByDefault.IsTracked(type, PgValueGrid.Instance.Context) && !IsAList(type), "A set, a queue, a stack or a linked list: EF Core throws before it saves a row with one."),
        ("a set or a queue of ranges", (type, store) => store.EndsWith("multirange", StringComparison.Ordinal) && !type.IsArray && !IsAList(type), "Npgsql throws for a value of one."),
        ("a multirange whose ranges can be null", (type, store) => store.EndsWith("multirange", StringComparison.Ordinal) && HasNullableElements(type), "PostgreSQL has none with a null."),
        ("a type of Npgsql's own that no model stores", (type, store) => store is "record" or "record[]" or "tid" or "tid[]" || type.Name is "NpgsqlCidr" || store is "tsquery" && type != typeof(NpgsqlTsQuery), "A row, the place of one, a part of a value, and an obsolete type."),
    ];

    private static Type? ElementOf(Type type) => type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments()[0] : null;

    // By what PostgreSQL's package reads as an array, which IsTracked is asked beside.
    private static bool IsAList(Type type) => NpgsqlSpelling.ArrayOf(type).IsArray;

    private static bool HasNullableElements(Type type) => ElementOf(type) is { } element && Nullable.GetUnderlyingType(element) is not null;

    /// <summary>
    /// A property with nothing configured is no pair a consumer thinks of: each C# type Npgsql maps by itself is taken without the marker, a list and an
    /// array of it too, or is one nobody has measured, with the reason. The store types Npgsql knows by name, which the grid is made of, have no array among them.
    /// </summary>
    [TestMethod]
    public void Every_type_the_provider_maps_by_itself_is_measured_or_is_on_a_list_with_its_reason()
    {
        using var context = PgValueGrid.Instance.Context(_ => { });
        var types = MappedByDefault.Of(context, typeof(NpgsqlBox).Assembly.GetExportedTypes().Concat(typeof(LTree).Assembly.GetExportedTypes()).Concat([typeof(ValueGrid.Priority), typeof(ValueGrid.Level), .. PgValueGrid.Mapped.Value.Values.SelectMany(mapped => mapped)]));
        var refused = MappedByDefault.Refused(types, PgValueGrid.Instance.Context, asKey: true, (row, key) => row.DeclarePostgresUnchecked([new PgIndex.BTree([new BTreeKey(KeyTarget.Of(key, PgSchema.Spelling))]) { Name = "o1" }]));
        MappedByDefault.Hold(types, refused, NotMeasuredByDefault);
    }
}
