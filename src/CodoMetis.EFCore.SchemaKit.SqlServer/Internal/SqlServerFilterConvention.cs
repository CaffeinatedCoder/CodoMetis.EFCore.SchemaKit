using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>Adds this package's convention to the set a model is built with.</summary>
internal sealed class SqlServerConventionSetPlugin : IConventionSetPlugin
{
    public ConventionSet ModifyConventions(ConventionSet conventionSet)
    {
        // First on the finalized model, beside the kernel's own check: a filter the server
        // would refuse stops the model before EF Core's conventions there do their work. The
        // refusal is the same from the end of the list, which was measured.
        conventionSet.ModelFinalizedConventions.Insert(0, new SqlServerFilterConvention());
        return conventionSet;
    }
}

/// <summary>
/// Holds the condition of every declared index to what SQL Server takes in a filter, when the
/// model is finalized: the kernel has made SQL of each lambda by then, from the model's facts,
/// and that SQL is what is read (<see cref="SqlServerFilters" />).
/// </summary>
/// <remarks>
/// <para>
/// A convention and not the contributor's <c>Resolve</c>, for two reasons. The model that is
/// built is the consumer's own, the only one a rule is for: a snapshot's model is finalized
/// without conventions, so one that holds a filter is read as it is. And a model is built by
/// the application too, so a filter the server would refuse stops the context, not only
/// <c>migrations add</c>.
/// </para>
/// <para>
/// Audit: the contract has no moment at which a package is handed a declaration as it was bound.
/// The kernel binds through the declaration's own <c>Write</c>, which sees no segment, and a
/// resolver says a column's name and its type, not that the column is computed. EF Core's
/// conventions are the way round both (issue 411).
/// </para>
/// </remarks>
internal sealed class SqlServerFilterConvention : IModelFinalizedConvention
{
    public IModel ProcessModelFinalized(IModel model)
    {
        foreach (var entityType in model.GetEntityTypes())
        {
            foreach (var index in entityType.GetDeclarations<SqlServerIndex>().OfType<SqlServerIndex.Nonclustered>())
                if (index.Where is { Template: { IsBound: true } filter }) SqlServerFilters.Require(entityType, index, filter);
        }

        return model;
    }
}
