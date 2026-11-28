using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// What reads a database's catalog for the objects of one contributor, for
/// <see cref="SchemaKitDatabaseFacadeExtensions.VerifySchemaKitAsync" />. A contributor serves
/// the verifier by implementing it on its own class.
/// </summary>
/// <remarks>
/// <para>
/// It is the one optional part of the contract, and its absence is no "nothing to do": every
/// object of a contributor without a probe is reported as
/// <see cref="CatalogFinding.Unverifiable" />, which is never a clean report.
/// </para>
/// <para>
/// A probe answers <see cref="CatalogFinding.Present" /> only for what it compared in full. A
/// part of an object it does not compare is <see cref="CatalogFinding.Unverifiable" /> with the
/// part named, and so is everything when the role may not read the catalog. It reads and changes
/// nothing a rollback does not undo.
/// </para>
/// <para>
/// Whether the role can read the catalog is the probe's to find out. A database may refuse the
/// read, and the refusal is the answer; another leaves the rows a role may not see out of its
/// catalog without a word, and an object the role cannot see is then not
/// <see cref="CatalogFinding.Missing" />: the probe asks what the role may see before it says
/// that something is not there.
/// </para>
/// </remarks>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public interface ICatalogProbe
{
    /// <summary>What the database holds of each object.</summary>
    /// <param name="objects">
    /// The objects the context's own model declares for this contributor, each as its
    /// <see cref="ISchemaContributor.Resolve" /> answered it, in the order of the model.
    /// </param>
    /// <param name="context">The connection to read through.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <returns>One finding for each object, in the order given. The kernel refuses any other number.</returns>
    Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken);
}

/// <summary>
/// What a probe reads through: the context's own connection, open, and the transaction it is in.
/// A class the kernel makes, so a member added to it later breaks no probe.
/// </summary>
[Experimental(SchemaKitDiagnosticIds.ContributorContract)]
public sealed class CatalogProbeContext
{
    internal CatalogProbeContext(DbConnection connection, DbTransaction? transaction)
    {
        Connection = connection;
        Transaction = transaction;
    }

    /// <summary>The context's connection, open. The kernel opened it and closes it.</summary>
    public DbConnection Connection { get; }

    /// <summary>
    /// The transaction the context is in, or null. A command a probe makes takes it: some
    /// providers refuse a command without the connection's transaction.
    /// </summary>
    public DbTransaction? Transaction { get; }
}
