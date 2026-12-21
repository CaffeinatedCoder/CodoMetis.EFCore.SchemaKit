using System.Linq.Expressions;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Analyzers;
using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests;

/// <summary>
/// The kernel's analyzer over a consumer of the satellite (#426): <c>pg.Hnsw(…)</c> marks its
/// key and its condition with an attribute of its own, in a namespace that is not SchemaKit's,
/// and what the translator refuses there is reported where it is compiled, exactly when the
/// factory method refuses it. Until #426 nothing was reported, and a refused condition threw in
/// <c>OnModelCreating</c>. The key's marker states the role <c>Path</c> (#409), so a key the
/// translator takes and that is more than one property, which the factory method refuses, is
/// reported too: a package outside this repository gets the rule by stating the role.
/// </summary>
[TestClass]
public sealed class HnswAnalyzerTests
{
    private const string MarkerName = "DeclarationLambdaAttribute";

    [TestMethod]
    public void Every_lambda_parameter_of_the_satellite_is_marked_with_the_spelling_it_is_translated_with()
    {
        var parameters = typeof(HnswContributor).Assembly.GetExportedTypes()
            .Where(type => type.Namespace == typeof(HnswIndex).Namespace)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetParameters().Select(parameter => (Method: method, Parameter: parameter)))
            .Where(p => p.Parameter.ParameterType is { IsGenericType: true } type && type.GetGenericTypeDefinition() == typeof(Expression<>))
            .ToList();

        // The premise: the key and the condition of Hnsw are found.
        CollectionAssert.IsSubsetOf(new[] { "key", "where" }, parameters.Select(p => p.Parameter.Name).ToList());

        var unmarked = parameters
            .Where(p => p.Parameter.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == MarkerName) is not { } marker
                        || !Equals(marker.ConstructorArguments.Single().Value, PgSchema.Spelling.Provider))
            .Select(p => $"{p.Method.Name}({p.Parameter.Name})")
            .ToList();
        Assert.IsEmpty(unmarked, $"Not marked with [{MarkerName}(\"{PgSchema.Spelling.Provider}\")]: " + string.Join(", ", unmarked));

        // The role: the key is one property, which Hnsw refuses more than at the call; the
        // condition takes every lambda the translator takes.
        string? Role(ParameterInfo parameter)
            => parameter.CustomAttributes.Single(a => a.AttributeType.Name == MarkerName).NamedArguments.SingleOrDefault(a => a.MemberName == "Role").TypedValue.Value as string;
        var roles = parameters.Select(p => $"{p.Parameter.Name}: {Role(p.Parameter) ?? "none"}").Distinct().Order(StringComparer.Ordinal).ToList();
        CollectionAssert.AreEqual(new[] { "key: Path", "where: none" }, roles);

        // What the test is about: a marker of the satellite's own, outside SchemaKit's namespaces.
        var attribute = parameters[0].Parameter.CustomAttributes.Single(a => a.AttributeType.Name == MarkerName).AttributeType;
        Assert.AreSame(typeof(HnswContributor).Assembly, attribute.Assembly, "The marker is not the satellite's own.");
        Assert.IsFalse(attribute.IsPublic, $"{attribute.FullName} is public.");
        Assert.IsFalse(attribute.Namespace!.StartsWith("CodoMetis.EFCore.SchemaKit", StringComparison.Ordinal), $"{attribute.FullName} is in a namespace of SchemaKit's.");
    }

    private sealed record Row(string Lambda, bool IsKey = false);

    // Conditions and keys a consumer writes into pg.Hnsw, refused and taken side by side.
    private static readonly Row[] Rows =
    [
        new("x => (int)x.Amount == 2"),
        new("x => x.Count == 2"),
        new("x => x.Count > 2.5"),
        new("x => x.Count > 2"),
        new("x => x.Title.ToLower() == \"a\""),
        new("x => x.Title.GetHashCode() == 2"),
        new("x => x.Status == x.Other"),
        new("x => x.Status == Status.Final"),
        new("x => unchecked((byte)x.Status) == 1"),
        new("x => (int)x.Status == 1"),
        new("x => (long)x.Status == 4294967297L"),
        new("x => !x.Archived"),
        new("x => x.NFlag == true"),
        new("x => x.Date.Ticks > 0"),
        new("x => x.Date > x.Since"),
        new("x => CodoMetis.EFCore.SchemaKit.Sql.Raw<bool>(\"{Count} > 1\")"),
        new("x => x.Embedding", IsKey: true),
        new("x => (int)x.Amount", IsKey: true),
        new("x => x.Count", IsKey: true),
        new("x => CodoMetis.EFCore.SchemaKit.Sql.Raw<Pgvector.Vector>(\"{Embedding}\")", IsKey: true),
        new("x => x.Title.ToLower()", IsKey: true),
        new("x => x.Title + \"-\"", IsKey: true),
        new("x => x.Count > 2", IsKey: true),
        new("x => CodoMetis.EFCore.SchemaKit.Sql.Raw<Pgvector.Vector>(\"({Embedding})\")", IsKey: true),
    ];

    [TestMethod]
    public async Task A_lambda_written_into_Hnsw_is_reported_exactly_when_the_factory_refuses_it()
    {
        List<string> lines =
        [
            "#nullable enable",
            "using System; using CodoMetis.EFCore.SchemaKit.PostgreSQL; using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;",
            "public enum Status { Draft, Final }",
            "public sealed class Doc { public int Id { get; set; } public Pgvector.Vector? Embedding { get; set; } public int Count { get; set; } public decimal Amount { get; set; } "
            + "public string Title { get; set; } = \"\"; public bool Archived { get; set; } public bool? NFlag { get; set; } public Status Status { get; set; } public Status Other { get; set; } "
            + "public DateTime Date { get; set; } public DateTime Since { get; set; } }",
            "public static class Rows {",
        ];
        var first = lines.Count;
        for (var i = 0; i < Rows.Length; i++)
            lines.Add(Rows[i].IsKey
                ? $"public static object R{i}() => PgSchema.For<Doc>().Hnsw({Rows[i].Lambda}, HnswOps.VectorL2);"
                : $"public static object R{i}() => PgSchema.For<Doc>().Hnsw(x => x.Embedding, HnswOps.VectorL2, where: {Rows[i].Lambda});");
        lines.Add("}");

        var compilation = CSharpCompilation.Create(
            "HnswConsumer" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(string.Join("\n", lines))],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.IsTrue(emitted.Success, "The consumer does not compile:\n" + string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(10)));
        var type = Assembly.Load(stream.ToArray()).GetType("Rows")!;

        var reported = (await compilation.WithAnalyzers([new DeclarationLambdaAnalyzer()]).GetAnalyzerDiagnosticsAsync())
            .ToLookup(d => d.Location.GetLineSpan().StartLinePosition.Line - first, d => d.Id);

        List<string> disagreements = [];
        var refusedCount = 0;
        for (var i = 0; i < Rows.Length; i++)
        {
            var refusal = Refusal(type.GetMethod($"R{i}")!);
            if (refusal is not null)
                refusedCount++;

            var ids = string.Join(", ", reported[i].Distinct());
            if (ids.Length > 0 && refusal is null)
                disagreements.Add($"Reported ({ids}), and taken by the factory: {Rows[i].Lambda}");
            else if (ids.Length == 0 && refusal is not null)
                disagreements.Add($"Refused by the factory, and not reported: {Rows[i].Lambda}\n    {refusal}");
        }

        // The premise: both kinds of row are here, so a test that agrees agrees on something.
        Assert.IsGreaterThan(5, refusedCount, "Too few rows are refused for the comparison to say anything.");
        Assert.IsGreaterThan(5, Rows.Length - refusedCount, "Too few rows are taken for the comparison to say anything.");
        Assert.IsEmpty(disagreements, string.Join("\n", disagreements));
    }

    // What the factory method refuses where the lambda is written: the translator's refusal, and
    // the satellite's own of a key that is more than a property, which the role reports (#409).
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

    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(HnswContributor).Assembly.Location)
             .Append(typeof(PgSchema).Assembly.Location)
             .Append(typeof(KeyTarget).Assembly.Location)
             .Append(typeof(global::Pgvector.Vector).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.DbContext).Assembly.Location)
             .Append(typeof(Microsoft.EntityFrameworkCore.RelationalModelBuilderExtensions).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());
}
