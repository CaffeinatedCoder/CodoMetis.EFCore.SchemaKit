using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Row = CodoMetis.EFCore.SchemaKit.Tests.Analyzers.AnalyzerGrid.Row;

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
        + "public char Grade { get; set; } public char? NGrade { get; set; } public bool Flag { get; set; } public bool? NFlag { get; set; } public Status Status { get; set; } public Status? NStatus { get; set; } public Status? NOther { get; set; } "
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
        "x.Str + V == \"a\"", "V + x.Str == \"a\"", "x.Grade == V", "x.NGrade == V", "(int)x.Status == V", "(int)x.Size == V", "x.Status == V", "x.NStatus != V", "x.NStatus > V", "(x.NStatus ?? x.NOther) == V", "x.NFlag == V", "x.Flag && V",
        "x.NStr == V", "x.Str.ToLower() == V", "x.Guid == V", "x.Date > V", "x.Str.Substring(V) == \"a\"", "x.Str.Replace(\"a\", V) == \"b\"",
        "x.NStr != V && x.Str.Replace(\"a\", x.NStr) == \"b\"", "x.NStr == V || x.Str.Replace(\"a\", x.NStr) == \"b\"",
        "(object)x.Count == V", "V != (object?)x.NCount", "x.Str == (object)V", "(object)x.Str.Length == V", "((object?)x.NCount ?? V) == null", "(object)x.Flag == V", "(object)(int)x.Grade == V",
    ];

    // What the code says of a value though its type can hold null, or is one an object hides (#644).
    private static readonly (string Text, string? Captured)[] DecidedForms =
    [
        ("string.Empty", null), ("(object)string.Empty", null), ("v + \"\"", "string?"), ("(object)(v + \"\")", "string?"), ("(object)(v + v)", "string?"), ("$\"{v}\"", "string?"), ("(object)$\"{v}\"", "int"), ("(IComparable)$\"{v}\"", "int"),
        ("(IFormattable)$\"{v}\"", "int"), ("(object)(FormattableString)$\"{v}\"", "int"),
        ("65.5m as object", null), ("65m as object", null), ("65.5 as IFormattable", null), ("\"a\" as object", null), ("v as object", "decimal"), ("v as object", "decimal?"), ("v as object", "string?"), ("(v + \"\") as object", "string?"), ("v as string", "object"), ("v as decimal?", "decimal"), ("(object)v as decimal?", "decimal"), ("(object)v as Guid?", "Guid"), ("v as int?", "decimal"), ("(object)v as int?", "decimal?"),
        ("new decimal(65.5)", null), ("(object)new decimal(65.5)", null), ("(object)new decimal(65)", null), ("(object)new decimal(65.5f)", null), ("(object)new decimal(v)", "double"), ("(object)new decimal(655, 0, 0, false, 1)", null), ("(object)new decimal(lo: 655, mid: 0, hi: 0, isNegative: false, scale: (byte)1)", null), ("(object)new decimal(65.1)", null), ("(object)new string('a', 2)", null), ("(object)new Guid()", null),
        ("v ?? \"a\"", "string?"), ("(object)(v ?? \"a\")", "string?"), ("(object)(v ?? 5)", "int?"), ("(v ?? 0.1)", "int?"), ("(object)(v ?? 0.1)", "int?"), ("(new int?(v) ?? 0.1)", "int"), ("(object?)v ?? 5", "int?"), ("(object?)v ?? \"a\"", "int?"), ("(object?)v ?? 5m", "int?"), ("(object)(v ?? w)", "string? v, string? w"),
        ("(object)(v ? \"a\" : \"b\")", "bool"), ("(object?)(v ? \"a\" : null)", "bool"), ("(v ? (object)\"a\" : 5)", "bool"), ("(v ? (object)5 : 65.5m)", "bool"), ("(object)(v ? 5 : 6)", "bool"), ("(object)(v switch { 1 => \"a\", _ => \"b\" })", "int"), ("(object)v!", "string?"),
        ("(object)(v == 1)", "int"), ("(object)(v * 2)", "int"), ("(object)(v is null)", "string?"), ("new int?(5)", null), ("(object)new int?(5)", null), ("new int?()", null), ("new decimal?(65.5m)", null), ("(object)new decimal?(65m)", null), ("new decimal?(v)", "decimal"), ("\"a\" ?? v", "string?"), ("(object)(\"a\" ?? v)", "string?"), ("(object)\"a\" as string", null),
        ("(object)(v ? 65.5 : 66.5)", "bool"), ("(object)(v ? 65.5 : 66)", "bool"), ("(v ? (object)65.5 : 66.5m)", "bool"), ("(object)(v ? double.NaN : double.PositiveInfinity)", "bool"), ("(object)(v ? double.NaN : 5)", "bool"), ("(object)double.MaxValue", null), ("(object)decimal.One", null),
        ("true ? v : (Guid?)null", "Guid"), ("(object)(false ? null : v + \"\")", "string?"), ("(object)(true ? v : (decimal?)null)", "decimal"),
        ("typeof(int)", null), ("(object)typeof(int)", null), ("(Func<string, int>)int.Parse", null), ("(object)(Func<string, int>)int.Parse", null),
    ];

    private static readonly string[] KeySlots =
        ["V", "x.NCount ?? V", "x.NAmount ?? V", "x.NStatus ?? V", "x.NGuid ?? V", "x.NStr ?? V", "x.Str + V", "x.Str.Substring(1, V)", "x.Str.Replace(\"a\", V)",
         // A value where nothing of the row may be left in the key (#662).
         "V ?? x.NStr", "V ?? x.NCount", "V ?? x.Count", "V ?? x.NGuid", "V ?? (object)x.Count", "x.NStr ?? V ?? x.Str", "V ?? x.NStr ?? x.Str", "x.Str + (V ?? x.NStr)", "\"b\" + (V ?? x.NStr)", "(V ?? x.NStr)!.ToLower()", "(V ?? x.NStr)!.Length", "(V ?? x.NCount).HasValue", "(V ?? x.NCount)!.Value"];

    private static IEnumerable<Row> ValueRows()
    {
        // The name of a property is a text the compiler writes, and reads nothing.
        foreach (var none in new[] { "null", "default", "nameof(x.Str)", "(object)nameof(x.Count)" })
        {
            foreach (var slot in ConditionSlots) yield return new Row(true, "x => " + slot.Replace("V", none));
            foreach (var slot in KeySlots) yield return new Row(false, "x => " + slot.Replace("V", none));
        }

        foreach (var (text, captured) in DecidedForms)
        {
            foreach (var slot in ConditionSlots) yield return new Row(true, "x => " + slot.Replace("V", $"({text})"), captured);
            // Of a ?? over a FormattableString the compiler writes a tree the runtime does not make.
            foreach (var slot in KeySlots.Where(slot => !text.StartsWith("(IFormattable)$", StringComparison.Ordinal) || !slot.Contains("??", StringComparison.Ordinal)))
                yield return new Row(false, "x => " + slot.Replace("V", $"({text})"), captured);
        }

        foreach (var (type, literal) in ValueTypes)
        {
            var constant = literal is "5" ? $"({type}){literal}" : literal;
            List<(string Text, string? Captured, string? Constant)> forms =
            [
                (constant, null, null), ("v", type, null), ("v", type + "?", null), ("v", type, literal), ($"default({type})", null, null), ($"default({type}?)", null, null),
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

            // A char beside every number under two casts, of which each may be left out (#619).
            if (type is "char" or "char?")
                foreach (var (to, _) in Properties())
                foreach (var (_, other) in Properties().Where(one => one.Type.TrimEnd('?') is "char" or "short" or "int" or "uint" or "long" or "decimal"))
                {
                    yield return new Row(true, $"x => ({to})x.{name} == x.{other}");
                    yield return new Row(true, $"x => ({to})(int{(type is "char?" ? "?" : "")})x.{name} == x.{other}");
                }

            foreach (var (to, other) in Properties())
            {
                yield return new Row(false, $"x => ({to})x.{name}");
                yield return new Row(true, $"x => ({to})x.{name} == v", to);
                yield return new Row(true, $"x => x.{name} == x.{other}");
                yield return new Row(false, $"x => x.{name} ?? x.{other}");

                // A value in front of a ??, which C# converts before the database sees it.
                if (type.EndsWith('?') || ReferenceTypes.Contains(type)) yield return new Row(false, $"x => v ?? x.{other}", type);
            }
        }
    }

    // The catalogue of the translator's sweep at depth two (#548), with what its lambdas capture as
    // parameters, so that a null it captured is a variable that can hold one.
    private static IEnumerable<Row> DepthTwoRows()
    {
        (string Type, string Name)[] captured = [("string", "c"), ("string?", "n"), ("bool", "f"), ("bool", "g"), ("int?", "ni")];
        foreach (var row in DepthTwoCatalogue.Build(DepthTwoTables.Of(Shipped.Spelling)))
        {
            var used = captured.Where(one => Regex.IsMatch(row.Lambda, $@"(?<![\w.""]){one.Name}(?![\w""])")).ToList();
            yield return new Row(row.Kind == ParityKind.Filter, row.Lambda, used.Count == 0 ? null : string.Join(", ", used.Select(one => $"{one.Type} {one.Name}")));
        }
    }

    private const string ShapesModel = Shared
        + "public interface IDoc { int Count { get; } string Str { get; } } public class DocBase { public int Based { get; set; } } "
        + "public struct Money { public decimal Amount { get; set; } } public class Inner { public string Name { get; set; } = \"\"; public string? Note { get; set; } } public sealed class InnerPlus : Inner { public int More { get; set; } } "
        + "public class Keyed<T> { public T Key { get; set; } = default!; } public class Named<T> where T : notnull { public T Name { get; set; } = default!; } public class Tagged<T> where T : class { public T Tag { get; set; } = default!; } public class Loose<T> where T : class? { public T Any { get; set; } = default!; } "
        + "public sealed class OfKey : Keyed<string> { } public sealed class OfName : Named<string> { } public sealed class OfTag : Tagged<string> { } public sealed class OfAny : Loose<string> { } "
        + "public sealed class DocPlus : Doc { public int Extra { get; set; } public string? Remark { get; set; } } public sealed class DocMinus : Doc { public string? Remark { get; set; } } "
        + "public class Doc : DocBase, IDoc { public int Count { get; set; } public long Long { get; set; } public uint? NUint { get; set; } public short Small { get; set; } public decimal Amount { get; set; } public double Dbl { get; set; } public double? NDbl { get; set; } public float? NFlt { get; set; } public char Grade { get; set; } public char? NGrade { get; set; } "
        + "public int? NCount { get; set; } public Status Status { get; set; } public Status? NStatus { get; set; } public bool Flag { get; set; } public bool? NFlag { get; set; } public string Str { get; set; } = \"\"; public string? NStr { get; set; } public int[] Tags { get; set; } = []; "
        + "public System.Collections.Generic.List<int> List { get; set; } = []; public System.Collections.Generic.List<Uri> Links { get; set; } = []; public Uri Link { get; set; } = null!; public System.Collections.Generic.Dictionary<string, int> Map { get; set; } = []; public short? NSmall { get; set; } public Inner Inner { get; set; } = new(); public Money Money { get; set; } public Money? NMoney { get; set; } public DateTime Date { get; set; } public Guid Guid { get; set; } public int Field; "
        + "public OfKey OfKey { get; set; } = new(); public OfName OfName { get; set; } = new(); public OfTag OfTag { get; set; } = new(); public OfAny OfAny { get; set; } = new(); }";

    // What stands where the translator has a case for it, and where it has none, by the kind of node.
    private static readonly Row[] ShapeRows =
    [
        // A cast on a path: to a derived type it is a step, to any other it is not.
        .. Conditions("((DocPlus)x).Extra == 5", "((DocPlus)x).Status == Status.Final", "((DocPlus)(object)x).Extra == 5", "((DocPlus)(DocPlus)x).Extra == 5", "((IDoc)x).Count == 5", "((DocBase)x).Based == 5", "(x as DocBase)!.Based == 5", "((Doc)x).Count == 5",
            "((DocPlus)x).Remark != null && x.Str.Replace(\"a\", ((DocPlus)x).Remark) == \"b\"", "((DocPlus)x).Remark != null && x.Str.Replace(\"a\", ((DocMinus)x).Remark) == \"b\""),
        .. Keys("((IDoc)x).Str", "((IDoc)x).Str.ToLower()", "((Inner)x.Inner).Name", "((InnerPlus)x.Inner).More", "((Doc)x).Str", "((object)x).ToString()", "x.Str as object", "x.Inner.Name", "x.Money.Amount", "x.NMoney!.Value.Amount", "x.Field"),

        // A node the translator has no case for.
        .. Keys("new { x.Count, x.Str }", "new { x.Count }", "x", "new DateTime(x.Count, 1, 1)", "new[] { x.Str, x.NStr }", "new string[x.Count]", "new Inner { Name = x.Str }", "new System.Collections.Generic.List<int> { x.Count }", "(Func<int>)(() => x.Count)", "new Tuple<int, string>(x.Count, x.Str)",
            "$\"{x.Count}\"", "$\"{x.Str}-{x.Count}\"", "x.Tags[0]", "x.List[0]", "x.Str[0]", "x.Tags", "x.Tags.Length", "x.List.Count", "(x.Inner ?? null)!.Name", "x.Flag ? x.Count : 1", "x.Money", "typeof(Doc) == x.GetType()"),
        .. Conditions("x is DocPlus", "!(x is DocPlus)", "x.Count > 1 && x is DocPlus", "x.Str is string", "x.Inner is InnerPlus", "x == null", "x.Inner == null", "x.NMoney == null", "x.NMoney.HasValue", "x.Tags[0] == 1", "x.List[0] == 1", "x.Str[0] == 'a'",
            "x.List.Contains(x.Count)", "$\"{x.Count}\" == \"1\"", "x.Str + $\"{5}\" == \"a5\"", "x.Str.Replace(\"a\", $\"{x.Count}\") == \"b\"", "x.Count.Equals(1)", "object.Equals(x.Count, 1)"),

        // A condition where a value stands, and a value where a condition does.
        .. Conditions("(x.Count > 1) == true", "!x.Flag == true", "(x.Str == null) == x.Flag", "x.Flag == (x.Count > 1 && x.Flag)", "(x.Count == 1) != x.Flag", "((bool?)(x.Count > 1) ?? true) == true", "((x.Count > 1) == null) == false",
            "(bool)x.NFlag", "!(bool)x.NFlag", "x.NFlag!.Value", "(bool)x.NFlag == true", "(bool)(object)x.Flag", "(bool)(bool?)x.Flag", "x.Flag && true", "true", "!true || x.Flag", "x.Flag == x.NCount.HasValue", "x.Flag & x.Flag", "x.NFlag == null",
            "Sql.Raw<bool>(\"{Count} > 1\") == true", "Sql.Raw<bool?>(\"{Count} > 1\").Value", "(bool)Sql.Raw<bool?>(\"{Count} > 1\")", "Sql.Raw<bool?>(\"{Count} > 1\") ?? true"),
        .. Keys("x.Count > 1", "!x.Flag", "x.Flag && x.Flag", "x.Str == null", "x.NCount.HasValue", "x.Flag", "x.NFlag", "x.Str + (x.Count > 1)", "x.NFlag ?? (x.Count > 1)", "x.NFlag ?? !x.Flag"),

        // A null test of an enum (#605), and what is no null test of one.
        .. Conditions("x.NStatus == null", "null != x.NStatus", "x.NStatus == default", "x.NStatus != default(Status?)", "x.Status == null", "!(x.NStatus == null)", "(int?)x.NStatus == null", "(long?)x.NStatus != null", "(byte?)x.NStatus == null", "(Size?)x.NStatus == null", "x.NStatus < null",
            "(x.NStatus ?? x.Status) == null", "x.NStatus == null && x.Count > 1", "(x.NStatus == null) == x.Flag", "x.NStatus.HasValue", "x.Status == default"),

        // A number that is not finite, which SQL Server has none of.
        .. Conditions("x.Dbl != double.NaN", "x.Dbl > double.NegativeInfinity", "x.NDbl == double.NaN", "(x.NDbl ?? 0) < double.PositiveInfinity", "x.NFlt == float.NaN", "x.Dbl != 0"),
        // A value alone, which is a key on purpose, a value a method is called on, whose argument alone reads the row, and one where nothing does (#662).
        .. Keys("1", "true", "\"a\"", "\"a\" + 1", "(int?)7", "nameof(x.Str)"), new Row(false, "x => v", "string?"), new Row(false, "x => v", "int?"),
        .. Keys("\"b\".Replace(\"a\", x.Str)", "(\"b\" ?? x.NStr).Replace(\"a\", x.Str)", "(\"b\" ?? x.NStr).Replace(\"a\", \"c\" ?? x.Str)"),

        .. Keys("x.NDbl ?? double.NaN", "x.NFlt ?? float.PositiveInfinity", "x.NDbl ?? 0"),

        // A ?? that widens (#603), alone, inside another and in a text.
        .. Conditions("(x.NCount ?? 0.5) > 1", "((long?)x.NCount ?? 0.5) > 1", "(x.NCount ?? x.NFlt ?? 0.5) > 1", "((x.NCount ?? 0.5) == x.Dbl) && x.Flag", "(x.NFlt ?? 0.5) > 1", "(x.NGrade ?? 0.5) > 1"),
        .. Keys("x.NCount ?? 0.5", "x.NCount ?? 0.5f", "x.NCount ?? 5m", "x.Str + (x.NCount ?? 0.5)"),
        new Row(false, "x => v ?? x.Dbl", "long?"), new Row(false, "x => v ?? x.Amount", "int?"), new Row(false, "x => (long?)5 ?? x.Dbl"), new Row(false, "x => v ?? x.NCount ?? x.Dbl", "long?"),

        // A number that is none beside an integer, which has no such value, and beside one that has.
        .. Keys("x.NCount ?? double.NaN", "x.NSmall ?? float.NaN", "x.NSmall ?? (double)float.PositiveInfinity", "x.NCount ?? -double.PositiveInfinity", "x.NCount ?? x.NSmall ?? double.NaN", "(int?)x.NSmall ?? double.NaN",
            "x.NSmall ?? x.NFlt ?? float.NaN", "(x.NCount ?? x.Dbl) + x.Str", "x.NCount ?? double.MaxValue"),
        .. Conditions("(x.NCount ?? double.NaN) > 1", "(x.NCount ?? 0.5) < double.PositiveInfinity"),

        // The code of a char beside a number, on either side and under a cast, and a char beside a char.
        .. Keys("x.NGrade ?? 0", "(int?)x.NGrade ?? 0", "x.NCount ?? x.Grade", "x.NCount ?? (int)x.Grade", "x.NCount ?? x.NGrade ?? 0", "(int?)(x.NGrade ?? 'a') ?? 0", "(int?)x.NGrade ?? 0.5", "x.NGrade ?? 'a'", "x.NGrade ?? x.Grade",
            "x.NCount ?? 'a'", "(object)x.NGrade ?? \"a\""),
        .. Conditions("(x.NGrade ?? 0) == 65", "(x.NCount ?? x.Grade) == 65", "(x.NGrade ?? 'a') == 'b'", "(x.NGrade ?? 'a') == 65"),

        // A char compared with a number that is read too (#619), computed, under a cast and in front of
        // a value; two chars, a char and a value, and SQL written by hand on one side.
        .. Conditions("x.Grade == x.Count", "x.Count != x.Grade", "x.Grade > x.Small", "x.NGrade == x.NCount", "x.Grade == x.Str.Length", "(x.NGrade ?? 'a') == x.Count", "x.Grade == (x.NCount ?? 5)", "(int)x.Grade == x.Count", "(int?)x.NGrade < x.NSmall",
            "x.Flag && !(x.Grade == x.Count)", "(x.Grade == x.Count) == x.Flag", "x.Grade == x.Dbl", "x.Grade == (int)x.Status",
            "(int)x.Grade == x.Long", "(int?)x.NGrade < x.NUint", "(long)(int)x.Grade == x.Count", "(double)(int)x.Grade == x.Dbl", "(object)x.Grade == (object)x.Count", "x.Grade == (int)x.Long", "(int)x.Grade == x.Grade",
            "x.Grade == x.NGrade", "x.Grade == (x.NGrade ?? 'a')", "(int)x.Grade == (int)x.NGrade!.Value", "x.Grade == 5", "5 < x.Grade", "x.Count == 'a'", "x.Grade == Sql.Raw<int>(\"{Count}\")", "Sql.Raw<char>(\"{Grade}\") == x.Count", "x.NGrade == Sql.Raw<int?>(\"{NCount}\")"),

        // The code of a char where it is not compared (#623): joined, handed to a method, in a ??; and where it is.
        .. Conditions("x.Str + (int)x.Grade == \"a\"", "(int)x.Grade + x.Str == \"a\"", "x.Str + (object)(int)x.Grade == \"a\"", "x.Str + (long)(int)x.Grade == \"a\"", "x.Str + +x.Grade == \"a\"", "x.Str + (int?)x.NGrade == \"a\"",
            "x.Str + x.Grade == \"a\"", "x.Str + (object)x.Grade == \"a\"", "x.Str.Substring(x.Grade) == \"a\"", "x.Str.Substring((int)x.Grade) == \"a\"", "x.Str.Substring(1, x.Grade).Length > 1", "x.Str.Substring(x.Grade).Length == x.Count",
            "(int)(x.NGrade ?? 'a') == 65L", "(int)x.Grade == 65L", "(int?)x.NGrade == 70000L", "(int)(x.NGrade ?? 'a') > 70000", "(int)x.Grade == null", "(int)x.Grade == Sql.Raw<int>(\"{Count}\")", "((int)x.Grade == 65) == x.Flag", "x.Str.Substring((int)x.Grade == 65 ? 1 : 2) == \"a\""),
        .. Keys("(int)x.Grade", "(int?)x.NGrade", "+x.Grade", "(object)(int)x.Grade", "(int)(x.NGrade ?? 'a')", "x.Str + (int)x.Grade", "x.Str.Substring(x.Grade)", "(object)(int)x.Grade ?? \"a\"", "(object)x.NGrade ?? (int)x.Grade", "(int)(x.NGrade ?? 'a') + x.Str"),
        new Row(true, "x => (x.NGrade ?? 'a') == v", "int?"), new Row(true, "x => (x.NGrade ?? 'a') == v", "char?"), new Row(true, "x => (int)(x.NGrade ?? 'a') == v", "long"),

        // Two kinds of value beside each other under object (#623), and two of one kind.
        .. Conditions("x.Str == (object)x.Count", "(object)x.Count != x.Str", "(object)x.Flag == (object)x.Count", "(object)x.Str == (object)5", "x.Str == (object)5", "(object)\"a\" != (object)x.Count", "(object)x.Str.Length == (object)x.Str", "((object)x.NStr ?? x.Count) == null",
            "((object)x.NCount ?? \"a\") == (object)5", "(IComparable)x.Str == (IComparable)x.Count", "x.Str == (object)Sql.Raw<int>(\"{Count}\")", "(object)x.Status == x.Str", "(object)x.Money == (object)x.Str",
            "(object)x.Str == x.Str", "x.Str == (object)x.Grade", "(object)x.Count == (object)x.Small", "(object)x.Count == (object)5L", "(object)x.NStr == null", "(object)x.NCount != default", "(x.NStr ?? (object)\"a\") == (object)x.Str", "((object)x.NStatus ?? x.Str) == (object)x.Count", "((object)x.NStatus ?? x.NCount) == (object)x.Count"),

        // The code of a char through a nullable, and SQL by hand whose type says it is one.
        .. Conditions("((int?)x.Grade)!.Value == 65", "((int?)x.NGrade).HasValue", "!((int?)x.NGrade).HasValue", "((long?)(int?)x.Grade)!.Value == 65L", "((int?)x.Grade)!.Value == x.Count", "((int?)x.Grade)!.Value == 70000", "x.Str + ((int?)x.Grade)!.Value == \"a\"", "((int?)(x.NGrade ?? 'a'))!.Value == 65", "((int?)x.NGrade).HasValue == x.Flag",
            "Sql.Raw<char>(\"{Grade}\") == 65", "(int)Sql.Raw<char>(\"{Grade}\") == 70000L", "Sql.Raw<char>(\"{Grade}\") == 70000", "x.Str + (int)Sql.Raw<char>(\"{Grade}\") == \"a\"", "x.Str.Substring((int)Sql.Raw<char>(\"{Grade}\")) == \"a\""),
        .. Keys("((int?)x.Grade)!.Value", "((int?)x.NGrade)!.Value + x.Str", "Sql.Raw<char?>(\"{NGrade}\") ?? 0", "(int)Sql.Raw<char>(\"{Grade}\")"),

        // A number under object that the property's type makes another (#625), and one no char has.
        .. Conditions("(object)x.Count == (object)65.5m", "(object)65.5 != (object)x.Count", "(object)x.NCount == (object)0.1f", "(object)x.Small == (object)65.5m", "(object)x.Long == (object)9007199254740993.0", "(object)x.Count == (object)65m", "(object)x.Small == (object)70000", "(object)x.Amount == (object)0.1", "(object)x.NFlt == (object)0.1", "(object)x.Dbl == (object)65.5m", "(object)x.Str.Length == (object)65.5m",
            "(object)x.Dbl == (object)0.1m", "(object)x.NFlt == (object)0.1m", "(object)x.Count == (object)Status.Final", "x.Str == (object)Status.Final", "(object)x.Flag == (object)Status.Final", "(object)x.Status == (object)Status.Final", "(object)x.Grade == (object)Status.Final", "(object)(int)x.Grade == (object)Status.Final",
            "(object)x.Count == (object)double.NaN", "(object)x.Str.Length == (object)double.NaN", "(object)x.Str.Length != (object)double.PositiveInfinity", "(object)(x.NCount ?? 5) == (object)float.NaN", "((object)x.NCount ?? (object)double.NaN) == null", "(object)x.Dbl == (object)double.NaN",
            "(object)(int)x.Grade == (object)70000", "(object)(int)x.Grade == (object)5000000000L", "(object)(int)x.Grade == (object)-1", "(object)(int)x.Grade == (object)65ul", "(object)(int)x.Grade == (object)70000ul", "(object)(int)x.Grade == (object)65.5m", "(object)(int)x.Grade == (object)65m", "(object)(int)x.Grade == (object)double.NaN"),
        new Row(true, "x => (object)x.Count == (object)v", "decimal"),
        .. Keys("(object)x.NCount ?? \"a\"", "x.NStr ?? (object)5", "(object)x.NCount ?? x.Str", "((object)x.NCount ?? x.Small) ?? x.Str", "(object)x.NStr ?? x.Str", "(object)x.NCount ?? 5L", "(object)x.NFlag ?? x.NCount"),

        // What the compiler folds: a name, a ?: with a constant condition, a constant condition; and an
        // AND and an OR with a constant, which it does not.
        .. Conditions("x.Str == nameof(x.Str)", "x.Str == string.Intern(nameof(x.Str))", "x.Str + nameof(x.Count) == \"a\"", "x.Str.Replace(nameof(x.Str), \"a\") == \"b\"", "nameof(x.Str) == \"Str\"", "x.Str != null && nameof(x.Str) != x.NStr", "nameof(x.Str) == x.Str",
            "Sql.Raw<bool>(\"{\" + nameof(x.Count) + \"} > 1\")", "x.Str.Replace(\"a\", x.NStr ?? nameof(x.Str)) == \"b\"", "x.NStr != nameof(x.Str) && x.Str.Replace(\"a\", x.NStr) == \"b\"",
            "(true ? x.Count : (int)x.Amount) == 1", "(false ? x.Str + x.Amount : x.Str) == \"a\"", "(true ? x.Flag : x is DocPlus)", "(true ? x.Str + x.Amount : x.Str) == \"a\"", "(true ? 1 : x.Count) == x.Count", "x.Count == (false ? x.Count : 1)",
            "(true ? 1 : Sql.Raw<int>(\"{Count}\")) == x.Count", "x.Str.Replace(\"a\", true ? x.Str : x.NStr) == \"b\"",
            "false || true", "false || x.Flag", "true && x.Flag", "x.Flag || false", "!(true && false)"),
        .. Keys("nameof(x.Str)", "x.Str + nameof(x.Str)", "x.NStr ?? nameof(x.Str)", "true ? x.Count : x.Small", "false ? x.Count : x.Str.Length", "true ? x.Count : (int)x.Amount", "Sql.Raw<int>(\"{\" + nameof(x.Count) + \"}\")", "+(true ? x.Count : 1)"),

        // The same ?: as what a member is read of, at each step of a path (#620).
        .. Conditions("(true ? x.Inner : null!).Name == \"a\"", "(true ? x : null!).Inner.Name == \"a\"", "(true ? x.Str : \"\").Length == 1", "(false ? \"\" : x.Str).ToLower() == \"a\"", "(true ? x.NMoney : null)!.Value.Amount == 1", "(true ? x.NStatus : null)!.Value == Status.Final",
            "(true ? (DocPlus)x : null!).Extra == 5", "(true ? x as DocPlus : null)!.Extra == 5", "((DocPlus)(true ? x : null!)).Extra == 5", "(true ? (DocPlus)(false ? null! : x) : null!).Extra == 5", "(true ? (DocBase)x : null!).Based == 5", "(true ? (object)(DocPlus)x : 1) == null",
            "(true ? (DocPlus)x : null!).Remark != null && x.Str.Replace(\"a\", ((DocPlus)x).Remark) == \"b\"", "(true ? (DocPlus)x : null!).Remark != null && x.Str.Replace(\"a\", ((DocMinus)x).Remark) == \"b\"",
            "((DocPlus)(true ? x : null!)).Remark != null && x.Str.Replace(\"a\", ((DocMinus)x).Remark) == \"b\"", "(true ? x.NStatus : x.NStatus) == Status.Final", "(true ? x.List : null!)[0] == 1", "x.Str == (true ? new Inner() : x.Inner).Name"),
        .. Keys("(true ? x.Inner : null!).Name", "(true ? (DocPlus)x : null!).Extra", "((DocPlus)(true ? x : null!)).Extra", "(true ? (IDoc)x : null!).Str", "(true ? x.Inner : x.Inner).Note"),

        // An enum's null test over what the translator refuses by itself, an order against a null, and
        // the text of a struct's default.
        .. Conditions("(x.NStatus ?? (Status)x.Amount) == null", "(x.NStatus ?? (Status)x.Amount) != null", "x.NStatus > default(Status?)", "x.NStatus > null", "x.NCount > default(int?)", "x.Str + default(DateTime) == \"a\"", "x.Str + default(int) == \"a\"",
            "x.Str + default(DateTime?) == \"a\""),

        // An indexer, and a member of what it returns, which a spelling of a third party may have.
        .. Conditions("x.Links[0].Host == \"a\"", "x.Map[\"a\"] == 1", "((IDoc)x).Count == 1", "x.Link.Host == \"a\"", "x.List[x.List[0]] == 1"),
        .. Keys("x.Links[0]", "x.Links[0].Host.Length", "x.Str[0]", "((IDoc)x).Count"),

        // What a base type declares as T, and a constant cast to the nullable of another number.
        .. Keys("x.Str.Replace(\"a\", x.OfKey.Key)", "x.Str.Replace(\"a\", x.OfName.Name)", "x.Str.Replace(\"a\", x.OfTag.Tag)", "x.Str.Replace(\"a\", x.OfAny.Any)", "x.Str.Replace(\"a\", x.Inner.Note)", "x.Str.Replace(\"a\", x.Inner.Name)"),
        .. Conditions("x.NGrade == (int?)70000L", "x.NGrade == (int?)65L", "x.NGrade == unchecked((int?)4294967361L)", "(int?)x.NStatus == (int?)1L"),

        // A cast to an interface, ValueType or Enum wherever it stands, one the compiler writes included, and what is none (#763).
        .. Conditions("(IComparable)x.Count == (IComparable)5", "(IComparable)x.Str != (IComparable)\"a\"", "(IComparable)x.NCount != null", "(IFormattable)(ISpanFormattable)x.Count == (IFormattable)(ISpanFormattable)5", "(object)(IComparable)x.Count == (object)5", "(IComparable)(object)x.Str == null",
            "(ValueType)x.Count == (ValueType)5", "(Enum)x.Status == (Enum)Status.Final", "(Enum)x.NStatus == null", "((Enum)x.NStatus ?? x.Status) == null", "((IComparable)x.NCount ?? 5) == (IComparable)5", "((IComparable)x.NStr ?? x.Str) == (IComparable)\"a\"", "(x.NCount ?? (IComparable)5) == null", "(x.NStr ?? (IComparable)5) == null",
            "(System.Collections.Generic.IEnumerable<int>)x.List == null", "(System.Collections.Generic.IEnumerable<char>)x.Str == \"a\"", "x.Str + (IComparable)x.Count == \"a\"", "x.Str + (IComparable)5 == \"a\"", "x.Flag && (IComparable)x.Count == null", "!((IComparable)x.Count == null)", "((IComparable)x.Count).CompareTo(5) == 0",
            "(IComparable)Sql.Raw<int>(\"{Count}\") == (IComparable)5", "(IDoc)x == null", "x.Str == (IComparable)\"a\"", "(IComparable)Sql.Unchecked(x.Count) == (IComparable)5", "Sql.Unchecked((IComparable)x.Count) == (IComparable)5", "Sql.Unchecked((IComparable)x.Count == (IComparable)5) && x.Flag", "Sql.Unchecked((IComparable)x.Count == (IComparable)5) && (IComparable)x.Str != null",
            "Sql.Unchecked<IComparable>(x.Count) == null", "Sql.Unchecked<IComparable>(x.Str) == null", "x.Str.Replace(\"a\", Sql.Unchecked(x.Str)) == \"b\" && (IComparable)x.Count == null", "(true ? x.Flag : (IComparable)x.Count == null)", "(false ? x.Flag : (IComparable)x.Count == null)", "x.Str.Replace(\"a\", x.Str + (object)x.Str) == \"b\"", "x.Str.Replace(\"a\", x.Str + (IComparable)x.Count) == \"b\"", "x.Str.Replace(\"a\", Sql.Unchecked(x.Str + (object)x.Str)) == \"b\""),
        .. Keys("(IComparable)x.Count", "(IComparable)x.Str", "(ValueType)x.Count", "(Enum)x.Status", "(object)(IComparable)x.Count", "(IComparable)x.NCount ?? 5", "x.NCount ?? (IComparable)5", "x.NStr ?? (IComparable)5", "x.Str + (IComparable)x.Count", "(System.Collections.Generic.IReadOnlyList<int>)x.List", "Sql.Unchecked((IComparable)x.Count)", "Sql.Unchecked<ValueType>(x.Count)", "Sql.Unchecked((Enum)x.Status)", "(IComparable)5"),

        // A cast to object by hand of what a + joins, a class alone, and of two joined as one; the same cast anywhere else is taken (#763).
        .. Conditions("(object)x.Str + \"a\" == \"b\"", "x.Str + (object)x.NStr == \"b\"", "(object)(x.Str + x.NStr) + \"a\" == \"b\"", "x.Str + (object)x.Count == \"b\"", "x.Str + (object)(object)x.Count == \"b\"", "x.Str + (object)5 == \"b\"", "x.Str + (object)\"a\" == \"b\"", "x.Str + ((object)x.NStr ?? x.Str) == \"b\"", "x.Str + (object)(x.NStr ?? x.Str) == \"b\"",
            "x.Str + (object)Sql.Raw<string>(\"{Str}\") == \"b\"", "(object)(x.Str + x.NStr) == \"b\"", "Sql.Unchecked((object)x.Str) + \"a\" == \"b\"", "Sql.Unchecked((object)x.Str + \"a\") == \"b\"", "(object)Sql.Unchecked(x.Str) + \"a\" == \"b\"", "(object)Sql.Unchecked(x.Str + x.NStr) + \"a\" == \"b\""),
        .. Keys("(object)x.Str + \"a\"", "x.Str + (object)x.NStr", "(object)(x.Str + x.NStr) + \"b\"", "x.Str + (object)x.Count", "x.Str + x.List", "x.Str + (object)x.List", "x.Count + ((object)x.Str + \"a\")", "(x.Str + (object)x.NStr).Length", "(object)x.Str", "(object)x.NStr ?? x.Str", "Sql.Unchecked((object)x.Str) + \"a\"", "x.Str + Sql.Unchecked((object)(x.Str + x.NStr))", "(object)Sql.Unchecked(x.Str) + \"a\""),
    ];

    private static IEnumerable<Row> Conditions(params string[] lambdas) => lambdas.Select(lambda => new Row(true, "x => " + lambda));

    private static IEnumerable<Row> Keys(params string[] lambdas) => lambdas.Select(lambda => new Row(false, "x => " + lambda));

    // Every shape once more with the entity behind a ?: the compiler takes out, wherever it is read.
    private static IEnumerable<Row> ChoiceRows()
        => ShapeRows.Select(row => row with { Lambda = "x => " + Regex.Replace(row.Lambda["x => ".Length..], @"(?<![\w.""{])x(?![\w""])", "(true ? x : null!)") });

    // Every shape inside Sql.Unchecked: as a whole, and each property it reads by itself. And a value inside it, in each form the code
    // decides or a variable has, in every place a value stands: the translator takes the marker out before it reads anything (#715).
    private static IEnumerable<Row> UncheckedRows()
        => ShapeRows.SelectMany(row => new[]
           {
               row with { Lambda = $"x => Sql.Unchecked({row.Lambda["x => ".Length..]})" },
               row with { Lambda = "x => " + Regex.Replace(row.Lambda["x => ".Length..], @"(?<![\w.""{])x\.\w+(?![\w""(])", "Sql.Unchecked($0)") },
           });

    private static IEnumerable<Row> UncheckedValueRows()
    {
        foreach (var (text, captured, held) in DecidedForms.Select(form => (form.Text, form.Captured, (string?)null))
                     .Concat(ValueTypes.SelectMany(value => new (string, string?, string?)[] { (value.Literal, null, null), ("v", value.Type, null), ("v", value.Type + "?", null), ("v", value.Type, value.Literal), ($"default({value.Type}?)", null, null) })))
        foreach (var marked in AtEveryDepth(text))
        {
            foreach (var slot in ConditionSlots) yield return new Row(true, "x => " + slot.Replace("V", $"({marked})"), captured, held);
            foreach (var slot in KeySlots.Where(slot => !text.StartsWith("(IFormattable)$", StringComparison.Ordinal) || !slot.Contains("??", StringComparison.Ordinal)))
                yield return new Row(false, "x => " + slot.Replace("V", $"({marked})"), captured, held);
        }
    }

    // A constant, and what C# folds around one while no call stands in it (#772): each alone, each around each of the
    // conversions and the sign, and the marker at every depth of that.
    private static readonly string[] Constants = ["5", "70000", "65.5", "65.5m", "double.NaN", "float.PositiveInfinity", "'a'", "Status.Final", "true", "\"a\"", "(string?)null", "(int?)null"];
    private static readonly string[] Around = ["-V", "(double)V", "(decimal)V", "(int)V", "(object)V", "(double?)V", "(int?)V"];
    private static readonly string[] AroundAlone = [.. Around, "V", "+V", "~V", "!V", "(float)V", "(long)V", "(char)V", "(Status)V", "(string?)V", "V as object", "V * 2", "V + V", "V == V", "V ?? V", "true ? V : null", "true ? V : V", "false ? null : V", "new decimal(V)", "new int?(V)", "V ?? 0.1"];

    // What makes another value of one, or a null: where an operator is folded as another, or an as as a cast, a value is told by one of ConstantConditions.
    private static readonly string[] AroundInFull =
        ["V == 5", "V != 5", "V < 5", "V >= 70000", "V >> 1", "V << 1", "V - 1", "V & 1", "V as string", "V as int?", "V as long?", "V as Status?", "V as Size?", "(object)V as string", "(object)V as int?", "(object)V as Status?", "(object)V as IComparable", "(int)(object)V",
         "(object)V == (object)V", "(object)V != (object)V", "(object)V == null", "V != V", "((double?)V).Value", "((double?)V).HasValue", "((double?)V).GetValueOrDefault()", "((int?)V).GetValueOrDefault()", "(bool?)V & (bool?)null", "(bool?)false & (bool?)null", "$\"{V}\"", "$\"{V,3}\"", "true ? V : (string?)null"];

    // Where what a constant is decides, and not its type alone.
    private static readonly string[] ConstantConditions = ["x.Grade == V", "(int)x.Grade == V", "(object)x.Count == V", "(object)x.Str.Length == V", "(int)x.Size == V", "x.NStr == V", "x.NStatus > V", "x.Str.Replace(\"a\", V) == \"b\"", "Sql.Raw<bool>(V)"];
    private static readonly string[] ConstantKeys = ["V", "x.NCount ?? V", "V ?? x.NStr", "V ?? x.NCount", "Sql.Raw<int>(V)"];

    // And where a bool decides, or a null in front of what a filter takes in one order alone.
    private static readonly string[] ConditionsInFull =
        [.. ConstantConditions, "x.Str.Replace(\"a\", V ? \"b\" : null) == \"b\"", "x.Str.Replace(\"a\", V ? null : \"b\") == \"b\"", "x.NCount == V", "V == x.NCount", "x.Str.Length == V", "(object)x.Str == (object?)V", "x.Str + V == \"a\""];
    private static readonly string[] KeysInFull = [.. ConstantKeys, "x.NCount ?? (V ? 5 : double.NaN)", "x.NCount ?? (V ? double.NaN : 5)", "(object?)x.NCount ?? V"];

    private static IEnumerable<Row> UncheckedConstantRows()
    {
        foreach (var constant in Constants)
        foreach (var (form, conditions, keys) in AroundAlone.Select(one => (Form: one.Of(constant), ConstantConditions, ConstantKeys))
                     .Concat(Around.SelectMany(outer => Around.Select(inner => (outer.Of($"({inner.Of(constant)})"), ConstantConditions, ConstantKeys))))
                     .Concat(AroundInFull.Select(one => (one.Of(constant), ConditionsInFull, KeysInFull))))
        foreach (var marked in AtEveryDepth(form).Prepend(form))
        {
            // What an integer is that C# makes of no number is unspecified, and each runtime's own.
            if (constant is "double.NaN" or "float.PositiveInfinity" && Regex.IsMatch(form, @"\((int\??|long|char|Status)\)")) continue;

            // Whether two texts are one object is the runtime's too, and the text of a number the culture's.
            if (constant is "\"a\"" && (form == "(object)V == (object)V".Of(constant) || form == "(object)V != (object)V".Of(constant)) || form.StartsWith("$\"", StringComparison.Ordinal) && constant is not ("\"a\"" or "'a'" or "(string?)null")) continue;

            foreach (var slot in conditions) yield return new Row(true, "x => " + slot.Of($"({marked})"));
            foreach (var slot in keys) yield return new Row(false, "x => " + slot.Of($"({marked})"));
        }

        foreach (var sql in new[] { "\"{Count} > 1\"", "\"\"", "\" \"", "\"{Count} = $$a$$\"", "\"{\" + nameof(x.Count) + \"}\"", "\"{\" + \"Count\" + \"} = $$a$$\"", "\"{Count}\"", "true ? \"\" : \"{Count}\"", "(string)\"\"", "\" \" + ' '", "string.Empty", "string.Empty + \"\"", "$\"{\"\"}\"", "$\"{\"\":x}\"", "$\"{{{\"Count\"}}}\"", "$\"{\"{Count}\",9}\"", "$\"{\"{Count}\",-9}\"" })
        foreach (var marked in AtEveryDepth(sql).Prepend(sql))
        {
            yield return new Row(true, $"x => Sql.Raw<bool>({marked})");
            yield return new Row(false, $"x => Sql.Raw<int>({marked})");
        }
    }

    /// <summary>The text of a value with <c>Sql.Unchecked</c> around each part of it that is a value, one at a time, and around all of them at once.</summary>
    private static IEnumerable<string> AtEveryDepth(string text)
    {
        var parts = SyntaxFactory.ParseExpression(text).DescendantNodesAndSelf().OfType<ExpressionSyntax>()
            .Where(node => node is not (PredefinedTypeSyntax or NullableTypeSyntax or ParenthesizedExpressionSyntax)
                           && !(node.Parent is CastExpressionSyntax cast && cast.Type == node) && !(node.Parent is DefaultExpressionSyntax or TypeOfExpressionSyntax or ObjectCreationExpressionSyntax)
                           && node.Parent is not (MemberAccessExpressionSyntax or NameColonSyntax) && node is not MemberBindingExpressionSyntax)
            .Select(node => node.Span).Distinct().ToList();

        foreach (var part in parts)
            yield return text.Insert(part.End, ")").Insert(part.Start, Marker);

        if (parts.Count > 1)
            yield return string.Concat(Enumerable.Range(0, text.Length + 1).Select(at =>
                new string(')', parts.Count(part => part.End == at)) + string.Concat(Enumerable.Repeat(Marker, parts.Count(part => part.Start == at))) + (at < text.Length ? text[at] : "")));
    }

    private const string Marker = "Sql.Unchecked(";

    private static readonly Lazy<List<Row>> CompiledUncheckedConstants = new(() => AnalyzerGrid.Compiling(UncheckedConstantRows(), "Doc", ValuesModel));
    private static readonly Lazy<List<Row>> CompiledUnchecked = new(() => AnalyzerGrid.Compiling(UncheckedRows(), "Doc", ShapesModel));
    private static readonly Lazy<List<Row>> CompiledUncheckedValues = new(() => AnalyzerGrid.Compiling(UncheckedValueRows(), "Doc", ValuesModel));
    private static readonly Lazy<List<Row>> CompiledChoices = new(() => AnalyzerGrid.Compiling(ChoiceRows(), "Doc", ShapesModel));
    private static readonly Lazy<List<Row>> CompiledShapes = new(() => AnalyzerGrid.Compiling(ShapeRows, "Doc", ShapesModel));
    private static readonly Lazy<List<Row>> CompiledDepthTwo = new(() => AnalyzerGrid.Compiling(DepthTwoRows(), nameof(ParityRow), ""));
    private static readonly Lazy<List<Row>> CompiledValues = new(() => AnalyzerGrid.Compiling(ValueRows(), "Doc", ValuesModel));
    private static readonly Lazy<List<Row>> CompiledTypes = new(() => AnalyzerGrid.Compiling(TypeRows(), "Wide", TypesEntity()));

    /// <summary>
    /// Every form of a value, a constant, a variable, one that can hold null, and each of them under
    /// each cast, a box among them, in every place a value stands, under every marker (#602).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Values, without overflow checks")]
    [DataRow(true, DisplayName = "Values, with overflow checks")]
    public Task A_value_in_any_form_is_reported_exactly_when_the_factory_refuses_it_whatever_it_holds(bool overflowChecks)
        => Hold(CompiledValues.Value, "Doc", ValuesModel, overflowChecks, atLeast: 4500);

    /// <summary>
    /// What a method or a property of a library returns is not said by the code: its type may be a text and
    /// its value a null, whatever its annotation promises. So a text beside a number is the factory's to
    /// refuse there, when the lambda is run (#644).
    /// </summary>
    [TestMethod]
    public async Task What_a_method_returns_is_the_factorys_to_judge()
    {
        List<Row> rows = [.. new[] { ("v.ToString()", "int"), ("string.Concat(v, \"a\")", "string?"), ("typeof(int).Name", null) }
            .Select(value => new Row(true, $"x => (object)x.Count == (object){value.Item1}", value.Item2))];
        Assert.HasCount(3, AnalyzerGrid.Compiling(rows, "Doc", ValuesModel));

        var verdicts = (await AnalyzerGrid.Run(rows, "Doc", ValuesModel, overflowChecks: false)).Where(verdict => verdict.Marker.Role != "Path").ToList();
        Assert.HasCount(rows.Count * AnalyzerGrid.Markers.Count(marker => marker.Role != "Path"), verdicts);
        Assert.IsTrue(verdicts.TrueForAll(verdict => verdict is { Reported: null, Refusal: not null }), string.Join("\n", verdicts));
    }

    /// <summary>
    /// What C# leaves open of a constant is not decided by the code either (#772): the integer it makes of a number
    /// no integer holds, which is each runtime's own, the text of a number, which is the culture's, and whether two texts
    /// are one object.
    /// </summary>
    [TestMethod]
    [DataRow("x.Grade == (int)Sql.Unchecked(float.PositiveInfinity)")]
    [DataRow("(int)x.Size == (int)Sql.Unchecked(5e10)")]
    [DataRow("Sql.Raw<bool>(\"{Count} = $$a$$\" + Sql.Unchecked(5))")]
    [DataRow("x.Str.Replace(\"a\", (object)\"a\" == Sql.Unchecked((object)\"a\") ? null : \"b\") == \"b\"")]
    public async Task What_CSharp_leaves_open_of_a_constant_is_the_factorys_to_judge(string condition)
    {
        List<Row> rows = [new Row(true, "x => " + condition)];
        Assert.HasCount(1, AnalyzerGrid.Compiling(rows, "Doc", ValuesModel));

        var verdicts = (await AnalyzerGrid.Run(rows, "Doc", ValuesModel, overflowChecks: false)).Where(verdict => verdict.Marker.Role != "Path").ToList();
        // What is computed from a property is no filter, whatever it is computed with.
        Assert.IsTrue(verdicts.Count > 0 && verdicts.TrueForAll(verdict => verdict is { Reported: null, Refusal: not null } or { Reported: "SK2014", Marker.Role: "SqlServerFilter" }), string.Join("\n", verdicts));
    }

    /// <summary>
    /// A text of a thousand parts, which nobody writes and a generator does, is judged like a short one, whether the code
    /// decides it or a variable stands in it (#772). A thousand and no more is held here: <see cref="Folding" /> walks a text
    /// in a loop, which <c>FoldingTests</c> holds, and <c>Operations.Reads</c> descends it, an operand at a time.
    /// </summary>
    [TestMethod]
    [DataRow("x.Str == P", "v", "\"b\"", "", DisplayName = "With a variable")]
    [DataRow("x.Str == P", "Sql.Unchecked(\"a\")", "\"b\"", "", DisplayName = "With the marker")]
    [DataRow("(object)x.Count == (object)(P)", "Sql.Unchecked(\"a\")", "\"b\"", "SK2001", DisplayName = "With the marker, and refused")]
    [DataRow("x.Str.Length == P", "v.Length", "1", "", DisplayName = "Of numbers")]
    public async Task A_text_of_a_thousand_parts_is_judged_like_a_short_one(string condition, string first, string part, string reported)
    {
        var row = new Row(true, "x => " + condition.Replace("P", first + string.Concat(Enumerable.Repeat(" + " + part, 1000))), "string");
        Assert.AreEqual(reported, string.Join(", ", await AnalyzerGrid.Reported(row, "Doc", ValuesModel)));
    }

    /// <summary>
    /// Every construct in every operand slot of every construct, a condition where a value stands
    /// among them, under every marker (#604).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Depth two, without overflow checks")]
    [DataRow(true, DisplayName = "Depth two, with overflow checks")]
    public Task A_construct_in_any_slot_of_a_construct_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledDepthTwo.Value, nameof(ParityRow), "", overflowChecks, atLeast: 17500, besides: AnalyzerGrid.WithoutATable);

    // Value objects with an == of their own for another type, on either side, for anything, and behind a conversion to a text;
    // types nothing says a kind of (#649, #636), and types C# makes of a value (#743). Each operator of those hands out
    // a null wherever its signature leaves room for one, so that what is reported rests on the signature.
    private static readonly string OwnModel = Shared
        + "public class Ci { public string V { get; set; } = \"\"; public static bool operator ==(Ci? a, string? b) => a?.V == b; public static bool operator !=(Ci? a, string? b) => !(a == b); "
        + "public static bool operator ==(string? b, Ci? a) => a?.V == b; public static bool operator !=(string? b, Ci? a) => !(a == b); "
        + "public static bool operator <(Ci a, string b) => false; public static bool operator >(Ci a, string b) => false; "
        + "public static bool operator ==(Ci? a, Ci? b) => a?.V == b?.V; public static bool operator !=(Ci? a, Ci? b) => !(a == b); } public class Cii : Ci { } "
        + "public struct Shift { public int V { get; set; } public static bool operator ==(Shift a, int b) => a.V == b; public static bool operator !=(Shift a, int b) => !(a == b); } "
        + "public struct ByRef { public int V { get; set; } public static bool operator ==(in ByRef a, in int b) => a.V == b; public static bool operator !=(in ByRef a, in int b) => a.V != b; } "
        + "public class Any { public static bool operator ==(Any? a, object? b) => ReferenceEquals(a, b); public static bool operator !=(Any? a, object? b) => !(a == b); } "
        + "public class Worded { public static implicit operator string(Worded? w) => \"\"; } "
        + Made("Made", "", "Made", "string", "s is null ? null! : new()") + Made("Taking", "", "Taking", "string?", "new()")
        + Made("Handed", "[return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(s))] ", "Handed?", "string?", "s is null ? null : new()")
        + Made("Echoed", "[return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(s))] ", "Echoed", "string?", "s is null ? null! : new()")
        + Made("Perhaps", "", "Perhaps?", "string?", "null") + Made("Unsure", "[return: System.Diagnostics.CodeAnalysis.MaybeNull] ", "Unsure", "string?", "null")
        + Made("Sure", "[return: System.Diagnostics.CodeAnalysis.NotNull] ", "Sure?", "string?", "new()")
        // One from a number, which hands out a null for the number a variable holds, one from a struct whose default holds a null,
        // and one that hands out a type derived from the one it says.
        + Made("Counted", "", "Counted", "int", "s == 1 ? null! : new()")
        + "public readonly struct Slug(string v) { private readonly string _v = v; public static implicit operator string(Slug s) => s._v; } "
        + Made("Shape", "", "Shape", "string", "s is null ? null! : new Round()") + "public class Round : Shape { } "
        + "public struct Stamp { public static implicit operator Stamp(int i) => new(); public static bool operator ==(Stamp a, Stamp b) => true; public static bool operator !=(Stamp a, Stamp b) => false; } "
        + "public struct Late { public static implicit operator Late?(int i) => null; public static bool operator ==(Late a, Late b) => true; public static bool operator !=(Late a, Late b) => false; } "
        + "public class Coin { public static explicit operator int(Coin c) => 5; public static explicit operator ushort(Coin c) => 5; public static explicit operator DateTime(Coin c) => default; } "
        + "\n#nullable disable\n" + Made("Silent", "", "Silent", "string", "null") + "\n#nullable enable\n"
        + "public class Doc { public string Str { get; set; } = \"\"; public string? NStr { get; set; } public Ci Ci { get; set; } = new(); public Ci? NCi { get; set; } public Shift Shift { get; set; } public Shift? NShift { get; set; } public Any Any { get; set; } = new(); public ByRef ByRef { get; set; } "
        + "public Worded Worded { get; set; } = new(); public System.Numerics.BigInteger Big { get; set; } public System.Numerics.BigInteger? NBig { get; set; } public byte[] Bytes { get; set; } = []; "
        + "public System.Net.IPAddress? Ip { get; set; } public int[] Numbers { get; set; } = []; public System.Collections.Generic.IList<string> Tags { get; set; } = []; public Status Status { get; set; } public Status? NStatus { get; set; } "
        + "public object? Thing { get; set; } public int Count { get; set; } "
        + string.Join(" ", MadeTypes.Select(type => $"public {type}? {type} {{ get; set; }}")) + " }";

    private static string[] MadeTypes => ["Made", "Taking", "Handed", "Echoed", "Perhaps", "Unsure", "Sure", "Stamp", "Late", "Silent", "Counted", "Shape", "Round"];

    private static string Made(string type, string attributes, string returned, string taken, string body)
        => $"public class {type} {{ {attributes}public static implicit operator {returned}({taken} s) => {body}; "
           + $"public static bool operator ==({type} a, {type} b) => ReferenceEquals(a, b); public static bool operator !=({type} a, {type} b) => !(a == b); }} ";

    private static readonly Lazy<List<Row>> CompiledOwn = new(() => AnalyzerGrid.Compiling(OwnRows(), "Doc", OwnModel));

    private static IEnumerable<Row> OwnRows()
    {
        string[] properties = ["Ci", "NCi", "Shift", "NShift", "Any", "ByRef", "Worded", "Big", "NBig", "Bytes", "Ip", "Numbers", "Tags", "Status", "NStatus", "Thing", "Str", "Count"];
        (string Text, string? Captured)[] values =
        [
            ("\"a\"", null), ("'a'", null), ("5", null), ("5L", null), ("null", null), ("(string?)null", null), ("(object)\"a\"", null), ("(object)'a'", null), ("(object)5", null), ("new Ci()", null), ("new Cii()", null), ("(object)new Ci()", null),
            ("v", "string"), ("v", "string?"), ("v", "object"), ("v", "object?"), ("v", "int"), ("v", "int?"), ("v", "char"), ("v", "Ci"), ("v", "Ci?"), ("v", "IComparable"), ("(v ?? \"a\")", "string?"), ("(v + \"\")", "string?"), ("(object)(v + \"\")", "string?"),
            ("(v ? \"a\" : \"b\")", "bool"), ("(v ? \"a\" : null)", "bool"), ("(v ? (object)\"a\" : 5)", "bool"), ("(v ? (object)\"a\" : 'b')", "bool"), ("(object)$\"{v}\"", "int"), ("Sql.Raw<string>(\"'a'\")", null), ("(object)Sql.Raw<string>(\"'a'\")", null), ("x.Str", null), ("(object)x.Str", null),
        ];
        string[] conditions =
        [
            "P == V", "V == P", "P != V", "!(P == V)", "P < V", "(object)P == V", "(object?)P == V", "V != (object?)P", "((object?)P ?? V) == V", "((object?)P ?? V) == null", "((object?)P ?? x.Thing) == V", "((object?)x.Thing ?? P) == V", "(P ?? P) == V",
            "((object?)x.Str ?? P) == V", "((IComparable?)x.Str ?? x.Str) == V", "((System.Collections.Generic.IEnumerable<char>?)x.Str ?? x.Str) == V", "x.Count > 1 && P == V", "(true ? P : P) == V",
        ];
        foreach (var property in properties)
        foreach (var (text, captured) in values)
        {
            foreach (var condition in conditions) yield return new Row(true, "x => " + condition.Replace("P", "x." + property).Replace("V", text), captured);
            yield return new Row(false, $"x => (object?)x.{property} ?? {text}", captured);
            yield return new Row(false, $"x => {text} ?? (object?)x.{property}", captured);
        }

        // A value C# makes another type of, unasked beside a property of that type and under a cast (#743).
        string[] ofMade = [.. conditions, "V == (P ?? P)", "V != (P ?? P)", "(P ?? V) == P", "(V ?? P) == P", "x.Str + (T)V == \"a\"", "(T)V == P", "(P ?? P) == (T)V", "(object?)P == (object)(T)V", "P != V && x.Str.Replace(\"a\", x.Str) == \"a\""];
        string[] ofMadeKeys = ["(T)V", "(object)(T)V", "P ?? V", "V ?? P", "P ?? (T)V", "x.Str + (T)V", "(T)(V ?? V)", "(T)V ?? P", "(T)V ?? (T)V"];
        foreach (var type in MadeTypes)
        foreach (var (text, captured) in values.Concat([("(int?)5", null), ("(int?)null", null), ("(T?)null", null), ("Sql.Unchecked(\"a\")", null), ("Sql.Unchecked((string?)null)", null), ("v", type), ("v", type + "?"), ("v", "bool"), ("(v ? \"a\" : \"b\")", "bool"), ("(v ?? new T())", type + "?"), ("(v ?? new T())", "string?"), ("(\"a\" ?? new T())", null)]))
        {
            // A ?? whose left side an operator converts is not evaluated by the factory, which refuses its right side
            // whatever the operator hands out: passed over where the operator may hand out a null.
            if (type is "Perhaps" or "Unsure" or "Silent" && text.EndsWith("?? new T())", StringComparison.Ordinal) && captured != type + "?") continue;

            // One that takes a number says nothing of what a variable makes: its model hands out a null for the one an int
            // holds here and not for a char's, and C# throws for a null handed to it.
            if (type is "Counted" && (text is "(int?)null" || captured is "char" or "int?")) continue;

            // What is unboxed to another type than its own is no value: C# throws.
            foreach (var condition in ofMade.Where(IsAValue)) yield return new Row(true, "x => " + OfMade(condition), captured);
            foreach (var key in ofMadeKeys.Where(key => IsAValue(key) && !(type is "Counted" && key.Contains("(V ?? V)", StringComparison.Ordinal)))) yield return new Row(false, "x => " + OfMade(key), captured);

            bool IsAValue(string slot) => !slot.Contains("(T)", StringComparison.Ordinal) || !(text.Contains("(object)", StringComparison.Ordinal) || captured is "object" or "object?" or "IComparable");
            string OfMade(string slot) => Regex.Replace(Regex.Replace(slot, @"\bV\b", text), @"\bP\b", "x." + type).Replace("(T)", type is "Stamp" or "Late" ? $"({type}?)" : $"({type})").Replace("(T?)", $"({type}?)").Replace("new T()", $"new {type}()");
        }

        // What is no operator's is the type it says, and what one makes may be a derived one.
        foreach (var (text, captured) in new[] { ("new Shape()", null), ("(v ? new Shape() : new Shape())", "bool"), ("(v ? new Shape() : new Round())", "bool"), ("(v ? (Shape)\"a\" : new Shape())", "bool"), ("(Round)(Shape)\"a\"", null), ("(Shape)(Round)\"a\"", null), ("(v ?? (Shape)\"a\")", "Shape?"), ("(v ?? new Shape())", "string?") })
        foreach (var condition in new[] { "x.Round == V", "V == x.Round", "x.Round != V", "V == (x.Round ?? x.Round)", "x.Count > 1 && x.Round == V" })
            yield return new Row(true, "x => " + condition.Replace("V", text), captured);

        // And one an operator makes a text or a number of.
        foreach (var (text, captured) in new[] { ("(string)new Worded()", null), ("(string)v", "Worded"), ("(string)v", "Worded?"), ("(string)(Worded?)null", null), ("(string)v", "Slug"), ("(object)(string)v", "Slug"), ("(v ?? \"a\")", "Slug?"), ("(int)new Coin()", null), ("(ushort)v", "Coin"), ("(DateTime)new Coin()", null), ("(DateTime?)v", "Coin"), ("(object)(DateTime)v", "Coin"), ("(Stamp)5", null), ("(Stamp)v", "int"), ("(object)(Stamp)v", "int") })
        {
            foreach (var condition in new[] { "x.Str == V", "V == x.Str", "x.Count == V", "V == x.Count", "x.Str + V == \"a\"", "(object)x.Count == (object)V", "(object)x.Str == (object)V", "(object)x.Ip == (object)V", "x.Ci == V", "x.Str.Replace(\"a\", V) == \"b\"", "x.Str.Replace(\"a\", x.NStr ?? V) == \"b\"", "x.Str.Replace(V, \"a\") == \"b\"", "x.Str.Substring(V) == \"b\"" })
                yield return new Row(true, "x => " + condition.Replace("V", text), captured);
            foreach (var key in new[] { "V", "(object)V", "x.Str + V", "x.Str ?? V", "V ?? x.Str", "x.Str.Replace(\"a\", V)" })
                // Of a ?? an operator converts the left side of, the factory looks at the right one alone, as above.
                if (captured is not "Slug?" || key is not "V ?? x.Str") yield return new Row(false, "x => " + key.Replace("V", text), captured);
        }
    }

    /// <summary>
    /// A type's own <c>==</c> beside a value of another type, and a text under <c>object</c> beside a type that is
    /// no text, in each place one can stand and with each form of a value (#649, #636).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Own operators and other types, without overflow checks")]
    [DataRow(true, DisplayName = "Own operators and other types, with overflow checks")]
    public Task An_own_operator_and_a_text_beside_another_type_are_reported_exactly_when_the_factory_refuses_them(bool overflowChecks)
        => Hold(CompiledOwn.Value, "Doc", OwnModel, overflowChecks, atLeast: 3000, refused: 300, taken: 100, besides: AnalyzerGrid.WithoutATable);

    /// <summary>
    /// Nodes the translator has no case for beside those it has, the casts and the positions the
    /// catalogue does not nest, a null test of an enum, and a widening <c>??</c> (#603, #604, #605).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Shapes, without overflow checks")]
    [DataRow(true, DisplayName = "Shapes, with overflow checks")]
    public Task A_shape_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
    {
        // Written by hand, every one of them has to be a row.
        Assert.AreEqual("", string.Join("\n", ShapeRows.Except(CompiledShapes.Value)));
        return Hold(CompiledShapes.Value, "Doc", ShapesModel, overflowChecks, atLeast: 200, refused: 20, taken: 10, besides: AnalyzerGrid.WithoutATable);
    }

    /// <summary>
    /// The compiler takes a <c>?:</c> with a constant condition out of the tree, so the entity behind
    /// one changes no verdict, in whatever a member is read of or a cast is around (#620).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "The entity behind a choice, without overflow checks")]
    [DataRow(true, DisplayName = "The entity behind a choice, with overflow checks")]
    public Task The_entity_behind_a_constant_choice_is_the_entity(bool overflowChecks)
        => Hold(CompiledChoices.Value, "Doc", ShapesModel, overflowChecks, atLeast: 220, refused: 20, taken: 10, besides: AnalyzerGrid.WithoutATable);

    /// <summary>
    /// <c>Sql.Unchecked</c> lifts a cast to an interface and one to object in a concatenation, which stand inside it, and changes no other
    /// verdict: what is refused without it is refused and reported inside it, under every marker and role (#715, #763).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Shapes in the marker, without overflow checks")]
    [DataRow(true, DisplayName = "Shapes in the marker, with overflow checks")]
    public Task A_shape_inside_the_marker_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledUnchecked.Value, "Doc", ShapesModel, overflowChecks, atLeast: 380, refused: 40, taken: 20, besides: AnalyzerGrid.WithoutATable);

    /// <summary>And of a value with it around any part of its form.</summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Values in the marker, without overflow checks")]
    [DataRow(true, DisplayName = "Values in the marker, with overflow checks")]
    public Task A_value_inside_the_marker_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledUncheckedValues.Value, "Doc", ValuesModel, overflowChecks, atLeast: 2500);

    /// <summary>
    /// And of a constant under every cast, sign and operator C# folds, which it does not while the marker's call
    /// stands in it: what the constant would be is what the factory reads (#772).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Constants in the marker, without overflow checks")]
    [DataRow(true, DisplayName = "Constants in the marker, with overflow checks")]
    public Task A_constant_with_the_marker_in_it_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledUncheckedConstants.Value, "Doc", ValuesModel, overflowChecks, atLeast: 10000, unanswered: 3000);

    /// <summary>
    /// A property of every type by itself, under a plus, in a text, compared with a value, and under
    /// every cast and beside a property of every other type, under every marker (#602).
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Types, without overflow checks")]
    [DataRow(true, DisplayName = "Types, with overflow checks")]
    public Task A_property_of_any_type_under_any_cast_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
        => Hold(CompiledTypes.Value, "Wide", TypesEntity(), overflowChecks, atLeast: 3000);

    private static readonly Lazy<List<Row>> CompiledKinds = new(() => AnalyzerGrid.Compiling([.. KindsFamily.Conditions().Select(condition => new Row(true, "x => " + condition)), .. KindsFamily.ByHand().Select(condition => new Row(true, "x => " + condition)), .. KindsFamily.Keys().Select(key => new Row(false, "x => " + key))], nameof(KindRow), ""));

    /// <summary>
    /// Every kind of value beside every other, compared, joined, handed to a method and in a <c>??</c>
    /// (#623). <c>KindsTests</c> runs what is taken of it on a database.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Kinds, without overflow checks")]
    [DataRow(true, DisplayName = "Kinds, with overflow checks")]
    public Task Two_kinds_beside_each_other_are_reported_exactly_when_the_factory_refuses_them(bool overflowChecks)
        => Hold(CompiledKinds.Value, nameof(KindRow), "", overflowChecks, atLeast: 8000);

    private static async Task Hold(List<Row> rows, string entity, string model, bool overflowChecks, int atLeast, int refused = 1000, int taken = 300, int unanswered = 0, params AnalyzerGrid.Marker[] besides)
    {
        Console.WriteLine($"{rows.Count} rows");
        Assert.IsGreaterThan(atLeast, rows.Count, "The grid compiled fewer rows than it holds the analyzer by.");

        var verdicts = await AnalyzerGrid.Run(rows, entity, model, overflowChecks, unanswered, besides);
        var disagreements = verdicts.Where(v => !v.Agrees).ToList();
        Assert.IsEmpty(disagreements, $"{disagreements.Count} of {verdicts.Count}, the first of them:\n" + string.Join("\n", disagreements.DistinctBy(v => v.Row).Take(60).Select(v => $"[{v.Marker}] {v}")));

        foreach (var marker in AnalyzerGrid.Markers.Concat(besides))
        {
            var under = verdicts.Where(v => v.Marker == marker).ToList();
            Assert.IsGreaterThan(refused, under.Count(v => v.Refusal is not null), $"Too few rows are refused under {marker} for the comparison to say anything.");
            if (marker.Role != "Path")
                Assert.IsGreaterThan(taken, under.Count(v => v.Refusal is null), $"Too few rows are taken under {marker} for the comparison to say anything.");
        }
    }

    /// <summary>
    /// What is refused is said once and by the rule that knows it (#604): <c>SK2019</c> is for what no
    /// other id names, and a lambda that is more than one property is <c>SK2012</c> alone.
    /// </summary>
    [TestMethod]
    [DataRow("new PgSchema<Doc>().Key(x => new { x.Id, x.Code })", "SK2019")]
    [DataRow("new PgSchema<Doc>().Key(x => ((IHasCode)x).Code)", "SK2019")]
    [DataRow("new PgSchema<Doc>().Key(x => x.Id > 1)", "SK2019")]
    [DataRow("PgSchema.Where<Doc>(x => x is Rush)", "SK2019")]
    [DataRow("PgSchema.Where<Doc>(x => x.Id == 1 == (x.Code == \"a\"))", "SK2019, SK2019")]
    [DataRow("PgSchema.Where<Doc>(x => (Rush)x == null)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (x as Rush) == null)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (x.Id & 1) == 1)", "SK2006")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code.StartsWith(\"a\"))", "SK2005")]
    [DataRow("PgSchema.Where<Doc>(x => ((int)x.Amount == 1) == true)", "SK2001, SK2019")]
    [DataRow("new PgSchema<Doc>().Key(x => x.ParentId ?? double.NaN)", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => x.ParentId ?? float.NaN)", "SK2001, SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => x.ParentId ?? (double)Sql.Unchecked(float.NaN))", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => x.ParentId ?? -Sql.Unchecked(double.NaN))", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => Sql.Raw<int>(Sql.Unchecked(\"\")))", "SK2008")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => Sql.Raw<int>(Sql.Unchecked(\"{Id} + 1\")))", "SK2012")]
    [DataRow("SqlServerSchema.Where<Doc>(x => (x.ParentId ?? double.NaN) > 1)", "SK2010, SK2014")]
    [DataRow("new PgSchema<Doc>().Key(x => (true ? x : null!).Code)", "")]
    [DataRow("new PgSchema<Doc>().Key(x => (true ? (Rush)x : null!).Hours)", "")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => (true ? x : null!).Code)", "")]
    [DataRow("new PgSchema<Doc>().Key(x => x.Grade ?? 0)", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => x.Grade ?? 0.5)", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => x.ParentId ?? x.Grade)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Grade == x.Id)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Amount > x.Grade)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code + (int?)x.Grade == \"a\")", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code.Substring((int)x.Grade!) == \"a\")", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code == (object)x.Id)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Grade == (object)x.Id)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (object)(double)x.Id == x.Code)", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => (object)x.ParentId ?? x.Code)", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => (int?)x.Grade)", "")]
    [DataRow("PgSchema.Where<Doc>(x => ((int?)x.Grade).HasValue)", "")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Id == (object)65.5m)", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => x.Id > 2.5)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Id == (object)Kind.Final)", "")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code == (object)Kind.Final)", "SK2001")]
    [DataRow("SqlServerSchema.Where<Doc>(x => (object)x.Id == (object)double.NaN)", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => (object)(int?)x.Grade == (object)70000)", "SK2009")]
    [DataRow("PgSchema.Where<Doc>(x => (object)(int?)x.Grade == ((object?)x.ParentId ?? x.Id))", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => ((object?)x.ParentId ?? x.Id) == (object)double.NaN)", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => ((object?)x.ParentId ?? x.ParentId) ?? double.NaN)", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => ((object?)x.ParentId ?? 5.5) == (object)double.NaN)", "")]
    [DataRow("PgSchema.Where<Doc>(x => ((object?)x.ParentId ?? x.Kind) == (object)double.NaN)", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => x.ParentId == new int?(5))", "")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Id == (object)string.Empty)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Id == (65.5m as object))", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Id == (object)new decimal(65.5))", "SK2010")]
    [DataRow("PgSchema.Where<Doc>(x => x.Code + (int?)Sql.Raw<char?>(\"{Grade}\") == \"a\")", "")]
    [DataRow("PgSchema.Where<Doc>(x => x.Grade == (int)x.Amount)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (long)(int?)x.Grade == x.Id)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Grade == Sql.Raw<int>(\"ascii({Code})\"))", "")]
    [DataRow("PgSchema.Where<Doc>(x => Sql.Raw<int>(\"ascii({Grade})\") == x.Id)", "")]
    [DataRow("SqlServerSchema.Where<Doc>(x => x.Id != x.Grade)", "SK2001, SK2015")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => new { x.Id, x.Code })", "SK2012")]
    [DataRow("SqlServerSchema.Where<Doc>(x => (double)x.Id != 1)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => x.Tag == \"a\")", "SK2006")]
    [DataRow("SqlServerSchema.Where<Doc>(x => x.Tag == \"a\")", "SK2006")]
    [DataRow("PgSchema.Where<Doc>(x => x.Tag == new Tag())", "")]
    [DataRow("PgSchema.Where<Doc>(x => x.Made == \"a\")", "")]
    [DataRow("PgSchema.Where<Doc>(x => (x.Made ?? x.Made) == \"a\")", "SK2010")]
    [DataRow("SqlServerSchema.Where<Doc>(x => \"a\" == x.Made)", "SK2016")]
    [DataRow("SqlServerSchema.Where<Doc>(x => x.Made == \"a\")", "")]
    [DataRow("new PgSchema<Doc>().Key(x => Guid.Empty)", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => Kind.Final)", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => DateTime.UnixEpoch)", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => new { A = 1 })", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => (Made)\"a\")", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => typeof(int))", "SK2010")]
    [DataRow("new PgSchema<Doc>().Key(x => 1)", "")]
    [DataRow("new PgSchema<Doc>().Key(x => \"a\")", "")]
    [DataRow("new PgSchema<Doc>().Key(x => true)", "")]
    [DataRow("new PgSchema<Doc>().Unique(x => 1, where: x => x.Id > 1)", "")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => Guid.Empty)", "SK2012")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Tag == (object)\"a\")", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (object)x.Bytes == (object)\"a\")", "SK2001")]
    [DataRow("SqlServerSchema.Where<Doc>(x => (object)x.Bytes == (object)\"a\")", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => (object)x.Bytes ?? \"a\")", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (IComparable)x.Id == (IComparable)5)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => (IComparable)x.Code == (IComparable)x.Id)", "SK2001")]
    [DataRow("PgSchema.Where<Doc>(x => ((IComparable)x.Id).CompareTo(5) == 0)", "SK2005")]
    [DataRow("SqlServerSchema.Where<Doc>(x => (IComparable)x.Id == (IComparable)5)", "SK2001")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => (IComparable)x.Id)", "SK2001")]
    [DataRow("new SqlServerSchema<Doc>().Key(x => (object)x.Code + \"a\")", "SK2012")]
    [DataRow("new PgSchema<Doc>().Key(x => (object)x.Code + \"a\")", "SK2001")]
    [DataRow("new PgSchema<Doc>().Key(x => Sql.Unchecked((object)x.Code + \"a\"))", "")]
    public async Task What_is_refused_is_said_by_the_rule_that_knows_it(string declaration, string ids)
    {
        var (_, diagnostics) = await AnalyzerGrid.Consumer(
            "#nullable enable\nusing System; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL; using CodoMetis.EFCore.SchemaKit.SqlServer;\n" + GenericModel
            + $"public static class Rows {{ public static object R() => {declaration}; }}");
        Assert.AreEqual(ids, string.Join(", ", diagnostics.Select(d => d.Id).Order()), string.Join("\n", diagnostics));
    }

    /// <summary>Each lambda of a choice between two is looked at, and each arm of a switch (#604).</summary>
    [TestMethod]
    [DataRow("flag ? x => x.Id : x => (int)x.Amount", 1)]
    [DataRow("flag ? x => (int)x.Amount : x => x.Id", 1)]
    [DataRow("flag ? x => (int)x.Amount : flag ? x => x.Id : x => x.Id + 1", 2)]
    [DataRow("flag switch { true => x => (int)x.Amount, _ => x => x.Id }", 1)]
    [DataRow("flag switch { true => x => x.Id, _ => x => x.Id }", 0)]
    public async Task A_lambda_in_a_choice_is_looked_at(string choice, int reported)
    {
        var (_, diagnostics) = await AnalyzerGrid.Consumer(
            "#nullable enable\nusing System; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n" + GenericModel
            + $"public static class Rows {{ public static object R(bool flag) => new PgSchema<Doc>().Key<int>({choice}); }}");
        Assert.HasCount(reported, diagnostics, string.Join("\n", diagnostics));
    }

    private const string GenericModel =
        "public interface IHasId<TKey> { TKey Id { get; } } public interface IHasParent<TKey> where TKey : struct { TKey? ParentId { get; } } public interface IHasCode { string Code { get; } } "
        + "public class Doc : IHasId<int>, IHasParent<int>, IHasCode { public int Id { get; set; } public int? ParentId { get; set; } public char? Grade { get; set; } public string Code { get; set; } = \"\"; public decimal Amount { get; set; } public Kind Kind { get; set; } public Tag Tag { get; set; } = new(); public Made Made { get; set; } = new(); public byte[] Bytes { get; set; } = []; } "
        + "public class Made { public static implicit operator Made(string s) => new(); public static bool operator ==(Made? a, Made? b) => false; public static bool operator !=(Made? a, Made? b) => true; } "
        + "public class Tag { public static bool operator ==(Tag? a, string? b) => false; public static bool operator !=(Tag? a, string? b) => true; } "
        + "public enum Kind { Draft, Final } public class Rush : Doc { public int Hours { get; set; } public Kind Haste { get; set; } } "
        + "public class Held<TKey> { public TKey Field = default!; public TKey Id { get; set; } = default!; public string Code { get; set; } = \"\"; } "
        + "public class Coded : IHasId<string>, IHasCode { public string Id { get; set; } = \"\"; public string Code { get; set; } = \"\"; } public class Hashed : IHasId<byte[]> { public byte[] Id { get; set; } = []; } public class Tagged : IHasId<Tag> { public Tag Id { get; set; } = new(); } "
        + "public class Priced : IHasId<decimal>, IHasCode { public decimal Id { get; set; } public string Code { get; set; } = \"\"; } ";

    /// <summary>
    /// Configuration code written once for several types: what a type parameter is, only the call
    /// says, so a lambda is reported exactly when the shipped factory refuses it for every type it
    /// is called with (#602). The last rows are refused for each, and the constraint says why.
    /// </summary>
    [TestMethod]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey>, IHasCode => PgSchema.Where<T>(x => x.Code + x.Id == \"a1\")", new[] { "Of<Doc, int>()", "Of<Priced, decimal>()", "Of<Coded, string>()" }, true, DisplayName = "A key of any type in a text")]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey>, IHasCode => new PgSchema<T>().Key(x => x.Code + (x.Id ?? x.Id) + Sql.Raw<TKey>(\"{Id}\"))", new[] { "Of<Coded, string>()" }, true, DisplayName = "A coalesce and SQL of any type in a text")]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey>, IHasCode where TKey : class => new PgSchema<T>().Key(x => x.Code + (object)x.Id + (object)Sql.Unchecked(x.Id))", new[] { "Of<Coded, string>()" }, true, DisplayName = "A key of any class under object in a text")]
    [DataRow("Of<T>() where T : class, IHasId<string>, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)x.Id)", new[] { "Of<Coded>()" }, true, DisplayName = "What is declared as a type parameter under object in a text")]
    [DataRow("Of<T>() where T : Held<string> => new PgSchema<T>().Key(x => x.Code + (object)x.Field)", new[] { "Of<Held<string>>()" }, true, DisplayName = "A field declared as a type parameter under object in a text")]
    [DataRow("Of<T>() where T : Held<string> => new PgSchema<T>().Key(x => x.Code + (object)(x.Id ?? x.Id))", new[] { "Of<Held<string>>()" }, true, DisplayName = "A coalesce declared as a type parameter under object in a text")]
    [DataRow("Of<T, TKey>(TKey fallback) where T : class, IHasId<TKey>, IHasCode => new PgSchema<T>().Key(x => x.Code + (x.Id ?? fallback) + (TKey)x.Id + (x.Id ?? (TKey)x.Id))", new[] { "Of<Coded, string>(\"a\")" }, true, DisplayName = "A cast to the type parameter itself and a value beside one in a text")]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey>, IHasCode where TKey : class => new PgSchema<T>().Key(x => x.Code + (object)(TKey)x.Id)", new[] { "Of<Coded, string>()" }, true, DisplayName = "A cast to the type parameter itself under object in a text")]
    [DataRow("Of<T>(string fallback) where T : class, IHasId<string>, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)(x.Id ?? fallback))", new[] { "Of<Coded>(\"a\")" }, true, DisplayName = "A value beside what is declared as a type parameter under object in a text")]
    [DataRow("Of<T>() where T : class, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)x.Code.ToLower())", new[] { "Of<Coded>()" }, false, DisplayName = "A method that returns a text under object in a text")]
    [DataRow("Of<T>() where T : class, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)(string)x.Code)", new[] { "Of<Coded>()" }, false, DisplayName = "A text cast to a text under object in a text")]
    [DataRow("Of<T>() where T : class, IHasId<string>, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)(x.Id ?? x.Code))", new[] { "Of<Coded>()" }, false, DisplayName = "A class beside what is declared as a type parameter")]
    [DataRow("Of<T>() where T : class, IHasCode => new PgSchema<T>().Key(x => x.Code + (object)Sql.Unchecked(x.Code))", new[] { "Of<Coded>()" }, false, DisplayName = "A text in the marker under object in a text")]
    [DataRow("Of<TKey>(TKey key) => PgSchema.Where<Doc>(x => x.Code + key == \"a1\")", new[] { "Of(1)", "Of(1m)" }, true, DisplayName = "A value of any type in a text")]
    [DataRow("Of<TKey>(TKey key) where TKey : struct => new PgSchema<Doc>().Key(x => x.Code + key)", new[] { "Of(1)", "Of(Guid.Empty)" }, true, DisplayName = "A struct of any type as a literal")]
    [DataRow("Of<TKey>(TKey key) => new PgSchema<Doc>().Key(x => key)", new[] { "Of(1)", "Of(Guid.Empty)" }, true, DisplayName = "A key that is a value of any type")]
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
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey> => PgSchema.Where<T>(x => (object?)x.Id == (object)\"a\")", new[] { "Of<Coded, string>()", "Of<Hashed, byte[]>()", "Of<Doc, int>()" }, true, DisplayName = "A text under object beside a key of any type")]
    [DataRow("Of<T, TKey>() where T : class, IHasId<TKey> where TKey : Tag => PgSchema.Where<T>(x => x.Id == \"a\")", new[] { "Of<Tagged, Tag>()" }, false, DisplayName = "An operator of the constraint's class")]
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
