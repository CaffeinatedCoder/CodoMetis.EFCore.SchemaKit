using System.Runtime.ExceptionServices;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>A trigger as the catalog states it.</summary>
/// <param name="Type">When it fires, for what and for which: the bits of <c>tgtype</c>.</param>
/// <param name="Enabled"><c>O</c> as a new trigger is, <c>D</c> disabled, <c>R</c> on a replica only, <c>A</c> always.</param>
/// <param name="FunctionSchema">The schema of the function it calls.</param>
/// <param name="Function">The function's name.</param>
/// <param name="Arguments">How many arguments it hands the function.</param>
/// <param name="HasCondition">Whether it has a condition.</param>
/// <param name="Condition">The condition as the server writes it, or null for a trigger of another type, whose condition may read another row.</param>
internal sealed record PgCatalogTrigger(
    int Type,
    string Enabled,
    string FunctionSchema,
    string Function,
    int Arguments,
    bool HasCondition,
    string? Condition);

/// <summary>
/// Reads <c>pg_trigger</c> for the declared row guards, and compares what it holds with what the
/// package creates: the verifier's probe of the kind.
/// </summary>
/// <remarks>
/// <para>
/// Compared: that the table has a trigger of the name, that it fires before a delete for each row
/// and for nothing else, that it is enabled as a new trigger is, the function it calls with its
/// schema, that it hands the function no argument, and the condition. A trigger that is disabled,
/// or enabled on a replica only, guards nothing, and one that is always enabled was altered: none
/// of them is <see cref="CatalogFinding.Present" />.
/// </para>
/// <para>
/// The condition is the server's own text, so an unequal text says nothing: the declared guard is
/// created on a shadow of its table (<see cref="PgShadow" />) and the two texts of the server's are
/// compared. What the function does is not compared here. It is a declared object of its own, with
/// a probe of its own.
/// </para>
/// </remarks>
internal static class PgTriggerCatalog
{
    /// <summary>ROW, BEFORE and DELETE, the bits of <c>pg_trigger.tgtype</c> (1, 2 and 8): what a delete guard is.</summary>
    private const int BeforeDeleteForEachRow = 1 | 2 | 8;

    /// <summary>
    /// One row for each guard asked, in the order asked. The condition is read for a guard's own type
    /// alone: <c>pg_get_expr</c> refuses one that reads <c>NEW</c> (22023). Every name of the catalog's
    /// carries its schema (#292).
    /// </summary>
    internal const string Query =
        """
        SELECT g.oid IS NOT NULL,
               g.tgtype::pg_catalog.int4,
               g.tgenabled::pg_catalog.text,
               m.nspname::pg_catalog.text,
               f.proname::pg_catalog.text,
               g.tgnargs::pg_catalog.int4,
               g.tgqual IS NOT NULL,
               CASE WHEN g.tgtype = 11 THEN pg_catalog.pg_get_expr(g.tgqual, g.tgrelid) END
        FROM ROWS FROM (pg_catalog.unnest(@schemas), pg_catalog.unnest(@tables), pg_catalog.unnest(@names)) WITH ORDINALITY AS q(schema, tbl, name, ord)
        LEFT JOIN pg_catalog.pg_class t ON t.relname = q.tbl AND t.relkind IN ('r', 'p')
             AND CASE WHEN q.schema IS NULL THEN pg_catalog.pg_table_is_visible(t.oid) ELSE t.relnamespace = (SELECT n.oid FROM pg_catalog.pg_namespace n WHERE n.nspname = q.schema) END
        LEFT JOIN pg_catalog.pg_trigger g ON g.tgrelid = t.oid AND g.tgname = q.name AND NOT g.tgisinternal
        LEFT JOIN pg_catalog.pg_proc f ON f.oid = g.tgfoid
        LEFT JOIN pg_catalog.pg_namespace m ON m.oid = f.pronamespace
        ORDER BY q.ord
        """;

    public static async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(
        PgSession session,
        IReadOnlyList<PgRowConstraintDescriptor> guards,
        Func<PgRowConstraintDescriptor, IReadOnlyList<string>> onTheShadow,
        bool mayWrite,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PgCatalogTrigger?> read = [];
        async Task Read() => read = await ReadAsync(session, [.. guards.Select(Named)], cancellationToken).ConfigureAwait(false);

        PostgresException? refused = null;
        if (session.InTheCallers)
        {
            refused = await PgSavepoint.UndoneAsync(session, "schemakit_verify", Read, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            try
            {
                await Read().ConfigureAwait(false);
            }
            catch (PostgresException thrown) when (thrown.SqlState == PgCatalog.InsufficientPrivilege)
            {
                refused = thrown;
            }
        }

        if (refused is { SqlState: PgCatalog.InsufficientPrivilege })
            return [.. guards.Select(CatalogFinding (_) => new CatalogFinding.Unverifiable(PgStrings.CatalogNotReadable(refused.MessageText)))];
        if (refused is not null) ExceptionDispatchInfo.Throw(refused);

        var findings = guards.Select((guard, at) => Compare(guard, read[at])).ToArray();

        // What is left is the condition of a guard that agrees in everything else.
        List<int> open = [.. Enumerable.Range(0, guards.Count).Where(at => findings[at] is null)];
        if (open.Count == 0) return findings!;

        if (!mayWrite)
        {
            foreach (var at in open) findings[at] = new CatalogFinding.Unverifiable(PgStrings.ShadowForbidden(ItsCondition));
            return findings!;
        }

        var shadows = await PgShadow.ReadAsync(
            session,
            [.. open.Select(at => { var (schema, table, name) = Named(guards[at]); return (schema, table, name, onTheShadow(guards[at])); })],
            async named => (await ReadAsync(session, [named], cancellationToken).ConfigureAwait(false))[0],
            cancellationToken).ConfigureAwait(false);

        for (var index = 0; index < open.Count; index++)
        {
            var (at, shadow) = (open[index], shadows[index]);
            findings[at] = shadow.Written is { } written
                ? Condition(written, read[at]!)
                : new CatalogFinding.Unverifiable(PgStrings.ShadowRefused(ItsCondition, shadow.Step, shadow.SqlState ?? "", shadow.Refusal ?? ""));
        }

        return findings!;
    }

    private const string ItsCondition = "its condition";

    private static (string? Schema, string Table, string Name) Named(PgRowConstraintDescriptor guard)
        => (guard.Table.Schema?.Name, guard.Table.Name.Name, guard.Name.Name.Name);

    private static CatalogFinding Condition(PgCatalogTrigger declared, PgCatalogTrigger found)
        => string.Equals(declared.Condition, found.Condition, StringComparison.Ordinal)
            ? new CatalogFinding.Present()
            : new CatalogFinding.Different([new CatalogDifference("condition", declared.Condition ?? "none", found.Condition ?? "none")]);

    /// <summary>The finding, or null where only the texts of two conditions are left to compare.</summary>
    private static CatalogFinding? Compare(PgRowConstraintDescriptor declared, PgCatalogTrigger? found)
    {
        if (found is null) return new CatalogFinding.Missing();

        List<CatalogDifference> differences = [];
        Facet("fires", Fires(BeforeDeleteForEachRow), Fires(found.Type));
        Facet("enabled", Enabled("O"), Enabled(found.Enabled));
        Facet("function", $"{declared.Function.Schema?.Name}.{declared.Function.Name.Name}", $"{found.FunctionSchema}.{found.Function}");
        Facet("arguments", "0", found.Arguments.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // One side has a condition and the other has none: the guard holds for other rows,
        // whatever the text says.
        if (declared.When.IsEmpty == found.HasCondition)
            differences.Add(new CatalogDifference("condition", declared.When.IsEmpty ? "none" : declared.When.ToString(), found.HasCondition ? found.Condition ?? "one that is not read" : "none"));

        if (differences.Count > 0) return new CatalogFinding.Different([.. differences]);
        return declared.When.IsEmpty ? new CatalogFinding.Present() : null;

        void Facet(string facet, string expected, string held)
        {
            if (!string.Equals(expected, held, StringComparison.Ordinal)) differences.Add(new CatalogDifference(facet, expected, held));
        }

        static string Enabled(string state) => state switch
        {
            "O" => "enabled",
            "D" => "disabled",
            "R" => "enabled on a replica only",
            "A" => "enabled always",
            _   => state,
        };
    }

    // The bits of tgtype, in the words of CREATE TRIGGER.
    private static string Fires(int type)
    {
        var moment = (type & 64) != 0 ? "INSTEAD OF" : (type & 2) != 0 ? "BEFORE" : "AFTER";
        List<string> events = [];
        if ((type & 4) != 0) events.Add("INSERT");
        if ((type & 16) != 0) events.Add("UPDATE");
        if ((type & 8) != 0) events.Add("DELETE");
        if ((type & 32) != 0) events.Add("TRUNCATE");
        return $"{moment} {string.Join(" OR ", events)} FOR EACH {((type & 1) != 0 ? "ROW" : "STATEMENT")}";
    }

    /// <summary>What the catalog holds under each name on its table, in the order asked; null where there is no such trigger.</summary>
    internal static async Task<IReadOnlyList<PgCatalogTrigger?>> ReadAsync(
        PgSession session, IReadOnlyList<(string? Schema, string Table, string Name)> asked, CancellationToken cancellationToken)
    {
        var command = new NpgsqlCommand(PgCatalog.WithoutJit(Query), session.Connection, session.Transaction);
        await using (command.ConfigureAwait(false))
        {
            command.Parameters.Add(new NpgsqlParameter<string?[]>("schemas", [.. asked.Select(a => a.Schema)]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("tables", [.. asked.Select(a => a.Table)]));
            command.Parameters.Add(new NpgsqlParameter<string[]>("names", [.. asked.Select(a => a.Name)]));

            List<PgCatalogTrigger?> found = [];
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                // The first of the three statements answers with the setting it put aside.
                await reader.NextResultAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found.Add(!reader.GetBoolean(0)
                        ? null
                        : new PgCatalogTrigger(
                            reader.GetInt32(1),
                            reader.GetString(2),
                            reader.GetString(3),
                            reader.GetString(4),
                            reader.GetInt32(5),
                            reader.GetBoolean(6),
                            reader.IsDBNull(7) ? null : reader.GetString(7)));
                }
            }

            return found;
        }
    }
}
