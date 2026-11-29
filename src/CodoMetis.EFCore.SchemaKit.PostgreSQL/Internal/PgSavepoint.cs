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
    /// what the verifier reads and writes is never kept.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The savepoint is three plain statements, so it is taken in a transaction no object stands
    /// for as well (<see cref="PgSession" />).
    /// </para>
    /// <para>
    /// When the way back fails too, the connection is gone: a cancelled command the server did
    /// not answer in time, a backend that was ended. The failure of the work is then the one
    /// that leaves, and not the rollback's: a caller that cancelled catches its cancellation.
    /// That holds for a refusal as well, which is thrown then and not returned, since nothing
    /// is as it was promised.
    /// </para>
    /// <para>
    /// The caller's token is asked before the savepoint and not handed to it: a cancellation
    /// that landed in that statement would fail it inside the caller's transaction, with no
    /// savepoint to go back to.
    /// </para>
    /// </remarks>
    /// <param name="session">The connection, in a transaction.</param>
    /// <param name="name">The savepoint's name.</param>
    /// <param name="work">What is done inside it.</param>
    /// <param name="cancellationToken">Asked before the savepoint is taken. Neither the savepoint nor the way back is cancelled.</param>
    /// <returns>
    /// The server's refusal of the work, for the caller to answer or to throw again, or null.
    /// Every other failure leaves as itself.
    /// </returns>
    public static async Task<PostgresException?> UndoneAsync(PgSession session, string name, Func<Task> work, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await session.ExecuteAsync($"SAVEPOINT {name}", CancellationToken.None).ConfigureAwait(false);

        Exception? failure = null;
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception thrown)
        {
            failure = thrown;
        }

        try
        {
            // Not with the caller's token: it may be what failed the work, and the transaction
            // is to be left usable all the same.
            await session.ExecuteAsync($"ROLLBACK TO SAVEPOINT {name}; RELEASE SAVEPOINT {name}", CancellationToken.None).ConfigureAwait(false);
        }
        catch when (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }

        switch (failure)
        {
            case null:                       return null;
            case PostgresException refused:  return refused;
            default:                         ExceptionDispatchInfo.Throw(failure); return null;
        }
    }
}
