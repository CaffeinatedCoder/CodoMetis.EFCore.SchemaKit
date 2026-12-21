using System.Runtime.ExceptionServices;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>The row guard's function as the database holds it: its name in its schema, and nothing else, since the rest is the package's.</summary>
/// <param name="Name">The schema and the name, <c>codometis_row_constraint</c>.</param>
internal sealed record PgRowConstraintFunctionDescriptor(QualifiedName Name) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    // It reads no table, no column and no other object, and needs no extension: PL/pgSQL is
    // installed in every database PostgreSQL creates.
    public ValueList<Dependency> Dependencies => [];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="PgRowConstraintFunction" />: a plain <c>CREATE FUNCTION</c> with the
/// package's body, a drop that names the function with its schema and its arguments, and a move
/// to another schema in place. And reads the catalog for it, for the verifier.
/// </summary>
/// <remarks>
/// <para>
/// The function is the first kind of the model a package of this repository ships, written
/// against the kernel's public contract alone (#446, slice D of #382). Where the contract could
/// not say what it needs, a comment that begins <c>Audit:</c> says so.
/// </para>
/// <para>
/// The body is on one line. EF Core's idempotent script indents every line of a statement to
/// stand inside its <c>IF</c>, the lines of a body included, and PostgreSQL keeps a body as it
/// was sent (spike D): written over several lines, the function would be one text after a
/// plain script and a bundle and another after an idempotent script, and the verifier could not
/// call both the declared function. On one line the indentation is ahead of <c>CREATE</c>, and
/// <c>prosrc</c> is the same on every path.
/// </para>
/// </remarks>
internal sealed class PgRowConstraintFunctionContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<PgRowConstraintFunction, PgRowConstraintFunctionDescriptor>(dependencies), ICatalogProbe
{
    /// <summary>
    /// The body, as <c>prosrc</c> holds it: what stands between the dollar quotes of
    /// <see cref="Create" />, which writes it as a literal of its own, and a test holds the two to
    /// one text. Permanent: a function with another body is another function, under another name.
    /// </summary>
    internal const string Body =
        "BEGIN RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = COALESCE(TG_ARGV[0], pg_catalog.format('%s on table %I violates row constraint %I', TG_OP, TG_TABLE_NAME, TG_NAME)), CONSTRAINT = TG_NAME, TABLE = TG_TABLE_NAME, SCHEMA = TG_TABLE_SCHEMA; END";

    // After the tables, and ahead of every other contributor's objects: a trigger that calls the
    // function is created after it and dropped before it by what it needs (Dependency.SchemaObject),
    // whatever the placements say. Before the tables would put its create ahead of EF Core's
    // EnsureSchema for a schema the same migration creates, which the planner refuses (#318).
    //
    // Audit: an object of the model needs its schema, and a dependency names a table, a column,
    // an extension or another declared object, not a schema. EF Core ensures the schemas of its
    // own objects alone, so the function in a schema none of the model's tables is in gets no
    // EnsureSchema and fails when the migration runs (3F000), until #115's slice C places SchemaKit's
    // statements among EF Core's.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 0);

    protected override PgRowConstraintFunctionDescriptor Resolve(PgRowConstraintFunction declaration, SchemaResolver resolver)
    {
        // A schema left unsaid is the one an object without one is in: the model's default
        // schema, and failing that the dialect's. So a declaration without a schema and one that
        // names that schema are one function, and the kernel refuses the pair as one object
        // declared twice (#445). The function is always written with its schema: the search
        // path of the session that applies a migration is not the model's.
        var schema = declaration.Schema is { } written
            ? resolver.Dialect.Identifier(written)
            : resolver.DefaultSchema ?? throw new InvalidOperationException(PgStrings.NoSchemaForTheFunction(PgRowConstraintFunction.FunctionName));

        // The signature is empty, so there is no type in it to spell two ways (#445, "Aliases"):
        // the descriptor holds none.
        return new PgRowConstraintFunctionDescriptor(new QualifiedName(schema, resolver.Dialect.Identifier(PgRowConstraintFunction.FunctionName)));
    }

    // Never CREATE OR REPLACE: run by a role that does not own the function it fails (42501), and
    // it would let a later version of the package change the function every guard of a database
    // calls. A function of this name without arguments in the schema fails the statement (42723)
    // and is not replaced, whatever its body: a collision fails, as everywhere in SchemaKit.
    protected override void Create(PgRowConstraintFunctionDescriptor descriptor, SchemaSql sql)
        => sql.Statement(
            $"CREATE FUNCTION {descriptor.Name}() RETURNS trigger LANGUAGE plpgsql AS $$BEGIN RAISE EXCEPTION USING ERRCODE = 'check_violation', MESSAGE = COALESCE(TG_ARGV[0], pg_catalog.format('%s on table %I violates row constraint %I', TG_OP, TG_TABLE_NAME, TG_NAME)), CONSTRAINT = TG_NAME, TABLE = TG_TABLE_NAME, SCHEMA = TG_TABLE_SCHEMA; END$$");

    // Without CASCADE: while a trigger calls the function the server refuses the drop (2BP01),
    // and the migration fails rather than take the trigger with it.
    //
    // Audit: a routine is named by its argument types besides its schema and name, and a
    // descriptor, a dependency and a claim have no place for them (ISchemaDescriptor.Name is a
    // QualifiedName). This function has none, so `()` is written here as the package's text.
    protected override void Drop(PgRowConstraintFunctionDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP FUNCTION {descriptor.Name}()");

    // The name and the body are the package's, so two descriptors of the function differ in
    // their schema alone, and the planner pairs them as one object under another name. PostgreSQL
    // moves a function with SET SCHEMA, and what calls it follows: a trigger names its function
    // by its object id. A statement in place runs after EF Core's operations, so a schema the
    // same migration ensures is there by then.
    protected override SchemaChange Plan(PgRowConstraintFunctionDescriptor from, PgRowConstraintFunctionDescriptor to, SchemaSql sql)
    {
        if (!from.Name.Name.Equals(to.Name.Name) || to.Name.Schema is not { } schema) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER FUNCTION {from.Name}() SET SCHEMA {schema}");
        return new SchemaChange.InPlace();
    }

    // The function depends on nothing of EF Core's, so the planner asks about no change for it:
    // the answer is for a caller that asks all the same, and it is the true one. Nothing EF Core
    // does to a table or a column touches a function that reads neither.
    protected override Impact ImpactOf(PgRowConstraintFunctionDescriptor descriptor, BaseChange change) => new Impact.Unaffected();

    // Nothing of the model as a whole: the function is one object in each schema it is declared
    // in, two declarations of it in one schema are the kernel's to find, and it reads nothing of
    // EF Core's. A function in a schema none of the model's tables is in fails when the migration
    // runs (3F000) until #115; refused here, it would also refuse the way round it, an
    // EnsureSchema the consumer writes into the migration.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<PgRowConstraintFunction, PgRowConstraintFunctionDescriptor> model) => [];

    // A routine is named within its schema. A relation of the same name is in another namespace
    // to the server, and so is a type.
    //
    // Audit: a claim is a kind, a scope and a name, and PostgreSQL tells two routines of one name
    // apart by their argument types too. Two routines of one name in one schema are one claim
    // here, SK1001, where the server takes them when their arguments differ. Nothing else claims
    // a routine's name yet, so nothing is refused that the server takes.
    protected override IEnumerable<NameClaim> Claims(PgRowConstraintFunctionDescriptor descriptor)
        => [new NameClaim(PgNameKinds.Routine, new SchemaScope.Schema(descriptor.Name.Schema), descriptor.Name.Name)];

    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(context);

        List<PgRowConstraintFunctionDescriptor> functions = [.. objects.Cast<PgRowConstraintFunctionDescriptor>()];
        return PgSession.InAsync(
            (NpgsqlConnection)context.Connection,
            (NpgsqlTransaction?)context.Transaction,
            session => PgFunctionCatalog.ProbeAsync(session, functions, cancellationToken),
            cancellationToken);
    }
}

/// <summary>A function of no arguments as the catalog states it.</summary>
internal sealed record PgCatalogFunction(
    string Kind,
    string Returns,
    string Language,
    string Body,
    bool ReturnsASet,
    bool Strict,
    bool SecurityDefiner,
    string Volatility,
    string? Settings);

/// <summary>
/// Reads <c>pg_proc</c> for the row guard's function, and compares what it holds with what the
/// package creates: the verifier's probe of the kind.
/// </summary>
/// <remarks>
/// <para>
/// Compared, each by itself: that it is a function, what it returns, its language, its body
/// character for character, and what a plain <c>CREATE FUNCTION</c> leaves as it is and an
/// <c>ALTER FUNCTION</c> changes how the function runs: <c>STRICT</c> (a trigger's function that
/// returns null for a null argument), <c>SECURITY DEFINER</c>, its volatility, a set it returns,
/// and the settings it runs with. A function of the name with any of them otherwise is
/// <see cref="CatalogFinding.Different" />, with each facet named.
/// </para>
/// <para>
/// Not compared, and no part of what the function does when a trigger calls it: its owner, who
/// may execute it (checked when a trigger is created, not when it fires), its estimated cost and
/// rows, and whether it is leakproof or parallel safe, which concern a function in a query. So
/// these leave a function <see cref="CatalogFinding.Present" />.
/// </para>
/// </remarks>
internal static class PgFunctionCatalog
{
    /// <summary>
    /// One row for each schema asked, in the order asked: whether the schema has a routine of the
    /// function's name without arguments, and what it is. Every name of the catalog's carries its
    /// schema (#292).
    /// </summary>
    internal const string Query =
        """
        SELECT p.oid IS NOT NULL,
               p.prokind::pg_catalog.text,
               pg_catalog.format_type(p.prorettype, NULL),
               l.lanname::pg_catalog.text,
               p.prosrc,
               p.proretset,
               p.proisstrict,
               p.prosecdef,
               p.provolatile::pg_catalog.text,
               pg_catalog.array_to_string(p.proconfig, ', ')
        FROM pg_catalog.unnest(@schemas) WITH ORDINALITY AS asked(schema, at)
        LEFT JOIN pg_catalog.pg_namespace n ON n.nspname = asked.schema
        LEFT JOIN pg_catalog.pg_proc p ON p.pronamespace = n.oid AND p.proname = @name AND p.pronargs = 0
        LEFT JOIN pg_catalog.pg_language l ON l.oid = p.prolang
        ORDER BY asked.at
        """;

    private static readonly PgCatalogFunction Created = new(
        Kind: "f",
        Returns: "trigger",
        Language: "plpgsql",
        Body: PgRowConstraintFunctionContributor.Body,
        ReturnsASet: false,
        Strict: false,
        SecurityDefiner: false,
        Volatility: "v",
        Settings: null);

    public static async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(PgSession session, IReadOnlyList<PgRowConstraintFunctionDescriptor> functions, CancellationToken cancellationToken)
    {
        IReadOnlyList<PgCatalogFunction?> read = [];
        async Task Read() => read = await ReadAsync(session, [.. functions.Select(function => function.Name.Schema!.Name)], cancellationToken).ConfigureAwait(false);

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

        switch (refused)
        {
            case null:
                return [.. read.Select(Compare)];
            case { SqlState: PgCatalog.InsufficientPrivilege }:
                return [.. functions.Select(CatalogFinding (_) => new CatalogFinding.Unverifiable(PgStrings.CatalogNotReadable(refused.MessageText)))];
            default:
                ExceptionDispatchInfo.Throw(refused);
                return [];
        }
    }

    private static async Task<IReadOnlyList<PgCatalogFunction?>> ReadAsync(PgSession session, IReadOnlyList<string> schemas, CancellationToken cancellationToken)
    {
        var command = new NpgsqlCommand(Query, session.Connection, session.Transaction);
        await using (command.ConfigureAwait(false))
        {
            command.Parameters.Add(new NpgsqlParameter<string[]>("schemas", [.. schemas]));
            command.Parameters.Add(new NpgsqlParameter<string>("name", PgRowConstraintFunction.FunctionName));

            List<PgCatalogFunction?> found = [];
            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    found.Add(!reader.GetBoolean(0)
                        ? null
                        : new PgCatalogFunction(
                            reader.GetString(1),
                            reader.GetString(2),
                            reader.IsDBNull(3) ? "" : reader.GetString(3),
                            reader.GetString(4),
                            reader.GetBoolean(5),
                            reader.GetBoolean(6),
                            reader.GetBoolean(7),
                            reader.GetString(8),
                            reader.IsDBNull(9) ? null : reader.GetString(9)));
                }
            }

            return found;
        }
    }

    /// <summary>The function as the catalog states it against the one the package creates, facet by facet.</summary>
    internal static CatalogFinding Compare(PgCatalogFunction? found)
    {
        if (found is null) return new CatalogFinding.Missing();

        List<CatalogDifference> differences = [];
        Facet("kind", Words(Created.Kind), Words(found.Kind));
        Facet("returns", Created.Returns, found.Returns);
        Facet("language", Created.Language, found.Language);
        Facet("body", Created.Body, found.Body);
        Facet("returns a set", Flag(Created.ReturnsASet), Flag(found.ReturnsASet));
        Facet("strict", Flag(Created.Strict), Flag(found.Strict));
        Facet("security", Security(Created.SecurityDefiner), Security(found.SecurityDefiner));
        Facet("volatility", Volatility(Created.Volatility), Volatility(found.Volatility));
        Facet("settings", Created.Settings ?? "none", found.Settings ?? "none");

        return differences.Count > 0 ? new CatalogFinding.Different([.. differences]) : new CatalogFinding.Present();

        void Facet(string facet, string declared, string held)
        {
            if (!string.Equals(declared, held, StringComparison.Ordinal)) differences.Add(new CatalogDifference(facet, declared, held));
        }

        static string Flag(bool value) => value ? "yes" : "no";

        static string Security(bool definer) => definer ? "definer" : "invoker";

        static string Words(string kind) => kind switch
        {
            "f" => "function",
            "p" => "procedure",
            "a" => "aggregate",
            "w" => "window function",
            _   => kind,
        };

        static string Volatility(string token) => token switch
        {
            "v" => "volatile",
            "s" => "stable",
            "i" => "immutable",
            _   => token,
        };
    }
}
