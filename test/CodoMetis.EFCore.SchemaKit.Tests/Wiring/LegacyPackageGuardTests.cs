using System.Reflection;
using System.Reflection.Emit;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.Tests.Wiring;

/// <summary>
/// The 5.x packages put a design-time services reference into the consuming assembly, which would
/// place their differ in front of SchemaKit's at design time. The guard looks for that reference.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class LegacyPackageGuardTests
{
    [TestMethod]
    [DataRow("EFCore.ComplexIndexes.CustomDesignTimeServices, EFCore.ComplexIndexes")]
    [DataRow("EFCore.ComplexIndexes.PostgreSQL.NpgsqlComplexIndexDesignTimeServices, EFCore.ComplexIndexes.PostgreSQL")]
    [DataRow("EFCore.ComplexIndexes.SqlServer.SqlServerComplexIndexDesignTimeServices, EFCore.ComplexIndexes.SqlServer, Version=5.6.0.0")]
    public void A_reference_into_a_5x_assembly_is_found(string typeName)
        => Assert.AreEqual(typeName, LegacyPackageGuard.Find([new DesignTimeServicesReferenceAttribute(typeName)]));

    [TestMethod]
    [DataRow("Npgsql.EntityFrameworkCore.PostgreSQL.Design.Internal.NpgsqlDesignTimeServices, Npgsql.EntityFrameworkCore.PostgreSQL")]
    [DataRow("EFCore.ComplexIndexes.Something, MyApp")]                 // a consumer's own type in a namespace of that name
    [DataRow("MyApp.DesignTimeServices")]                               // no assembly part at all
    public void Any_other_reference_is_left_alone(string typeName)
        => Assert.IsNull(LegacyPackageGuard.Find([new DesignTimeServicesReferenceAttribute(typeName)]));

    [TestMethod]
    public void An_assembly_without_the_reference_passes()
        => LegacyPackageGuard.ThrowIfReferenced(typeof(LegacyPackageGuardTests).Assembly, null, typeof(string).Assembly);

    /// <summary>
    /// A context whose assembly has the reference is refused where it reads its model, its own or one
    /// it is handed: at design time the 5.x differ is in front whichever of the two it is (#599).
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql, false), DataRow(Provider.SqlServer, false), DataRow(Provider.Sqlite, false)]
    [DataRow(Provider.Npgsql, true), DataRow(Provider.SqlServer, true), DataRow(Provider.Sqlite, true)]
    public void A_context_of_an_assembly_with_the_reference_is_refused_also_when_it_is_handed_its_model(Provider provider, bool handed)
    {
        var cell    = new WiringCell(provider, Way.Options, ModelFrom.ItsOwn, WrittenIn.OnModelCreating, Decorated.Differ, Displacement.None);
        var builder = new DbContextOptionsBuilder();
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new CellExtension(cell, -1));
        builder.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        WiringGrid.Wire(builder, provider);
        using (var first = new WiredContext(builder.Options))
        {
            var model = first.GetService<IDesignTimeModel>().Model;
            if (handed) builder.UseModel(model);
        }

        using var context = (DbContext)Activator.CreateInstance(ReferencingContext(), builder.Options)!;
        var error = Assert.ThrowsExactly<InvalidOperationException>(() => _ = context.GetService<IDesignTimeModel>().Model);
        StringAssert.Contains(error.Message, "EFCore.ComplexIndexes.CustomDesignTimeServices");
    }

    /// <summary>
    /// The startup project of <c>dotnet ef</c> is the entry assembly, and its reference counts beside
    /// the context's own assembly, which has none here.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_context_is_refused_when_the_entry_assembly_has_the_reference(Provider provider)
    {
        WiredContext Context()
        {
            var cell    = new WiringCell(provider, Way.Options, ModelFrom.ItsOwn, WrittenIn.OnModelCreating, Decorated.Differ, Displacement.None);
            var builder = new DbContextOptionsBuilder();
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new CellExtension(cell, -2));
            builder.ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
            WiringGrid.Wire(builder, provider);
            return new WiredContext(builder.Options);
        }

        var entry = Assembly.GetEntryAssembly();
        try
        {
            Assembly.SetEntryAssembly(ReferencingAssembly());
            using var refused = Context();
            StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => _ = refused.Model).Message, "'StartupOf5x'");
        }
        finally
        {
            Assembly.SetEntryAssembly(entry);
        }

        using var context = Context();
        Assert.IsNotNull(context.Model);
    }

    /// <summary>A compiled assembly, since the runtime takes no dynamic one for the entry assembly.</summary>
    private static Assembly ReferencingAssembly()
    {
        var source = "[assembly: Microsoft.EntityFrameworkCore.Design.DesignTimeServicesReference(\"EFCore.ComplexIndexes.CustomDesignTimeServices, EFCore.ComplexIndexes\")]";
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path));
        using var image = new MemoryStream();
        var emitted = CSharpCompilation.Create("StartupOf5x", [CSharpSyntaxTree.ParseText(source)], references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).Emit(image);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return Assembly.Load(image.ToArray());
    }

    /// <summary>A context in an assembly that carries what the 5.x packages' targets put there.</summary>
    private static Type ReferencingContext()
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ReferencesComplexIndexes"), AssemblyBuilderAccess.Run);
        assembly.SetCustomAttribute(new CustomAttributeBuilder(
            typeof(DesignTimeServicesReferenceAttribute).GetConstructor([typeof(string)])!,
            ["EFCore.ComplexIndexes.CustomDesignTimeServices, EFCore.ComplexIndexes"]));

        var type = assembly.DefineDynamicModule("main").DefineType("Referencing", TypeAttributes.Public, typeof(WiredContext));
        var make = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [typeof(DbContextOptions)]).GetILGenerator();
        make.Emit(OpCodes.Ldarg_0);
        make.Emit(OpCodes.Ldarg_1);
        make.Emit(OpCodes.Call, typeof(WiredContext).GetConstructor([typeof(DbContextOptions)])!);
        make.Emit(OpCodes.Ret);
        return type.CreateType();
    }
}
