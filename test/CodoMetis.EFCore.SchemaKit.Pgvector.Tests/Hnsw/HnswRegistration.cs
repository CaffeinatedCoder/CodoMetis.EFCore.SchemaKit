using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;

/// <summary>The registration a satellite's consumer writes: <c>UseNpgsql(…, o => o.UseVector().UseSchemaKitHnsw())</c>.</summary>
public static class HnswRegistration
{
    /// <summary>The PostgreSQL package's <c>UseSchemaKit()</c>, and the hnsw contributor beside it.</summary>
    /// <remarks>
    /// Audit: a package of this repository calls <c>SchemaKitPackages.RequireKernel</c> first, so
    /// that a kernel of another version is a message and not a <c>MissingMethodException</c>. It
    /// compares the caller's version with the kernel's, which a satellite released on its own
    /// does not share; it has no way to say which kernel it was built against.
    /// </remarks>
    public static NpgsqlDbContextOptionsBuilder UseSchemaKitHnsw(this NpgsqlDbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSchemaKit();

        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        if (core.Options.FindExtension<HnswOptionsExtension>() is null)
            ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(new HnswOptionsExtension());

        return optionsBuilder;
    }
}

internal sealed class HnswOptionsExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<HnswContributor>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using SchemaKit.Pgvector.Hnsw ";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["CodoMetis:SchemaKit:Pgvector:Hnsw"] = "1";
    }
}
