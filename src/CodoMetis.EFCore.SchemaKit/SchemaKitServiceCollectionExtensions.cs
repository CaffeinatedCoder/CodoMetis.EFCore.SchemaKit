using System.Diagnostics.CodeAnalysis;
using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Metadata.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Verification.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>Registers SchemaKit in a service collection the caller owns.</summary>
public static class SchemaKitServiceCollectionExtensions
{
    /// <summary>
    /// Adds SchemaKit's services to the collection of a provider passed to
    /// <see cref="DbContextOptionsBuilder.UseInternalServiceProvider" />. Only that case needs it:
    /// otherwise <see cref="SchemaKitDbContextOptionsBuilderExtensions.UseSchemaKit(DbContextOptionsBuilder)" />
    /// is the whole registration.
    /// </summary>
    /// <remarks>
    /// Call it after the provider's <c>AddEntityFramework…()</c> and after any other package that
    /// registers <see cref="IMigrationsModelDiffer" /> or <see cref="IMigrationsSqlGenerator" />: it
    /// wraps the registration that is last at this point. One added after it is refused when a
    /// context reads its model, also one it is handed. A second call changes nothing.
    /// </remarks>
    /// <param name="services">The collection the internal service provider is built from.</param>
    /// <returns>The same collection.</returns>
    public static IServiceCollection AddEntityFrameworkSchemaKit(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // A second capture would take SchemaKit's own decorators for the inner services, and the
        // differ would build itself until the stack ran out (#234).
        if (services.Any(d => d.ServiceType == typeof(IMigrationsModelDiffer) && d.ImplementationType == typeof(SchemaKitModelDiffer)))
            return services;

        var inner = new InnerServices();
        inner.Capture<IMigrationsModelDiffer>(services);
        inner.Capture<IMigrationsSqlGenerator>(services);
        services.AddSingleton(inner);

        services.AddScoped<IMigrationsModelDiffer, SchemaKitModelDiffer>();
        services.AddScoped<IMigrationsSqlGenerator, SchemaKitSqlGenerator>();
        AddShared(services);
        return services;
    }

    /// <summary>
    /// Adds a contributor: what renders one kind of schema object. A package that brings a kind of
    /// its own calls this from its options extension's <c>ApplyServices</c>, or on the collection of
    /// a provider passed to <see cref="DbContextOptionsBuilder.UseInternalServiceProvider" />. It
    /// touches neither <see cref="IMigrationsModelDiffer" /> nor <see cref="IMigrationsSqlGenerator" />.
    /// </summary>
    /// <remarks>
    /// Adding the same contributor twice adds it once. Two different contributors with one owner
    /// are refused at the first diff. This call is also what lets a model declare the
    /// contributor's objects: a declaration whose owner no call registered is refused where it is
    /// written, and a contributor added to the collection another way is not counted. Which of the
    /// two base classes the contributor derives from is recorded beside its owner: a declaration of
    /// that owner is taken on an entity type for a
    /// <see cref="SchemaContributor{TDeclaration, TDescriptor}" />, and on the model for a
    /// <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TContributor" /> derives from neither <see cref="SchemaContributor{TDeclaration, TDescriptor}" />
    /// nor <see cref="ModelSchemaContributor{TDeclaration, TDescriptor}" />.
    /// </exception>
    /// <param name="services">The collection the context's services are built from.</param>
    /// <typeparam name="TContributor">The contributor.</typeparam>
    /// <returns>The same collection.</returns>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    public static IServiceCollection AddSchemaContributor<TContributor>(this IServiceCollection services)
        where TContributor : class, ISchemaContributor
    {
        ArgumentNullException.ThrowIfNull(services);

        // C# cannot constrain a type argument to "derives from SchemaContributor<,>" without naming
        // its two arguments, so it is said here, where the contributor is added.
        if (!SchemaContributorRegistry.DerivesFromTheBaseClass(typeof(TContributor)))
            throw new InvalidOperationException(SchemaKitStrings.ContributorNotDerived(typeof(TContributor)));

        services.TryAddEnumerable(ServiceDescriptor.Scoped<ISchemaContributor, TContributor>());

        // What a declaration is checked against where it is written. An owner the registry will
        // refuse is refused there; here it only has to be a value.
        var registration = new SchemaContributorRegistration(
            SchemaContributorRegistry.OwnerOf(typeof(TContributor)) ?? "",
            typeof(TContributor),
            SchemaContributorRegistry.IsOfTheModel(typeof(TContributor)));
        if (!services.Any(d => registration.Equals(d.ImplementationInstance)))
            services.AddSingleton(registration);
        return services;
    }

    /// <summary>
    /// Adds a reader for declarations a model snapshot holds in another format. A package that
    /// takes over from an earlier one calls this where it adds its contributor.
    /// </summary>
    /// <remarks>Adding the same reader twice adds it once.</remarks>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="TReader" /> does not derive from <see cref="LegacyDeclarationReader{TDeclaration}" />.
    /// </exception>
    /// <param name="services">The collection the context's services are built from.</param>
    /// <typeparam name="TReader">The reader.</typeparam>
    /// <returns>The same collection.</returns>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    public static IServiceCollection AddLegacyDeclarationReader<TReader>(this IServiceCollection services)
        where TReader : class
    {
        ArgumentNullException.ThrowIfNull(services);

        // As for a contributor: the base class cannot be named as a constraint without its argument.
        if (!typeof(ILegacyDeclarationSource).IsAssignableFrom(typeof(TReader)))
            throw new InvalidOperationException(SchemaKitStrings.LegacyReaderNotDerived(typeof(TReader)));

        services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(ILegacyDeclarationSource), typeof(TReader)));
        return services;
    }

    /// <summary>
    /// Adds a rewriter for operations of a migration an earlier package scaffolded, which only
    /// that package's SQL generator rendered. A package that takes over from an earlier one calls
    /// this where it adds its contributor.
    /// </summary>
    /// <remarks>
    /// Adding the same rewriter twice adds it once. Two different rewriters that name one
    /// annotation are refused when the first migration is generated, and an operation that
    /// carries annotations of two rewriters where it is met.
    /// </remarks>
    /// <param name="services">The collection the context's services are built from.</param>
    /// <typeparam name="TRewriter">The rewriter.</typeparam>
    /// <returns>The same collection.</returns>
    [Experimental(SchemaKitDiagnosticIds.ContributorContract)]
    public static IServiceCollection AddLegacyOperationRewriter<TRewriter>(this IServiceCollection services)
        where TRewriter : LegacyOperationRewriter
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Scoped<LegacyOperationRewriter, TRewriter>());
        return services;
    }

    /// <summary>What both registration paths add besides the two decorators.</summary>
    internal static void AddShared(IServiceCollection services)
    {
        services.TryAddScoped<ISchemaOperationPlanner, SchemaOperationPlanner>();
        services.TryAddScoped<SchemaContributorDependencies>();
        services.TryAddScoped<SchemaContributorRegistry>();
        services.TryAddScoped<SchemaResolverFactory>();
        services.TryAddScoped<SchemaVerifier>();

        // The packages' rewriters, behind the one interface the generator runs. Resolved by the
        // generator on first use, like every rewriter: one of them may need what a model needs.
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMigrationOperationRewriter, LegacyOperationRewriters>());

        // The dialect of a provider without a SchemaKit package; a provider package registers its
        // own before this. The identifier limit is the design-time model's, so this must not be
        // resolved while a model is being built: it is a diff-time service.
        services.TryAddScoped<ISchemaDialect>(provider => new SchemaDialect(
            new SchemaDialectDependencies(
                provider.GetRequiredService<ISqlGenerationHelper>(),
                provider.GetRequiredService<IRelationalTypeMappingSource>()),
            provider.GetRequiredService<IDesignTimeModel>().Model.GetMaxIdentifierLength()));
        services.TryAddScoped<WiringCheck>();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IConventionSetPlugin, SchemaKitConventionSetPlugin>());
    }
}
