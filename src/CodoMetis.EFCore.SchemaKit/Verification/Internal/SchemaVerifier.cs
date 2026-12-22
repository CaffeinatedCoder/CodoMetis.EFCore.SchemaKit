using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Verification.Internal;

/// <summary>
/// The verifier: every object the context's own model declares, and what its contributor's probe
/// finds of it in the database.
/// </summary>
/// <remarks>
/// <para>
/// It reads the model the planner reads, through the same <see cref="DeclaredObjects" />: the
/// context's design-time model, which is what <c>migrations add</c> and <c>EnsureCreated()</c>
/// build their statements from. So the objects asked about here are the objects a migration
/// creates, a copy in each table of a TPC hierarchy among them, and a model no migration could
/// be made of is refused here as it is there.
/// </para>
/// <para>
/// It knows nothing of a catalog. What a database holds is its provider's to read, behind
/// <see cref="ICatalogProbe" />, and an object nothing can read is reported as such.
/// </para>
/// </remarks>
internal sealed class SchemaVerifier(IServiceProvider services)
{
    public async Task<SchemaVerificationReport> VerifyAsync(SchemaVerificationOptions options, CancellationToken cancellationToken)
    {
        var model = services.GetRequiredService<IDesignTimeModel>().Model.GetRelationalModel();
        var objects = new DeclaredObjects(services);
        var read = objects.Of(model);
        if (read.IsEmpty) return new SchemaVerificationReport([]);

        // The planner's refusals for the consumer's own model, before a database is asked: a
        // model no migration can be made of has no database to compare it with. Passed over, a
        // declaration under the name of one of EF Core's own indexes would find that index.
        objects.RequireSound(read, model);
        var declared = read.Objects;

        var findings = new CatalogFinding?[declared.Count];

        // A contributor without a probe: nothing reads the catalog for its objects, and an
        // object nobody looked at must not count as one that is there.
        for (var index = 0; index < declared.Count; index++)
        {
            if (declared[index].Contributor is not ICatalogProbe)
                findings[index] = new CatalogFinding.Unverifiable(SchemaKitStrings.NoCatalogProbe(declared[index].Contributor.GetType()));
        }

        var probed = declared
            .Select((item, index) => (Object: item, Index: index))
            .Where(item => item.Object.Contributor is ICatalogProbe)
            .GroupBy(item => item.Object.Contributor, ReferenceEqualityComparer.Instance)
            .ToList();

        if (probed.Count > 0)
        {
            // The context's own connection, in the transaction it is in: what the application
            // reads through is what is verified.
            var connection = services.GetRequiredService<IRelationalConnection>();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var context = new CatalogProbeContext(
                    connection.DbConnection,
                    connection.CurrentTransaction?.GetDbTransaction(),
                    mayWrite: !options.ReadOnly,
                    // On first use: the dialect reads the design-time model, and a probe that
                    // writes no statement needs none.
                    services.GetRequiredService<ISchemaDialect>);
                foreach (var group in probed)
                {
                    var items = group.ToList();
                    var probe = (ICatalogProbe)items[0].Object.Contributor;
                    IReadOnlyList<ISchemaDescriptor> descriptors = [.. items.Select(item => item.Object.Descriptor)];

                    var answers = await probe.ProbeAsync(descriptors, context, cancellationToken).ConfigureAwait(false);

                    // One finding for each object, or an object would go without one, or take
                    // its neighbour's: a probe that answers otherwise is refused, not read.
                    if (answers is null || answers.Count != descriptors.Count || answers.Any(answer => answer is null))
                        throw new InvalidOperationException(SchemaKitStrings.ProbeAnsweredOtherwise(probe.GetType(), descriptors.Count, answers?.Count));

                    for (var position = 0; position < items.Count; position++)
                        findings[items[position].Index] = answers[position];
                }
            }
            finally
            {
                await connection.CloseAsync().ConfigureAwait(false);
            }
        }

        return new SchemaVerificationReport([.. declared.Select((item, index) => Row(item, findings[index]!))]);
    }

    private static VerifiedObject Row(DeclaredObject declared, CatalogFinding finding) => new(
        declared.EntityType?.ShortName(),
        declared.Declaration.Owner,
        declared.Declaration.Kind,
        declared.Descriptor.Name.ToString(),
        declared.Descriptor.Scope is SchemaScope.Table table ? table.Ref.ToString() : null,
        finding);
}
