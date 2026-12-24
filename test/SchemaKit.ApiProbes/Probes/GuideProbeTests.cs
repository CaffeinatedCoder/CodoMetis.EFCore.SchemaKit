using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace SchemaKit.ApiProbes.Probes;

/// <summary>
/// The package of <c>docs/write-your-own-package.md</c> (#628), read out of the page and compiled as
/// its reader's build compiles it: with the SDK's own compiler, against the shipped kernel and
/// PostgreSQL package, warnings as errors. A reader copies the page's <c>ImpactOf</c>, and what the
/// page says of it, that the compiler reports a case left out, is held for each case.
/// </summary>
/// <remarks>
/// Here and not in <c>PackageOfThePageTests</c>, which compile the samples and run them: that project
/// has Roslyn 5.9, which does not see that a switch over a closed record of another assembly is
/// whole, so nothing there would say that the page's switch is not.
/// </remarks>
[TestClass]
public sealed partial class GuideProbeTests
{
    /// <summary>What <c>ImplicitUsings</c> gives the page's project; the page's own usings are one of its samples.</summary>
    private const string ImplicitUsings = """
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """;

    /// <summary>The samples that are files of the package. The one that is a statement of an application is compiled with the documentation's.</summary>
    private static readonly IReadOnlyList<string> Package = Load();

    [GeneratedRegex(@"^```csharp\r?\n(.*?)^```", RegexOptions.Multiline | RegexOptions.Singleline)]
    private static partial Regex CSharpBlock();

    [GeneratedRegex(@"^(?:global using |(?:public |internal )(?:sealed |static |partial )*(?:class|record) )", RegexOptions.Multiline)]
    private static partial Regex File();

    /// <summary>
    /// Each case of <c>BaseChange</c> in the page's switch: the text that names it, what is left
    /// without it, and the diagnostic. Where an arm with a <c>when</c> for the same case stays, the
    /// compiler has an id of its own for what is missing.
    /// </summary>
    public static IEnumerable<object[]> Arms =>
    [
        ["BaseChange.ColumnRenamed or BaseChange.TableRenamed", "BaseChange.TableRenamed", "CS8509"],
        ["BaseChange.TableRenamed or BaseChange.TableMoved", "BaseChange.TableMoved", "CS8509"],
        ["BaseChange.TableRenamed or BaseChange.TableMoved", "BaseChange.TableRenamed", "CS8509"],
        ["            BaseChange.ColumnAltered => new Impact.RebuildAround(),\n", "", "CS8846"],
        ["            BaseChange.ColumnDropped => new Impact.RebuildAround(),\n", "", "CS8846"],
        ["BaseChange.TableDropped or BaseChange.TableRebuilt", "BaseChange.TableRebuilt", "CS8509"],
        ["BaseChange.TableDropped or BaseChange.TableRebuilt", "BaseChange.TableDropped", "CS8509"],
        ["            BaseChange.BaseObjectChanged => new Impact.RebuildAround(),\n", "", "CS8509"],
    ];

    [TestMethod]
    public void The_package_of_the_guide_compiles_clean()
    {
        // The premise: the usings, the model, and the parts of the package are found.
        Assert.IsGreaterThan(10, Package.Count);

        var errors = Compile(Package);
        Assert.IsEmpty(errors, Describe(errors));
    }

    [TestMethod]
    [DynamicData(nameof(Arms))]
    public void A_case_left_out_of_its_ImpactOf_is_reported(string arm, string without, string diagnostic)
    {
        var errors = Compile(Changed(arm, without));

        CollectionAssert.AreEqual(new[] { diagnostic }, errors.Select(d => d.Id).ToArray(), Describe(errors));
    }

    /// <summary>The page says that a contributor without one of the mandatory members does not compile.</summary>
    [TestMethod]
    [DataRow("    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<BloomIndex, BloomDescriptor> model) => [];\n")]
    public void A_mandatory_member_left_out_is_reported(string member)
    {
        var errors = Compile(Changed(member, ""));

        Assert.IsTrue(errors.Any(d => d.Id == "CS0534"), Describe(errors));
    }

    private static List<string> Changed(string from, string to)
    {
        Assert.AreEqual(1, Package.Sum(file => file.Split(from).Length - 1), $"The page has this text not exactly once:\n{from}");
        return [.. Package.Select(file => file.Replace(from, to, StringComparison.Ordinal))];
    }

    private static List<string> Load()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var page = Path.Combine(folder.FullName, "docs", "write-your-own-package.md");
            if (System.IO.File.Exists(page))
                return [.. CSharpBlock().Matches(System.IO.File.ReadAllText(page)).Select(block => block.Groups[1].Value).Where(code => File().IsMatch(code))];
        }

        throw new FileNotFoundException($"No docs/write-your-own-package.md above {AppContext.BaseDirectory}.");
    }

    private static ImmutableArray<Diagnostic> Compile(IEnumerable<string> files)
        => [.. CSharpCompilation.Create(
                $"Guide_{Guid.NewGuid():N}",
                files.Prepend(ImplicitUsings).Select(file => CSharpSyntaxTree.ParseText(file, new CSharpParseOptions(LanguageVersion.Latest))),
                PostgresProbeTests.References,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable,
                    generalDiagnosticOption: ReportDiagnostic.Error,
                    // SK9001 is what the page's project file suppresses (PackageOfThePageTests); the other two are off in every project.
                    specificDiagnosticOptions: ((string[])["SK9001", "CS1701", "CS1702"]).Select(id => KeyValuePair.Create(id, ReportDiagnostic.Suppress))))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)];

    private static string Describe(IEnumerable<Diagnostic> diagnostics)
        => string.Join("\n", diagnostics.Select(d => $"  {d.Id} {d.GetMessage(CultureInfo.InvariantCulture)} {d.Location.GetLineSpan().StartLinePosition}"));
}
