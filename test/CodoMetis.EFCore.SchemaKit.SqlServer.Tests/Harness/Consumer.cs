using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// A consumer's code, compiled against the shipped assemblies with nothing suppressed. This test
/// project opts into the experimental contributor contract (<c>SK9001</c>), so none of its own
/// code would notice a feature that asks a consumer for the same.
/// </summary>
internal static class Consumer
{
    /// <summary>The errors of the sources compiled together, and every diagnostic of SchemaKit's own.</summary>
    public static List<Diagnostic> Compile(params string[] sources)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
            // The shipped assemblies and what they are built on; nothing of this test project.
            .Append(typeof(SqlServerIndex).Assembly.Location)
            .Append(typeof(KeyTarget).Assembly.Location)
            .Append(typeof(Microsoft.EntityFrameworkCore.SqlServerDbContextOptionsExtensions).Assembly.Location)
            .Where(path => !path.EndsWith("CodoMetis.EFCore.SchemaKit.SqlServer.Tests.dll", StringComparison.Ordinal))
            .Distinct()
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path));

        return [.. CSharpCompilation.Create(
                $"Consumer_{Guid.NewGuid():N}",
                sources.Select(source => CSharpSyntaxTree.ParseText(source)),
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable))
            .GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error || d.Id.StartsWith("SK", StringComparison.Ordinal))];
    }
}
