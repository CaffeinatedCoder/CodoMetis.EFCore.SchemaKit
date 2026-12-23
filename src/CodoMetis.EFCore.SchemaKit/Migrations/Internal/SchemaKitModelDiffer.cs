using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>What <see cref="Metadata.Internal.WiringCheck" /> asks of both decorators.</summary>
internal interface IDecorator
{
    /// <inheritdoc cref="SchemaKitModelDiffer.HasContext" />
    bool HasContext { get; }
}

/// <summary>
/// The differ every path uses: the inner differ's operations, with SchemaKit's among them.
/// </summary>
/// <remarks>
/// A decorator, not a subclass of EF Core's differ: it is handed whatever differ the context would
/// have had (the provider's, or another package's) and never touches its operations or their order.
/// The same instance serves <c>dotnet ef</c>, because EF Core seeds its design-time services from
/// the context's.
/// </remarks>
internal sealed class SchemaKitModelDiffer(
    IServiceProvider services,
    IDbContextOptions options,
    InnerServices inner) : IMigrationsModelDiffer, IDecorator
{
    // Resolved on first use, not injected. The ownership check resolves this differ while the model
    // is being built, and a planner needs what only exists afterwards: the dialect reads the
    // design-time model. Injected, the planner would make that check cycle.
    private ISchemaOperationPlanner Planner => field ??= services.GetRequiredService<ISchemaOperationPlanner>();

    /// <summary>The differ this one wraps.</summary>
    /// <remarks>
    /// Made on first use: <see cref="Metadata.Internal.WiringCheck" /> resolves this differ where the
    /// context's convention set is being made, and another package's differ may need that set.
    /// </remarks>
    public IMigrationsModelDiffer Inner => field ??=
        inner.Create<IMigrationsModelDiffer>(services, options, options.FindExtension<SchemaKitOptionsExtension>()?.InnerDiffer);

    /// <summary>
    /// Whether this one was made for a context. A singleton of another package behind SchemaKit's
    /// registration has EF Core make this decorator as a singleton, and it then has none (#611).
    /// </summary>
    public bool HasContext => (IDbContextOptions?)options is not null;

    /// <summary>
    /// Whether anything differs, SchemaKit's objects included. It runs the plan
    /// <see cref="GetDifferences" /> runs, so the two cannot disagree: EF Core's own
    /// <c>HasDifferences</c> takes a shortcut past <c>GetDifferences</c>, which is how 5.x reported
    /// "no changes" for a change only it could see.
    /// </summary>
    public bool HasDifferences(IRelationalModel? source, IRelationalModel? target)
        => GetDifferences(source, target).Count > 0;

    public IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
    {
        return Planner.Plan(source, target, Inner.GetDifferences(source, target)).Operations;
    }
}
