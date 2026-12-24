using System.Collections.Immutable;
using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SchemaKit.ApiProbes.Probes;

/// <summary>
/// P9's missing arm for the PostgreSQL package's closed records, <c>PgIndex</c> and
/// <c>PgExclusion</c>, compiled against the shipped assembly as a consumer's build compiles it
/// (#348): a switch over every case is whole without a default arm, and one that leaves a case
/// out is CS8509, an error under warnings as errors. Here and not beside the package's other
/// probes, in <c>PgDeclarationShapeProbeTests</c>: that project compiles with Roslyn 5.9, which
/// knows a closed type and not that a switch over its cases is whole.
/// </summary>
[TestClass]
public sealed class PostgresProbeTests
{
    private const string Usings = "using CodoMetis.EFCore.SchemaKit.PostgreSQL;\n";

    private const string IndexSwitch = """
        public static class Methods
        {
            public static string Of(PgIndex index) => index switch
            {
                PgIndex.BTree => "btree", PgIndex.Hash => "hash", PgIndex.Gist => "gist",
                PgIndex.SpGist => "spgist", PgIndex.Gin => "gin", PgIndex.Brin => "brin",
            };
        }
        """;

    private const string ExclusionSwitch = """
        public static class Methods
        {
            public static string Of(PgExclusion constraint) => constraint switch
            {
                PgExclusion.Gist => "gist", PgExclusion.SpGist => "spgist",
            };
        }
        """;

    public static IEnumerable<object[]> Probes =>
    [
        ["P9.missing-arm.index", IndexSwitch, IndexSwitch.Replace(""", PgIndex.Brin => "brin",""", ",", StringComparison.Ordinal)],
        ["P9.missing-arm.exclusion", ExclusionSwitch, ExclusionSwitch.Replace(""" PgExclusion.SpGist => "spgist",""", "", StringComparison.Ordinal)],
    ];

    [TestMethod]
    [DynamicData(nameof(Probes))]
    public void A_switch_over_the_cases_is_whole_and_one_that_leaves_a_case_out_is_not(string probe, string allowed, string forbidden)
    {
        Assert.AreNotEqual(allowed, forbidden, probe);
        Assert.IsEmpty(Compile(probe, Usings + allowed), $"{probe}: the allowed form must compile clean.");

        var errors = Compile(probe, Usings + forbidden);
        Assert.IsTrue(errors.Any(d => d.Id == "CS8509"), $"{probe}: expected CS8509.\n{string.Join("\n", errors.Select(d => d.GetMessage(CultureInfo.InvariantCulture)))}");
    }

    [TestMethod]
    public void The_snippets_are_compiled_against_the_shipped_package()
        => CollectionAssert.Contains(References.Select(r => Path.GetFileName(r.Display)).ToList(), "CodoMetis.EFCore.SchemaKit.PostgreSQL.dll");

    internal static readonly ImmutableArray<MetadataReference> References =
    [
        .. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
            .Where(path => !Path.GetFileName(path).StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal))
            .Where(path => Path.GetFileName(path) != "SchemaKit.ApiProbes.dll")
            .GroupBy(Path.GetFileName)
            .Select(group => MetadataReference.CreateFromFile(group.First())),
        MetadataReference.CreateFromFile(Package()),
    ];

    // The package's own build output, in this build's configuration: it is built first, and not
    // copied here (the project file says why).
    private static string Package()
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent!.Name;
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var path = Path.Combine(folder.FullName, "src", "CodoMetis.EFCore.SchemaKit.PostgreSQL", "bin", configuration, "net11.0", "CodoMetis.EFCore.SchemaKit.PostgreSQL.dll");
            if (File.Exists(path)) return path;
        }

        throw new FileNotFoundException($"The PostgreSQL package's assembly was not built for {configuration}.");
    }

    private static IReadOnlyList<Diagnostic> Compile(string id, string source)
        => [.. CSharpCompilation.Create(
                $"PostgresProbe_{id.Replace('.', '_').Replace('-', '_')}",
                [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
                References,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable, generalDiagnosticOption: ReportDiagnostic.Error))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)];
}
