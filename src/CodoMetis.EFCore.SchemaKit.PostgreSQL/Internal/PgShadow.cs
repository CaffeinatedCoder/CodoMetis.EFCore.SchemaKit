using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>What the server made of one declared object on the shadow of its table, or why it made none.</summary>
/// <param name="Index">The object's index as the catalog states it.</param>
/// <param name="SqlState">The SQLSTATE of the server's refusal, when it made none.</param>
/// <param name="Refusal">The refusal's message.</param>
internal sealed record PgShadowAnswer(PgCatalogIndex? Index, string? SqlState, string? Refusal);

/// <summary>
/// Lets the server say what a declared object is: the object is created on a temporary table
/// that has the real table's name and columns, read from the catalog as the real one is read,
/// and rolled back (issue 259; measured in spike G, issue 255).
/// </summary>
/// <remarks>
/// <para>
/// The catalog holds an expression and a condition as the server's own text, which is not what
/// a declaration holds: a cast is added, <c>IN</c> becomes <c>= ANY</c>. No rule of this package
/// could say whether two such texts are one object, and the server can, by writing both.
/// </para>
/// <para>
/// The shadow has the real table's name, so SQL that names its table still finds one, and it is
/// made from <c>pg_attribute</c>, which locks nothing and needs no right on the table. Every
/// step is a savepoint: a statement the server refuses ends a PostgreSQL transaction, and
/// neither the next object nor the caller's work may go with it. Nothing is left: no relation,
/// and inside a transaction of the caller's no savepoint.
/// </para>
/// <para>
/// It writes, so it needs a server that takes writes and <c>TEMP</c> on the database. Where it
/// has neither, the answer is the server's refusal, and the object is reported as not verified.
/// </para>
/// </remarks>
internal static class PgShadow
{
    /// <summary>The schema a session's temporary tables are in, as a statement names it.</summary>
    private const string Schema = "pg_temp";

    /// <summary>In place of a SQLSTATE, where the server refused nothing and nothing was made.</summary>
    private const string NothingMade = "no object";

    private const string TableSavepoint = "schemakit_shadow";

    private const string ObjectSavepoint = "schemakit_shadow_object";

    /// <summary>The shadow of a table, as a statement names it: the table's own name, among the session's temporary tables.</summary>
    public static TableRef Of(TableRef table, ISchemaDialect dialect) => new(dialect.Identifier(Schema), table.Name);

    /// <summary>What the server makes of each object's statements on the shadow of its table.</summary>
    /// <param name="context">The connection, and the transaction the caller is in.</param>
    /// <param name="objects">Each object: its real table, its name, and the statements that create it on the shadow.</param>
    /// <param name="constraints">True where the names are constraints', false where they are indexes'.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static async Task<IReadOnlyList<PgShadowAnswer>> ReadAsync(
        CatalogProbeContext context,
        IReadOnlyList<(string? Schema, string Table, string Name, IReadOnlyList<string> Statements)> objects,
        bool constraints,
        CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)context.Connection;
        var answers = new PgShadowAnswer?[objects.Count];

        // In the caller's transaction, or in one of this reading's own. Either way everything
        // below is undone: to a savepoint in the first case, with the transaction in the second.
        var own = context.Transaction is null ? await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false) : null;
        var transaction = own ?? (NpgsqlTransaction)context.Transaction!;
        var failed = true;
        try
        {
            // The statement for each shadow table, read while the real tables are what the
            // session sees: once a shadow is there, its name finds the shadow. In a savepoint
            // like everything else here: a read that fails inside the caller's transaction,
            // by a timeout or a cancelled command, must leave that transaction usable.
            var tables = objects.Select(o => (o.Schema, o.Table)).Distinct().ToList();
            IReadOnlyList<string?> made = [];
            var unread = await PgSavepoint.UndoneAsync(
                transaction,
                TableSavepoint,
                async () => made = await PgCatalog.ShadowTablesAsync(connection, transaction, tables, cancellationToken).ConfigureAwait(false),
                cancellationToken).ConfigureAwait(false);

            // Refused, as for a role that may not call what writes a column's type: no shadow
            // of any table, and the server's word for every object that needed one.
            if (unread is not null)
            {
                failed = false;
                return [.. objects.Select(_ => new PgShadowAnswer(null, unread.SqlState, unread.MessageText))];
            }

            for (var at = 0; at < tables.Count; at++)
            {
                var table = tables[at];
                List<int> onIt = [.. Enumerable.Range(0, objects.Count).Where(o => (objects[o].Schema, objects[o].Table) == table)];

                // Two tables of one name in two schemas have shadows of one name, one after the other.
                var statement = made[at] ?? throw new InvalidOperationException(PgStrings.TableGoneWhileVerifying(table.Table));
                var noTable = await PgSavepoint.UndoneAsync(
                    transaction,
                    TableSavepoint,
                    async () =>
                    {
                        await ExecuteAsync(connection, transaction, statement, cancellationToken).ConfigureAwait(false);
                        var temporary = await TemporarySchemaAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

                        foreach (var index in onIt)
                        {
                            var refused = await PgSavepoint.UndoneAsync(
                                transaction,
                                ObjectSavepoint,
                                async () =>
                                {
                                    foreach (var create in objects[index].Statements)
                                        await ExecuteAsync(connection, transaction, create, cancellationToken).ConfigureAwait(false);

                                    var read = await PgCatalog.ReadAsync(connection, transaction, [(temporary, table.Table, objects[index].Name)], constraints, cancellationToken).ConfigureAwait(false);
                                    // Statements that ran and left no object of the name are no answer either.
                                    answers[index] = read[0].Index is { } written
                                        ? new PgShadowAnswer(written, null, null)
                                        : new PgShadowAnswer(null, NothingMade, PgStrings.ShadowMadeNothing(objects[index].Name));
                                },
                                cancellationToken).ConfigureAwait(false);

                            if (refused is not null) answers[index] = new PgShadowAnswer(null, refused.SqlState, refused.MessageText);
                        }
                    },
                    cancellationToken).ConfigureAwait(false);

                // No shadow table: no TEMP on the database, or a server that takes no writes.
                if (noTable is not null)
                    foreach (var index in onIt) answers[index] = new PgShadowAnswer(null, noTable.SqlState, noTable.MessageText);
            }

            failed = false;
        }
        finally
        {
            if (own is not null)
            {
                try
                {
                    await own.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
                }
                catch when (failed)
                {
                    // The connection is gone, and what failed the reading is what the caller hears.
                }

                await own.DisposeAsync().ConfigureAwait(false);
            }
        }

        return [.. answers.Select(answer => answer!)];
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    // The schema's real name, pg_temp_3: the reader looks a table up by the name of its schema.
    private static async Task<string> TemporarySchemaAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand("SELECT nspname::text FROM pg_namespace WHERE oid = pg_my_temp_schema()", connection, transaction);
        return (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
