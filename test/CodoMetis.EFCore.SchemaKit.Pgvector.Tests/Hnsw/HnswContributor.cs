using System.Globalization;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;

/// <summary>An <c>hnsw</c> index as the database holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The index's name, with the table's schema: an index is a relation of the schema its table is in.</param>
/// <param name="Key">The key column.</param>
/// <param name="Column">The key column's name, as the catalog holds it.</param>
/// <param name="OpClass">The operator class.</param>
/// <param name="M">m, where it is stated.</param>
/// <param name="EfConstruction">ef_construction, where it is stated.</param>
/// <param name="Where">The condition, or the empty fragment.</param>
/// <param name="Extension">pgvector's extension, which the index cannot be created without.</param>
public sealed record HnswDescriptor(
    TableRef Table,
    QualifiedName Name,
    SqlFragment Key,
    Identifier Column,
    SqlName OpClass,
    int? M,
    int? EfConstruction,
    SqlFragment Where,
    BaseObject Extension) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. new[] { Key, Where }.SelectMany(part => part.Dependencies).Distinct(),
        new Dependency.OnBaseObject(Extension),
    ];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>An <c>hnsw</c> index the server would refuse when the migration is applied. The id has a prefix of the satellite's own.</summary>
/// <param name="Index">The index's name.</param>
/// <param name="Reason">What is against it.</param>
public sealed record HnswNotTaken(string Index, string Reason) : SchemaDiagnostic(HnswNotTaken.DiagnosticId)
{
    public const string DiagnosticId = "HNSW1001";

    public override string Message => $"{Id}: PostgreSQL would refuse the hnsw index '{Index}': {Reason}.";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["index"] = Index,
        ["reason"] = Reason,
    };
}

/// <summary>
/// Renders <see cref="HnswIndex" />: a plain <c>CREATE INDEX … USING hnsw</c>, a drop by the
/// qualified name, a rename in place. And reads the catalog for one, for the verifier.
/// </summary>
public sealed class HnswContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<HnswIndex, HnswDescriptor>(dependencies), ICatalogProbe
{
    /// <summary>pgvector's extension, by the name it is created under.</summary>
    public const string VectorExtension = "vector";

    // With the PostgreSQL package's indexes: neither reads the other.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    // Nothing here throws for what a declaration says (#545). Resolve runs for a snapshot too, and
    // the way back of the migration that takes the index out creates the snapshot's index. So what
    // is against the index is a finding on its key, which the create writes: the context's own model
    // is refused for it, and a snapshot is read.
    protected override HnswDescriptor Resolve(HnswIndex declaration, TableResolver resolver)
    {
        var key = resolver.Column(declaration.Key);
        var name = resolver.Name(declaration.Name, "IX", [key]);
        var column = key.Dependencies.OfType<Dependency.Column>().First();

        // The server refuses the pair when the migration is applied. The factory refuses it where it
        // is written; a record or a snapshot went around the factory.
        if (declaration.AgainstEfConstruction() is { } parameters) key = key.WithFinding(new HnswNotTaken(name.Name, parameters));

        // A member of a JSON document is an expression to the resolver; this record keeps a
        // column. Audit: PgIndex has the rules for a member as a key (PgJsonMembers, internal:
        // which casts the server does not take in an index); a satellite that took one would copy
        // them.
        if (!key.IsColumn) key = key.WithFinding(new HnswNotTaken(name.Name, $"its key '{declaration.Key}' is no column of its own"));

        // The server refuses the index when the migration is applied ("operator class … does not
        // accept data type …"), so it is refused here, where the migration is scaffolded. The type
        // is the model's, on both sides of a diff: the resolver asks a snapshot too.
        var storeType = resolver.StoreType(declaration.Key);
        if (!HnswOperatorClasses.Takes(declaration.Ops, storeType))
            key = key.WithFinding(new HnswNotTaken(
                name.Name, $"its class {HnswOperatorClasses.Name(declaration.Ops)} takes a {HnswOperatorClasses.TypeOf(declaration.Ops)}, and '{declaration.Key}' is a {storeType}"));

        // Audit: a condition's paths into a JSON document are not checked for a cast the server
        // does not take in an index (42P17), as PgJsonMembers.RequireImmutable does for PgIndex.
        // Such a condition fails when the migration is applied.
        var where = declaration.Where is { } condition ? resolver.Template(condition.Template).As(ColumnRole.Condition) : SqlFragment.Empty;

        return new HnswDescriptor(
            resolver.Table,
            resolver.Table.Qualify(name),
            key,
            column.Name,
            resolver.Dialect.Name(HnswOperatorClasses.Name(declaration.Ops)),
            declaration.M,
            declaration.EfConstruction,
            where,
            new BaseObject(PgBaseObjectKinds.Extension, new SchemaScope.Database(), resolver.Dialect.Identifier(VectorExtension)));
    }

    // No IF NOT EXISTS: a name that is taken fails (42P07) and nothing is passed over.
    protected override void Create(HnswDescriptor descriptor, SchemaSql sql)
    {
        List<SqlFragment> parameters = [];
        if (descriptor.M is { } m) parameters.Add(sql.Fragment($"m = {m}"));
        if (descriptor.EfConstruction is { } ef) parameters.Add(sql.Fragment($"ef_construction = {ef}"));

        var with = parameters.Count > 0 ? sql.Fragment($" WITH ({sql.List(parameters)})") : SqlFragment.Empty;
        var where = descriptor.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE {descriptor.Where}");

        // Only a snapshot's key can be an expression, on the way back to it.
        var key = descriptor.Key.IsColumn ? descriptor.Key : sql.Fragment($"({descriptor.Key})");

        sql.Statement($"CREATE INDEX {descriptor.Name.Name} ON {descriptor.Table} USING hnsw ({key} {descriptor.OpClass}){with}{where}");
    }

    // By its qualified name, as the PostgreSQL package drops its own; no IF EXISTS.
    protected override void Drop(HnswDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name}");

    // A rename, and a rebuild for everything else: pgvector reads m and ef_construction when
    // the graph is built, so a changed one set in place would leave the graph as it was.
    protected override SchemaChange Plan(HnswDescriptor from, HnswDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER INDEX {from.Name} RENAME TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }

    /// <summary>
    /// What PostgreSQL 18 with pgvector does to the index when EF Core changes what it reads, as
    /// <c>HnswImpactLiveTests</c> measures each row.
    /// </summary>
    /// <remarks>
    /// Audit: the PostgreSQL package's table for its own indexes, <c>PgImpact</c>, is internal,
    /// and its rows for an index are the same as the ones measured here: renames follow, an
    /// altered key leaves the index, a column of the condition whose type or collation changes has
    /// the index built again, a dropped column takes it, SQL written by hand is rebuilt around a
    /// rename and around such an alteration. They are written again, and so is the rule for SQL
    /// by hand.
    /// </remarks>
    protected override Impact ImpactOf(HnswDescriptor descriptor, BaseChange change)
    {
        var byHand = descriptor.Dependencies.Any(read => read is Dependency.WholeTable);

        return change switch
        {
            // PostgreSQL carries a rename into the index; SQL written by hand in the model goes
            // on saying the old name, so it is rebuilt around the rename, as PgImpact does.
            BaseChange.ColumnRenamed or BaseChange.TableRenamed or BaseChange.TableMoved
                => byHand ? new Impact.RebuildAround() : new Impact.Follows(),

            // PostgreSQL keeps a condition as it was parsed under the old column and puts a cast
            // around the column where its type becomes another: over text that becomes citext it
            // goes on comparing text, where a new database compares citext. Another collation is
            // the same. Neither concerns a default or the nullability.
            BaseChange.ColumnAltered altered when (altered.What & ReadAgain) != 0 && (byHand || Reads(descriptor, altered.Column, ColumnRole.Condition))
                => new Impact.RebuildAround(),

            // The server builds the index again under the altered key. A type the class does not
            // take is a finding of the target model, which is refused before this is asked.
            BaseChange.ColumnAltered altered when Reads(descriptor, altered.Column) || byHand => new Impact.Unaffected(),

            // The index goes with its key column and with a column of its condition, in silence.
            BaseChange.ColumnDropped dropped when Reads(descriptor, dropped.Column) => new Impact.Lost(),

            // A column that is not among what the index reads: SQL written by hand may read it, or
            // not. Rebuilt around, which is never an index that is another one without a word.
            BaseChange.ColumnAltered => new Impact.RebuildAround(),
            BaseChange.ColumnDropped => new Impact.RebuildAround(),

            BaseChange.TableDropped => new Impact.Lost(),
            BaseChange.TableRebuilt => new Impact.Lost(),

            // The one object the index needs is pgvector's extension, which Npgsql never drops.
            BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
        };

        // A change names the column as the source has it, as the descriptor does, also where the
        // migration renames it; and an index is on one table.
        static bool Reads(HnswDescriptor descriptor, Identifier column, ColumnRole? role = null)
            => descriptor.Dependencies.OfType<Dependency.Column>().Any(read => read.Name.Equals(column) && (role is null || read.Role == role));
    }

    private const ColumnAlteration ReadAgain = ColumnAlteration.Type | ColumnAlteration.Collation | ColumnAlteration.Other;

    // Nothing of the model as a whole: PostgreSQL keeps any number of indexes on a table.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<HnswIndex, HnswDescriptor> model) => [];

    // An index is a relation of its table's schema. The kind is the PostgreSQL package's own,
    // public for this (#200), so a native index or a PgIndex under the same name collides.
    protected override IEnumerable<NameClaim> Claims(HnswDescriptor descriptor)
        => [new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Name.Schema), descriptor.Name.Name)];

    /// <summary>
    /// The verifier's probe: each declared index read from the catalog and compared in what the
    /// catalog holds in columns of its own. Present only for what was compared in full.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Audit: the PostgreSQL package's reader (<c>PgCatalog</c>, <c>PgCatalogProbe</c>) is
    /// internal, and this is a reader of its own, for one key. It has none of what that reader
    /// learned: no savepoint inside the caller's transaction (<c>PgSession</c>,
    /// <c>PgSavepoint</c>), so a statement that fails there ends the caller's transaction; the
    /// server's JIT is left as it is (<c>PgCatalog.UnderItsOwnSettings</c>); a 42501 is thrown, not
    /// reported as unverifiable.
    /// </para>
    /// <para>
    /// Audit: a condition is text in the catalog, written by the server in its own form, and the
    /// PostgreSQL package compares it through a shadow of the table (<c>PgShadow</c>, internal).
    /// Without one an index with a condition is <see cref="CatalogFinding.Unverifiable" />, never
    /// <see cref="CatalogFinding.Present" />.
    /// </para>
    /// <para>
    /// Audit: a storage parameter is compared as a decimal number. The server reads <c>m=010</c>
    /// as 8 (<c>PgStorageParameters</c>, internal, has the rules), so an index built with it and
    /// declared with 10 is called present: <c>HnswLiveTests</c> holds that as a record.
    /// </para>
    /// </remarks>
    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        var connection = (NpgsqlConnection)context.Connection;
        List<CatalogFinding> findings = [];

        foreach (var descriptor in objects.Cast<HnswDescriptor>())
            findings.Add(Compare(descriptor, await ReadAsync(connection, (NpgsqlTransaction?)context.Transaction, descriptor, cancellationToken).ConfigureAwait(false)));

        return findings;
    }

    private sealed record Found(
        string Table, string TableSchema, string Method, int Columns, bool HasExpressions, string? Column,
        string? OpClass, bool OpClassVisible, string[] Options, bool IsValid, bool IsUnique, bool HasCondition);

    // Every name the statement uses carries pg_catalog: a temporary table or a function ahead
    // on the search path is not read in the catalog's place (#292).
    private const string Query =
        """
        SELECT t.relname::text, tn.nspname::text, am.amname::text, x.indnatts::int, x.indexprs IS NOT NULL,
               (SELECT a.attname::text FROM pg_catalog.pg_attribute a WHERE a.attrelid = x.indrelid AND a.attnum = x.indkey[0]),
               oc.opcname::text, COALESCE(pg_catalog.pg_opclass_is_visible(oc.oid), false),
               COALESCE(i.reloptions, '{}'::text[]), x.indisvalid, x.indisunique, x.indpred IS NOT NULL
        FROM pg_catalog.pg_class i
        JOIN pg_catalog.pg_namespace n ON n.oid = i.relnamespace
        JOIN pg_catalog.pg_index x ON x.indexrelid = i.oid
        JOIN pg_catalog.pg_class t ON t.oid = x.indrelid
        JOIN pg_catalog.pg_namespace tn ON tn.oid = t.relnamespace
        JOIN pg_catalog.pg_am am ON am.oid = i.relam
        LEFT JOIN pg_catalog.pg_opclass oc ON oc.oid = x.indclass[0]
        WHERE i.relname = @name
          AND CASE WHEN @schema::text IS NULL THEN pg_catalog.pg_table_is_visible(i.oid) ELSE n.nspname = @schema::text END
        """;

    private static async Task<Found?> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, HnswDescriptor descriptor, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(Query, connection, transaction);
        command.Parameters.AddWithValue("name", descriptor.Name.Name.Name);
        command.Parameters.AddWithValue("schema", (object?)descriptor.Name.Schema?.Name ?? DBNull.Value);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) return null;

        return new Found(
            reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetBoolean(4),
            reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6), reader.GetBoolean(7),
            reader.GetFieldValue<string[]>(8), reader.GetBoolean(9), reader.GetBoolean(10), reader.GetBoolean(11));
    }

    private static CatalogFinding Compare(HnswDescriptor declared, Found? found)
    {
        if (found is null) return new CatalogFinding.Missing();

        List<CatalogDifference> differences = [];
        void Differs(string part, string expected, string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.Ordinal)) differences.Add(new CatalogDifference(part, expected, actual));
        }

        // The table: by name, and by schema where the declaration names one. A table without a
        // schema is the one the session's search path finds, which is where the index was looked for.
        Differs("table", declared.Table.Name.Name, found.Table);
        if (declared.Table.Schema is { } schema) Differs("schema", schema.Name, found.TableSchema);

        Differs("access method", "hnsw", found.Method);
        Differs("unique", "False", found.IsUnique.ToString());
        Differs("valid", "True", found.IsValid.ToString());

        var key = found.Columns != 1 ? $"{found.Columns} columns" : found.HasExpressions ? "an expression" : found.Column ?? "none";
        Differs("key", declared.Column.Name, key);

        // A class the search path does not find under its name is another class of that name.
        Differs("operator class", declared.OpClass.Name, found.OpClassVisible ? found.OpClass ?? "none" : $"{found.OpClass} (not on the search path)");

        var options = found.Options.Select(option => option.Split('=', 2)).ToDictionary(pair => pair[0], pair => pair.Length > 1 ? pair[1] : "");
        Differs("m", Stated(declared.M), Read(options, "m"));
        Differs("ef_construction", Stated(declared.EfConstruction), Read(options, "ef_construction"));
        var others = options.Keys.Except(["m", "ef_construction"]).Order().ToList();
        if (others.Count > 0) differences.Add(new CatalogDifference("storage parameters", "m and ef_construction", string.Join(", ", others)));

        Differs("condition", declared.Where.IsEmpty ? "none" : "a condition", found.HasCondition ? "a condition" : "none");

        if (differences.Count > 0) return new CatalogFinding.Different([.. differences]);

        // Both have a condition: nothing here reads the server's text of it as the declaration's.
        return found.HasCondition
            ? new CatalogFinding.Unverifiable("its condition: the catalog holds the server's text of it, and this probe has no shadow of the table to compare it with")
            : new CatalogFinding.Present();

        static string Stated(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "not stated";

        // As a decimal number: see the remarks on ProbeAsync for what that misses.
        static string Read(Dictionary<string, string> options, string name)
            => !options.TryGetValue(name, out var text) ? "not stated"
               : int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number.ToString(CultureInfo.InvariantCulture)
               : text;
    }
}
