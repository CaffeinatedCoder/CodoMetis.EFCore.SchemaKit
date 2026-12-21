using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Migrations.Internal;

/// <summary>
/// What the host asks of the planning layer: the migration's operations, the inner differ's with
/// SchemaKit's among them. The host knows nothing of declarations, descriptors or contributors; they sit behind
/// this.
/// </summary>
/// <remarks>
/// Internal on purpose. The public seam is the contributor contract, which is not frozen before
/// rc.1; <see cref="SchemaOperationPlanner" /> is the planner that reads contributors.
/// </remarks>
internal interface ISchemaOperationPlanner
{
    /// <param name="source">The model migrated from; null when there is none.</param>
    /// <param name="target">The model migrated to; null when everything is dropped.</param>
    /// <param name="inner">The inner differ's operations, sorted. Read them (a renamed table, a dropped column); never change them.</param>
    SchemaOperationPlan Plan(IRelationalModel? source, IRelationalModel? target, IReadOnlyList<MigrationOperation> inner);
}

/// <summary>
/// The whole migration as one list (#115): the inner differ's operations, each the object it was
/// and in the order it was in, and SchemaKit's where they belong among them.
/// </summary>
/// <param name="Operations">The list. For a plan that adds nothing, the inner differ's own.</param>
internal sealed record SchemaOperationPlan(IReadOnlyList<MigrationOperation> Operations);
