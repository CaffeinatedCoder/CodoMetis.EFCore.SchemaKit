using System.Data;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// The connection a probe reads through, and the transaction everything it does is in: the
/// caller's, or one of the reading's own that is rolled back.
/// </summary>
/// <remarks>
/// <para>
/// EF Core hands out the transaction it began or was given (<c>UseTransaction</c>). A connection
/// can be in one EF Core holds no <see cref="NpgsqlTransaction" /> for: an ambient
/// <c>TransactionScope</c> the connection enlisted in, <c>BeginTransaction()</c> on the
/// connection itself, a <c>BEGIN</c> the caller sent. Taken for no transaction, the reading
/// began one of its own, which Npgsql refuses, and a statement the server refused ended the
/// caller's work with no savepoint to go back to.
/// </para>
/// <para>
/// So the connection is asked, and Npgsql is what knows: it keeps the state the server reports
/// after every statement, and refuses to begin a transaction inside one, whichever way that one
/// came to be (measured for the four ways above). Its refusal is the answer: the transaction is
/// the caller's, and everything is undone to savepoints, which are plain statements and need no
/// transaction object. Where it begins one, that is the reading's own.
/// </para>
/// </remarks>
internal sealed class PgSession
{
    private PgSession(NpgsqlConnection connection, NpgsqlTransaction? transaction, bool inTheCallers)
    {
        Connection = connection;
        Transaction = transaction;
        InTheCallers = inTheCallers;
    }

    public NpgsqlConnection Connection { get; }

    /// <summary>
    /// What a command is given: the caller's transaction where EF Core holds it, the reading's
    /// own, or null inside a transaction nothing holds an object for. Npgsql runs a command in
    /// the connection's transaction whatever the command names.
    /// </summary>
    public NpgsqlTransaction? Transaction { get; }

    /// <summary>
    /// Whether the transaction is the caller's: its work must outlive whatever a statement of
    /// the reading's does. False in a transaction of the reading's own.
    /// </summary>
    public bool InTheCallers { get; }

    /// <summary>
    /// Does the work in the caller's transaction, or in one of its own that is rolled back
    /// afterwards. When that rollback fails after the work failed, the connection is gone, and
    /// what failed the work is what the caller catches.
    /// </summary>
    /// <param name="connection">The connection, open.</param>
    /// <param name="known">The transaction EF Core says the connection is in, or null.</param>
    /// <param name="work">What is done.</param>
    /// <param name="cancellationToken">Cancels beginning a transaction of the reading's own.</param>
    public static async Task<T> InAsync<T>(NpgsqlConnection connection, NpgsqlTransaction? known, Func<PgSession, Task<T>> work, CancellationToken cancellationToken)
    {
        if (known is not null) return await work(new PgSession(connection, known, inTheCallers: true)).ConfigureAwait(false);

        NpgsqlTransaction own;
        try
        {
            own = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException) when (connection.FullState == ConnectionState.Open)
        {
            // A transaction is already in progress, and it is not one EF Core knows. Npgsql
            // has no type of its own for that refusal, and refuses with the same one on a
            // connection that is closed and on one that is busy with a reader. So only a
            // connection that is open and idle is taken to be in a transaction; the other two
            // refusals leave as they are, which is the reason the caller needs.
            return await work(new PgSession(connection, null, inTheCallers: true)).ConfigureAwait(false);
        }

        await using (own.ConfigureAwait(false))
        {
            T result;
            try
            {
                result = await work(new PgSession(connection, own, inTheCallers: false)).ConfigureAwait(false);
            }
            catch
            {
                try
                {
                    await own.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // The connection is gone, and what failed the work is what the caller hears.
                }

                throw;
            }

            await own.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            return result;
        }
    }

    public async Task ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        var command = new NpgsqlCommand(sql, Connection, Transaction);
        await using (command.ConfigureAwait(false))
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
