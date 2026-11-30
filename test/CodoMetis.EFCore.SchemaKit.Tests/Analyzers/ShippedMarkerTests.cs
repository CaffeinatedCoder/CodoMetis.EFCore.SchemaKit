using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.Tests.Analyzers;

/// <summary>
/// The analyzer (#31) meets a consumer's lambdas through the marker the PostgreSQL package puts on
/// its parameters, an internal attribute it reads from the compiled assembly. A parameter without
/// the marker is a lambda the analyzer never sees, and nothing else would say so.
/// </summary>
[TestClass]
public sealed class ShippedMarkerTests
{
    private const string MarkerName = "DeclarationLambdaAttribute";

    [TestMethod(DisplayName = "Every lambda a consumer hands the PostgreSQL package is marked for the analyzer")]
    public void Every_lambda_parameter_of_the_PostgreSQL_package_is_marked()
    {
        var parameters = typeof(PgSchema).Assembly.GetExportedTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters().Select(parameter => (Method: method, Parameter: parameter)))
            .Where(p => IsLambda(p.Parameter.ParameterType))
            .ToList();

        // The premise: the factory's methods are found.
        Assert.IsGreaterThan(40, parameters.Count, $"Only {parameters.Count} lambda parameters were found.");

        var unmarked = parameters
            .Where(p => Marker(p.Parameter) is not { } marker || !Equals(marker.ConstructorArguments.Single().Value, PgSchema.Spelling.Provider))
            .Select(p => $"{p.Method.DeclaringType!.Name}.{p.Method.Name}({p.Parameter.Name})")
            .Distinct()
            .ToList();

        Assert.IsEmpty(
            unmarked,
            $"These parameters take a lambda and carry no [{MarkerName}(\"{PgSchema.Spelling.Provider}\")], so the analyzer does not "
            + "look at what a consumer writes there: " + string.Join(", ", unmarked));

        // The marker adds nothing to the public surface rc.1 freezes.
        var marker = Marker(parameters[0].Parameter)!.AttributeType;
        Assert.IsFalse(marker.IsPublic, $"{marker.FullName} is public.");
        StringAssert.StartsWith(marker.Namespace, "CodoMetis.EFCore.SchemaKit", "The analyzer reads the marker in SchemaKit's namespaces alone.");
    }

    /// <summary>
    /// A consumer's code against the shipped assemblies, with the analyzer: each way into the
    /// factory reports a conversion the translator refuses, on its own line, and its twin that the
    /// translator takes reports nothing.
    /// </summary>
    [TestMethod(DisplayName = "A refused lambda is reported through each of the PostgreSQL package's entry points")]
    public async Task A_refused_lambda_is_reported_through_each_entry_point()
    {
        string[] refused =
        [
            "pg.BTree([pg.Key(x => (int)x.Amount).Desc()]),",
            "pg.BTree(x => (int)x.Amount),",
            "pg.BTree(x => x.Count, where: x => (int)x.Amount == 2),",
            "pg.BTree(x => x.Count, include: [x => (int)x.Amount]),",
            "pg.Hash(x => (int)x.Amount),",
            "pg.Gin(x => x.Tags, where: x => (int)x.Amount == 2),",
            "pg.Exclusion(pg.Equal(x => (int)x.Amount).Overlaps(x => x.Period)),",
            "pg.Exclusion(pg.Overlaps(x => x.Period).Equal(x => (int)x.Amount)),",
            "pg.Exclusion(pg.WithUncheckedOperator(x => (int)x.Amount, \"<>\")),",
            "pg.Exclusion(pg.Overlaps(x => x.Period), where: x => (int)x.Amount == 2),",
            "pg.BTree(x => x.Count).AndWhere(x => (int)x.Amount == 2),",
        ];

        var taken = refused.Select(line => line.Replace("(int)x.Amount", "x.Count", StringComparison.Ordinal)).ToArray();
        string[] standalone =
        [
            "public static readonly Predicate Refused = PgSchema.Where<Doc>(x => (int)x.Amount == 2);",
            "public static readonly Predicate Taken = PgSchema.Where<Doc>(x => x.Count == 2);",
        ];

        var lines = new List<string>
        {
            "using System; using System.Collections.Generic; using Microsoft.EntityFrameworkCore; using NpgsqlTypes;",
            "using CodoMetis.EFCore.SchemaKit; using CodoMetis.EFCore.SchemaKit.PostgreSQL;",
            "public sealed class Doc { public int Id { get; set; } public int Count { get; set; } public decimal Amount { get; set; } public int[] Tags { get; set; } = []; public NpgsqlRange<DateOnly> Period { get; set; } }",
            "public static class Model {",
            standalone[0],
            standalone[1],
            "public static void Apply(ModelBuilder modelBuilder) => modelBuilder.Entity<Doc>().DeclarePostgres(pg => [",
        };
        var first = lines.Count;
        lines.AddRange(refused);
        lines.AddRange(taken);
        lines.Add("]); }");

        var compilation = CSharpCompilation.Create(
            "ShippedMarker" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.IsEmpty(errors, "The consumer does not compile:\n" + string.Join("\n", errors.Take(10)));

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line, d => d.Id);

        Assert.AreEqual("SK2001", string.Join(",", reported[4]), $"Not reported as SK2001: {standalone[0]}");
        Assert.IsEmpty(reported[5], $"Reported: {standalone[1]}");

        for (var i = 0; i < refused.Length; i++)
            Assert.AreEqual("SK2001", string.Join(",", reported[first + i]), $"Not reported as SK2001 once: {refused[i]}");
        for (var i = 0; i < taken.Length; i++)
            Assert.IsEmpty(reported[first + refused.Length + i], $"Reported: {taken[i]}");
    }

    private static bool IsLambda(Type type)
        => type.IsGenericType
           && (type.GetGenericTypeDefinition() == typeof(Expression<>)
               || (type.GetGenericTypeDefinition() == typeof(IEnumerable<>) && IsLambda(type.GetGenericArguments()[0])));

    private static CustomAttributeData? Marker(ParameterInfo parameter)
        => parameter.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == MarkerName);

    // The shipped assemblies and what they are built on; nothing of this test project.
    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(PgSchema).Assembly.Location)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Append(typeof(NpgsqlTypes.NpgsqlRange<>).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.NpgsqlDbContextOptionsBuilderExtensions).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.RelationalModelBuilderExtensions).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
