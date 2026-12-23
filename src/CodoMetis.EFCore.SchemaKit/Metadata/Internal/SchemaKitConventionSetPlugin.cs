using System.Reflection;
using CodoMetis.EFCore.SchemaKit.Contributors.Internal;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Metadata.Internal;

/// <summary>
/// Adds <see cref="SchemaKitWiringConvention" /> and <see cref="SchemaKitBindingConvention" /> to
/// every model the context builds, and asks <see cref="WiringCheck" /> of every context that reads
/// a model, its own or one it is handed.
/// </summary>
/// <remarks>
/// <para>
/// EF Core makes the convention plugins for every context that reads its model, before it looks
/// whether the options hand it one or a cache has it. That is the one moment of SchemaKit's such a
/// context passes, so the check is asked in the constructor (#599).
/// </para>
/// <para>
/// A convention outlives the context whose convention set it is in: a model built with
/// <c>ConventionSet.CreateConventionSet(context)</c> is finalized, and checked where another context
/// is handed it, after that context is disposed (#601). So a convention takes what it needs as a
/// value here, where the context lives, and never the context's service provider.
/// </para>
/// </remarks>
internal sealed class SchemaKitConventionSetPlugin : IConventionSetPlugin
{
    private readonly IServiceProvider _services;
    private readonly WiringCheck _check;

    public SchemaKitConventionSetPlugin(IServiceProvider services, WiringCheck check)
    {
        _services = services;
        _check    = check;
        _check.RequireOutermost();
    }

    public ConventionSet ModifyConventions(ConventionSet conventionSet)
    {
        _check.RequireInner();

        // The registrations are plain values: a contributor itself may need the dialect, which reads
        // the design-time model, and must not be resolved while a model is being built.
        conventionSet.ModelInitializedConventions.Add(new SchemaKitWiringConvention(
            [.. _services.GetServices<SchemaContributorRegistration>().Select(r => (r.Owner, r.OfTheModel))]));

        // A singleton that needs no model, which is why it may be resolved while one is built.
        var mappings = _services.GetRequiredService<IRelationalTypeMappingSource>();

        // Last among those that run when a model is finalized: what a declaration is bound from
        // is the model as every other convention left it.
        conventionSet.ModelFinalizingConventions.Add(new SchemaKitBindingConvention(mappings));

        // First among those that run on the finalized model, before anything is made from it.
        conventionSet.ModelFinalizedConventions.Insert(0, new SchemaKitBindingCheckConvention(mappings));
        return conventionSet;
    }
}

/// <summary>Runs when a model is created, before <c>OnModelCreating</c>: stamps the model.</summary>
internal sealed class SchemaKitWiringConvention(IReadOnlyList<(string Owner, bool OfTheModel)> owners) : IModelInitializedConvention
{
    public void ProcessModelInitialized(
        IConventionModelBuilder modelBuilder,
        IConventionContext<IConventionModelBuilder> context)
        => SchemaKitModelStamp.Stamp((IMutableModel)modelBuilder.Metadata, owners);
}

/// <summary>
/// Checks that SchemaKit owns the two services it decorates, and that nothing of 5.x would take
/// the differ's place at design time.
/// </summary>
/// <remarks>
/// <para>
/// It resolves both services of the context, so it says what the context has, and not what the
/// options or a collection say it should have. It catches a displacement the options do not show: a
/// registration added to a caller-owned provider after SchemaKit's, in the collection or in a copy
/// of it, and a replacement keyed on SchemaKit's own type.
/// </para>
/// <para>
/// Neither of SchemaKit's two needs the model, so this may be asked while one is being built and
/// does not cycle (measured on Npgsql, SQL Server and SQLite).
/// </para>
/// </remarks>
internal sealed class WiringCheck(IServiceProvider services)
{
    private bool _running;

    /// <summary>
    /// Asked of every context that reads a model, its own or one it is handed. It makes the two
    /// decorators and neither of the services they wrap: the context's convention set is being made
    /// here, and what another package brings may need it.
    /// </summary>
    public void RequireOutermost()
    {
        // Without a context there is no model to read: the plugins are listed from a bare scope. And
        // a displacing service that needs the convention set comes back here while it is made; that
        // inner call answers nothing, and the outer one goes on to judge.
        if (_running || services.GetService<ICurrentDbContext>()?.Context is not { } context) return;

        _running = true;
        try
        {
            Outermost<IMigrationsModelDiffer, SchemaKitModelDiffer>();
            Outermost<IMigrationsSqlGenerator, SchemaKitSqlGenerator>();
        }
        finally
        {
            _running = false;
        }

        // EF Core reads design-time service references from the startup assembly and the one that
        // holds the migrations; the context's own and the entry assembly are the two this can see.
        LegacyPackageGuard.ThrowIfReferenced(context.GetType().Assembly, Assembly.GetEntryAssembly());
    }

    /// <summary>
    /// Asked where a convention set is modified, and so for each model a context builds: makes the
    /// two wrapped services, so that options with nothing to wrap are refused there and not at the
    /// first diff.
    /// </summary>
    public void RequireInner()
    {
        // A wrapped service that makes a convention set where it is made comes back here, and would
        // be made again for that one, without end.
        if (_running) return;

        _running = true;
        try
        {
            _ = Outermost<IMigrationsModelDiffer, SchemaKitModelDiffer>().Inner;
            _ = Outermost<IMigrationsSqlGenerator, SchemaKitSqlGenerator>().Inner;
        }
        finally
        {
            _running = false;
        }
    }

    private TOurs Outermost<TService, TOurs>()
        where TService : notnull
        where TOurs : TService, IDecorator
    {
        var actual = services.GetRequiredService<TService>();
        if (actual is not TOurs ours) throw new InvalidOperationException(SchemaKitStrings.NotOutermost(typeof(TService), actual.GetType()));
        return ours.HasContext ? ours : throw new InvalidOperationException(SchemaKitStrings.SingletonBehind(typeof(TService)));
    }
}
