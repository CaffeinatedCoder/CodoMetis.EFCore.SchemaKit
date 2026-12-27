using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer (#31) against the translator: a row the analyzer reports is one the translator
/// refuses where the lambda is written, and a row the translator refuses there is one it reports,
/// for every refusal the translator has at the call. Over every row of the parity sweep, and over
/// rows of the refusals the sweep has few or none of: the sweep crosses the translator's tables,
/// so every conversion it writes is one the table takes.
/// </summary>
/// <remarks>
/// The translator is asked as the call asks it, through <see cref="UnboundLambda" /> and with the C#
/// types' facts (<see cref="TranslationFacts.OfTheTypes" />): what only the model refuses when it is
/// finalized is no compile-time fact. Each row set is compiled without overflow checks and with them.
/// </remarks>
[TestClass]
public sealed class DeclarationLambdaAnalyzerTests
{
    private sealed record Row(ParityKind Kind, string Lambda, string Captures = "");

    /// <summary>Conversions and enums, from <c>LambdaTranslatorTests</c>' cases: refused and taken, side by side.</summary>
    private static readonly Row[] ConversionRows =
    [
        new(ParityKind.Filter, "x => x.Count > 2.5"),
        new(ParityKind.Filter, "x => (int)x.Amount == 2"),
        new(ParityKind.Filter, "x => (float)x.Count == 16777216f"),
        new(ParityKind.Filter, "x => (decimal)x.Count == 5m"),
        new(ParityKind.Filter, "x => x.Count == (int)x.Amount"),
        new(ParityKind.Filter, "x => (long)x.Count == 5L"),
        new(ParityKind.Filter, "x => checked((long)x.Count) == 5L"),
        new(ParityKind.Filter, "x => x.Small == 5"),
        new(ParityKind.Filter, "x => x.Grade == 'A'"),
        new(ParityKind.Filter, "x => x.NCount.Value == 5"),
        new(ParityKind.Filter, "x => (long?)x.NCount == 5L"),
        new(ParityKind.Filter, "x => x.NCount == limit", "int? limit = 3;"),
        new(ParityKind.Expression, "x => x.NCount ?? x.Amount"),
        new(ParityKind.Expression, "x => x.NCount ?? x.Count"),
        new(ParityKind.Expression, "x => (object)x.Count"),
        new(ParityKind.Filter, "x => x.Status == Status.Final"),
        new(ParityKind.Filter, "x => Status.Final != x.Status"),
        new(ParityKind.Filter, "x => x.NStatus == Status.Final"),
        new(ParityKind.Filter, "x => x.NStatus.Value == Status.Final"),
        new(ParityKind.Filter, "x => (int)x.Status == 1"),
        new(ParityKind.Filter, "x => (long)x.Status == 1L"),
        new(ParityKind.Filter, "x => (long)x.Status == 4294967297L"),
        new(ParityKind.Filter, "x => unchecked((byte)x.Status) == 1"),
        new(ParityKind.Filter, "x => (Size)x.Status == Size.Big"),
        new(ParityKind.Filter, "x => (int)x.Size > -1"),
        new(ParityKind.Filter, "x => (int)x.Size < 256"),
        new(ParityKind.Filter, "x => (int)x.Size <= 255"),
        new(ParityKind.Filter, "x => x.Status == x.Other"),
        new(ParityKind.Filter, "x => x.Status == wanted", "Status wanted = Status.Final;"),

        // A value under a cast is the value C# makes of it, and no enum (#602).
        new(ParityKind.Filter, "x => x.Count == (int)Status.Final"),
        new(ParityKind.Filter, "x => x.Count == (int)wanted", "Status wanted = Status.Final;"),
        new(ParityKind.Filter, "x => (x.NCount ?? 0) == (int)Status.Final"),
        new(ParityKind.Filter, "x => (int?)x.Size == 300"),
        new(ParityKind.Filter, "x => (long?)x.Size == 300"),
        new(ParityKind.Filter, "x => (int)x.Size == (int)Wide.Far"),
        new(ParityKind.Filter, "x => (int?)x.Size == 200"),
    ];

    /// <summary>Methods, operators, members, literals, chars and SQL by hand: refused and taken, side by side.</summary>
    private static readonly Row[] ShapeRows =
    [
        new(ParityKind.Expression, "x => x.Str.ToLower()"),
        new(ParityKind.Expression, "x => x.Str.Substring(1, 2)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace('a', 'b')"),
        new(ParityKind.Expression, "x => x.Str.ToLowerInvariant()"),
        new(ParityKind.Filter, "x => x.Str.StartsWith(\"a\")"),
        new(ParityKind.Filter, "x => string.IsNullOrEmpty(x.Str)"),
        new(ParityKind.Filter, "x => x.Str.Length > 3"),
        new(ParityKind.Expression, "x => x.Count.ToString()"),
        new(ParityKind.Expression, "x => x.Str + x.Count"),
        new(ParityKind.Expression, "x => x.Count + 1"),
        new(ParityKind.Expression, "x => -x.Count"),
        new(ParityKind.Filter, "x => (x.Count & 1) == 1"),
        new(ParityKind.Filter, "x => x.Flag & x.Other"),
        new(ParityKind.Filter, "x => !x.Flag || x.Count == 2"),
        new(ParityKind.Expression, "x => x.Flag ? \"y\" : \"n\""),
        new(ParityKind.Filter, "x => x.Count == limit + 1", "int limit = 3;"),
        new(ParityKind.Filter, "x => x.Date.Year > 2020"),
        new(ParityKind.Filter, "x => x.NDate.Value.Year > 2020"),
        new(ParityKind.Filter, "x => x.NDate.HasValue"),
        new(ParityKind.Filter, "x => x.NDate.Value > when", "DateTime when = new DateTime(2026, 1, 1);"),
        new(ParityKind.Filter, "x => x.Date > new DateTime(2026, 1, 1)"),
        new(ParityKind.Filter, "x => x.Guid == id", "Guid id = Guid.Empty;"),
        new(ParityKind.Expression, "x => x.NGuid ?? Guid.Empty"),
        new(ParityKind.Expression, "x => x.NCount ?? 5"),
        new(ParityKind.Filter, "x => x.Tags.Length > 1"),
        new(ParityKind.Filter, "x => x.Chr == 'A'"),
        new(ParityKind.Filter, "x => x.Chr == 65"),
        new(ParityKind.Filter, "x => x.Chr == 70000"),
        new(ParityKind.Filter, "x => x.Chr > -1"),
        new(ParityKind.Filter, "x => x.NChr == 65"),
        new(ParityKind.Filter, "x => x.NChr == 70000"),
        new(ParityKind.Filter, "x => x.NChr == (short)-1"),
        new(ParityKind.Filter, "x => +x.Chr == 70000"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Count} > 1\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(x.Str)"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\" \")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Str} = '\\\\'a'\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Str} = $$a$$\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"Str = $$a$$\")"),

        // A name with an apostrophe: read, and not read where it can be the start of a literal (#558).
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"[it's] <> '{Str}'\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"[it's] <> '{Str}' OR [it's] IS NULL\")"),

        // The same two spellings in a comment are no literal (#547), and behind one they are.
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Str} = 'a' -- costs $$\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Str} = 'a' /* c:\\\\' */\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"/* one /* in */ $$ */ {Str} = 'a'\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"/* c */ {Str} = $$a$$\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Str} = $$-- a$$\")"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"\\uFDD0\")"),
        new(ParityKind.Filter, "x => x.Count > 1 && Sql.Raw<bool>(\"{Str} IS NULL\")"),
        new(ParityKind.Filter, "x => x.NFlag ?? true"),
        new(ParityKind.Filter, "x => x.Count > 1 && !(x.NFlag ?? false)"),
        new(ParityKind.Filter, "x => (x.NFlag ?? true) == true"),
        new(ParityKind.Expression, "x => x.NFlag ?? true"),

        // A property of a derived type that shares the table (#85): a cast or `as` to the derived
        // class is a step of the path, read for a member; not read for a member, it is a
        // conversion, refused as before.
        new(ParityKind.Expression, "x => ((ThingPlus)x).Extra"),
        new(ParityKind.Expression, "x => (x as ThingPlus)!.Extra"),
        new(ParityKind.Expression, "x => ((ThingPlus)x).Note!.ToLower()"),
        new(ParityKind.Expression, "x => (long)((ThingPlus)x).Extra"),
        new(ParityKind.Filter, "x => ((ThingPlus)x).Extra != 5"),
        new(ParityKind.Filter, "x => ((ThingPlus)x).Note == null && x.Count > 1"),
        new(ParityKind.Filter, "x => (x as ThingPlus)!.Extra > x.Count"),
        new(ParityKind.Filter, "x => (ThingPlus)x == null"),
        new(ParityKind.Filter, "x => (x as ThingPlus) == null"),
    ];

    private const string ShapeModel =
        "public interface IThing { int Count { get; } } public sealed class ThingPlus : Thing { public int Extra { get; set; } public string? Note { get; set; } } "
        + "public class Thing : IThing { public int Count { get; set; } public int? NCount { get; set; } public string Str { get; set; } = \"\"; "
        + "public bool Flag { get; set; } public bool Other { get; set; } public bool? NFlag { get; set; } public DateTime Date { get; set; } public DateTime? NDate { get; set; } "
        + "public Guid Guid { get; set; } public Guid? NGuid { get; set; } public int[] Tags { get; set; } = []; public char Chr { get; set; } public char? NChr { get; set; } }";

    [TestMethod]
    [DataRow(false, DisplayName = "Methods, operators, members, literals and SQL by hand, without overflow checks")]
    [DataRow(true, DisplayName = "Methods, operators, members, literals and SQL by hand, with overflow checks")]
    public async Task A_shape_row_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        var (verdicts, disagreements) = await Compare(ShapeRows, "Thing", ShapeModel, overflowChecks);

        Assert.IsGreaterThan(10, verdicts.Count(v => v.Refused), "Too few rows are refused for the comparison to say anything.");
        Assert.IsGreaterThan(10, verdicts.Count(v => !v.Refused), "Too few rows are taken for the comparison to say anything.");
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    private const string ConversionModel =
        "public enum Status { Draft, Final } public enum Size : byte { Small, Big } public enum Wide { Near, Far = 300 } "
        + "public sealed class Doc { public int Count { get; set; } public decimal Amount { get; set; } public short Small { get; set; } "
        + "public char Grade { get; set; } public int? NCount { get; set; } public Status Status { get; set; } public Status Other { get; set; } "
        + "public Status? NStatus { get; set; } public Size Size { get; set; } }";

    [TestMethod]
    [DataRow(false, DisplayName = "Conversions and enums, without overflow checks")]
    [DataRow(true, DisplayName = "Conversions and enums, with overflow checks")]
    public async Task A_conversion_or_enum_row_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        var (verdicts, disagreements) = await Compare(ConversionRows, "Doc", ConversionModel, overflowChecks);

        // The premise: both kinds of row are here, so a test that agrees agrees on something.
        Assert.IsGreaterThan(5, verdicts.Count(v => v.Refused), "Too few rows are refused for the comparison to say anything.");
        Assert.IsGreaterThan(5, verdicts.Count(v => !v.Refused), "Too few rows are taken for the comparison to say anything.");
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "The sweep's rows, without overflow checks")]
    [DataRow(true, DisplayName = "The sweep's rows, with overflow checks")]
    public async Task A_row_of_the_sweep_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        var compiled = ParitySweep.Results.Where(r => r.Lambda is not null).Select(r => r.Case.Id).ToHashSet();
        var rows = ParityCatalogue.Build().Where(c => compiled.Contains(c.Id)).DistinctBy(c => c.Id)
                                  .Select(c => new Row(c.Kind, c.Lambda, c.Captures)).ToList();

        var (verdicts, disagreements) = await Compare(rows, nameof(ParityRow), "", overflowChecks);

        Assert.IsGreaterThan(1000, verdicts.Count, "The sweep compiled almost no rows.");
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    /// <summary>
    /// A value beside no column: the spelling writes it, of the types it has a literal of, and
    /// the two spellings do not have the same. SQL Server's has none for the unsigned types and
    /// the signed byte, whose columns its provider stores through a converter.
    /// </summary>
    private static readonly Row[] LiteralRows =
    [
        new(ParityKind.Expression, "x => x.NInt ?? c", "int c = 5;"),
        new(ParityKind.Expression, "x => x.NLong ?? c", "long c = 5L;"),
        new(ParityKind.Expression, "x => x.NUShort ?? c", "ushort c = 5;"),
        new(ParityKind.Expression, "x => x.NUInt ?? c", "uint c = 5u;"),
        new(ParityKind.Expression, "x => x.NULong ?? c", "ulong c = 5ul;"),
        new(ParityKind.Expression, "x => x.NSByte ?? c", "sbyte c = 5;"),
        new(ParityKind.Expression, "x => x.NGuid ?? c", "Guid c = Guid.Empty;"),
        new(ParityKind.Expression, "x => x.NDate ?? c", "DateTime c = new DateTime(2026, 1, 1);"),
        // #410: a value boxed into a concatenation is judged as the value it is, and an enum
        // beside no column has no literal; compared with a property, the mapping writes it.
        new(ParityKind.Expression, "x => x.Str + c", "Guid c = Guid.Empty;"),
        new(ParityKind.Expression, "x => x.Str + c", "ushort c = 5;"),
        new(ParityKind.Expression, "x => x.Str + c", "int c = 5;"),
        new(ParityKind.Expression, "x => x.Str + c", "int? c = 5;"),
        new(ParityKind.Expression, "x => x.NEnum ?? d", "DayOfWeek d = DayOfWeek.Monday;"),
        new(ParityKind.Filter, "x => x.NEnum == d", "DayOfWeek d = DayOfWeek.Monday;"),
        new(ParityKind.Filter, "x => x.Day == d", "DayOfWeek d = DayOfWeek.Monday;"),
    ];

    private const string LiteralModel =
        "public sealed class Valued { public int? NInt { get; set; } public long? NLong { get; set; } public ushort? NUShort { get; set; } public uint? NUInt { get; set; } "
        + "public ulong? NULong { get; set; } public sbyte? NSByte { get; set; } public Guid? NGuid { get; set; } public DateTime? NDate { get; set; } "
        + "public string Str { get; set; } = \"\"; public DayOfWeek? NEnum { get; set; } public DayOfWeek Day { get; set; } }";

    /// <summary>
    /// The same agreement under SQL Server's spelling (#379), whose tables the analyzer carries
    /// as <c>Tables/Spelling.SqlServer.txt</c>: every row set above, reported exactly when the
    /// translator refuses the row with that spelling. And the two spellings are two: the rows of
    /// a value beside no column are not refused alike under both.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Under SQL Server's spelling, without overflow checks")]
    [DataRow(true, DisplayName = "Under SQL Server's spelling, with overflow checks")]
    public async Task Under_SQL_Servers_spelling_a_row_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        var sqlServer = CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling;

        foreach (var (rows, entity, model) in new[] { (ShapeRows, "Thing", ShapeModel), (ConversionRows, "Doc", ConversionModel), (LiteralRows, "Valued", LiteralModel) })
        {
            var (verdicts, disagreements) = await Compare(rows, entity, model, overflowChecks, sqlServer);

            Assert.IsGreaterThan(2, verdicts.Count(v => v.Refused), "Too few rows are refused for the comparison to say anything.");
            Assert.IsGreaterThan(1, verdicts.Count(v => !v.Refused), "Too few rows are taken for the comparison to say anything.");
            Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
        }

        var (underSqlServer, _) = await Compare(LiteralRows, "Valued", LiteralModel, overflowChecks, sqlServer);
        var (underPostgres, none) = await Compare(LiteralRows, "Valued", LiteralModel, overflowChecks, Shipped.Spelling);

        Assert.IsEmpty(none, string.Join("\n", none));
        CollectionAssert.AreEqual(
            new[] { "ushort c = 5;", "uint c = 5u;", "ulong c = 5ul;", "sbyte c = 5;", "ushort c = 5;" },
            underSqlServer.Zip(underPostgres).Where(pair => pair.First.Refused && !pair.Second.Refused).Select(pair => pair.First.Row.Captures).ToList(),
            "The rows SQL Server's spelling refuses and PostgreSQL's takes.");
    }

    /// <summary>
    /// A package outside this repository marks its lambdas with a marker of its own, in a
    /// namespace of its own (#426): the analyzer takes the attribute by its name. Every row set
    /// above, under both spellings, with the marker in a namespace that is not SchemaKit's, is
    /// reported exactly when the translator refuses the row.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Under a marker in another package's namespace, without overflow checks")]
    [DataRow(true, DisplayName = "Under a marker in another package's namespace, with overflow checks")]
    public async Task Under_a_marker_in_another_packages_namespace_a_row_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        foreach (var spelling in new[] { Shipped.Spelling, CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling })
        foreach (var (rows, entity, model) in new[] { (ShapeRows, "Thing", ShapeModel), (ConversionRows, "Doc", ConversionModel), (LiteralRows, "Valued", LiteralModel) })
        {
            var (verdicts, disagreements) = await Compare(rows, entity, model, overflowChecks, spelling, ForeignNamespace);

            Assert.IsGreaterThan(2, verdicts.Count(v => v.Refused), "Too few rows are refused for the comparison to say anything.");
            Assert.IsGreaterThan(1, verdicts.Count(v => !v.Refused), "Too few rows are taken for the comparison to say anything.");
            Assert.IsEmpty(disagreements, $"Under {spelling.Provider}'s spelling:\n" + string.Join("\n", disagreements));
        }
    }

    private const string ForeignNamespace = "Elsewhere.Satellite.Internal";

    /// <summary>
    /// A null handed to a method of the spelling (#228), in each form the code decides, beside
    /// what is taken: a value that is no null, a concatenation and a <c>??</c> with a null, which
    /// are no methods of the table, and a column that can be null.
    /// </summary>
    private static readonly Row[] NullRows =
    [
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", null)"),
        new(ParityKind.Expression, "x => x.Str.Replace(null!, \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", default(string))"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", default)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", (string?)null)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", n)", "const string? n = null;"),
        new(ParityKind.Expression, "x => n!.Replace(x.Str, \"b\")", "const string? n = null;"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", null).ToLower()"),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", null) == \"b\""),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", null) == null"),
        new(ParityKind.Filter, "x => !(x.Other!.Replace(\"a\", null) != \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", \"\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", n)", "const string n = \"\";"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", null + \"\")"),
        new(ParityKind.Expression, "x => x.Str.Substring(1, 2)"),
        new(ParityKind.Expression, "x => x.Str + null"),
        new(ParityKind.Expression, "x => x.Other ?? null"),
        new(ParityKind.Filter, "x => x.Other == null"),
    ];

    /// <summary>
    /// A property that can be null in the place of a null (#550): refused, unless it is given a
    /// value or a null test in front has settled it, in each shape that settles one and that does not.
    /// </summary>
    private static readonly Row[] NullableRows =
    [
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other)"),
        new(ParityKind.Expression, "x => x.Str.Replace(x.Other!, \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other!.ToLower())"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other ?? x.Third)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other ?? \"\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other + \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Other ?? x.Str)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Str)"),

        // What the attributes say of a property goes before its annotation (#602).
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Always)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Perhaps)"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", Sql.Raw<string>(\"{Other}\"))"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Str.Substring(x.Start!.Value))"),
        new(ParityKind.Expression, "x => x.Str.Substring(x.Start!.Value)"),
        new(ParityKind.Expression, "x => x.Other!.Replace(\"a\", \"b\")"),
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", x.Part!.Value.Text)"),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", x.Other) == null"),
        new(ParityKind.Filter, "x => x.Other != null && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Other == null || x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => !(x.Other == null || x.Str.Replace(\"a\", x.Other) == \"b\")"),
        new(ParityKind.Filter, "x => x.Other != null || x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", x.Other) == \"b\" && x.Other != null"),
        new(ParityKind.Filter, "x => x.Third != null && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Other != null && x.Other != \"c\" && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Other!.ToLower() != null && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => (x.Other ?? x.Third) != null && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => (x.Other != null && x.Str == \"a\" || x.Other != null && x.Str == \"b\") && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => (x.Other != null || x.Str == \"b\") && x.Str.Replace(\"a\", x.Other) == \"b\""),
        new(ParityKind.Filter, "x => x.Extra != null && x.Str.Replace(\"a\", x.Extra.Note) == \"b\""),
        new(ParityKind.Filter, "x => x.Extra != null && x.Str.Replace(\"a\", x.Extra.Name) == \"b\""),
        new(ParityKind.Filter, "x => x.Start.HasValue && x.Str.Replace(\"a\", x.Str.Substring(x.Start.Value)) == \"b\""),
    ];

    /// <summary>An operand of a concatenation by its type, in a condition and in a key (#518).</summary>
    private static readonly Row[] TextRows =
    [
        .. new[] { "Flag", "NFlag", "Day", "NDay", "Date", "Only", "Time", "Span", "Offset", "Amount", "NAmount", "Weight", "Ratio", "Count", "NCount", "Big", "Tiny", "Guid", "NGuid", "Chr", "Str", "Note" }
            .SelectMany(name => new[]
            {
                new Row(ParityKind.Filter, $"x => x.Str + x.{name} == \"a\""),
                new Row(ParityKind.Expression, $"x => x.Str + x.{name}"),
            }),
        new(ParityKind.Filter, "x => x.Flag + x.Str == \"a\""),
        new(ParityKind.Filter, "x => x.Str + (x.Count + x.Str) == \"a\""),
        new(ParityKind.Filter, "x => x.Str + (x.Amount + x.Str) == \"a\""),
        new(ParityKind.Filter, "x => (x.Str + x.Flag).Length > 3"),
        new(ParityKind.Filter, "x => x.Count > 1 && !(x.Str + x.Date != \"a\")"),
        new(ParityKind.Filter, "x => x.Str + 5.5 == \"a5.5\""),
        new(ParityKind.Filter, "x => x.Str + true == \"aTrue\""),
        new(ParityKind.Filter, "x => x.Str + 5 == \"a5\""),
        new(ParityKind.Filter, "x => x.Str + c == \"a5\"", "decimal c = 5m;"),
        new(ParityKind.Filter, "x => x.Str + (x.NAmount ?? 5m) == \"a5\""),
        new(ParityKind.Filter, "x => x.Str + (x.NCount ?? 5) == \"a5\""),
        new(ParityKind.Filter, "x => x.Str + null == \"a\""),
        new(ParityKind.Filter, "x => x.Str + Sql.Raw<string>(\"{Flag}::text\") == \"a\""),
        new(ParityKind.Filter, "x => x.Str + Sql.Raw<bool>(\"{Flag}\") == \"a\""),

        // An object made in place is there, and is its class; a cast that may fail, or one of the
        // consumer's own, makes something else of it (#602).
        new(ParityKind.Filter, "x => x.Str + new Exception() == \"a\""),
        new(ParityKind.Filter, "x => x.Str + (new Exception() as ArgumentException) == \"a\""),
        new(ParityKind.Filter, "x => x.Str + (string)h == \"a\"", "Handle h = default;"),
    ];

    private const string TextModel =
        "public struct Handle { public static explicit operator string(Handle h) => \"a\"; } public sealed class Worded { public string Str { get; set; } = \"\"; public string? Note { get; set; } public bool Flag { get; set; } public bool? NFlag { get; set; } "
        + "public DayOfWeek Day { get; set; } public DayOfWeek? NDay { get; set; } public DateTime Date { get; set; } public DateOnly Only { get; set; } public TimeOnly Time { get; set; } "
        + "public TimeSpan Span { get; set; } public DateTimeOffset Offset { get; set; } public decimal Amount { get; set; } public decimal? NAmount { get; set; } public double Weight { get; set; } "
        + "public float Ratio { get; set; } public int Count { get; set; } public int? NCount { get; set; } public ulong Big { get; set; } public byte Tiny { get; set; } "
        + "public Guid Guid { get; set; } public Guid? NGuid { get; set; } public char Chr { get; set; } }";

    /// <summary>A null the code does not decide: the translator refuses it where the lambda is written, and the analyzer cannot know it.</summary>
    private static readonly Row[] CapturedNullRows =
    [
        new(ParityKind.Expression, "x => x.Str.Replace(\"a\", n)", "string? n = null;"),
        new(ParityKind.Filter, "x => x.Str.Replace(\"a\", n) == \"b\"", "string? n = null;"),
    ];

    private const string NullModel = "public struct Part { public string Text { get; set; } } "
        + "public sealed class Texts { public string Str { get; set; } = \"\"; public string? Other { get; set; } public string? Third { get; set; } public int? Start { get; set; } public Part? Part { get; set; } public Extra? Extra { get; set; } "
        + "[System.Diagnostics.CodeAnalysis.NotNull] public string? Always { get; set; } [System.Diagnostics.CodeAnalysis.MaybeNull] public string Perhaps { get; set; } = \"\"; } "
        + "public sealed class Extra { public string? Note { get; set; } public string Name { get; set; } = \"\"; }";

    /// <summary>
    /// <c>SK2017</c> agrees with the translator's refusal of a null handed to a method of the
    /// spelling (#228), under each spelling, with and without overflow checks: a row is reported
    /// exactly when the translator refuses it, but for a captured variable that holds null, which
    /// only the run says and which the translator refuses where the lambda is written.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "A null handed to a method, without overflow checks")]
    [DataRow(true, DisplayName = "A null handed to a method, with overflow checks")]
    public async Task A_null_handed_to_a_method_is_reported_exactly_when_the_code_decides_it_and_the_translator_refuses_it(bool overflowChecks)
    {
        foreach (var spelling in new[] { Shipped.Spelling, CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling })
        {
            var (verdicts, disagreements) = await Compare(NullRows, "Texts", NullModel, overflowChecks, spelling);

            Assert.AreEqual(11, verdicts.Count(v => v.Refused), $"The rows with a null are not all refused under {spelling.Provider}'s spelling.");
            Assert.AreEqual(7, verdicts.Count(v => !v.Refused), $"The rows without a null are not all taken under {spelling.Provider}'s spelling.");
            Assert.IsEmpty(disagreements, $"Under {spelling.Provider}'s spelling:\n" + string.Join("\n", disagreements));

            var (captured, apart) = await Compare(CapturedNullRows, "Texts", NullModel, overflowChecks, spelling);
            Assert.IsTrue(captured.All(v => v.Refused), "The translator refuses a captured null where the lambda is written.");
            Assert.HasCount(CapturedNullRows.Length, apart, "A captured null is reported, which the code does not decide: " + string.Join("\n", apart));
            Assert.IsTrue(apart.All(d => d.StartsWith("Refused at the call, and not reported", StringComparison.Ordinal)), string.Join("\n", apart));
        }
    }

    /// <summary>
    /// <c>SK2017</c> and <c>SK2018</c> agree with the translator's refusals of a property that can be
    /// null, handed to a method where C#'s meaning of a null is no NULL (#550), and of a value whose
    /// text is another in the database, concatenated in a condition (#518): row by row, under each
    /// spelling, with and without overflow checks. A key over the same concatenation is taken.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "A property that can be null and the text of a value, without overflow checks")]
    [DataRow(true, DisplayName = "A property that can be null and the text of a value, with overflow checks")]
    public async Task What_answers_otherwise_than_CSharp_is_reported_exactly_when_the_translator_refuses_it(bool overflowChecks)
    {
        foreach (var spelling in new[] { Shipped.Spelling, CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling })
        {
            var (nullable, first) = await Compare(NullableRows, "Texts", NullModel, overflowChecks, spelling);
            Assert.IsEmpty(first, $"Under {spelling.Provider}'s spelling:\n" + string.Join("\n", first));
            Assert.AreEqual(15, nullable.Count(v => v.Refused), $"Refused under {spelling.Provider}'s spelling:\n" + string.Join("\n", nullable.Where(v => v.Refused).Select(v => v.Row.Lambda)));

            var (texts, second) = await Compare(TextRows, "Worded", TextModel, overflowChecks, spelling);
            Assert.IsEmpty(second, $"Under {spelling.Provider}'s spelling:\n" + string.Join("\n", second));
            Assert.IsTrue(texts.Where(v => v.Row.Kind == ParityKind.Expression).All(v => !v.Refused), "A key is not asked.");
            Assert.AreEqual(23, texts.Count(v => v.Refused), $"Refused under {spelling.Provider}'s spelling:\n" + string.Join("\n", texts.Where(v => v.Refused).Select(v => v.Row.Lambda)));
        }
    }

    /// <summary><c>SK2017</c> is reported once, on the null.</summary>
    [TestMethod]
    public async Task A_null_handed_to_a_method_is_SK2017_on_the_null()
    {
        var source = string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions;",
            "namespace CodoMetis.EFCore.SchemaKit { [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute { } }",
            $"namespace Consumer {{ using CodoMetis.EFCore.SchemaKit; {NullModel}",
            "public static class Rows {",
            "static LambdaExpression E<T>([DeclarationLambda(\"PostgreSQL\")] Expression<Func<Texts, T>> e) => e;",
            "public static LambdaExpression Row() => E(x => x.Str.Replace(\"a\",",
            "    null));",
            "} }");

        var diagnostics = await Analyzed(source);
        Assert.AreEqual("SK2017", string.Join(",", diagnostics.Select(d => d.Id)));
        Assert.AreEqual(7, diagnostics.Single().Location.GetLineSpan().StartLinePosition.Line, "Not reported on the null.");
        StringAssert.Contains(diagnostics.Single().GetMessage(System.Globalization.CultureInfo.InvariantCulture), "as its argument 'newValue'");
    }

    /// <summary>
    /// <c>SK2018</c> says of an index what the translator's refusal says (#655): SQL by hand is no way there
    /// for the text of a date or an enum, which PostgreSQL takes in none.
    /// </summary>
    [TestMethod]
    [DataRow("On")]
    [DataRow("Day")]
    public async Task The_text_of_a_date_or_an_enum_is_SK2018_with_what_works_in_an_index(string property)
    {
        var source = string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions;",
            "namespace CodoMetis.EFCore.SchemaKit { [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute { } }",
            "namespace Consumer { using CodoMetis.EFCore.SchemaKit;",
            "public sealed class Dated { public string Str { get; set; } = \"\"; public DateOnly On { get; set; } public DayOfWeek Day { get; set; } }",
            "public static class Rows {",
            "static LambdaExpression F([DeclarationLambda(\"PostgreSQL\")] Expression<Func<Dated, bool>> e) => e;",
            $"public static LambdaExpression Row() => F(x => x.Str + x.{property} == \"a\");",
            "} }");

        var diagnostic = (await Analyzed(source)).Single();
        Assert.AreEqual("SK2018", diagnostic.Id);
        StringAssert.Contains(
            diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture),
            "A database may reject the text of a date, a TimeSpan or an enum in an index or a constraint: compare the property by itself there.");
    }

    /// <summary><c>SK2008</c> says which SQL can be read in two ways and what to write, apart from the one with a literal that is not read.</summary>
    [TestMethod]
    [DataRow("[it's] <> '{Str}' OR [it's] IS NULL", "can be read in two ways: brackets or backticks with a quote or a comment sign in them, or a comment inside another", "Write the name in double quotes, or take the inner comment out.")]
    [DataRow("{Str} = $$a$$", "a literal that is not read: a backslash before a quote, or a dollar quote", "Write the literal with plain quotes, a quote in it doubled.")]
    public async Task SQL_that_is_not_read_is_SK2008_with_what_to_write(string sql, string reason, string way)
    {
        var source = string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions;",
            "namespace CodoMetis.EFCore.SchemaKit { [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute { } }",
            $"namespace Consumer {{ using CodoMetis.EFCore.SchemaKit; {NullModel}",
            "public static class Rows {",
            "static LambdaExpression F([DeclarationLambda(\"PostgreSQL\")] Expression<Func<Texts, bool>> e) => e;",
            $"public static LambdaExpression Row() => F(x => Sql.Raw<bool>(\"{sql}\"));",
            "} }");

        var diagnostic = (await Analyzed(source)).Single();
        Assert.AreEqual("SK2008", diagnostic.Id);
        var message = diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture);
        StringAssert.Contains(message, reason);
        StringAssert.Contains(message, way);
    }

    /// <summary>
    /// A parameter that takes one property and nothing else, a key or a carried column, under
    /// the role <c>Path</c> (#409): a lambda the translator takes and that is more than a path,
    /// beside the paths a column is made of, through a class, the value of a nullable, a
    /// conversion that keeps the value, and SQL by hand that is a placeholder alone.
    /// </summary>
    private static readonly Row[] PathRows =
    [
        new(ParityKind.Expression, "x => x.Str"),
        new(ParityKind.Expression, "x => x.Inner.Name"),
        new(ParityKind.Expression, "x => x.NDate.Value"),
        new(ParityKind.Expression, "x => x.NCount"),
        new(ParityKind.Expression, "x => x.Flag"),
        new(ParityKind.Expression, "x => (object)x.Count"),
        new(ParityKind.Expression, "x => (long)x.Count"),
        new(ParityKind.Expression, "x => (int)x.Amount"),
        new(ParityKind.Expression, "x => Sql.Raw<int>(\"{Count}\")"),
        new(ParityKind.Expression, "x => Sql.Raw<string>(\"{Inner.Name}\")"),
        new(ParityKind.Expression, "x => Sql.Raw<int>(\"({Count})\")"),
        new(ParityKind.Expression, "x => Sql.Raw<string>(\"lower({Str})\")"),
        new(ParityKind.Expression, "x => Sql.Raw<int>(\"{Count} \")"),
        new(ParityKind.Expression, "x => Sql.Raw<int>(sql)", "string sql = \"{Count}\";"),
        new(ParityKind.Expression, "x => x.Str.ToLower()"),
        new(ParityKind.Expression, "x => x.Str.Length"),
        new(ParityKind.Expression, "x => x.Inner.Name.Length"),
        new(ParityKind.Expression, "x => x.Str + \"-\""),
        new(ParityKind.Expression, "x => x.NCount ?? 5"),
        new(ParityKind.Expression, "x => x.NDate.HasValue"),
        new(ParityKind.Expression, "x => !x.Flag"),
        new(ParityKind.Expression, "x => x.Count > 1"),
        new(ParityKind.Expression, "x => 5"),
        new(ParityKind.Expression, "x => limit", "int limit = 3;"),
        new(ParityKind.Expression, "x => ((ItemPlus)x).Extra"),
        new(ParityKind.Expression, "x => (x as ItemPlus)!.Extra"),
        new(ParityKind.Expression, "x => ((ItemPlus)x).Extra + 1"),
    ];

    /// <summary>
    /// The condition of a filtered index of SQL Server, under the role <c>SqlServerFilter</c>
    /// (#409): each form <c>SqlServerFilters.RequireForm</c> refuses where the lambda is written
    /// beside forms it takes, those only the model refuses included, and SQL written by hand,
    /// which is not judged.
    /// </summary>
    private static readonly Row[] FilterRows =
    [
        new(ParityKind.Filter, "x => x.Flag"),
        new(ParityKind.Filter, "x => !x.Flag"),
        new(ParityKind.Filter, "x => x.Count > 1"),
        new(ParityKind.Filter, "x => x.Inner.Name == \"a\""),
        new(ParityKind.Filter, "x => x.Str == null"),
        new(ParityKind.Filter, "x => null != x.Str"),
        new(ParityKind.Filter, "x => x.Str == none", "string? none = null;"),
        new(ParityKind.Filter, "x => x.Str.Trim() == null"),
        new(ParityKind.Filter, "x => x.NCount.HasValue"),
        new(ParityKind.Filter, "x => x.NCount.Value > 2"),
        new(ParityKind.Filter, "x => x.Count > limit", "int limit = 3;"),
        new(ParityKind.Filter, "x => x.Flag && x.Count > 1"),
        new(ParityKind.Filter, "x => !(x.Str == null || x.Count != 5)"),
        new(ParityKind.Filter, "x => x.NCount != 5"),
        new(ParityKind.Filter, "x => !(x.Count > 1)"),
        new(ParityKind.Filter, "x => Sql.Raw<bool>(\"{Count} > 1 OR {Flag} = 1\")"),
        new(ParityKind.Filter, "x => Sql.Raw<int>(\"{Count}\") > 5"),
        new(ParityKind.Filter, "x => 5 < Sql.Raw<int>(\"{Count}\")"),
        new(ParityKind.Filter, "x => x.Count > 1 && Sql.Raw<bool>(\"{Str} IS NULL OR {Flag} = 1\")"),
        new(ParityKind.Filter, "x => x.Flag || x.Count > 1"),
        new(ParityKind.Filter, "x => !(x.Flag && x.Count > 1)"),
        new(ParityKind.Filter, "x => x.Count > 1 && (x.Flag || x.Str == null)"),
        new(ParityKind.Filter, "x => x.Str.ToLower() == \"a\""),
        new(ParityKind.Filter, "x => x.Str.Length > 3"),
        new(ParityKind.Filter, "x => x.Inner.Name.Length > 3"),
        new(ParityKind.Filter, "x => x.NCount.HasValue == true"),
        new(ParityKind.Filter, "x => x.Str + x.Other == \"ab\""),
        new(ParityKind.Filter, "x => (x.Str ?? \"n\") == \"n\""),
        new(ParityKind.Filter, "x => x.Count > x.Small"),
        new(ParityKind.Filter, "x => x.Str == x.Other"),
        new(ParityKind.Filter, "x => 5 < x.Count"),
        new(ParityKind.Filter, "x => \"a\" == x.Str"),
        new(ParityKind.Filter, "x => limit < x.Count", "int limit = 3;"),
        new(ParityKind.Filter, "x => ((ItemPlus)x).Extra > 1"),
        new(ParityKind.Filter, "x => (x as ItemPlus)!.Extra > 1"),
        new(ParityKind.Filter, "x => ((ItemPlus)x).Extra + 1 > 2"),
    ];

    private const string RoleModel =
        "public sealed class Part { public string Name { get; set; } = \"\"; } "
        + "public sealed class ItemPlus : Item { public int Extra { get; set; } } "
        + "public class Item { public int Count { get; set; } public int Small { get; set; } public int? NCount { get; set; } public decimal Amount { get; set; } "
        + "public string Str { get; set; } = \"\"; public string? Other { get; set; } public bool Flag { get; set; } public DateTime? NDate { get; set; } public Part Inner { get; set; } = new(); }";

    /// <summary>
    /// A marker that states a role (#409): what the role's package refuses at the call beyond the
    /// translator is reported, on the lambda's line, exactly when the package refuses it. The
    /// rule is the role's and not the provider's: a path alone is held under both spellings, and
    /// the marker is a third party's, in a namespace that is not SchemaKit's. The oracle is the
    /// shipped contract and package: <c>KeyTarget.Of</c> makes a column of a path, and
    /// <c>SqlServerSchema.Where</c> takes a filter's condition.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Under a role, without overflow checks")]
    [DataRow(true, DisplayName = "Under a role, with overflow checks")]
    public async Task Under_a_role_a_row_is_reported_exactly_when_the_package_refuses_it_at_the_call(bool overflowChecks)
    {
        var sqlServer = CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Spelling;

        foreach (var (rows, role, spelling) in new[] { (PathRows, "Path", Shipped.Spelling), (PathRows, "Path", sqlServer), (FilterRows, "SqlServerFilter", sqlServer) })
        {
            var (verdicts, disagreements) = await Compare(rows, "Item", RoleModel, overflowChecks, spelling, ForeignNamespace, role);

            // The premise: the role refuses rows the translator takes, so the rule is what agrees.
            var (bare, _) = await Compare(rows, "Item", RoleModel, overflowChecks, spelling, ForeignNamespace);
            Assert.IsGreaterThan(5, verdicts.Zip(bare).Count(pair => pair.First.Refused && !pair.Second.Refused), $"Too few rows are the role's to refuse under {role}.");
            Assert.IsGreaterThan(5, verdicts.Count(v => !v.Refused), "Too few rows are taken for the comparison to say anything.");
            Assert.IsEmpty(disagreements, $"Under {role} and {spelling.Provider}'s spelling:\n" + string.Join("\n", disagreements));
        }
    }

    /// <summary>
    /// A key whose <c>??</c> ends at a value has the words of its own descriptor under <c>SK2019</c>, and one error: where
    /// another rule refuses the lambda, or a role takes a property alone, that is what is said (#755).
    /// </summary>
    [TestMethod]
    [DataRow("(\"PostgreSQL\")", "\"s\" ?? x.Other", "SK2019", "a ?? ends at its first operand that is not null, and the property behind it is never read. Drop the value in front of the property, or write it behind the property")]
    [DataRow("(\"PostgreSQL\")", "\"b\" + (\"s\" ?? x.Other)", "SK2019", "If one value for every row is meant, write a value alone (x => 1).")]
    [DataRow("(\"PostgreSQL\")", "(\"s\" ?? x.Other)!.ToUpperInvariant()", "SK2005", "ToUpperInvariant")]
    [DataRow("(\"PostgreSQL\")", "(\"s\" ?? x.Other) == \"a\"", "SK2019", "has no translation in a declaration where a value stands")]
    [DataRow("(\"PostgreSQL\", Role = \"Path\")", "\"s\" ?? x.Other", "SK2012", "is more than one property")]
    public async Task A_key_whose_coalesce_ends_at_a_value_is_reported_once_and_in_its_own_words(string marker, string key, string id, string words)
    {
        var source = string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions;",
            "namespace CodoMetis.EFCore.SchemaKit { [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute { public string? Role { get; set; } } }",
            $"namespace Consumer {{ using CodoMetis.EFCore.SchemaKit; {NullModel}",
            "public static class Rows {",
            $"static LambdaExpression E<T>([DeclarationLambda{marker}] Expression<Func<Texts, T>> e) => e;",
            $"public static LambdaExpression Row() => E(x => {key});",
            "} }");

        var diagnostics = await Analyzed(source);
        Assert.AreEqual(id, string.Join(",", diagnostics.Select(d => d.Id)));
        StringAssert.Contains(diagnostics.Single().GetMessage(System.Globalization.CultureInfo.InvariantCulture), words);
    }

    /// <summary>
    /// Each refusal of a filter's form has its own id, as the issue lists them: an OR, something
    /// computed, two properties, a value first; and a lambda that is more than a path is
    /// <c>SK2012</c>. Reported once, on the part that is refused.
    /// </summary>
    [TestMethod]
    public async Task Each_refusal_of_a_role_has_its_id()
    {
        (string Role, string Lambda, string Id)[] rows =
        [
            ("Path", "x => x.Str.ToLower()", "SK2012"),
            ("SqlServerFilter", "x => x.Flag || x.Count > 1", "SK2013"),
            ("SqlServerFilter", "x => x.Str.Length > 3", "SK2014"),
            ("SqlServerFilter", "x => x.Count > x.Small", "SK2015"),
            ("SqlServerFilter", "x => 5 < x.Count", "SK2016"),
        ];

        foreach (var (role, lambda, id) in rows)
        {
            var source = string.Join("\n",
                "#nullable enable",
                "using System; using System.Linq.Expressions;",
                $"namespace {ForeignNamespace} {{ [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute {{ public string? Role {{ get; set; }} }} }}",
                $"namespace Consumer {{ using {ForeignNamespace}; {RoleModel}",
                "public static class Rows {",
                $"static LambdaExpression P([DeclarationLambda(\"SQL Server\", Role = \"{role}\")] Expression<Func<Item, bool>> p) => p;",
                $"static LambdaExpression E<T>([DeclarationLambda(\"SQL Server\", Role = \"{role}\")] Expression<Func<Item, T>> e) => e;",
                $"public static LambdaExpression Row() => {(role == "Path" ? "E" : "P")}({lambda});",
                "} }");

            var diagnostics = await Analyzed(source);
            Assert.AreEqual(id, string.Join(",", diagnostics.Select(d => d.Id)), $"{lambda} under {role}");
            Assert.AreEqual(7, diagnostics.Single().Location.GetLineSpan().StartLinePosition.Line, $"{lambda} is not reported on its line.");
        }
    }

    private static async Task<List<Diagnostic>> Analyzed(string source)
    {
        var compilation = CSharpCompilation.Create(
            "Analyzed" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The source does not compile:\n" + string.Join("\n", errors.Take(10)));

        List<Exception> thrown = [];
        var analyzers = compilation.WithAnalyzers(
            [new DeclarationLambdaAnalyzer()],
            new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), (exception, _, _) => thrown.Add(exception), concurrentAnalysis: false, logAnalyzerExecutionTime: false));
        var diagnostics = await analyzers.GetAnalyzerDiagnosticsAsync();

        Assert.IsEmpty(thrown, "The analyzer threw: " + string.Join("\n", thrown));
        Assert.IsEmpty(diagnostics.Where(d => d.Id == "AD0001"), "The analyzer threw.");
        return [.. diagnostics];
    }

    /// <summary>
    /// An attribute named like the marker in another shape than the shipped packages' markers
    /// have is no marker (#426): the analyzer passes the lambda over, as one nobody declared, and
    /// does not throw. A marker's one argument is a string, the spelling's provider; a provider
    /// the analyzer has no table of, or none, still has the rules that read no table, as before.
    /// The refused row is a conversion, which every spelling refuses. A role is a named argument,
    /// a string (#409): beside the provider it leaves the marker one, and a role the analyzer does
    /// not know, or one that is no string, has no rule and takes none of the others away.
    /// </summary>
    [TestMethod]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { }", "[DeclarationLambda(\"PostgreSQL\")]", true, DisplayName = "The marker's shape, in another namespace: reported")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { }", "[DeclarationLambda(\"Oracle\")]", true, DisplayName = "A provider the analyzer has no table of: reported")]
    [DataRow("public DeclarationLambdaAttribute(string? spelling) { }", "[DeclarationLambda(null)]", true, DisplayName = "A null provider: reported, as for a provider without a table")]
    [DataRow("public DeclarationLambdaAttribute() { }", "[DeclarationLambda]", false, DisplayName = "No argument: no marker")]
    [DataRow("public DeclarationLambdaAttribute(int spelling) { }", "[DeclarationLambda(5)]", false, DisplayName = "An argument that is a number: no marker")]
    [DataRow("public DeclarationLambdaAttribute(Type spelling) { }", "[DeclarationLambda(typeof(string))]", false, DisplayName = "An argument that is a type: no marker")]
    [DataRow("public DeclarationLambdaAttribute(params string[] spellings) { }", "[DeclarationLambda(\"PostgreSQL\")]", false, DisplayName = "An array of strings: no marker")]
    [DataRow("public DeclarationLambdaAttribute(string spelling, int role) { }", "[DeclarationLambda(\"PostgreSQL\", 1)]", false, DisplayName = "Two arguments: no marker")]
    [DataRow("public DeclarationLambdaAttribute(string spelling, string? role = null) { }", "[DeclarationLambda(\"PostgreSQL\")]", false, DisplayName = "A second argument left to its default: no marker")]
    [DataRow("public string? Spelling { get; set; }", "[DeclarationLambda(Spelling = \"PostgreSQL\")]", false, DisplayName = "A named argument alone: no marker")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { } public string? Role { get; set; }", "[DeclarationLambda(\"SQL Server\", Role = \"SqlServerFilter\")]", true, DisplayName = "The marker's shape with a role: reported")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { } public string? Role { get; set; }", "[DeclarationLambda(\"PostgreSQL\", Role = \"Elsewhere\")]", true, DisplayName = "A role the analyzer does not know: reported as without one")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { } public string? Role { get; set; }", "[DeclarationLambda(\"PostgreSQL\", Role = null)]", true, DisplayName = "A null role: reported as without one")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { } public int Role { get; set; }", "[DeclarationLambda(\"PostgreSQL\", Role = 1)]", true, DisplayName = "A role that is no string: reported as without one")]
    [DataRow("public DeclarationLambdaAttribute(string spelling) { } public string[]? Role { get; set; }", "[DeclarationLambda(\"PostgreSQL\", Role = new[] { \"Path\" })]", true, DisplayName = "A role that is an array: reported as without one")]
    [DataRow("public string? Role { get; set; }", "[DeclarationLambda(Role = \"Path\")]", false, DisplayName = "A role without a provider: no marker")]
    public async Task An_attribute_named_like_the_marker_in_another_shape_is_no_marker(string members, string marker, bool reported)
    {
        var source = string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions;",
            $"namespace {ForeignNamespace} {{ [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute : Attribute {{ {members} }} }}",
            $"namespace Consumer {{ using {ForeignNamespace};",
            "public sealed class Doc { public int Count { get; set; } public decimal Amount { get; set; } }",
            "public static class Rows {",
            $"static LambdaExpression P({marker} Expression<Func<Doc, bool>> p) => p;",
            $"static LambdaExpression E<T>({marker} Expression<Func<Doc, T>> e) => e;",
            "public static LambdaExpression Refused() => P(x => (int)x.Amount == 2);",
            "public static LambdaExpression RefusedKey() => E(x => (int)x.Amount);",
            "public static LambdaExpression Taken() => P(x => x.Count == 2);",
            "} }");

        var compilation = CSharpCompilation.Create(
            "MarkerShape" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The source does not compile:\n" + string.Join("\n", errors.Take(10)));

        List<Exception> thrown = [];
        var analyzers = compilation.WithAnalyzers(
            [new DeclarationLambdaAnalyzer()],
            new CompilationWithAnalyzersOptions(new AnalyzerOptions([]), (exception, _, _) => thrown.Add(exception), concurrentAnalysis: false, logAnalyzerExecutionTime: false));
        var diagnostics = await analyzers.GetAnalyzerDiagnosticsAsync();

        Assert.IsEmpty(thrown, "The analyzer threw: " + string.Join("\n", thrown));
        Assert.IsEmpty(diagnostics.Where(d => d.Id == "AD0001"), "The analyzer threw.");

        var lines = diagnostics.ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line, d => d.Id);
        Assert.IsEmpty(lines[10], "The row the translator takes is reported.");
        if (reported)
        {
            Assert.AreEqual("SK2001", string.Join(",", lines[8]), "The refused condition is not reported once as SK2001.");
            Assert.AreEqual("SK2001", string.Join(",", lines[9]), "The refused key is not reported once as SK2001.");
        }
        else
        {
            Assert.IsEmpty(diagnostics, "A lambda under an attribute that is no marker is reported: " + string.Join(", ", diagnostics));
        }
    }

    private sealed record Verdict(Row Row, bool Refused);

    // Each row on its own line, through helpers whose parameter carries the marker the analyzer
    // looks for, declared here as a package declares it: by default in a namespace of SchemaKit's,
    // as the shipped packages declare theirs, and in another one as a package outside this
    // repository does.
    private static async Task<(List<Verdict> Verdicts, List<string> Disagreements)> Compare(
        IReadOnlyList<Row> rows, string entity, string model, bool overflowChecks, SqlSpelling? spelling = null,
        string markerNamespace = "CodoMetis.EFCore.SchemaKit", string? role = null)
    {
        spelling ??= Shipped.Spelling;
        var marker = $"[{markerNamespace}.DeclarationLambda(\"{spelling.Provider}\"{(role is null ? "" : $", Role = \"{role}\"")})]";
        var source = new StringBuilder();
        source.AppendLine("#nullable enable");
        source.AppendLine("using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;");
        source.AppendLine($"namespace {markerNamespace} {{ [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute {{ public string? Role {{ get; set; }} }} }}");
        source.AppendLine(model);
        source.AppendLine("public static class Rows {");
        source.AppendLine($"static LambdaExpression E<T>({marker} Expression<Func<{entity}, T>> e) => e;");
        source.AppendLine($"static LambdaExpression P({marker} Expression<Func<{entity}, bool>> p) => p;");
        const int firstRowLine = 7;
        for (var i = 0; i < rows.Count; i++)
            source.AppendLine($"public static LambdaExpression R{i}() {{ {rows[i].Captures} return {(rows[i].Kind == ParityKind.Filter ? "P" : "E")}({rows[i].Lambda}); }}");
        source.AppendLine("}");

        var compilation = CSharpCompilation.Create(
            "AnalyzerRows" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(source.ToString())],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflowChecks));

        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.IsTrue(emitted.Success, "The rows do not compile:\n" + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        var type = Assembly.Load(stream.ToArray()).GetType("Rows")!;

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
                       .GroupBy(d => d.Location.GetLineSpan().StartLinePosition.Line - firstRowLine)
                       .ToDictionary(g => g.Key, g => string.Join(", ", g.Select(d => d.Id).Distinct()));

        List<Verdict> verdicts = [];
        List<string> disagreements = [];
        for (var i = 0; i < rows.Count; i++)
        {
            var lambda = (LambdaExpression)type.GetMethod($"R{i}")!.Invoke(null, null)!;
            var refusal = Refusal(rows[i].Kind, lambda, spelling) ?? RoleRefusal(role, lambda, spelling);
            verdicts.Add(new Verdict(rows[i], refusal is not null));

            var row = $"{rows[i].Lambda}{(rows[i].Captures.Length == 0 ? "" : "  with " + rows[i].Captures)}";
            if (reported.TryGetValue(i, out var ids) && refusal is null)
                disagreements.Add($"Reported ({ids}), and taken at the call: {row}");
            else if (!reported.ContainsKey(i) && refusal is not null)
                disagreements.Add($"Refused at the call, and not reported: {row}\n    {refusal}");
        }

        return (verdicts, disagreements);
    }

    // The route every factory takes, KeyTarget.Of and Predicate.Of: what the lambda captured is read
    // first, so the translator is asked about the value C# made and never about how it was written
    // (#602). Asked with the tree as written, it agreed with the analyzer's defect.
    private static string? Refusal(ParityKind kind, LambdaExpression lambda, SqlSpelling spelling)
    {
        try
        {
            _ = UnboundLambda.Of(lambda, spelling, isPredicate: kind == ParityKind.Filter);
            return null;
        }
        catch (NotSupportedException e)
        {
            return e.Message;
        }
    }

    // What a role's package refuses at the call beyond the translator, as its factory refuses it:
    // a path alone is what KeyTarget.Of makes a column of, and the condition of SQL Server's
    // filter is what SqlServerSchema.Where takes.
    private static string? RoleRefusal(string? role, LambdaExpression lambda, SqlSpelling spelling)
    {
        switch (role)
        {
            case "Path":
                return KeyTarget.Of(lambda, spelling) is KeyTarget.Column ? null : $"No column: {lambda}";

            case "SqlServerFilter":
                try
                {
                    typeof(CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema).GetMethod(nameof(CodoMetis.EFCore.SchemaKit.SqlServer.SqlServerSchema.Where))!
                        .MakeGenericMethod(lambda.Parameters[0].Type).Invoke(null, [lambda]);
                    return null;
                }
                catch (TargetInvocationException e) when (e.InnerException is NotSupportedException refused)
                {
                    return refused.Message;
                }

            default:
                return null;
        }
    }

    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(ParityRow).Assembly.Location)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
