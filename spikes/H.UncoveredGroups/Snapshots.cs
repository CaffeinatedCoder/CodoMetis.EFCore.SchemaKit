using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.Extensions.DependencyInjection;

namespace SchemaKit.Spikes.H;

/// <summary>What a consumer's next diff reads: the snapshot EF Core scaffolds, compiled. As Snapshots.cs of the kernel's tests.</summary>
internal static class Snapshots
{
    private static readonly MetadataReference[] References =
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))];

    public static IModel Of(DbContext context)
    {
        var assembly = typeof(Snapshots).Assembly;
        var code = new DesignTimeServicesBuilder(assembly, assembly, new OperationReporter(handler: null), []).Build(context)
            .GetRequiredService<IMigrationsScaffolder>().ScaffoldMigration("Initial", rootNamespace: "Scaffolded").SnapshotCode
            // The probes' types are internal to this assembly, which the snapshot's typeof may not name.
            .Replace("[DbContext(typeof(ProbeContext))]", "");
        var compilation = CSharpCompilation.Create($"Snapshot_{Guid.NewGuid():N}", [CSharpSyntaxTree.ParseText(code)], References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new InvalidOperationException(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)) + "\n" + code);

        stream.Position = 0;
        var type = new AssemblyLoadContext("snapshot").LoadFromStream(stream).GetTypes().Single(t => typeof(ModelSnapshot).IsAssignableFrom(t));
        return ((ModelSnapshot)Activator.CreateInstance(type, nonPublic: true)!).Model;
    }
}
