using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests;

/// <summary>
/// The kernel's analyzer over a consumer of this package (#409): what the factory refuses where a
/// lambda is written is reported where it is compiled, exactly when the factory refuses it. The
/// package's markers state the role of each parameter, a key and a carried column the role
/// <c>Path</c> and a condition <c>SqlServerFilter</c>, and the analyzer holds a lambda to the
/// role's rules beside the translator's.
/// </summary>
/// <remarks>
/// The rows are the ones the package's tests already hold, read from their source, so a row
/// added there is a row here: every condition of <see cref="SqlServerFilterForms" />, those taken,
/// those refused where they are written and those refused only when the model is built, which
/// the analyzer must not report; and every declaration the key tests of
/// <c>SqlServerIndexDeclarationTests</c> refuse. Beside them, taken keys and carried columns of
/// this test's own. Each row is run as the consumer's code calls it, through the shipped
/// package's factory, whose marker the analyzer reads from the compiled assembly.
/// </remarks>
[TestClass]
public sealed class SqlServerAnalyzerTests
{
    private sealed record Row(string Call, string From);

    // Keys and carried columns the factory takes: a property, through a class, a value
    // converted to object and SQL by hand that is a placeholder alone.
    private static readonly string[] TakenKeys =
    [
        "Ss.Key(x => x.Number)",
        "Ss.Key(x => x.Billing.City)",
        "Ss.Key(x => x.Note)",
        "Ss.Key<object>(x => x.Total)",
        "Ss.Key(x => Sql.Raw<string>(\"{Number}\"))",
        "Ss.Clustered(x => x.IssuedOn)",
        "Ss.Nonclustered(x => x.Number, include: [x => x.Total, x => x.Billing.City])",
        "Ss.Clustered([Ss.Key(x => x.Id), Ss.Key(x => x.Number).Desc()])",
    ];

    [TestMethod]
    [DataRow(false, DisplayName = "Without overflow checks")]
    [DataRow(true, DisplayName = "With overflow checks")]
    public async Task A_lambda_written_into_the_factory_is_reported_exactly_when_the_factory_refuses_it(bool overflowChecks)
    {
        var (forms, fields) = FilterForms();
        var keys = RefusedKeys();
        List<Row> rows = [.. forms, .. keys, .. TakenKeys.Select(call => new Row(call, "taken keys"))];

        // The premise: the rows are read, both kinds of each.
        Assert.AreEqual(SqlServerFilterForms.Taken.Length + SqlServerFilterForms.RefusedWhereWritten.Length + SqlServerFilterForms.RefusedWhenBuilt.Length, forms.Count, "Not every condition of SqlServerFilterForms is read.");
        Assert.IsGreaterThan(8, keys.Count, "The key tests' refused declarations are not read.");

        List<string> lines =
        [
            "#nullable enable",
            "using System; using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.SqlServer; using CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;",
            "public static class Rows {",
            "private static readonly SqlServerSchema<Invoice> Ss = default; private static readonly SqlServerSchema<Ticket> Ts = default;",
            .. fields,
        ];
        var first = lines.Count;
        lines.AddRange(rows.Select((row, i) => $"public static object R{i}() => {row.Call};"));
        lines.Add("}");

        var compilation = CSharpCompilation.Create(
            "SqlServerConsumer" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflowChecks));

        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.IsTrue(emitted.Success, "The consumer does not compile:\n" + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        var type = Assembly.Load(stream.ToArray()).GetType("Rows")!;

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line - first, d => d.Id);

        List<string> disagreements = [];
        var refused = new Dictionary<string, int>();
        for (var i = 0; i < rows.Count; i++)
        {
            var refusal = Refusal(type.GetMethod($"R{i}")!);
            if (refusal is not null)
                refused[rows[i].From] = refused.GetValueOrDefault(rows[i].From) + 1;

            var ids = string.Join(", ", reported[i].Distinct());
            if (ids.Length > 0 && refusal is null)
                disagreements.Add($"Reported ({ids}), and taken by the factory: {rows[i].Call}");
            else if (ids.Length == 0 && refusal is not null)
                disagreements.Add($"Refused by the factory, and not reported: {rows[i].Call}\n    {refusal}");
        }

        // The premise of each kind: the factory refuses what the rows say it refuses where the
        // lambda is written, and takes the rest, those the model refuses later among them.
        Assert.AreEqual(SqlServerFilterForms.RefusedWhereWritten.Length, refused.GetValueOrDefault(nameof(SqlServerFilterForms.RefusedWhereWritten)));
        Assert.AreEqual(0, refused.GetValueOrDefault(nameof(SqlServerFilterForms.Taken)));
        Assert.AreEqual(0, refused.GetValueOrDefault(nameof(SqlServerFilterForms.RefusedWhenBuilt)));
        Assert.AreEqual(keys.Count, refused.GetValueOrDefault("key tests"));
        Assert.AreEqual(0, refused.GetValueOrDefault("taken keys"));
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    // Each condition of the three arrays, written into where: of the factory, and the fields its
    // lambdas read, as SqlServerFilterForms declares them.
    private static (List<Row> Rows, List<string> Fields) FilterForms()
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(Source("Harness/SqlServerFilterForms.cs"))).GetRoot();
        var forms = root.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == nameof(SqlServerFilterForms));

        List<Row> rows = [];
        List<string> fields = [];
        foreach (var field in forms.Members.OfType<FieldDeclarationSyntax>())
        {
            var variable = field.Declaration.Variables.Single();
            if (variable.Initializer?.Value is not CollectionExpressionSyntax collection)
            {
                fields.Add(field.ToString());
                continue;
            }

            if (variable.Identifier.Text is not (nameof(SqlServerFilterForms.Taken) or nameof(SqlServerFilterForms.RefusedWhereWritten) or nameof(SqlServerFilterForms.RefusedWhenBuilt)))
                continue;

            foreach (var element in collection.Elements.OfType<ExpressionElementSyntax>())
            {
                var lambda = ((TupleExpressionSyntax)element.Expression).Arguments[0].Expression;
                rows.Add(new Row($"Ts.Nonclustered(x => x.QueueId, where: {lambda})", variable.Identifier.Text));
            }
        }

        return (rows, fields);
    }

    // The declarations the key tests hold refused: each `() => Ss.…(…)` they hand an assertion.
    private static List<Row> RefusedKeys()
    {
        var root = CSharpSyntaxTree.ParseText(File.ReadAllText(Source("SqlServerIndexDeclarationTests.cs"))).GetRoot();
        string[] tests = ["A_key_that_is_more_than_one_property_is_refused_where_it_is_written", "An_included_column_is_a_property_and_nothing_more"];

        return [.. root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(method => tests.Contains(method.Identifier.Text))
            .SelectMany(method => method.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>())
            .Where(lambda => lambda.ParameterList.Parameters.Count == 0 && lambda.Body is InvocationExpressionSyntax call && call.ToString().StartsWith("Ss.", StringComparison.Ordinal))
            .Select(lambda => new Row(lambda.Body.ToString(), "key tests"))];
    }

    private static string? Refusal(MethodInfo row)
    {
        try
        {
            row.Invoke(null, null);
            return null;
        }
        catch (TargetInvocationException e) when (e.InnerException is NotSupportedException or ArgumentException)
        {
            return e.InnerException.Message;
        }
    }

    // A file of this project, from the checkout's root as git tracks it: a path the compiler
    // recorded is /_/… in a build for CI, which names no file on the runner.
    private static string Source(string path)
    {
        var file = Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.SqlServer.Tests", path.Replace('/', Path.DirectorySeparatorChar));
        Assert.Contains(file, RepositoryLayout.Files(), $"{path} is not a file git tracks.");
        return file;
    }

    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(SqlServerAnalyzerTests).Assembly.Location)
             .Append(typeof(SqlServerSchema).Assembly.Location)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.RelationalModelBuilderExtensions).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
