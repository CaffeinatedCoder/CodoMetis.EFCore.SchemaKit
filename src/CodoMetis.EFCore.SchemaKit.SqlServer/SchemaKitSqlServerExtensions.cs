using System.Runtime.CompilerServices;
using CodoMetis.EFCore.SchemaKit.SqlServer.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer;

/// <summary>Registers SchemaKit on a context that uses SQL Server.</summary>
public static class SchemaKitSqlServerDbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Puts SchemaKit into every path that turns this context's model into DDL, with SQL Server's
    /// dialect: <c>options.UseSqlServer(connectionString, o => o.UseSchemaKit())</c>. It is the
    /// whole registration: the kernel's, and what says where SQL Server keeps a name and what its
    /// provider writes for a migration's operations.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With <see cref="DbContextOptionsBuilder.UseInternalServiceProvider" />, call it before
    /// <c>UseSqlServer</c>, <c>options.UseInternalServiceProvider(provider).UseSqlServer(connectionString,
    /// o => o.UseSchemaKit())</c>, and add
    /// <see cref="SchemaKitSqlServerServiceCollectionExtensions.AddEntityFrameworkSchemaKitSqlServer" />
    /// to that provider's collection. Called after it, the context fails when it is constructed,
    /// with EF Core's message that a call was made to <c>ReplaceService</c>: without a provider
    /// of yours this call replaces EF Core's migration services in the options.
    /// </para>
    /// <para>
    /// It is on the builder of <c>UseSqlServer</c> alone. <c>UseAzureSql</c> and
    /// <c>UseAzureSynapse</c> have builders of their own, and nothing of this package is measured
    /// on either service (issue 393).
    /// </para>
    /// </remarks>
    /// <param name="optionsBuilder">SQL Server's builder, as <c>UseSqlServer</c> hands it to its callback.</param>
    /// <returns>The same builder.</returns>
    public static SqlServerDbContextOptionsBuilder UseSchemaKit(this SqlServerDbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);

        // First, and from a method that calls nothing else of the kernel: beside a kernel of another
        // version this is the message, where the calls below would be a MissingMethodException.
        SchemaKitPackages.RequireKernel(typeof(SchemaKitSqlServerDbContextOptionsBuilderExtensions).Assembly);
        return Register(optionsBuilder);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static SqlServerDbContextOptionsBuilder Register(SqlServerDbContextOptionsBuilder optionsBuilder)
    {
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        core.UseSchemaKit();

        if (core.Options.FindExtension<SqlServerSchemaKitOptionsExtension>() is null)
            ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(new SqlServerSchemaKitOptionsExtension());

        return optionsBuilder;
    }
}

/// <summary>Registers SchemaKit for SQL Server in a service collection the caller owns.</summary>
public static class SchemaKitSqlServerServiceCollectionExtensions
{
    /// <summary>
    /// Adds SchemaKit's services and its SQL Server ones to the collection of a provider passed to
    /// <see cref="DbContextOptionsBuilder.UseInternalServiceProvider" />. Only that case needs it.
    /// Call <c>UseInternalServiceProvider</c> before <c>UseSqlServer(…, o => o.UseSchemaKit())</c>
    /// on the options.
    /// Call it after <c>AddEntityFrameworkSqlServer()</c>, in place of
    /// <see cref="SchemaKitServiceCollectionExtensions.AddEntityFrameworkSchemaKit" />, which it calls.
    /// A second call, of either, changes nothing.
    /// </summary>
    /// <param name="services">The collection the internal service provider is built from.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddEntityFrameworkSchemaKitSqlServer(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        SchemaKitPackages.RequireKernel(typeof(SchemaKitSqlServerServiceCollectionExtensions).Assembly);
        return Register(services);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IServiceCollection Register(IServiceCollection services)
    {
        services.AddEntityFrameworkSchemaKit();
        SqlServerSchemaKitOptionsExtension.AddServices(services);
        return services;
    }
}
