using System.Runtime.ExceptionServices;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// A savepoint around what the verifier does in a transaction, and the way back to it. A
/// statement that fails ends a PostgreSQL transaction, and the caller's work must not go with it.
/// </summary>
internal static class PgSavepoint
{
    /// <summary>
    /// Does the work inside a savepoint and goes back to it afterwards, whatever the work did:
    /// what the verifier reads and writes is never kept. Without a transaction the work is done
    /// as it is.
    /// </summary>
    /// <remarks>
    /// When the way back fails too, the connection is gone: a cancelled command the server did
    /// not answer in time, a backend that was ended. The failure of the work is then the one
    /// that leaves, and not the rollback's: a caller that cancelled catches its cancellation.
    /// That holds for a refusal as well, which is thrown then and not returned, since nothing
    /// is as it was promised.
    /// </remarks>
    /// <param name="transaction">The transaction, or null.</param>
    /// <param name="name">The savepoint's name.</param>
    /// <param name="work">What is done inside it.</param>
    /// <param name="cancellationToken">Cancels taking the savepoint. The way back is not cancelled.</param>
    /// <returns>
    /// The server's refusal of the work, for the caller to answer or to throw again, or null.
    /// Every other failure leaves as itself.
    /// </returns>
    public static async Task<PostgresException?> UndoneAsync(NpgsqlTransaction? transaction, string name, Func<Task> work, CancellationToken cancellationToken)
    {
        if (transaction is not null) await transaction.SaveAsync(name, cancellationToken).ConfigureAwait(false);

        Exception? failure = null;
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception thrown)
        {
            failure = thrown;
        }

        if (transaction is not null)
        {
            try
            {
                // Not with the caller's token: it may be what failed the work, and the
                // transaction is to be left usable all the same.
                await transaction.RollbackAsync(name, CancellationToken.None).ConfigureAwait(false);
                await transaction.ReleaseAsync(name, CancellationToken.None).ConfigureAwait(false);
            }
            catch when (failure is not null)
            {
                ExceptionDispatchInfo.Throw(failure);
            }
        }

        switch (failure)
        {
            case null:                       return null;
            case PostgresException refused:  return refused;
            default:                         ExceptionDispatchInfo.Throw(failure); return null;
        }
    }
}
