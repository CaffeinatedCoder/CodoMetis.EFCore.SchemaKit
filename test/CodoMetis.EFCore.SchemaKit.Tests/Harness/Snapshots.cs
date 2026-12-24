using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// What a consumer's next diff reads is not the model but the model snapshot: C# that EF Core
/// generated, compiled into the consumer's assembly. This makes one the same way: the snapshot is
/// scaffolded by EF Core's own design-time services, compiled with Roslyn and loaded.
/// </summary>
internal static class Snapshots
{
    // Each assembly is read once: a grid compiles hundreds of snapshots and migrations.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, MetadataReference> References = new();

    public static (IModel Model, string Code) Of(DbContext context)
    {
        var code = Code(context);
        return (Compile(code), code);
    }

    /// <summary>The code <c>migrations add</c> writes for the context's model, not compiled: for a context whose type no assembly on the disk holds.</summary>
    public static string Code(DbContext context)
        => new DesignTimeServicesBuilder(typeof(Snapshots).Assembly, typeof(Snapshots).Assembly, new OperationReporter(handler: null), [])
            .Build(context)
            .GetRequiredService<IMigrationsScaffolder>()
            .ScaffoldMigration("Initial", rootNamespace: "Scaffolded")
            .SnapshotCode;

    /// <summary>
    /// The snapshot <c>migrations add</c> writes for the context's model, without the diff it
    /// makes first: the same code generator, handed the same design-time model. For a model no
    /// migration can be made of, whose stored form is still what a snapshot has to carry.
    /// </summary>
    public static (IModel Model, string Code) Written(DbContext context)
    {
        var code = new DesignTimeServicesBuilder(typeof(Snapshots).Assembly, typeof(Snapshots).Assembly, new OperationReporter(handler: null), [])
            .Build(context)
            .GetRequiredService<IMigrationsCodeGeneratorSelector>()
            .Select(language: null)
            .GenerateSnapshot("Scaffolded", context.GetType(), "WrittenSnapshot", context.GetService<IDesignTimeModel>().Model);
        return (Compile(code), code);
    }

    /// <summary>The model of a snapshot's code, as a consumer's assembly holds it: one EF Core scaffolded here, or one kept from an earlier version.</summary>
    public static IModel Compile(string snapshotCode)
    {
        var assembly = Compiled(snapshotCode, out var errors);
        Assert.IsNotNull(assembly, errors + "\n" + snapshotCode);
        var type = assembly.GetTypes().Single(t => typeof(ModelSnapshot).IsAssignableFrom(t));
        return ((ModelSnapshot)Activator.CreateInstance(type)!).Model;
    }

    /// <summary>The code of a snapshot or of a migration, compiled as a consumer's build compiles it; null with the errors where it does not compile.</summary>
    public static System.Reflection.Assembly? Compiled(string code, out string errors)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.Location.Length > 0).Select(a => a.Location))
            .Distinct()
            .Select(path => References.GetOrAdd(path, static path => MetadataReference.CreateFromFile(path)));
        var compilation = CSharpCompilation.Create(
            $"Snapshot_{Guid.NewGuid():N}",
            [CSharpSyntaxTree.ParseText(code)],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        errors = string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        if (!result.Success) return null;

        stream.Position = 0;
        return new AssemblyLoadContext("snapshot", isCollectible: true).LoadFromStream(stream);
    }
}
