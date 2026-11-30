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
/// refuses where the lambda is written, and a row the translator refuses there for a reason the
/// analyzer covers is one it reports. Over every row of the parity sweep, and over rows of the
/// refusals the sweep has none of: the sweep crosses the translator's tables, so every
/// conversion it writes is one the table takes.
/// </summary>
/// <remarks>
/// The translator is asked as the call asks it, with the C# types' facts
/// (<see cref="TranslationFacts.OfTheTypes" />): what only the model refuses when it is finalized
/// is no compile-time fact. Each row set is compiled without overflow checks and with them.
/// </remarks>
[TestClass]
public sealed class DeclarationLambdaAnalyzerTests
{
    /// <summary>The refusals the analyzer mirrors so far, told by the translator's message.</summary>
    private static readonly string[] Covered =
    [
        "A declaration has no spelling for a conversion",   // ConversionNotTranslated
        "compares an enum. How an enum is stored",          // EnumNotTranslated
        "C# compares the enum as a wider number",           // NotAValueOfTheEnum
    ];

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
    ];

    private const string ConversionModel =
        "public enum Status { Draft, Final } public enum Size : byte { Small, Big } "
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
    public async Task No_row_of_the_sweep_is_reported_unless_the_translator_refuses_it(bool overflowChecks)
    {
        var compiled = ParitySweep.Results.Where(r => r.Lambda is not null).Select(r => r.Case.Id).ToHashSet();
        var rows = ParityCatalogue.Build().Where(c => compiled.Contains(c.Id)).DistinctBy(c => c.Id)
                                  .Select(c => new Row(c.Kind, c.Lambda, c.Captures)).ToList();

        var (verdicts, disagreements) = await Compare(rows, nameof(ParityRow), "", overflowChecks);

        Assert.IsGreaterThan(1000, verdicts.Count, "The sweep compiled almost no rows.");
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    private sealed record Verdict(Row Row, bool Refused);

    // Each row on its own line, through helpers whose parameter carries the marker the analyzer
    // looks for, declared here as a package declares it.
    private static async Task<(List<Verdict> Verdicts, List<string> Disagreements)> Compare(
        IReadOnlyList<Row> rows, string entity, string model, bool overflowChecks)
    {
        const string marker = "[CodoMetis.EFCore.SchemaKit.DeclarationLambda(\"Npgsql\")]";
        var source = new StringBuilder();
        source.AppendLine("#nullable enable");
        source.AppendLine("using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;");
        source.AppendLine("namespace CodoMetis.EFCore.SchemaKit { [AttributeUsage(AttributeTargets.Parameter)] internal sealed class DeclarationLambdaAttribute(string spelling) : Attribute { } }");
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
            var refusal = Refusal(rows[i].Kind, lambda);
            verdicts.Add(new Verdict(rows[i], refusal is not null));

            var row = $"{rows[i].Lambda}{(rows[i].Captures.Length == 0 ? "" : "  with " + rows[i].Captures)}";
            if (reported.TryGetValue(i, out var ids) && refusal is null)
                disagreements.Add($"Reported ({ids}), and taken by the translator: {row}");
            else if (!reported.ContainsKey(i) && refusal is not null && Covered.Any(refusal.Contains))
                disagreements.Add($"Refused by the translator, and not reported: {row}\n    {refusal}");
        }

        return (verdicts, disagreements);
    }

    private static string? Refusal(ParityKind kind, LambdaExpression lambda)
    {
        try
        {
            _ = kind == ParityKind.Filter
                    ? LambdaTranslator.Predicate(lambda, Shipped.Spelling)
                    : LambdaTranslator.Expression(lambda, Shipped.Spelling);
            return null;
        }
        catch (NotSupportedException e)
        {
            return e.Message;
        }
    }

    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(ParityRow).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
