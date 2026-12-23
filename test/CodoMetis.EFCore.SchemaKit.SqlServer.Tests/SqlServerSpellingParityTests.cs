using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The package's spelling against the queries of EF Core's SQL Server provider (issue 379): an
/// index serves a query whose condition is written as the index's, so each construct has to be
/// the text the provider's <c>ToQueryString()</c> has for the same lambda. Without a server;
/// <c>SqlServerSpellingLiveTests</c> runs the same rows on SQL Server 2022.
/// </summary>
[TestClass]
public sealed class SqlServerSpellingParityTests
{
    private const string TrueIsCompared =
        "The kernel keeps the comparison it was given, [Bool] <> CAST(1 AS bit), and EF Core's query compares with what false is. The same rows.";

    private const string NarrowInteger =
        "The compiler compares a short or a byte as an int, so the value on the right is an int, and the kernel hands the spelling that int: "
        + "6 where EF Core's query, which reads the type off the left side, has CAST(6 AS smallint). One number, and no column is compared.";

    private const string NarrowBesideWide =
        "The query casts the int and has ISNULL. The kernel leaves the cast out beside a column of the wider type, as it is stored for every provider, "
        + "so the operands are of two types and the package writes COALESCE, whose type is the wider one.";

    private const string StatedAsItIs =
        "HasColumnType(\"nvarchar(max)\") on a string says what the column is anyway. EF Core compares the mapping objects, finds another one and writes COALESCE; "
        + "the package compares the store types and writes ISNULL. Of two texts without a length the two are one value.";

    /// <summary>
    /// The rows both sides write, differently, each with its reason. A waiver nothing needs
    /// fails, so the list cannot outlive what it excuses. None is a difference of the spelling:
    /// each is a rule of the kernel's translator, which is every provider's.
    /// </summary>
    internal static readonly Dictionary<string, string> Waivers = new()
    {
        ["condition: (x.Bool != True)"] = TrueIsCompared,
        ["condition: Not((x.Bool == True))"] = TrueIsCompared,
        ["condition: (Convert((x.NShort ?? 5), Int32) == 6)"] = NarrowInteger,
        ["condition: (Convert((x.NByte ?? 5), Int32) == 6)"] = NarrowInteger,
        ["value: (x.Stated ?? \"none\")"] = StatedAsItIs,
        ["value: (Convert(x.NInt, Nullable`1) ?? x.Long)"] = NarrowBesideWide,
    };

    private const string CharIsConverted =
        "EF Core's SQL Server provider stores a char through a converter, as a string of one character. A value beside such a property that is not "
        + "compared with the property itself is refused when the model is finalized (issue 338): nothing writes it as the column stores it.";

    /// <summary>The rows the kernel refuses on this provider, each with its reason; one that is taken after all fails.</summary>
    internal static readonly Dictionary<string, string> Refused = new()
    {
        ["condition: ((x.Str + Convert(x.Chr, Object)) == \"ab\")"] = CharIsConverted,
        ["condition: (Convert((x.NChr ?? A), Int32) == 66)"] = CharIsConverted,
    };

    [TestMethod]
    public void Every_row_is_the_expression_EF_Core_writes_for_the_same_lambda()
    {
        var results = SpellingSweep.Results;

        // The premise: the catalogue is not empty, and nearly all of it is written by both sides.
        Assert.IsGreaterThan(100, results.Count, $"Only {results.Count} rows.");
        Assert.IsGreaterThan(results.Count - 10, results.Count(result => result.Agree), "Few rows agree.");

        var differ = results.Where(result => result.Differ && !Waivers.ContainsKey(result.Case.Id)).ToList();
        Assert.IsEmpty(differ, $"{differ.Count} of {results.Count} rows differ from EF Core's query:\n" + string.Join("\n", differ));

        var refused = results.Where(result => result.Refused is not null && !Refused.ContainsKey(result.Case.Id)).ToList();
        Assert.IsEmpty(refused, $"{refused.Count} rows are refused:\n" + string.Join("\n", refused));

        var unneeded = Waivers.Keys.Where(id => results.SingleOrDefault(result => result.Case.Id == id) is not { Differ: true })
            .Concat(Refused.Keys.Where(id => results.SingleOrDefault(result => result.Case.Id == id) is not { Refused: not null }))
            .ToList();
        Assert.IsEmpty(unneeded, "These waivers excuse nothing: " + string.Join("; ", unneeded));
    }

    [TestMethod]
    public void Every_construct_of_the_spelling_has_a_row_that_agrees()
    {
        var held = SpellingSweep.Results.Where(result => result.Agree).SelectMany(result => result.Case.Constructs).ToHashSet();
        var missing = SpellingSweep.Constructs().Where(construct => !held.Contains(construct)).ToList();

        Assert.IsEmpty(missing, "No row that agrees with EF Core's query holds: " + string.Join(", ", missing));
    }

    /// <summary>
    /// Two operands EF Core's query is no oracle for (#535): a narrower column that is written without
    /// a cast is of the type its SQL has, since <c>ISNULL([NInt], [Long])</c> is an int and fails for
    /// a number that is none; and of SQL written by hand nobody knows how it is stored.
    /// </summary>
    [TestMethod]
    public void An_operand_that_may_be_another_type_than_the_first_is_not_put_behind_ISNULL()
    {
        Assert.AreEqual("COALESCE([NInt], [Long])", Spelled.Value<SweptRow>((Expression<Func<SweptRow, long>>)(x => (long?)x.NInt ?? x.Long), SpellingSweep.Configure));
        Assert.AreEqual("ISNULL(CAST([NInt] AS bigint), CAST([Int] AS bigint))", Spelled.Value<SweptRow>((Expression<Func<SweptRow, long>>)(x => (long?)x.NInt ?? x.Int), SpellingSweep.Configure));
        Assert.AreEqual("COALESCE((LEFT([Str], 2)), N'none')", Spelled.Value<SweptRow>((Expression<Func<SweptRow, string>>)(x => Sql.Raw<string?>("LEFT({Str}, 2)") ?? "none"), SpellingSweep.Configure));
        Assert.AreEqual("[Str] + COALESCE((LEFT([Str], 2)), N'')", Spelled.Value<SweptRow>((Expression<Func<SweptRow, string>>)(x => x.Str + Sql.Raw<string?>("LEFT({Str}, 2)")), SpellingSweep.Configure));
    }

    // ── The literals ──

    private static string Mapped(object value)
    {
        using var context = SpellingSweep.Context();
        return context.GetService<IRelationalTypeMappingSource>().FindMapping(value.GetType())!.GenerateSqlLiteral(value);
    }

    /// <summary>
    /// Each literal of the spelling is the one the provider's own mapping writes for the value,
    /// which is what its queries hold: a number that says its type, a decimal with its
    /// fraction, a double with seventeen digits and an exponent, a float as a real.
    /// </summary>
    [TestMethod]
    public void Each_literal_is_the_one_the_providers_mapping_writes()
    {
        object[] values =
        [
            "a", "", "it's", "{x} and 'y'", "ü€ 語",
            true, false,
            'A', '\'',
            5, -5, 0, int.MinValue, int.MaxValue,
            5L, -5L, long.MinValue, long.MaxValue,
            (short)5, (short)-5, short.MinValue,
            (byte)5, byte.MaxValue,
            5m, 5.5m, -3.25m, 0.001m, 79228162514264337593543950335m, 1.0m,
            5d, 5.5, 0.1, -1e-7, 1e30, 1d / 3, double.MaxValue, double.Epsilon,
            5f, 5.5f, 0.1f, -1e-7f, 1e30f, float.MaxValue,
        ];

        foreach (var value in values)
            Assert.AreEqual(Mapped(value), SqlServerSchema.Spelling.Literal(value), $"{value.GetType().Name} {value}");

        // Every type the spelling says it writes has a value above.
        CollectionAssert.AreEquivalent(SqlServerSchema.Spelling.LiteralTypes.ToList(), values.Select(value => value.GetType()).Distinct().ToList());
    }

    /// <summary>
    /// A string is one literal to the spelling and to the dialect, which writes the literals of
    /// DDL (#343): a JSON path, the constant a filtered index's statement is put in.
    /// </summary>
    [TestMethod]
    public void A_string_is_one_literal_to_the_spelling_and_to_the_dialect()
    {
        using var context = Contexts.Of<Models.Bare>();

        foreach (var text in new[] { "a", "", "it's", "{x}", "ü€ 語", "N'x'" })
            Assert.AreEqual(context.Dialect().Literal(text).ToString(), SqlServerSchema.Spelling.Literal(text), text);
    }

    /// <summary>
    /// A record: for a text with a line break the provider's mapping writes a <c>CONCAT</c> of
    /// the lines and <c>NCHAR</c>, and the spelling one constant with the break in it. The two
    /// are one value to the server
    /// (<c>A_text_with_a_line_break_is_one_value_however_it_is_written</c>). No filter has
    /// either: a value compared with a property is the mapping's, and its <c>CONCAT</c> is a
    /// function, which a filter takes none of (Msg 10735), refused at the diff.
    /// </summary>
    [TestMethod]
    public void A_text_with_a_line_break_is_a_CONCAT_to_the_mapping_and_one_constant_to_the_spelling()
    {
        Assert.AreEqual("N'a\nb'", SqlServerSchema.Spelling.Literal("a\nb"));
        Assert.AreEqual("CONCAT(CAST(N'a' AS nvarchar(max)), nchar(10), N'b')", Mapped("a\nb"));

        using var context = Tickets.Declaring(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Title == "a\nb", name: "IX_filtered")]);
        _ = context.Model;
        StringAssert.Contains(context.RefusedBothWays().Message, "'CONCAT' is nothing a filter has there");
    }

    /// <summary>SQL Server's float is finite: a NaN and an infinity have no literal, and are refused where the lambda is written.</summary>
    [TestMethod]
    public void A_value_that_is_not_finite_has_no_literal()
    {
        foreach (var value in new object[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, float.NaN, float.PositiveInfinity })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Spelling.Literal(value)).Message, "SQL Server has no number for");

        var nan = double.NaN;
        Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Where<SweptRow>(x => (x.NDouble ?? nan) > 1));
        Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Where<SweptRow>(x => x.Double == nan));
        Assert.ThrowsExactly<NotSupportedException>(() => SqlServerSchema.Where<SweptRow>(x => x.Double != double.NaN));
    }

    /// <summary>
    /// A null handed to a function of the spelling is refused where the lambda is written (#228),
    /// on this spelling as on PostgreSQL's: <c>REPLACE</c> is NULL when an input is, so the
    /// expression was NULL for every row, where C# takes a null newValue for an empty string and
    /// throws for a null oldValue. Through the contract a package writes against, for a value and
    /// a condition; without a null each is what it was. The server's word on <c>REPLACE</c> is
    /// <c>SqlServerSpellingLiveTests</c>'.
    /// </summary>
    [TestMethod]
    public void A_null_handed_to_a_function_of_the_spelling_is_refused()
    {
        var row = new SweptRow { Str = "axa" };
        Assert.AreEqual("aa", ((Expression<Func<SweptRow, string>>)(x => x.Str.Replace("x", null))).Compile()(row), "The premise: C# takes a null newValue for an empty one.");

        string? none = null;
        LambdaExpression[] values =
        [
            (Expression<Func<SweptRow, string>>)(x => x.Str.Replace("x", null)),
            (Expression<Func<SweptRow, string>>)(x => x.Str.Replace(null!, "b")),
            (Expression<Func<SweptRow, string>>)(x => x.NStr!.Replace("x", none)),
        ];

        foreach (var value in values)
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => KeyTarget.Of(value, SqlServerSchema.Spelling)).Message, "hands null to String.Replace", value.ToString());

        StringAssert.Contains(
            Assert.ThrowsExactly<NotSupportedException>(() => Predicate.Of<SweptRow>(x => x.Str.Replace("x", null) == "aa", SqlServerSchema.Spelling)).Message,
            "hands null to String.Replace as its argument 'newValue'");

        Assert.AreEqual("REPLACE([Str], N'x', N'')", Spelled.Value<SweptRow>((Expression<Func<SweptRow, string>>)(x => x.Str.Replace("x", "")), SpellingSweep.Configure));
        Assert.AreEqual("REPLACE([Str], N'x', N'') = N'aa'", Spelled.Condition<SweptRow>(x => x.Str.Replace("x", "") == "aa", SpellingSweep.Configure));
    }
}
