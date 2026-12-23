using System.Text.RegularExpressions;
using Row = CodoMetis.EFCore.SchemaKit.Tests.Analyzers.AnalyzerGrid.Row;
using Verdict = CodoMetis.EFCore.SchemaKit.Tests.Analyzers.AnalyzerGrid.Verdict;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer against the factories over two generated grids: every form of a value in every place
/// one stands, and every property type under every cast (#602). The hand-written rows of
/// <see cref="DeclarationLambdaAnalyzerTests" /> had no value under a cast, and an error in the build
/// for <c>x.KindId == (int)Kind.Final</c> was published twice.
/// </summary>
[TestClass]
public sealed class AnalyzerGridTests
{
    private const string Shared =
        "public enum Status { Draft, Final } public enum Size : byte { Small, Big } ";

    private const string ValuesModel = Shared
        + "public sealed class Doc { public int Count { get; set; } public int? NCount { get; set; } public decimal? NAmount { get; set; } public double? NDbl { get; set; } "
        + "public char Grade { get; set; } public char? NGrade { get; set; } public bool Flag { get; set; } public bool? NFlag { get; set; } public Status Status { get; set; } public Status? NStatus { get; set; } "
        + "public Size Size { get; set; } public string Str { get; set; } = \"\"; public string? NStr { get; set; } public DateTime Date { get; set; } public Guid Guid { get; set; } public Guid? NGuid { get; set; } }";

    private static readonly (string Type, string Literal)[] ValueTypes =
    [
        ("sbyte", "5"), ("short", "5"), ("int", "5"), ("uint", "5"), ("long", "5"),
        ("char", "'a'"), ("bool", "true"), ("decimal", "5m"), ("double", "5.0"), ("float", "5f"), ("string", "\"a\""),
        ("Status", "Status.Final"), ("Size", "Size.Big"), ("Guid", "Guid.Empty"), ("DateTime", "DateTime.MinValue"),
        ("object", "5"), ("IFormattable", "5"),
    ];

    private static readonly string[] Casts = ["int", "long", "char", "decimal", "double", "Status", "object", "IFormattable", "int?", "decimal?", "Status?", "string"];

    // Of a variable that can hold null, those that keep a null and one that throws on it.
    private static readonly string[] CastsOfANullable = ["int", "object", "int?", "decimal?", "Status?"];

    // Where a value stands, V: compared with a property and with what is computed, in a text, beside
    // a ??, handed to a method, as a condition, and as what a null test is of.
    private static readonly string[] ConditionSlots =
    [
        "x.NCount == V", "V == x.NCount", "x.Count > V", "x.Str.Length == V", "(x.NCount ?? 0) == V", "(x.NAmount ?? 1m) > V",
        "x.Str + V == \"a\"", "V + x.Str == \"a\"", "x.Grade == V", "x.NGrade == V", "(int)x.Status == V", "(int)x.Size == V", "x.Status == V", "x.NStatus != V", "x.NFlag == V", "x.Flag && V",
        "x.NStr == V", "x.Str.ToLower() == V", "x.Guid == V", "x.Date > V", "x.Str.Substring(V) == \"a\"", "x.Str.Replace(\"a\", V) == \"b\"",
        "x.NStr != V && x.Str.Replace(\"a\", x.NStr) == \"b\"", "x.NStr == V || x.Str.Replace(\"a\", x.NStr) == \"b\"",
    ];

    private static readonly string[] KeySlots =
        ["x.NCount ?? V", "x.NAmount ?? V", "x.NStatus ?? V", "x.NGuid ?? V", "x.NStr ?? V", "x.Str + V", "x.Str.Substring(1, V)", "x.Str.Replace(\"a\", V)"];

    private static IEnumerable<Row> ValueRows()
    {
        foreach (var none in new[] { "null", "default" })
        {
            foreach (var slot in ConditionSlots) yield return new Row(true, "x => " + slot.Replace("V", none));
            foreach (var slot in KeySlots) yield return new Row(false, "x => " + slot.Replace("V", none));
        }

        foreach (var (type, literal) in ValueTypes)
        {
            var constant = literal is "5" ? $"({type}){literal}" : literal;
            List<(string Text, string? Captured, string? Constant)> forms =
            [
                (constant, null, null), ("v", type, null), ("v", type + "?", null), ("v", type, literal),
                .. Casts.Select(to => ($"({to})v", (string?)type, (string?)null)),
                .. CastsOfANullable.Select(to => ($"({to})v", (string?)(type + "?"), (string?)null)),

                // An unboxing of a constant to another type than its own is no value: C# throws.
                .. type is "object" or "IFormattable" ? [] : Casts.Select(to => ($"({to}){constant}", (string?)null, (string?)null)),
            ];

            foreach (var (text, captured, held) in forms)
            {
                foreach (var slot in ConditionSlots) yield return new Row(true, "x => " + slot.Replace("V", text), captured, held);
                foreach (var slot in KeySlots) yield return new Row(false, "x => " + slot.Replace("V", text), captured, held);
            }
        }
    }

    private const string TypesModel = Shared
        + "public interface ITag { string Text { get; } } public class Tag : ITag { public string Text { get; set; } = \"\"; public static implicit operator string(Tag t) => t.Text; } "
        + "public struct Handle { public int Value { get; set; } public static implicit operator int(Handle h) => h.Value; public static explicit operator Handle(int i) => new() { Value = i }; "
        + "public static Handle operator +(Handle h) => h; public static string operator +(Handle a, string b) => b; } ";

    private static readonly string[] PropertyTypes =
    [
        "sbyte", "byte", "short", "ushort", "int", "uint", "long", "ulong", "char", "bool", "decimal", "double", "float", "string", "Status", "Size", "Guid", "DateTime",
        "Handle", "ITag", "Tag", "IFormattable", "object",
    ];

    private static readonly HashSet<string> ReferenceTypes = ["string", "ITag", "Tag", "IFormattable", "object"];

    private static IEnumerable<(string Type, string Name)> Properties()
        => PropertyTypes.Select(type => (type, "P" + Regex.Replace(type, "[^A-Za-z0-9]", "_")))
            .Concat(PropertyTypes.Where(type => !ReferenceTypes.Contains(type)).Select(type => (type + "?", "N" + Regex.Replace(type, "[^A-Za-z0-9]", "_"))));

    private static string TypesEntity()
        => TypesModel + "public class Wide { public string Str { get; set; } = \"\"; " + string.Join(" ", Properties().Select(p => $"public {p.Type} {p.Name} {{ get; set; }} = default!;")) + " }";

    private static IEnumerable<Row> TypeRows()
    {
        foreach (var (type, name) in Properties())
        {
            yield return new Row(false, $"x => x.{name}");
            yield return new Row(false, $"x => +x.{name}");
            yield return new Row(true, $"x => +x.{name} == v", type);
            yield return new Row(true, $"x => x.Str + +x.{name} == \"a\"");
            yield return new Row(false, $"x => x.Str + x.{name}");
            yield return new Row(true, $"x => x.Str + x.{name} == \"a\"");
            yield return new Row(true, $"x => x.{name} + x.Str == \"a\"");
            yield return new Row(true, $"x => x.{name} == null");
            yield return new Row(true, $"x => x.{name} == v", type);
            yield return new Row(true, $"x => x.{name} > v", type);
            yield return new Row(false, $"x => x.{name} ?? v", type.TrimEnd('?'));

            foreach (var (to, other) in Properties())
            {
                yield return new Row(false, $"x => ({to})x.{name}");
                yield return new Row(true, $"x => ({to})x.{name} == v", to);
                yield return new Row(true, $"x => x.{name} == x.{other}");
                yield return new Row(false, $"x => x.{name} ?? x.{other}");
            }
        }
    }

    private static readonly Lazy<List<Row>> CompiledValues = new(() => AnalyzerGrid.Compiling(ValueRows(), "Doc", ValuesModel));
    private static readonly Lazy<List<Row>> CompiledTypes = new(() => AnalyzerGrid.Compiling(TypeRows(), "Wide", TypesEntity()));

    // The rows on which the two still differ, each waiting for a decision (#603, #604). They are
    // counted, under every marker they stand under, so that neither a row more nor one less passes.
    private static readonly (string Issue, Func<Verdict, bool> Is)[] Undecided =
    [
        ("#603", v => v.Reported == "SK2001" && v.Refusal is null && Regex.IsMatch(v.Row.Lambda, @"^x => x\.\w+ \?\? ")),
        ("#604", v => v.Reported is null && v.Row.Lambda == "x => x.NStatus != default"),
    ];

    /// <summary>
    /// Every form of a value, a constant, a variable, one that can hold null, and each of them under
    /// each cast, a box among them, in every place a value stands, under every marker (#602).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Values, without overflow checks")]
    [DataRow(true, DisplayName = "Values, with overflow checks")]
    public Task A_value_in_any_form_is_reported_exactly_when_the_factory_refuses_it_whatever_it_holds(bool overflowChecks)
        => Hold(CompiledValues.Value, "Doc", ValuesModel, overflowChecks, atLeast: 4500, ("#603", 32), ("#604", 1));

    /// <summary>
    /// A property of every type by itself, under a plus, in a text, compared with a value, and under
    /// every cast and beside a property of every other type, under every marker (#602).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Types, without overflow checks")]
    [DataRow(true, DisplayName = "Types, with overflow checks")]
    public Task A_property_of_any_type_under_any_cast_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledTypes.Value, "Wide", TypesEntity(), overflowChecks, atLeast: 3000, ("#603", 46), ("#604", 0));

    private static async Task Hold(List<Row> rows, string entity, string model, bool overflowChecks, int atLeast, params (string Issue, int Rows)[] undecided)
    {
        Assert.IsGreaterThan(atLeast, rows.Count, "The grid compiled fewer rows than it holds the analyzer by.");

        var verdicts = await AnalyzerGrid.Run(rows, entity, model, overflowChecks);
        var disagreements = verdicts.Where(v => !v.Agrees && !Undecided.Any(waits => waits.Is(v))).ToList();
        Assert.IsEmpty(disagreements, $"{disagreements.Count} of {verdicts.Count}, the first of them:\n" + string.Join("\n", disagreements.Take(40).Select(v => $"[{v.Marker}] {v}")));

        foreach (var marker in AnalyzerGrid.Markers)
        {
            var under = verdicts.Where(v => v.Marker == marker).ToList();
            Assert.IsGreaterThan(1000, under.Count(v => v.Refusal is not null), $"Too few rows are refused under {marker} for the comparison to say anything.");
            if (marker.Role != "Path")
                Assert.IsGreaterThan(300, under.Count(v => v.Refusal is null), $"Too few rows are taken under {marker} for the comparison to say anything.");

            // A role takes one kind of lambda, and the filter's refuses what a ?? is compared with.
            foreach (var (issue, count) in undecided)
                if (marker.Role is null)
                    Assert.AreEqual(count, under.Count(v => Undecided.Single(waits => waits.Issue == issue).Is(v)), $"The rows that wait for {issue} under {marker} are others than were counted.");
        }
    }

    private const string GenericModel =
        "public interface IHasId<TKey> { TKey Id { get; } } public interface IHasParent<TKey> where TKey : struct { TKey? ParentId { get; } } public interface IHasCode { string Code { get; } } "
        + "public class Doc : IHasId<int>, IHasParent<int>, IHasCode { public int Id { get; set; } public int? ParentId { get; set; } public string Code { get; set; } = \"\"; public decimal Amount { get; set; } public Kind Kind { get; set; } } "
        + "public enum Kind { Draft, Final } public class Rush : Doc { public int Hours { get; set; } public Kind Haste { get; set; } } "
        + "public class Priced : IHasId<decimal>, IHasCode { public decimal Id { get; set; } public string Code { get; set; } = \"\"; } ";

    /// <summary>
    /// Configuration code written once for several types: what a type parameter is, only the call
    /// says, so a lambda is reported exactly when the shipped factory refuses it for every type it
    /// is called with (#602). The last rows are refused for each, and the constraint says why.
    /// </summary>
    [TestMethod]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey>, IHasCode => PgSchema.Where<T>(x => x.Code + x.Id == \"a1\")", new[] { "Of<Doc, int>()", "Of<Priced, decimal>()" }, true, DisplayName = "A key of any type in a text")]
    [DataRow("Of<TKey>(TKey key) => PgSchema.Where<Doc>(x => x.Code + key == \"a1\")", new[] { "Of(1)", "Of(1m)" }, true, DisplayName = "A value of any type in a text")]
    [DataRow("Of<TKey>(TKey key) where TKey : struct => new PgSchema<Doc>().Key(x => x.Code + key)", new[] { "Of(1)", "Of(Guid.Empty)" }, true, DisplayName = "A struct of any type as a literal")]
    [DataRow("Of<TKey>(TKey key) where TKey : struct, IFormattable => new PgSchema<Doc>().Key(x => x.Code + (IFormattable)key)", new[] { "Of(1)", "Of(Guid.Empty)" }, true, DisplayName = "A struct of any type behind an interface")]
    [DataRow("Of<TKey>(TKey key) where TKey : struct => new PgSchema<Doc>().Key(x => x.Code + (ValueType)key)", new[] { "Of(1)", "Of(Guid.Empty)" }, true, DisplayName = "A struct of any type behind ValueType")]
    [DataRow("Of<T, TKey>(TKey none) where T : class, IHasParent<TKey> where TKey : struct => new PgSchema<T>().Key(x => x.ParentId ?? none)", new[] { "Of<Doc, int>(1)" }, true, DisplayName = "A fallback of any type")]
    [DataRow("Of<TKey>() => new PgSchema<Doc>().Key(x => (TKey)(object)x.Id)", new[] { "Of<object>()", "Of<string>()" }, true, DisplayName = "A cast to any type")]
    [DataRow("Of<T>() where T : Doc => new PgSchema<T>().Key(x => (x as Rush)!.Hours)", new[] { "Of<Doc>()", "Of<Rush>()" }, true, DisplayName = "A step to a derived type, from a class")]
    [DataRow("Of<T>() where T : class, IHasCode => new PgSchema<T>().Key(x => (x as Rush)!.Hours)", new[] { "Of<Doc>()", "Of<Priced>()" }, true, DisplayName = "A step to a derived type, from an interface")]
    [DataRow("Of<T>() where T : Rush => new PgSchema<Doc>().Key(x => ((T)x).Hours)", new[] { "Of<Rush>()" }, true, DisplayName = "A step to any derived type")]
    [DataRow("Of<T>() where T : Doc => new PgSchema<Doc>().Key(x => ((T)x).Code)", new[] { "Of<Rush>()", "Of<Doc>()" }, true, DisplayName = "A step to any type of the class")]
    [DataRow("Of<T>() where T : Doc => PgSchema.Where<T>(x => (x as Rush)!.Haste == Kind.Final)", new[] { "Of<Doc>()", "Of<Rush>()" }, true, DisplayName = "An enum behind a step, from a class")]
    [DataRow("Of<T>() where T : class, IHasCode => PgSchema.Where<T>(x => (x as Rush)!.Haste == Kind.Final)", new[] { "Of<Doc>()", "Of<Priced>()" }, true, DisplayName = "An enum behind a step, from an interface")]
    [DataRow("Of<T>() where T : Doc => PgSchema.Where<Doc>(x => ((T)x).Kind == Kind.Final)", new[] { "Of<Rush>()", "Of<Doc>()" }, true, DisplayName = "An enum behind a step to any type of the class")]
    [DataRow("Of<T>() where T : Doc => PgSchema.Where<T>(x => x.Code + x.Amount == \"a1\")", new[] { "Of<Doc>()", "Of<Rush>()" }, false, DisplayName = "A decimal of the constraint's class in a text")]
    [DataRow("Of<T>() where T : Doc => PgSchema.Where<T>(x => (int)x.Amount == 1)", new[] { "Of<Doc>()", "Of<Rush>()" }, false, DisplayName = "A conversion of the constraint's class")]
    public async Task Under_a_type_parameter_a_lambda_is_reported_exactly_when_the_factory_refuses_it_for_every_type(string method, string[] calls, bool taken)
    {
        var source = "#nullable enable\nusing System; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n" + GenericModel
                     + $"public static class Rows {{ static object {method};\n" + string.Join("\n", calls.Select((call, i) => $"public static object R{i}() => {call};")) + " }";

        var (assembly, reported) = await AnalyzerGrid.Consumer(source);
        var refusals = calls.Select((_, i) => AnalyzerGrid.RefusalOf(assembly.GetType("Rows")!.GetMethod($"R{i}")!)).ToList();

        Assert.AreEqual(taken, refusals.Contains(null), "The premise: " + string.Join("\n", refusals));
        Assert.AreEqual(taken, reported.Count == 0, "Reported: " + string.Join("\n", reported));
    }
}
