using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// Compiles a grid of lambdas once, asks the shipped route about each, and the analyzer about each
/// under every marker (#602).
/// </summary>
/// <remarks>
/// A row's captured value is the parameter of its method, so one row is asked with several values
/// of its type: a null, a number, a string. What the code decides is then no judgement of this
/// file's: a row is to be reported exactly when the factory refuses it with <em>every</em> value,
/// and one it takes with any of them is the translator's to refuse when the model is built.
/// </remarks>
internal static class AnalyzerGrid
{
    /// <summary>A lambda, a condition or a key, and the type of the value <c>v</c> it captures, if it does.</summary>
    /// <param name="IsCondition">Whether the lambda is a condition.</param>
    /// <param name="Lambda">The lambda.</param>
    /// <param name="Captured">The type of <c>v</c>, or several variables with their types and names, or null where the lambda captures nothing.</param>
    /// <param name="Constant">A constant <c>v</c> is, where it is one.</param>
    internal sealed record Row(bool IsCondition, string Lambda, string? Captured = null, string? Constant = null)
    {
        public override string ToString()
            => Lambda + (Constant is not null ? $"  with const {Captured} v = {Constant}" : Captured is not null ? $"  with {Parameters}" : "");

        public string Parameters => Captured is null ? "" : Captured.Contains(' ') ? Captured : Captured + " v";
    }

    /// <summary>A marker as a package has it: its spelling, the namespace it is declared in and the role it states.</summary>
    internal sealed record Marker(SqlSpelling Spelling, string Namespace, string? Role)
    {
        public override string ToString() => $"{Spelling.Provider}{(Role is null ? "" : ", " + Role)}{(Namespace == Own ? "" : ", a third party's")}";
    }

    private const string Own = "CodoMetis.EFCore.SchemaKit";
    private const string Foreign = "Elsewhere.Satellite.Internal";

    /// <summary>The markers of the two packages, a third party's, and each role where a package states it.</summary>
    public static readonly IReadOnlyList<Marker> Markers =
    [
        new(Shipped.Spelling, Own, null),
        new(SqlServerSchema.Spelling, Own, null),
        new(Shipped.Spelling, Foreign, null),
        new(Shipped.Spelling, Foreign, "Path"),
        new(SqlServerSchema.Spelling, Own, "Path"),
        new(SqlServerSchema.Spelling, Own, "SqlServerFilter"),
    ];

    /// <summary>A third party's marker with a spelling the analyzer has no table of, which translates calls no shipped spelling does.</summary>
    public static readonly Marker WithoutATable = new(new SpellingWithoutATable(), Foreign, null);

    /// <summary>PostgreSQL's spelling under another name, and with indexers and members of what is no scalar.</summary>
    private sealed class SpellingWithoutATable() : SqlSpelling("Elsewhere")
    {
        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods { get; } = new Dictionary<MethodInfo, SpelledCall>(Shipped.Spelling.Methods)
        {
            [typeof(List<int>).GetMethod("get_Item")!] = (target, arguments) => $"{target}[{arguments[0].Sql}]",
            [typeof(List<Uri>).GetMethod("get_Item")!] = (target, arguments) => $"{target}[{arguments[0].Sql}]",
            [typeof(Dictionary<string, int>).GetMethod("get_Item")!] = (target, arguments) => $"{target}[{arguments[0].Sql}]",
            [typeof(string).GetMethod("get_Chars")!] = (target, arguments) => $"substr({target}, {arguments[0].Sql} + 1, 1)",
        };

        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members { get; } = new Dictionary<MemberInfo, Func<string, string>>(Shipped.Spelling.Members)
        {
            [typeof(Uri).GetProperty(nameof(Uri.Host))!] = uri => $"host({uri})",
        };

        public override IReadOnlySet<Type> LiteralTypes => Shipped.Spelling.LiteralTypes;
        public override string Literal(object value) => Shipped.Spelling.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => Shipped.Spelling.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Shipped.Spelling.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Shipped.Spelling.Coalesce(operands);
        public override string Condition(string value, bool negated) => Shipped.Spelling.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Shipped.Spelling.UnlessTrue(comparison);
    }

    /// <summary>What a marker and the shipped route say of one row.</summary>
    /// <param name="Row">The row.</param>
    /// <param name="Marker">The marker it stands under.</param>
    /// <param name="Reported">The ids the analyzer reports, or null.</param>
    /// <param name="Refusal">What the factory says of the last value it refuses, or null where it takes one.</param>
    internal sealed record Verdict(Row Row, Marker Marker, string? Reported, string? Refusal)
    {
        // Without a table the analyzer passes over what only the spelling knows, and reports nothing that is taken.
        public bool Agrees => Marker == WithoutATable ? Reported is null || Refusal is not null : Reported is null == Refusal is null;

        public override string ToString()
            => Reported is not null ? $"Reported ({Reported}), and taken by the factory: {Row}" : $"Refused by the factory, and not reported: {Row}\n    {Refusal}";
    }

    /// <summary>The rows of the grid C# takes: the grid crosses blindly, and what does not compile is no row.</summary>
    public static List<Row> Compiling(IEnumerable<Row> rows, string entity, string model)
    {
        var all = rows.Distinct().ToList();
        var wrong = Compilation(Tree(all, model), entity, Markers[0], overflowChecks: true).GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Location.GetLineSpan().StartLinePosition.Line - FirstRow(model)).ToHashSet();

        Assert.IsFalse(wrong.Any(line => line < 0 || line >= all.Count), "The grid's frame does not compile.");
        return [.. all.Where((_, i) => !wrong.Contains(i))];
    }

    /// <summary>
    /// Every row under every marker that takes its kind: a role <c>Path</c> takes a key and a role
    /// <c>SqlServerFilter</c> a condition. A row C# has no answer for with any value is an error of the grid,
    /// unless it says how many may have none (<paramref name="throwing" />): they are no verdicts.
    /// </summary>
    public static async Task<List<Verdict>> Run(IReadOnlyList<Row> rows, string entity, string model, bool overflowChecks, int throwing = 0, params Marker[] besides)
    {
        var tree = Tree(rows, model);
        List<Marker> markers = [.. Markers, .. besides];

        using var stream = new MemoryStream();
        var emitted = Compilation(tree, entity, Markers[0], overflowChecks).Emit(stream);
        Assert.IsTrue(emitted.Success, "The rows do not compile:\n" + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        var assembly = Assembly.Load(stream.ToArray());

        // The factory's word is the spelling's and the role's: whose marker it is changes nothing of it.
        var refusals = markers.Select(marker => (marker.Spelling, marker.Role)).Distinct().ToDictionary(
            asked => asked,
            asked => rows.Select((row, i) => (Row: row, Index: i)).AsParallel().AsOrdered()
                .Select(row => asked.Role is null || row.Row.IsCondition == (asked.Role != "Path")
                                   ? Refused(assembly.GetType($"Rows{row.Index / RowsPerClass}")!.GetMethod($"R{row.Index}")!, row.Row, asked.Spelling, asked.Role)
                                   : (false, null))
                .ToList());

        var unanswered = rows.Where((_, i) => refusals.Values.All(refused => !refused[i].Answered)).ToList();
        Assert.IsLessThanOrEqualTo(throwing, unanswered.Count, "C# itself throws for these rows, whatever they capture:\n" + string.Join("\n", unanswered.Take(10)));

        List<Verdict> verdicts = [];
        foreach (var marker in markers)
        {
            var diagnostics = await Compilation(tree, entity, marker, overflowChecks).WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync();

            // It has no line, so no row would say it.
            Assert.IsEmpty(diagnostics.Where(d => d.Id == "AD0001").Select(d => d.ToString()), $"The analyzer threw under {marker}.");
            var reported = diagnostics.ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line - FirstRow(model), d => d.Id);

            var refused = refusals[(marker.Spelling, marker.Role)];
            verdicts.AddRange(rows.Select((row, i) => (Row: row, Index: i, refused[i].Answered, refused[i].Refusal)).Where(row => row.Answered)
                .Select(row => new Verdict(row.Row, marker, reported.Contains(row.Index) ? string.Join(", ", reported[row.Index].Distinct().Order()) : null, row.Refusal)));
        }

        return verdicts;
    }

    /// <summary>What the analyzer reports of one row under PostgreSQL's marker, of a row too long for C# to make an assembly of.</summary>
    public static async Task<IReadOnlyList<string>> Reported(Row row, string entity, string model)
        => [.. (await Compilation(Tree([row], model), entity, Markers[0], overflowChecks: false).WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync()).Select(d => d.Id)];

    /// <summary>A consumer's source compiled against the shipped assemblies, and what the analyzer reports in it.</summary>
    public static async Task<(Assembly Assembly, IReadOnlyList<Diagnostic> Reported)> Consumer(string source)
    {
        var compilation = CSharpCompilation.Create(
            "Consumer" + Guid.NewGuid().ToString("N"), [CSharpSyntaxTree.ParseText(source)], References.Value, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.IsTrue(emitted.Success, "The consumer does not compile:\n" + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        return (Assembly.Load(stream.ToArray()), await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync());
    }

    /// <summary>What a factory says of the lambda a method hands it, or null where it takes it.</summary>
    public static string? RefusalOf(MethodInfo method)
    {
        try
        {
            method.Invoke(null, null);
            return null;
        }
        catch (TargetInvocationException e) when (Innermost(e) is NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    // Whether the factory refuses the row with every value of its type, and the reason it gives. A
    // value C# itself has no answer for, (int)v over a v that holds a string, says nothing.
    private static (bool Answered, string? Refusal) Refused(MethodInfo method, Row row, SqlSpelling spelling, string? role)
    {
        string? refusal = null;
        var every = method.GetParameters().Aggregate<ParameterInfo, IEnumerable<object?[]>>([[]],
            (chosen, captured) => chosen.SelectMany(values => Values(captured.ParameterType, method.Module.GetType("Status") ?? typeof(DayOfWeek)).Select(object?[] (value) => [.. values, value])));
        foreach (var arguments in every)
            switch (Asked((LambdaExpression)method.Invoke(null, arguments)!, row, spelling, role))
            {
                case { Threw: true }:              continue;
                case { Refusal: null }:            return (true, null);
                case { Refusal: { } because }:     refusal = because; break;
            }

        return (refusal is not null, refusal);
    }

    private static (bool Threw, string? Refusal) Asked(LambdaExpression lambda, Row row, SqlSpelling spelling, string? role)
    {
        try
        {
            switch (role)
            {
                // A path alone is what KeyTarget.Of makes a column of.
                case "Path":
                    return (false, KeyTarget.Of(lambda, spelling) is KeyTarget.Column ? null : $"No column: {lambda}");
                case "SqlServerFilter":
                    WhereMethod.MakeGenericMethod(lambda.Parameters[0].Type).Invoke(null, [lambda]);
                    return (false, null);
                default:
                    _ = UnboundLambda.Of(lambda, spelling, row.IsCondition);
                    return (false, null);
            }
        }
        catch (NotSupportedException e)
        {
            return (false, e.Message);
        }
        catch (TargetInvocationException e) when (Innermost(e) is NotSupportedException refused)
        {
            return (false, refused.Message);
        }
        catch (TargetInvocationException e) when (Innermost(e) is InvalidCastException or NullReferenceException or OverflowException or InvalidOperationException)
        {
            return (true, null);
        }
    }

    private static Exception Innermost(TargetInvocationException e)
        => e.InnerException is TargetInvocationException inner ? Innermost(inner) : e.InnerException!;

    private static readonly MethodInfo WhereMethod = typeof(SqlServerSchema).GetMethod(nameof(SqlServerSchema.Where))!;

    /// <summary>Values of a type a captured variable can hold, with null wherever the type holds one: an annotation is no promise at run time.</summary>
    private static IEnumerable<object?> Values(Type type, Type modelsEnum)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return [.. Values(underlying, modelsEnum), null];
        if (type.IsEnum)
            return [Enum.ToObject(type, 1)];
        if (type == typeof(char))
            return ['a'];
        if (type == typeof(bool))
            return [true, false];
        if (type.IsPrimitive || type == typeof(decimal))
            return [Convert.ChangeType(1, type)];

        // A struct of the model made by its constructor beside the default, which none made.
        if (type.IsValueType)
            return [Activator.CreateInstance(type), .. type.Namespace is null && type.GetConstructor([typeof(string)]) is { } made ? [made.Invoke(["a"])] : Array.Empty<object?>()];

        object?[] boxed = ["a", 1, 1L, 1m, 'a', Enum.ToObject(modelsEnum, 1), 1.5, null];
        return boxed.Where(value => value is null || type.IsInstanceOfType(value)).Concat(type is { IsClass: true, IsAbstract: false } && type.GetConstructor([]) is not null ? [Activator.CreateInstance(type)] : []);
    }

    // Behind the two lines of the frame and those of the model.
    private static int FirstRow(string model) => 2 + model.Split('\n').Length;

    // The compiler binds classes side by side and the methods of one class in turn.
    private const int RowsPerClass = 50;

    private static SyntaxTree Tree(IReadOnlyList<Row> rows, string model)
    {
        var source = new StringBuilder();
        source.AppendLine("#nullable enable");
        source.AppendLine("using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;");
        source.AppendLine(model);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var call = $"{(row.IsCondition ? "Declared.P" : "Declared.E")}({row.Lambda})";
            if (i % RowsPerClass == 0) source.Append($"public static class Rows{i / RowsPerClass} {{ ");
            source.Append(row.Constant is not null ? $"public static LambdaExpression R{i}() {{ const {row.Captured} v = {row.Constant}; return {call}; }}"
                        : row.Captured is not null ? $"public static LambdaExpression R{i}({row.Parameters}) => {call};"
                        :                            $"public static LambdaExpression R{i}() => {call};");
            source.AppendLine(i % RowsPerClass == RowsPerClass - 1 || i == rows.Count - 1 ? " }" : "");
        }

        return CSharpSyntaxTree.ParseText(source.ToString());
    }

    // The rows are one tree, parsed once; the helpers they go through, whose parameters carry the marker, another.
    private static CSharpCompilation Compilation(SyntaxTree rows, string entity, Marker marker, bool overflowChecks)
    {
        var attribute = $"[{marker.Namespace}.DeclarationLambda(\"{marker.Spelling.Provider}\"{(marker.Role is null ? "" : $", Role = \"{marker.Role}\"")})]";
        var helpers = CSharpSyntaxTree.ParseText(string.Join("\n",
            "#nullable enable",
            "using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;",
            $"namespace {marker.Namespace} {{ [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute {{ public string? Role {{ get; set; }} }} }}",
            "internal static class Declared {",
            $"public static LambdaExpression E<T>({attribute} Expression<Func<{entity}, T>> e) => e;",
            $"public static LambdaExpression P({attribute} Expression<Func<{entity}, bool>> p) => p; }}"));

        return CSharpCompilation.Create(
            "AnalyzerGrid" + Guid.NewGuid().ToString("N"), [rows, helpers], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflowChecks));
    }

    /// <summary>What a consumer references, and the shipped assemblies.</summary>
    internal static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Append(typeof(PostgreSQL.PgSchema).Assembly.Location)
             .Append(typeof(SqlServerSchema).Assembly.Location)
             .Append(typeof(TranslatorParity.ParityRow).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
