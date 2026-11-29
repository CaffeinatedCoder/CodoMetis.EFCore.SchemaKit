using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;
using CodoMetis.EFCore.SchemaKit.Verification.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit;

/// <summary>Asks a context's database whether it holds what the context's model declares with SchemaKit.</summary>
public static class SchemaKitDatabaseFacadeExtensions
{
    /// <summary>
    /// Reads the database's catalog for every object the context's model declares with SchemaKit
    /// and reports, for each, whether it is there as declared.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It reads the database and not the migrations history, so its answer does not depend on
    /// what applied the migrations: a database that was migrated by a context without
    /// <c>UseSchemaKit()</c>, or changed by hand, is reported as it is.
    /// </para>
    /// <para>
    /// A report is clean only when every object is <see cref="CatalogFinding.Present" />. An
    /// object nothing could read, for want of a probe for its kind or of the right to read the
    /// catalog, is <see cref="CatalogFinding.Unverifiable" />, and that is no clean report.
    /// </para>
    /// <para>
    /// The model is the one migrations are made of: a model no migration could be scaffolded
    /// from is refused here with the same error.
    /// </para>
    /// <para>
    /// Where the catalog holds a part of an object as text of the database's own, such as an
    /// expression or a condition, a provider may have the database write the declared one too, in
    /// a temporary place it rolls back, to compare the two. No object of that is left, inside a
    /// transaction of the caller's either, which goes on. What a database keeps of such a write
    /// all the same is said on <see cref="SchemaVerificationOptions.ReadOnly" />, which forbids
    /// it: the call for a transaction that is prepared for a two-phase commit, and for a check
    /// that runs again and again on pooled connections.
    /// </para>
    /// </remarks>
    /// <param name="database">The context's database.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <returns>One finding for each declared object.</returns>
    /// <exception cref="InvalidOperationException">The context's options have no <c>UseSchemaKit()</c>.</exception>
    public static Task<SchemaVerificationReport> VerifySchemaKitAsync(this DatabaseFacade database, CancellationToken cancellationToken = default)
        => database.VerifySchemaKitAsync(new SchemaVerificationOptions(), cancellationToken);

    /// <summary>
    /// Reads the database's catalog for every object the context's model declares with SchemaKit,
    /// as <see cref="VerifySchemaKitAsync(DatabaseFacade, CancellationToken)" /> does, with options.
    /// </summary>
    /// <param name="database">The context's database.</param>
    /// <param name="options">How to verify.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <returns>One finding for each declared object.</returns>
    /// <exception cref="InvalidOperationException">The context's options have no <c>UseSchemaKit()</c>.</exception>
    public static Task<SchemaVerificationReport> VerifySchemaKitAsync(this DatabaseFacade database, SchemaVerificationOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(options);

        var verifier = ((IInfrastructure<IServiceProvider>)database).Instance.GetService<SchemaVerifier>()
                       ?? throw new InvalidOperationException(SchemaKitStrings.VerifyWithoutSchemaKit);

        return verifier.VerifyAsync(options, cancellationToken);
    }
}
