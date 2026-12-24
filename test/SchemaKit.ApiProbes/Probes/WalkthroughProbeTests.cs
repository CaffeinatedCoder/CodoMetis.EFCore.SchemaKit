extern alias kernel;

using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SchemaKit.ApiProbes.Probes;

/// <summary>
/// The ltree walkthrough of <c>design/schemakit-api.md</c>, section 10.1 (#36), read out of the page
/// and compiled as the package it describes: against the shipped kernel and PostgreSQL package, with
/// the SDK's own compiler and warnings as errors. Each X probe is the page's code with one change,
/// and fails with the diagnostic the page's table names.
/// </summary>
/// <remarks>
/// The page is the one copy. A probe names the text it changes, and one that is no longer there
/// fails the probe, so the walkthrough cannot be edited past it.
/// </remarks>
[TestClass]
public sealed partial class WalkthroughProbeTests
{
    /// <summary>What the page leaves out: the opt-in and the usings, and the types of Hierarchies and of its consumer.</summary>
    private const string Given = """
        #pragma warning disable SK9001
        using System;
        using System.Collections.Generic;
        using System.Linq;
        using System.Linq.Expressions;
        using CodoMetis.EFCore.SchemaKit;
        using CodoMetis.EFCore.SchemaKit.PostgreSQL;
        using CodoMetis.EFCore.SchemaKit.SqlServer;
        using Microsoft.EntityFrameworkCore.Metadata.Builders;

        public readonly record struct TreePath(string Value);

        public sealed class Category
        {
            public int Id { get; set; }
            public int? ParentId { get; set; }
            public TreePath Path { get; set; }
        }

        """;

    private static readonly string Page = File.ReadAllText(Path.Combine(Root(), "design", "schemakit-api.md"));

    private static readonly string Section = Between(Page, "### 10.1 ", "### 10.2 ");

    private static readonly string Walkthrough = string.Join("\n", CSharpBlock().Matches(Section).Select(block => block.Groups[1].Value));

    private static readonly ImmutableArray<MetadataReference> References =
        [.. PostgresProbeTests.References, MetadataReference.CreateFromFile(PostgresProbeTests.Package("CodoMetis.EFCore.SchemaKit.SqlServer"))];

    [GeneratedRegex(@"^```csharp\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex CSharpBlock();

    [GeneratedRegex(@"\| (CS[0-9]{4}).*\| `(X[0-9]\.[a-z-]+)` \|")]
    private static partial Regex Row();

    /// <summary>Each probe: its id, its diagnostic, the text of the page it changes, and what it puts there.</summary>
    public static IEnumerable<object[]> Probes =>
    [
        ["X1.extension-misses-its-own-case", "CS8509", "        LtreeObject.PathCheck check => Check(check, resolver),\n", ""],
        ["X2.extension-renders-a-raw-name", "CS1503", "DROP TRIGGER {descriptor.Name.Name} ON", "DROP TRIGGER {descriptor.Name.Name.Name} ON"],
        ["X3.extension-declaration-on-sqlserver", "CS0029",
            "b.DeclarePostgres(pg =>\n        [pg.MaintainedPath(x => x.Path, x => x.ParentId), pg.PathCheck(x => x.Path), pg.Gist([pg.Key(x => x.Path)])]);",
            "b.DeclareSqlServer(ss =>\n        [PgSchema.For<Category>().PathCheck(x => x.Path)]);"],
        ["X6.render-a-declaration", "CS0115", "void Create(LtreeDescriptor descriptor, SchemaSql sql)", "void Create(LtreeObject descriptor, SchemaSql sql)"],
        ["X7.impact-misses-a-base-change", "CS8509", "        BaseChange.BaseObjectChanged => new Impact.RebuildAround(),\n", ""],
    ];

    [TestMethod]
    public void The_walkthrough_of_the_page_compiles_clean()
    {
        // The premise: the union, the descriptor, the contributor, and the factory with its consumer.
        Assert.HasCount(4, CSharpBlock().Matches(Section));

        var errors = Compile("Walkthrough", Walkthrough);
        Assert.IsEmpty(errors, Describe(errors));
    }

    [TestMethod]
    [DynamicData(nameof(Probes))]
    public void One_change_to_it_fails_with_the_claimed_diagnostic(string id, string diagnostic, string from, string to)
    {
        Assert.AreEqual(2, Walkthrough.Split(from).Length, $"{id}: the page has the text it changes not exactly once:\n{from}");

        var errors = Compile(id, Walkthrough.Replace(from, to, StringComparison.Ordinal));
        Assert.IsTrue(errors.Any(d => d.Id == diagnostic), $"{id}: expected {diagnostic}.\n{Describe(errors)}");
    }

    /// <summary>The page's table names each probe of this class with its diagnostic, and no other.</summary>
    [TestMethod]
    public void The_pages_table_is_these_probes()
        => CollectionAssert.AreEquivalent(
            Probes.Select(probe => $"{probe[0]} {probe[1]}").ToList(),
            Row().Matches(Section).Select(row => $"{row.Groups[2].Value} {row.Groups[1].Value}").ToList());

    /// <summary>
    /// The contract at a glance, section 9.10: each member of the two interfaces as the kernel has
    /// it, with its type and its parameters' types and names, and no other.
    /// </summary>
    [TestMethod]
    [DataRow("ISchemaContributor")]
    [DataRow("ISchemaDescriptor")]
    public void The_contract_the_page_shows_is_the_kernels(string name)
    {
        var shown = Between(Between(Page, "### 9.10 ", "### 9.11 "), $"public interface {name}", "\n}");
        var type = typeof(kernel::CodoMetis.EFCore.SchemaKit.KeyTarget).Assembly.GetType($"CodoMetis.EFCore.SchemaKit.{name}")!;

        List<string> kernels =
        [
            .. type.GetProperties().Select(property => $"{Written(property.PropertyType)} {property.Name} {{ get; }}"),
            .. type.GetMethods().Where(method => !method.IsSpecialName).Select(method
                => $"{Written(method.ReturnType)} {method.Name}({string.Join(", ", method.GetParameters().Select(parameter => $"{Written(parameter.ParameterType)} {parameter.Name}"))});"),
        ];

        // The lines between the braces.
        List<string> page = [.. shown.Split('\n').SkipWhile(line => line != "{").Skip(1).Select(line => line.Trim()).Where(line => line.Length > 0)];

        CollectionAssert.AreEquivalent(kernels, page, $"The kernel has:\n{string.Join("\n", kernels)}");
    }

    /// <summary>A type as the page writes it.</summary>
    private static string Written(Type type)
        => type == typeof(void) ? "void"
            : type == typeof(string) ? "string"
            : type == typeof(int) ? "int"
            : type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(Written))}>"
            : type.Name;

    private static string Between(string text, string from, string to)
    {
        var start = text.IndexOf(from, StringComparison.Ordinal);
        var end = start < 0 ? -1 : text.IndexOf(to, start + from.Length, StringComparison.Ordinal);
        return end < 0 ? throw new InvalidOperationException($"The page has no '{from}' … '{to}'.") : text[start..end];
    }

    private static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "global.json")) && Directory.Exists(Path.Combine(folder.FullName, "design")))
                return folder.FullName;

        throw new InvalidOperationException($"No repository root above {AppContext.BaseDirectory}.");
    }

    private static IReadOnlyList<Diagnostic> Compile(string id, string code)
        => [.. CSharpCompilation.Create(
                $"Walkthrough_{id.Replace('.', '_').Replace('-', '_')}",
                [CSharpSyntaxTree.ParseText(Given + code, new CSharpParseOptions(LanguageVersion.Latest))],
                References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)];

    private static string Describe(IEnumerable<Diagnostic> diagnostics)
        => string.Join("\n", diagnostics.Select(d => $"  {d.Id} {d.GetMessage(CultureInfo.InvariantCulture)} {d.Location.GetLineSpan().StartLinePosition}"));
}
