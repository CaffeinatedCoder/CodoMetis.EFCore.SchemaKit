using System.Linq.Expressions;
using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// What the depth-two catalogue is generated from: a spelling's tables, and the operators of the
/// translator. The operators are written out here, since the SQL Server package's tests run the
/// catalogue too and see nothing internal of the kernel;
/// <c>TranslatorDepthTwoTests.The_operators_of_the_catalogue_are_the_translators</c> holds them to
/// the translator's tables.
/// </summary>
internal sealed record DepthTwoTables(IEnumerable<MethodInfo> Methods, IEnumerable<MemberInfo> Members)
{
    public static readonly IReadOnlyDictionary<ExpressionType, string> Values = new Dictionary<ExpressionType, string>
    {
        [ExpressionType.Add] = "+", [ExpressionType.Coalesce] = "??",
    };

    public static readonly IReadOnlyDictionary<ExpressionType, string> Comparisons = new Dictionary<ExpressionType, string>
    {
        [ExpressionType.Equal] = "==", [ExpressionType.NotEqual] = "!=",
        [ExpressionType.LessThan] = "<", [ExpressionType.LessThanOrEqual] = "<=", [ExpressionType.GreaterThan] = ">", [ExpressionType.GreaterThanOrEqual] = ">=",
    };

    public static readonly IReadOnlyDictionary<ExpressionType, string> Logicals = new Dictionary<ExpressionType, string>
    {
        [ExpressionType.AndAlso] = "&&", [ExpressionType.OrElse] = "||", [ExpressionType.Not] = "!",
    };

    public static DepthTwoTables Of(SqlSpelling spelling) => new(spelling.Methods.Keys, spelling.Members.Keys);
}

/// <summary>
/// Every construct of the tables in every operand slot of every construct (issue 548). The other
/// catalogue crosses each construct with each operand once and nests nothing, and so it could not
/// see that EF Core shortens a nested expression before it writes it: a <c>??</c> that ends early,
/// a chain that is one call, a null test that settles its column for what follows, a computed
/// operand that is cast. A construct added to a table is crossed here with no edit.
/// </summary>
internal static class DepthTwoCatalogue
{
    // "n" is a null the lambda captured, and "c" a text: values, which the compiler does not fold.
    private const string Captures = "string c = \"b\"; string? n = null; bool f = true; bool g = false; int? ni = null;";

    private static readonly IReadOnlySet<string> Nothing = new HashSet<string>();

    public static IReadOnlyList<ParityCase> Build(DepthTwoTables tables)
    {
        List<ParityCase> cases = [];

        var strings = Strings(tables, cases);
        Numbers(tables, strings, cases);
        Booleans(cases);
        Scalars(cases);
        Structure(cases);

        return cases.DistinctBy(row => row.Id).ToList();
    }

    private static void Key(List<ParityCase> cases, string text) => cases.Add(new ParityCase(ParityKind.Expression, "x => " + text, Captures, Nothing));

    private static void Filter(List<ParityCase> cases, string text) => cases.Add(new ParityCase(ParityKind.Filter, "x => " + text, Captures, Nothing));

    /// <summary>A comparison and its negation.</summary>
    private static void Compared(List<ParityCase> cases, string left, string op, string right)
    {
        Filter(cases, $"{left} {op} {right}");
        Filter(cases, $"!({left} {op} {right})");
    }

    // ── Strings ──

    private static List<string> Strings(DepthTwoTables tables, List<ParityCase> cases)
    {
        string[] columns = ["x.Str", "x.NStr!"];
        string[] others = ["x.Str2", "x.NStr2", "\"ab\"", "n"];
        var methods = tables.Methods.ToList();

        var one = columns.SelectMany(OnIt).Concat(columns.SelectMany(Beside)).Append("x.Place!.Value.City + x.NStr2").Append("(x.NStr ?? c)").Distinct().ToList();
        var two = one.SelectMany(OnIt).Concat(one.SelectMany(InAnArgument)).Concat(one.SelectMany(Beside)).Distinct().ToList();

        // Three value operators, in each grouping.
        List<string> chains = [];
        string[] four = ["x.NStr", "x.NStr2", "x.Str", "\"ab\""];

        // Texts that are stored otherwise than a string is by itself, beside those that are, in every
        // operator that makes a string of two, called on and handed to a method, and as an object.
        string[] stored = ["x.NVar", "x.Var", "x.NAnsi"];
        foreach (var text in stored)
        {
            foreach (var other in new[] { "x.NStr", "x.Str", "x.NVar", "x.Var", "\"ab\"" }.Except([text]))
                foreach (var op in DepthTwoTables.Values.Values)
                    foreach (var made in new[] { $"({text} {op} {other})", $"({other} {op} {text})" }.Where(made => made != "(\"ab\" ?? " + text + ")"))
                    {
                        Key(cases, made);
                        Key(cases, $"(x.NStr {DepthTwoTables.Values[ExpressionType.Coalesce]} {made})");
                        Key(cases, $"(x.Str {DepthTwoTables.Values[ExpressionType.Add]} {made})");
                        Filter(cases, $"{made} == \"ab\"");
                    }

            foreach (var call in OnIt(text + "!").Concat(InAnArgument(text + "!")))
            {
                Key(cases, call);
                Key(cases, $"({call} {DepthTwoTables.Values[ExpressionType.Coalesce]} \"ab\")");
                Key(cases, $"(x.Str {DepthTwoTables.Values[ExpressionType.Add]} {call})");
            }
        }

        foreach (var text in stored.Concat(four[..3]))
            Key(cases, $"(x.Str + (object){text}!)");
        foreach (var first in DepthTwoTables.Values.Values)
        foreach (var second in DepthTwoTables.Values.Values)
        foreach (var third in DepthTwoTables.Values.Values)
            for (var pick = 1; pick < 256; pick += 11)
            {
                var (a, b, d, e) = (four[pick % 4], four[pick / 4 % 4], four[pick / 16 % 4], four[pick / 64 % 4]);
                chains.Add($"((({a} {first} {b}) {second} {d}) {third} {e})");
                chains.Add($"({a} {first} ({b} {second} ({d} {third} {e})))");
                chains.Add($"(({a} {first} {b}) {second} ({d} {third} {e}))");
            }

        foreach (var text in one.Concat(two).Concat(chains))
            Key(cases, text);

        // Operands that are no text in every grouping that has a text behind them (#656): a database may join
        // no two of them, and a lambda never has two side by side without a group.
        string[] noTexts = ["x.Int", "x.Long", "x.Guid", "x.NInt", "7", "x.Str2.Length", "(x.NInt ?? 5)"];
        var plus = DepthTwoTables.Values[ExpressionType.Add];
        foreach (var a in noTexts)
        foreach (var b in noTexts)
        {
            Key(cases, $"({a} {plus} ({b} {plus} x.Str))");
            Key(cases, $"({a} {plus} ({b} {plus} x.NStr))");
            Key(cases, $"({a} {plus} (({b} {plus} x.Str) {plus} {a}))");
            Key(cases, $"({a} {plus} ({b} {plus} ({a} {plus} x.Str)))");
            Key(cases, $"(({a} {plus} x.Str) {plus} {b})");
            Filter(cases, $"({a} {plus} ({b} {plus} x.Str)) == \"ab\"");
        }

        var comparisons = DepthTwoTables.Comparisons.Values.ToList();
        foreach (var text in columns.Concat(one))
        {
            foreach (var op in new[] { "==", "!=" })
            {
                foreach (var other in new[] { "\"ab\"", "null", "x.NStr2", "x.Str2" })
                    Compared(cases, text, op, other);
                Filter(cases, $"\"ab\" {op} {text}");
            }

            foreach (var op in comparisons)
                foreach (var member in Members(tables, text))
                {
                    Filter(cases, $"{member} {op} 2");
                    Filter(cases, $"!({member} {op} x.NInt)");
                }
        }

        foreach (var text in two.Concat(chains).Where((_, at) => at % 3 == 0))
        {
            Filter(cases, $"{text} == \"ab\"");
            Filter(cases, $"{text} != x.NStr2");
            Filter(cases, $"{text} == null");
        }

        return one.Concat(two.Where((_, at) => at % 5 == 0)).ToList();

        // Every method called on it.
        IEnumerable<string> OnIt(string text) => methods.Select(method => $"{text}.{method.Name}({string.Join(", ", method.GetParameters().Select(Sample))})");

        // It as every argument that takes a string.
        IEnumerable<string> InAnArgument(string text)
            => methods.SelectMany(method => method.GetParameters().Where(p => p.ParameterType == typeof(string)).Select(slot
                => $"x.Str2.{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.Position == slot.Position ? text : Sample(p)))})"));

        // It on either side of every operator that makes a string of two.
        IEnumerable<string> Beside(string text)
            => DepthTwoTables.Values.Values.SelectMany(op => others.SelectMany(other => new[] { $"({text.TrimEnd('!')} {op} {other})", $"({other} {op} {text.TrimEnd('!')})" }))
                             .Where(made => made is not ("(n ?? n)" or "(\"ab\" ?? x.Str)" or "(\"ab\" ?? x.NStr)"));
    }

    private static string Sample(ParameterInfo parameter) => parameter.ParameterType switch
    {
        var type when type == typeof(int)    => parameter.Position == 0 ? "1" : "2",
        var type when type == typeof(string) => parameter.Position == 0 ? "\"a\"" : "\"b\"",
        var type                             => throw new InvalidOperationException($"No sample for {type.Name}; add one so the method is swept."),
    };

    private static IEnumerable<string> Members(DepthTwoTables tables, string text)
        => tables.Members.Select(member => member.DeclaringType == typeof(string)
                                               ? $"{text}.{member.Name}"
                                               : throw new InvalidOperationException($"No operand for {member.DeclaringType!.Name}.{member.Name}; add one so the member is swept."));

    // ── Numbers ──

    private static void Numbers(DepthTwoTables tables, List<string> strings, List<ParityCase> cases)
    {
        foreach (var member in strings.SelectMany(text => Members(tables, text)))
        {
            Key(cases, member);
            Filter(cases, $"{member} > 2L");
        }

        string[] lefts =
        [
            "x.Int", "x.NInt", "x.Long", "x.NLong", "x.Short", "x.NShort", "x.NByte", "x.Dec", "x.NDec", "x.Dbl", "x.NDbl", "x.Flt", "x.NFlt", "x.Cents", "x.NInt!.Value",
            .. Members(tables, "x.Str"), .. Members(tables, "x.NStr!"), .. Members(tables, "(x.NStr ?? \"ab\")"),
            "(x.NInt ?? 5)", "(x.NInt ?? x.Int)", "(x.NInt ?? x.NLong)", "(x.NInt ?? 5L)", "(x.NInt ?? x.Str.Length)", "(x.NInt ?? x.NStr!.Length)", "(x.NInt ?? x.NShort ?? 5)", "((x.NInt ?? x.NShort) ?? 5)",
            "(x.NShort ?? 5)", "(x.NShort ?? x.Int)", "(x.NShort ?? (short)5)", "(x.NByte ?? x.NInt)", "(x.NByte ?? x.NShort)", "(x.NByte ?? (byte)5)", "(x.NLong ?? x.Int)", "(x.NLong ?? 5)",
            "(x.NDec ?? 5m)", "(x.NDec ?? 5.50m)", "(x.NDec ?? 5.5m)", "(x.NDec ?? x.Dec)", "(x.NDec ?? x.NDec ?? 5m)", "x.NPrec", "(x.NPrec ?? 5m)", "(x.NPrec ?? x.NDec)", "(x.NDec ?? x.NPrec)", "(x.NDbl ?? 0.1)", "(x.NFlt ?? 0.1f)", "(x.NFlt ?? 5.5f)",
            "((int?)x.Int ?? 5)", "((long?)x.Int ?? 5L)", "((int?)x.Short ?? 5)", "((long?)x.NInt ?? 5L)", "((long)x.Int)", "((long?)x.NInt)",
            "((long?)x.NInt ?? x.NShort)", "((long?)x.NInt ?? x.NLong)", "((long?)x.NInt ?? x.Long)", "((long?)x.NInt ?? x.Int)", "((long?)x.NShort ?? (long?)x.NInt ?? 5L)", "((long?)x.NStr!.Length ?? x.NInt)", "(x.NULong ?? x.UInt)",
            "x.NULong", "(x.NULong ?? 5ul)",
        ];
        string[] rights = ["5", "5L", "5m", "5.50m", "0.1f", "0.1", "null", "ni", "x.Int", "x.NInt", "x.NLong", "x.NDec", "6ul", "(x.NInt ?? x.Int)", "(x.NDec ?? 5m)", .. Members(tables, "x.Str2")];

        // The four orders are one rule, so each pair takes one of them, and every order is taken.
        var orders = DepthTwoTables.Comparisons.Values.Except(["==", "!="]).ToList();
        for (var l = 0; l < lefts.Length; l++)
        {
            Key(cases, lefts[l]);
            for (var r = 0; r < rights.Length; r++)
            {
                foreach (var op in new[] { "==", "!=", orders[(l + r) % orders.Count] })
                    Compared(cases, lefts[l], op, rights[r]);
                if (r < 6) Filter(cases, $"{rights[r]} {orders[(l + r) % orders.Count]} {lefts[l]}");
            }
        }
    }

    // ── Booleans, and the types a query writes through a mapping ──

    private static void Booleans(List<ParityCase> cases)
    {
        string[] values =
        [
            "x.Bool", "x.NBool", "x.NBool!.Value", "x.Flag", "x.NFlag", "x.NFlag!.Value", "x.NInt.HasValue", "x.NBool.HasValue", "x.NFlag.HasValue", "(x.NBool ?? true)", "(x.NBool ?? x.Bool)", "(x.NBool ?? x.NInt.HasValue)",
            "true", "false", "f", "null", "(x.Int > 5)", "!x.Bool", "(x.NInt == null)",
            // A query negates a member of a document otherwise than a column (#586).
            "x.Doc.Flag", "x.Doc.NFlag", "x.Doc.NFlag!.Value",
        ];

        foreach (var left in values)
        {
            Filter(cases, left);
            Filter(cases, "!" + left);
            Filter(cases, "!!" + left);
            foreach (var right in values)
                foreach (var op in new[] { "==", "!=" })
                    Compared(cases, left, op, right);
        }
    }

    private static void Scalars(List<ParityCase> cases)
    {
        string[][] families =
        [
            ["x.State", "x.NState", "x.Stage", "x.NStage", "ParityState.Closed", "(x.NState ?? ParityState.Closed)", "(x.NStage ?? ParityState.Closed)", "(int)x.State", "(int)x.Stage", "1", "null"],
            ["x.Chr", "x.NChr", "'a'", "(x.NChr ?? 'a')", "null"],
            ["x.Date", "x.NDate", "(x.NDate ?? x.Date)", "null"],
            ["x.Guid", "x.NGuid", "(x.NGuid ?? x.Guid)", "Guid.Empty", "null"],
        ];

        foreach (var family in families)
            foreach (var left in family)
                foreach (var right in family)
                    foreach (var op in new[] { "==", "!=", "<" })
                        Compared(cases, left, op, right);
    }

    // ── The boolean structure ──

    private static void Structure(List<ParityCase> cases)
    {
        var (and, or, not) = (DepthTwoTables.Logicals[ExpressionType.AndAlso], DepthTwoTables.Logicals[ExpressionType.OrElse], DepthTwoTables.Logicals[ExpressionType.Not]);

        // Conditions on one column and on several, null tests of what can be null and what cannot.
        string[] atoms =
        [
            "x.Int == 5", "x.Int != 6", "x.Int > 5", "x.NInt == 5", "x.NInt != 5", "x.NInt != 6", "!(x.NInt > 5)", "x.NInt == null", "x.NInt != null", "x.NInt.HasValue", "(x.NInt ?? 5) > 1",
            "x.Bool", "x.NBool != true", "!x.NBool!.Value", "x.NBool != null", "x.NStr != \"ab\"", "x.NStr != x.NStr2", "x.NStr != null", "x.NStr!.ToLower() != null", "x.NStr + \"a\" == \"ba\"",
            "x.NState != ParityState.Closed", "x.NFlag != null", "!x.NFlag!.Value", "x.Str != null", "x.Str == null", "f", "g", "x.Flag", "!x.Doc.Flag",
        ];

        foreach (var left in atoms)
            foreach (var right in atoms)
                foreach (var op in new[] { and, or })
                {
                    Filter(cases, $"{left} {op} {right}");
                    Filter(cases, $"{not}({left} {op} {right})");
                }

        // A number inside a concatenation: the query's in a key, and C#'s text in a condition.
        foreach (var text in new[] { "(x.Str + (x.NInt ?? 5))", "(x.Str + (x.NDec ?? 5m))", "(x.Str + (x.NULong ?? 5ul))" })
        {
            Key(cases, text);
            Filter(cases, $"{text} == \"a5\"");
        }

        // A required member of a document, which a document may lack.
        foreach (var text in new[] { $"x.Bool {and} x.Doc.Str != null", $"x.Doc.Str == null {or} x.Bool", "(x.Doc.Str ?? \"ab\") == \"ab\"" })
            Filter(cases, text);
        Key(cases, "(x.Doc.Str ?? \"ab\")");
        Key(cases, "(x.NStr ?? x.Doc.Str ?? \"ab\")");

        // Several values of one column, which a query holds as one list: the null test in every
        // place of it, in either grouping, written as a negation, and with something behind the list.
        foreach (var column in new[] { ("x.NInt", "5", "6"), ("x.NStr", "\"ab\"", "\"cd\"") })
        {
            var (path, one, two) = column;
            string[] list = ["null", one, two];
            foreach (var (a, b, d) in new[] { (0, 1, 2), (1, 0, 2), (1, 2, 0) }.Select(at => (list[at.Item1], list[at.Item2], list[at.Item3])))
            {
                string[] written =
                [
                    $"({path} != {a} {and} {path} != {b} {and} {path} != {d})", $"({path} != {a} {and} ({path} != {b} {and} {path} != {d}))",
                    $"{not}({path} == {a} {or} {path} == {b} {or} {path} == {d})",
                ];
                foreach (var text in written)
                    foreach (var behind in new[] { "", $" {and} x.Bool", $" {and} {path} != x.{(path == "x.NInt" ? "Int" : "Str2")}", $" {and} {not}(x.NInt > 5)" })
                        Filter(cases, text + behind);
                Filter(cases, $"{path} != {a} {and} {path} != {b} {and} x.Bool {and} {path} != {d}");
            }

            Filter(cases, $"{path} != {one} {and} {path} != {two}");
            Filter(cases, $"({path} != {one} {and} {path} != {two}) {and} x.Bool");
        }

        // What two sides both settle, and what only one does.
        string[] few = ["x.NInt == null", "x.NInt != null", "x.NInt != 5", "!(x.NInt > 5)", "x.Bool"];
        foreach (var a in few)
            foreach (var b in few)
                foreach (var d in few)
                    foreach (var inner in new[] { and, or })
                        foreach (var outer in new[] { and, or })
                        {
                            Filter(cases, $"({a} {inner} {b}) {outer} {d}");
                            Filter(cases, $"{not}({not}({a} {inner} {b}) {outer} {d})");
                        }
    }
}
