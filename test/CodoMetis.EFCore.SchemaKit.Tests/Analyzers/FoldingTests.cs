using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>A value put where a form says V: the letter alone, not that of <c>.Value</c>.</summary>
internal static class Forms
{
    public static string Of(this string form, string value) => Regex.Replace(form, @"\bV\b", _ => value);
}

/// <summary>
/// What <see cref="Folding" /> says a constant is, against what C# makes of it when the lambda is run (#772).
/// </summary>
/// <remarks>
/// <see cref="AnalyzerGridTests" /> asks for verdicts, and most verdicts read a value's type and whether it is
/// null, so an operator that was folded as another one passed there. Here the value is compared, and its type.
/// </remarks>
[TestClass]
public sealed class FoldingTests
{
    private const string Model =
        "public enum Status { Draft, Final } public enum Size : byte { Small, Big } public static class Declared { public static LambdaExpression E<T>(Expression<Func<T>> e) => e; }";

    private static readonly string[] Numbers =
        ["5", "0", "-7", "70000", "int.MaxValue", "5L", "long.MinValue", "3u", "ulong.MaxValue", "(byte)200", "(short)-7", "'a'", "65.5", "-0.0", "1e300", "double.NaN", "double.PositiveInfinity", "0.5f", "65.5m", "0m", "Status.Final", "Size.Big", "(int?)5", "(double?)65.5", "(int?)null", "(Status?)null"];
    private static readonly string[] Others = ["true", "false", "(bool?)true", "(bool?)null", "\"a\"", "\"\"", "(string?)null", "(object)5", "(object)\"a\"", "(object?)null", "string.Empty", "null", "default(int?)", "nameof(Status)", "new int?(5)", "new int?()"];

    // What C# writes around one: every conversion, the operators of one operand, and what a Nullable<T> has.
    private static readonly string[] Around =
    [
        "V", "-V", "+V", "~V", "!V", "V!", "(int)V", "(uint)V", "(long)V", "(ulong)V", "(byte)V", "(sbyte)V", "(short)V", "(ushort)V", "(char)V", "(float)V", "(double)V", "(decimal)V", "(bool)V", "(string)V", "(Status)V", "(Size)V",
        "(object)V", "(IFormattable)V", "(IComparable)V", "(int?)V", "(long?)V", "(double?)V", "(decimal?)V", "(char?)V", "(bool?)V", "(Status?)V", "(Size?)V",
        "V as object", "V as string", "V as IComparable", "V as IComparable<int>", "V as Enum", "V as int?", "V as long?", "V as double?", "V as Status?", "V as Size?", "(object)V as string", "(object)V as int?", "(object)V as Status?", "(object)V as Uri", "(int)(object)V", "(Status)(object)V", "(string)(object)V", "(int?)(object)V",
        "checked((int)V)", "unchecked((byte)V)", "checked((byte)V)", "checked(-V)", "unchecked(-V)", "new decimal(V)", "new int?(V)", "new decimal?(V)", "V.Value", "V.HasValue", "V.GetValueOrDefault()", "V.GetValueOrDefault(3)",
        "true ? V : V", "false ? V : null", "V ? 1 : 2", "V ?? 0.5", "V ?? \"b\"", "V ?? (object)7",
    ];

    // Of a text and a character alone: the text of anything else is the culture's.
    private static readonly string[] AroundAText = ["$\"{V}\"", "$\"a{V}b{V}\"", "$\"{{{V}}}\"", "$\"{V:x}\"", "$\"{V,5}\"", "$\"{V,-5}|\"", "\"b\" + V", "V + \"b\"", "\"b\" + (V + \"c\")", "\"b\" + (object)V"];

    private static readonly string[] Operators = ["+", "-", "*", "/", "%", "<<", ">>", "&", "|", "^", "&&", "||", "==", "!=", "<", "<=", ">", ">=", "??"];

    private static IEnumerable<string> All()
    {
        foreach (var value in Numbers.Concat(Others))
        {
            foreach (var form in Around) yield return form.Of($"(Sql.Unchecked({value}))");

            // A box beside a box: two values never are one object, and a value and a text neither.
            foreach (var other in new[] { "5", "\"b\"", "null", "Status.Final" })
            foreach (var same in new[] { "==", "!=" })
                if (!(value.Contains('"') || value.Contains("mpty") || value.Contains("nameof")) || other != "\"b\"")
                    yield return $"(object)Sql.Unchecked({value}) {same} (object){other}";
        }

        foreach (var text in new[] { "\"a\"", "\"\"", "'a'", "(string?)null", "string.Empty", "(char?)null", "null" })
        foreach (var form in AroundAText)
            yield return form.Of($"(Sql.Unchecked({text}))");

        foreach (var left in Numbers.Concat(["true", "false", "(bool?)true", "(bool?)false", "(bool?)null", "\"a\"", "(string?)null"]))
        foreach (var right in Numbers.Concat(["true", "false", "(bool?)true", "(bool?)false", "(bool?)null", "\"a\"", "\"b\"", "null"]))
        foreach (var operation in Operators)
            yield return $"(Sql.Unchecked({left})) {operation} ({right})";

        yield return "(object)new decimal(lo: 655, mid: 0, hi: 0, isNegative: false, scale: (byte)1)";
        yield return "new decimal(Sql.Unchecked(655), 0, 0, true, (byte)1)";
    }

    /// <summary>
    /// Every constant with the marker in it, under everything C# writes around one and beside every other: it is
    /// what C# makes of it, by its value and by the type of the object, and what is not decided stands on the
    /// list of what is not.
    /// </summary>
    [TestMethod]
    [DataRow(false, DisplayName = "Without overflow checks")]
    [DataRow(true, DisplayName = "With overflow checks")]
    public void A_constant_is_what_CSharp_makes_of_it(bool overflowChecks)
    {
        var verdicts = Ask(All(), overflowChecks);
        Console.WriteLine($"{verdicts.Count} forms, {verdicts.Count(one => one.Threw)} of which C# throws for, {verdicts.Count(one => one is { Threw: false, Said: null })} not decided");

        Assert.IsGreaterThan(9000, verdicts.Count);
        Assert.AreEqual("", string.Join("\n", verdicts.Where(one => one.IsWrong).Take(40)));
        Assert.AreEqual("", string.Join("\n", verdicts.Where(one => one is { Threw: false, Said: null } && !IsLeftOpen(one)).Take(40)));
    }

    // The text of a number or of a bool; an operator the tree has none of for a byte, which an enum over one is; and the
    // integer of a number none holds. All three are Folding's to name.
    private static bool IsLeftOpen(Verdict one)
        => (one.Actual is string && one.Form.Contains(") + (", StringComparison.Ordinal))
           || (one.Form.Contains("Size.Big", StringComparison.Ordinal) && (one.Form.Contains(") + (", StringComparison.Ordinal) || one.Form.Contains(") - (", StringComparison.Ordinal)))
           || (one.Actual is not (null or string or bool or float or double or decimal) && new[] { "1e300", "NaN", "Infinity" }.Any(one.Form.Contains));

    /// <summary>And in each other, two and three deep, from a fixed seed: what is said is right, whatever is not said.</summary>
    [TestMethod]
    [TestCategory("Nightly")]
    [DataRow(false, DisplayName = "At random, without overflow checks")]
    [DataRow(true, DisplayName = "At random, with overflow checks")]
    public void A_constant_in_another_is_what_CSharp_makes_of_it(bool overflowChecks)
    {
        var random = new Random(772);
        string[] atoms = [.. Numbers, .. Others, "0.1", "0.1m", "65.00000000000001", "(object)new decimal(65.5)"];
        var verdicts = Ask(Enumerable.Range(0, 60000).Select(i => Form(2 + i % 2)), overflowChecks);
        Console.WriteLine($"{verdicts.Count} forms, {verdicts.Count(one => one.Threw)} of which C# throws for, {verdicts.Count(one => one is { Threw: false, Said: null })} not decided");

        Assert.IsGreaterThan(5000, verdicts.Count);
        Assert.AreEqual("", string.Join("\n", verdicts.Where(one => one.IsWrong).Take(40)));

        string Form(int depth)
        {
            var form = depth == 0 ? atoms[random.Next(atoms.Length)] : random.Next(10) switch
            {
                < 5 => Around[random.Next(Around.Length)].Of($"({Form(depth - 1)})"),
                < 6 => AroundAText[random.Next(AroundAText.Length)].Of($"({Form(depth - 1)})"),
                < 9 => $"({Form(depth - 1)}) {Operators[random.Next(Operators.Length)]} ({Form(random.Next(depth))})",
                _   => $"({Form(random.Next(depth))}) ? ({Form(depth - 1)}) : ({Form(random.Next(depth))})",
            };
            return random.Next(5) < 2 ? $"Sql.Unchecked({form})" : form;
        }
    }

    /// <summary>
    /// The last digits of a decimal made of a double are each runtime's own, 65.00000000000001 is 65 on .NET 10
    /// and none on .NET 11, and the analyzer runs on the build's (#625). So nothing is computed with one, and all
    /// that is said of it is that it is a fraction, where it is one on both.
    /// </summary>
    [TestMethod]
    [DataRow("(decimal)Sql.Unchecked(65.5)", "65.5", DisplayName = "To its last digit")]
    [DataRow("new decimal(65.5)", "65.5", DisplayName = "To its last digit, by the constructor")]
    [DataRow("(decimal)Sql.Unchecked(-1234567890.0)", "-1234567890", DisplayName = "A whole number")]
    [DataRow("(decimal)Sql.Unchecked(0.5f)", "0.5", DisplayName = "Of a float")]
    [DataRow("(double)Sql.Unchecked(65.5m)", "65.5", DisplayName = "The other way round")]
    [DataRow("(decimal)Sql.Unchecked(65.1)", "a fraction", DisplayName = "A fraction on every runtime")]
    [DataRow("new decimal(65.1f)", "a fraction", DisplayName = "A fraction on every runtime, of a float")]
    [DataRow("(object)(decimal?)Sql.Unchecked(65.1)", "a fraction", DisplayName = "A fraction in a box")]
    [DataRow("(decimal)Sql.Unchecked(65.00000000000001)", null, DisplayName = "Whole on one runtime alone")]
    [DataRow("new decimal(65.00000000000001)", null, DisplayName = "Whole on one runtime alone, by the constructor")]
    [DataRow("new decimal(16777.001f)", null, DisplayName = "Near a whole number, of a float")]
    [DataRow("(decimal)Sql.Unchecked(1e-28)", null, DisplayName = "Near nothing")]
    [DataRow("(decimal)Sql.Unchecked(1e20)", null, DisplayName = "Of more digits than are kept")]
    [DataRow("(int)(decimal)Sql.Unchecked(65.1)", null, DisplayName = "Made an integer")]
    [DataRow("(decimal)Sql.Unchecked(0.1) == 0.1m", null, DisplayName = "Compared")]
    [DataRow("-(decimal)Sql.Unchecked(0.1)", null, DisplayName = "Negated")]
    [DataRow("(double)Sql.Unchecked(0.1m)", null, DisplayName = "The other way round, where it is rounded")]
    public void Of_a_decimal_made_of_a_double_only_what_every_runtime_agrees_on_is_said(string form, string? said)
    {
        var folded = Folded([form], overflowChecks: false).Single();
        Assert.AreEqual(said, folded is not { } decided ? null : decided.IsOpen ? "a fraction" : Convert.ToString(decided.Value, CultureInfo.InvariantCulture));
        if (folded is { IsOpen: true, Value: decimal number })
            Assert.AreNotEqual(decimal.Truncate(number), number);
    }

    /// <summary>
    /// A text of three thousand parts on the stack a thread of Windows has: a compiler that runs out of it is gone,
    /// without a word of the analyzer.
    /// </summary>
    [TestMethod]
    [DataRow("Sql.Unchecked(\"a\")", "\"b\"", 3001, DisplayName = "Decided")]
    [DataRow("\"a\".ToLower()", "\"b\"", null, DisplayName = "Not decided")]
    [DataRow("Sql.Unchecked(1)", "1", 3001, DisplayName = "Of numbers")]
    public void A_long_text_is_walked_and_not_descended(string first, string part, int? length)
    {
        var value = Value(first + string.Concat(Enumerable.Repeat(" + " + part, 3000)));
        Folded? said = null;
        var thread = new Thread(() => said = Folding.Fold(value), maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();
        Assert.AreEqual(length, said?.Value is string text ? text.Length : (int?)said?.Value);
    }

    /// <summary>
    /// With overflow checks C# throws for each of the first four, and Roslyn's operation says of no conversion to or from an
    /// enum or a <c>Nullable&lt;T&gt;</c> that it is checked: such a one is folded as an unchecked one. A record: no verdict is
    /// wrong for it, since the factory throws, and the exception named in <see cref="Folding" /> goes when this fails.
    /// </summary>
    [TestMethod]
    [DataRow("(byte)(int?)Sql.Unchecked(300)", (byte)44)]
    [DataRow("checked((byte)(int?)300)", (byte)44)]
    [DataRow("(Size)Sql.Unchecked(70000)", (byte)112)]
    [DataRow("(sbyte)(Size)Sql.Unchecked(200)", (sbyte)-56)]
    [DataRow("(byte)Sql.Unchecked(300)", null)]
    [DataRow("(int?)Sql.Unchecked(int.MaxValue) + 1", null)]
    public void A_checked_conversion_of_an_enum_or_a_nullable_is_folded_as_an_unchecked_one(string form, object? value)
    {
        var verdict = Ask([form], overflowChecks: true).Single();
        Assert.IsTrue(verdict.Threw);
        Assert.AreEqual(value, verdict.Said?.Value);
    }

    /// <summary>Whether an object is one of a type parameter's types, only the call says.</summary>
    [TestMethod]
    public void An_as_to_a_type_parameter_is_not_decided()
        => Assert.IsTrue(Folded(["5 as IComparable<T>", "(object)5 as T", "5 as System.Collections.Generic.IEnumerable<T[]>"], overflowChecks: false, "<T>", " where T : class").TrueForAll(one => one is null));

    /// <summary>A form, what C# makes of it, and what is said of it.</summary>
    private sealed record Verdict(string Form, object? Actual, bool Threw, Folded? Said, string? SaidType)
    {
        public bool IsWrong
            => !Threw && Said is { } said && (said.Value is null ? Actual is not null : Actual is null || !said.IsOpen && !Number(Actual).Equals(said.Value) || SaidType != Actual.GetType().Name);

        private static object Number(object value) => value is Enum ? Convert.ChangeType(value, Enum.GetUnderlyingType(value.GetType()), CultureInfo.InvariantCulture) : value;

        public override string ToString()
            => $"{Form} is {Shown(Actual)}, and " + (Said is { } said ? $"said to be {Shown(said.Value)} of type {SaidType}" : "not decided");

        private static string Shown(object? value) => value is null ? "null" : $"{value.GetType().Name} {Convert.ToString(value, CultureInfo.InvariantCulture)}";
    }

    private static List<Verdict> Ask(IEnumerable<string> all, bool overflowChecks)
    {
        var forms = all.Distinct().ToList();
        var wrong = Compilation(forms, overflowChecks).GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(Line).ToHashSet();
        forms = [.. forms.Where((_, i) => !wrong.Contains(i))];

        using var stream = new MemoryStream();
        var emitted = Compilation(forms, overflowChecks).Emit(stream);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
        var assembly = Assembly.Load(stream.ToArray());

        var said = Folded(forms, overflowChecks);
        return [.. forms.Select((form, i) => (form, i)).AsParallel().AsOrdered().Select(row =>
        {
            var folded = said[row.i];
            var type = folded?.Type?.MetadataName;

            // C# throws for it, or the runtime makes no tree of what the compiler wrote.
            try
            {
                var lambda = (LambdaExpression)assembly.GetType($"Rows{row.i / 50}")!.GetMethod($"R{row.i}")!.Invoke(null, null)!;
                return new Verdict(row.form, Expression.Lambda(UncheckedParts.Without(lambda.Body, out _)).Compile().DynamicInvoke(), Threw: false, folded, type);
            }
            catch (Exception e) when (e is TargetInvocationException or InvalidOperationException)
            {
                return new Verdict(row.form, null, Threw: true, folded, type);
            }
        })];
    }

    private static List<Folded?> Folded(List<string> forms, bool overflowChecks, string parameters = "", string constraint = "")
        => [.. Lambdas(forms, overflowChecks, parameters, constraint).Select(lambda => Folding.Fold(Returned(lambda)))];

    private static IOperation Value(string form) => Returned(Lambdas([form], overflowChecks: false).Single());

    private static IOperation Returned(IAnonymousFunctionOperation lambda) => lambda.Body.Operations.OfType<IReturnOperation>().First().ReturnedValue!;

    private static List<IAnonymousFunctionOperation> Lambdas(List<string> forms, bool overflowChecks, string parameters = "", string constraint = "")
    {
        var compilation = Compilation(forms, overflowChecks, parameters, constraint);
        var tree = compilation.SyntaxTrees[0];
        var model = compilation.GetSemanticModel(tree);
        Assert.IsFalse(compilation.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), string.Join("\n", compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Take(5)));
        return [.. tree.GetRoot().DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Select(lambda => (IAnonymousFunctionOperation)model.GetOperation(lambda)!)];
    }

    private static int Line(Diagnostic diagnostic) => diagnostic.Location.GetLineSpan().StartLinePosition.Line - 3;

    private static CSharpCompilation Compilation(List<string> forms, bool overflowChecks, string parameters = "", string constraint = "")
    {
        var source = new StringBuilder("#nullable enable\nusing System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit;\n" + Model + "\n");
        for (var i = 0; i < forms.Count; i++)
        {
            if (i % 50 == 0) source.Append($"public static class Rows{i / 50} {{ ");
            source.AppendLine($"public static LambdaExpression R{i}{parameters}(){constraint} => Declared.E(() => {forms[i]});" + (i % 50 == 49 || i == forms.Count - 1 ? " }" : ""));
        }

        return CSharpCompilation.Create("Folding" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source.ToString())], AnalyzerGrid.References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflowChecks));
    }
}
