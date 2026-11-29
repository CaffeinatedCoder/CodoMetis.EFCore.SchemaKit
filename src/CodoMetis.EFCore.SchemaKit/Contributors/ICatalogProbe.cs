using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>
/// What reads a database's catalog for the objects of one contributor, for
/// <c>VerifySchemaKitAsync</c>. A contributor serves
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
/// part named, and so is everything when the role may not read the catalog. It changes nothing a
/// rollback does not undo, and writes nothing at all where
/// <see cref="CatalogProbeContext.MayWrite" /> is false: what it could have said only by writing
/// is <see cref="CatalogFinding.Unverifiable" /> then.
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
    private readonly Func<ISchemaDialect> _dialect;

    internal CatalogProbeContext(DbConnection connection, DbTransaction? transaction, bool mayWrite, Func<ISchemaDialect> dialect)
    {
        Connection = connection;
        Transaction = transaction;
        MayWrite = mayWrite;
        _dialect = dialect;
    }

    /// <summary>The context's connection, open. The kernel opened it and closes it.</summary>
    public DbConnection Connection { get; }

    /// <summary>
    /// The transaction EF Core holds for the context, or null. A command a probe makes takes
    /// it: some providers refuse a command without the connection's transaction.
    /// </summary>
    /// <remarks>
    /// Null says that EF Core holds none, and not that the connection is in none. Inside an
    /// ambient <c>System.Transactions</c> transaction the connection enlisted in, or one begun
    /// on the <see cref="DbConnection" /> itself, there is no object to hand out. Nothing every
    /// provider has says whether a connection is in a transaction, so a probe that begins one,
    /// or that must leave the caller's usable after a statement the database refused, asks its
    /// provider or its database: beginning a transaction inside one is refused by some
    /// providers and ends the caller's work on others.
    /// </remarks>
    public DbTransaction? Transaction { get; }

    /// <summary>
    /// Whether the probe may write what it then rolls back, such as a temporary object the
    /// database is asked to describe. False when the caller forbade it: the probe then reads
    /// only, and answers <see cref="CatalogFinding.Unverifiable" /> for what reading alone
    /// cannot say.
    /// </summary>
    public bool MayWrite { get; }

    /// <summary>
    /// The statements a contributor writes, as text: each as a migration would hold it, with the
    /// provider's terminator. For a probe that has the database say what a declared object is,
    /// by running the contributor's own create for a descriptor of that object in another
    /// place. Nothing is run here.
    /// </summary>
    /// <param name="write">Writes the statements, as a contributor's <c>Create</c> does.</param>
    public IReadOnlyList<string> Statements(Action<SchemaSql> write)
    {
        ArgumentNullException.ThrowIfNull(write);

        var sql = new SchemaSql(_dialect());
        write(sql);
        return [.. sql.Operations.Select(operation => operation.Sql)];
    }
}
