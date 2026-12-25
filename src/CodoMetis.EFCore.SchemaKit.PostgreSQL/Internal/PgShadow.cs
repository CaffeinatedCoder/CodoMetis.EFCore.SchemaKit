using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>What the server made of one declared object on the shadow of its table, or why it made none.</summary>
/// <typeparam name="T">What the catalog's reader answers for one object.</typeparam>
/// <param name="Written">The object as the catalog states it.</param>
/// <param name="SqlState">The SQLSTATE of the server's refusal, when it made none.</param>
/// <param name="Refusal">The refusal's message.</param>
/// <param name="Step">What the server refused, when it made none.</param>
internal sealed record PgShadowAnswer<T>(T? Written, string? SqlState, string? Refusal, PgShadowStep Step = PgShadowStep.Object)
    where T : class;

/// <summary>The steps to a shadow, each of which the server can refuse for reasons of its own.</summary>
internal enum PgShadowStep
{
    /// <summary>Reading the real table's columns, which the shadow table is written from.</summary>
    Columns,

    /// <summary>Making the temporary table.</summary>
    Table,

    /// <summary>Creating the declared object on it, and reading it.</summary>
    Object,
}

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
/// neither the next object nor the caller's work may go with it. No relation is left, and
/// inside a transaction of the caller's no savepoint.
/// </para>
/// <para>
/// PostgreSQL keeps two things all the same (measured on 16 and 18). The session has used its
/// buffers for temporary tables where the index's method writes through them, and takes no
/// other <c>temp_buffers</c> from then on, which no rollback undoes. And a transaction that
/// touched a temporary table cannot be prepared for a two-phase commit, although the table was
/// undone to a savepoint. The caller's way round both is to forbid the write.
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

    /// <summary>The name of the session's temporary schema. Each name with its schema, as the reader's are (issue 292).</summary>
    internal const string TemporarySchemaQuery = "SELECT nspname::pg_catalog.text FROM pg_catalog.pg_namespace WHERE oid = pg_catalog.pg_my_temp_schema()";

    /// <summary>
    /// A backslash in a plain literal is a backslash for as long as there is a shadow. Every literal
    /// the provider and this package write is meant so, and under a session with
    /// <c>standard_conforming_strings</c> off the declared object was read as another one than the
    /// migration created: a right index was called different (issue 659).
    /// </summary>
    internal const string PlainLiterals = "SELECT pg_catalog.set_config('standard_conforming_strings', 'on', true)";

    /// <summary>In place of a SQLSTATE, where the server refused nothing and nothing was made.</summary>
    private const string NothingMade = "no object";

    private const string TableSavepoint = "schemakit_shadow";

    private const string ObjectSavepoint = "schemakit_shadow_object";

    /// <summary>The shadow of a table, as a statement names it: the table's own name, among the session's temporary tables.</summary>
    public static TableRef Of(TableRef table, ISchemaDialect dialect) => new(dialect.Identifier(Schema), table.Name);

    /// <summary>What the server makes of each object's statements on the shadow of its table.</summary>
    /// <param name="session">The connection, in the caller's transaction or in one of the reading's own.</param>
    /// <param name="objects">Each object: its real table, its name, and the statements that create it on the shadow.</param>
    /// <param name="constraints">True where the names are constraints', false where they are indexes'.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    public static Task<IReadOnlyList<PgShadowAnswer<PgCatalogIndex>>> ReadAsync(
        PgSession session,
        IReadOnlyList<(string? Schema, string Table, string Name, IReadOnlyList<string> Statements)> objects,
        bool constraints,
        CancellationToken cancellationToken)
        => ReadAsync(
            session,
            objects,
            async named => (await PgCatalog.ReadAsync(session.Connection, session.Transaction, [named], constraints, cancellationToken).ConfigureAwait(false))[0].Index,
            cancellationToken);

    /// <summary>What the server makes of each object's statements on the shadow of its table, for any kind the catalog can be asked for.</summary>
    /// <param name="session">The connection, in the caller's transaction or in one of the reading's own.</param>
    /// <param name="objects">Each object: its real table, its name, and the statements that create it on the shadow.</param>
    /// <param name="read">Reads one object of the shadow table out of the catalog, by its schema, its table and its name.</param>
    /// <param name="cancellationToken">Cancels the reading.</param>
    /// <typeparam name="T">What the catalog's reader answers for one object.</typeparam>
    public static async Task<IReadOnlyList<PgShadowAnswer<T>>> ReadAsync<T>(
        PgSession session,
        IReadOnlyList<(string? Schema, string Table, string Name, IReadOnlyList<string> Statements)> objects,
        Func<(string? Schema, string Table, string Name), Task<T?>> read,
        CancellationToken cancellationToken)
        where T : class
    {
        var (connection, transaction) = (session.Connection, session.Transaction);
        var answers = new PgShadowAnswer<T>?[objects.Count];

        // The statement for each shadow table, read while the real tables are what the session
        // sees: once a shadow is there, its name finds the shadow. In a savepoint like
        // everything else here: a read that fails inside the caller's transaction, by a timeout
        // or a cancelled command, must leave that transaction usable.
        var tables = objects.Select(o => (o.Schema, o.Table)).Distinct().ToList();
        IReadOnlyList<string?> made = [];
        var unread = await PgSavepoint.UndoneAsync(
            session,
            TableSavepoint,
            async () => made = await PgCatalog.ShadowTablesAsync(connection, transaction, tables, cancellationToken).ConfigureAwait(false),
            cancellationToken).ConfigureAwait(false);

        // Refused, as for a role that may not call what writes a column's type: no shadow of
        // any table, and the server's word for every object that needed one.
        if (unread is not null)
            return [.. objects.Select(_ => new PgShadowAnswer<T>(null, unread.SqlState, unread.MessageText, PgShadowStep.Columns))];

        for (var at = 0; at < tables.Count; at++)
        {
            var table = tables[at];
            List<int> onIt = [.. Enumerable.Range(0, objects.Count).Where(o => (objects[o].Schema, objects[o].Table) == table)];

            // Two tables of one name in two schemas have shadows of one name, one after the other.
            var statement = made[at] ?? throw new InvalidOperationException(PgStrings.TableGoneWhileVerifying(table.Table));
            var noTable = await PgSavepoint.UndoneAsync(
                session,
                TableSavepoint,
                async () =>
                {
                    // Taken back with the savepoint, as the table is.
                    await session.ExecuteAsync(PlainLiterals, cancellationToken).ConfigureAwait(false);
                    await session.ExecuteAsync(statement, cancellationToken).ConfigureAwait(false);
                    var temporary = await TemporarySchemaAsync(connection, transaction, cancellationToken).ConfigureAwait(false);

                    foreach (var index in onIt)
                    {
                        var refused = await PgSavepoint.UndoneAsync(
                            session,
                            ObjectSavepoint,
                            async () =>
                            {
                                foreach (var create in objects[index].Statements)
                                    await session.ExecuteAsync(create, cancellationToken).ConfigureAwait(false);

                                // Statements that ran and left no object of the name are no answer either.
                                answers[index] = await read((temporary, table.Table, objects[index].Name)).ConfigureAwait(false) is { } written
                                    ? new PgShadowAnswer<T>(written, null, null)
                                    : new PgShadowAnswer<T>(null, NothingMade, PgStrings.ShadowMadeNothing(objects[index].Name));
                            },
                            cancellationToken).ConfigureAwait(false);

                        if (refused is not null) answers[index] = new PgShadowAnswer<T>(null, refused.SqlState, refused.MessageText);
                    }
                },
                cancellationToken).ConfigureAwait(false);

            // No shadow table: no TEMP on the database, or a server that takes no writes.
            if (noTable is not null)
                foreach (var index in onIt) answers[index] = new PgShadowAnswer<T>(null, noTable.SqlState, noTable.MessageText, PgShadowStep.Table);
        }

        return [.. answers.Select(answer => answer!)];
    }

    // The schema's real name, pg_temp_3: the reader looks a table up by the name of its schema.
    private static async Task<string> TemporarySchemaAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(TemporarySchemaQuery, connection, transaction);
        return (string)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
    }
}
