using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Legacy.Internal;

/// <summary>
/// A temporal constraint <c>EFCore.ComplexIndexes.PostgreSQL</c> 5.x declared with
/// <c>HasTemporalConstraint</c>: <c>UNIQUE (key…, period WITHOUT OVERLAPS)</c>, as its snapshot
/// holds it. Made by <see cref="ComplexIndexes5xTemporalReader" /> alone, and by nothing a
/// consumer can call (#18).
/// </summary>
/// <remarks>
/// <para>
/// It is no kind of object a model declares. SchemaKit has no temporal constraint of its own: the
/// way on is Npgsql's <c>WithoutOverlaps()</c> on a key, or a <see cref="PgExclusion" /> for a
/// period that has to change. So a model never holds one, no annotation is ever written with
/// this owner, and its stored form is written for the key the planner compares by and read by
/// nobody. The type is internal, which keeps it so: a declaration needs an instance, and only the
/// reader makes one.
/// </para>
/// <para>
/// What it is for: read out of a 5.x snapshot it is an object the model does not declare, so the
/// first migration after the move drops it before EF Core's operations, and EF Core creates the
/// key that replaces it under the same name. Down creates it again as 5.x wrote it, after EF
/// Core has dropped its key. The decision is the maintainer's of 2026-12-21, on #18: one
/// documented migration, and nothing that takes an operation of EF Core's out of a diff.
/// </para>
/// </remarks>
/// <param name="Keys">The key properties' paths, in their order.</param>
/// <param name="Period">The path of the range property written last, with <c>WITHOUT OVERLAPS</c>.</param>
internal sealed record ComplexIndexes5xTemporalConstraint(ValueList<string> Keys, string Period) : IPostgresObject, ISchemaDeclaration<ComplexIndexes5xTemporalConstraint>
{
    /// <summary>Never written into a snapshot: see the remarks of the type.</summary>
    public static string OwnerId => "Pg.ComplexIndexes5x.Temporal";

    public string Owner => OwnerId;

    public string Kind => "unique";

    /// <summary>The name 5.x was given, or null for <c>AK_{table}_{keys}_{period}</c>.</summary>
    public string? Name { get; init; }

    public int Epoch => 1;

    public void Write(SchemaJsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Strings("keys", Keys);
        writer.String("period", Period);
    }

    public static ComplexIndexes5xTemporalConstraint Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(reader);
        return new ComplexIndexes5xTemporalConstraint(reader.Strings("keys"), reader.String("period")) { Name = header.Name };
    }
}

/// <summary>A temporal constraint of 5.x as the database holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The constraint's name, without a schema: a constraint is named within its table.</param>
/// <param name="Keys">The key columns, in their order.</param>
/// <param name="Period">The range column, written last with <c>WITHOUT OVERLAPS</c>.</param>
/// <param name="Extension">
/// <c>btree_gist</c> where a key column has no GiST operator class of its own, or null. Not
/// compared, as for an exclusion constraint.
/// </param>
internal sealed record ComplexIndexes5xTemporalDescriptor(
    TableRef Table,
    QualifiedName Name,
    ValueList<SqlFragment> Keys,
    SqlFragment Period,
    Operational<BaseObject?> Extension) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. Keys.Append(Period).SelectMany(column => column.Dependencies).Distinct(),
        .. Extension.Value is { } extension ? new Dependency[] { new Dependency.OnBaseObject(extension) } : [],
    ];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Drops a temporal constraint of 5.x, and creates it as 5.x's differ wrote it: a plain
/// <c>ADD CONSTRAINT … UNIQUE (…, period WITHOUT OVERLAPS)</c>. It has no probe: the verifier
/// reads the context's own model, which never holds one.
/// </summary>
internal sealed class ComplexIndexes5xTemporalContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<ComplexIndexes5xTemporalConstraint, ComplexIndexes5xTemporalDescriptor>(dependencies)
{
    // Where an exclusion constraint stands: on the table, after it, and with nothing of its own
    // that needs it. A temporal foreign key would, and a snapshot that holds one is refused.
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 30);

    protected override ComplexIndexes5xTemporalDescriptor Resolve(ComplexIndexes5xTemporalConstraint declaration, TableResolver resolver)
    {
        var keys = declaration.Keys.Select(resolver.Column).ToList();
        var period = resolver.Column(declaration.Period);

        // 5.x's default name is AK_{table}_{keys}_{period}, with each column's name: the rule of
        // the resolver's Name for columns. It is also the default name EF Core gives the
        // alternate key over the same columns, which is what makes the handover one migration.
        var name = resolver.Name(declaration.Name, "AK", [.. keys, period]);

        // 5.x's rule for an exclusion constraint, which it applied to a temporal one too: GiST
        // needs btree_gist for a scalar column.
        var needsBtreeGist = declaration.Keys.Any(key => !PgExclusionContributor.HasGistOperatorClass(resolver.StoreType(key)));

        return new ComplexIndexes5xTemporalDescriptor(
            resolver.Table,
            new QualifiedName(null, name),
            [.. keys],
            period,
            new Operational<BaseObject?>(needsBtreeGist ? PgExclusionContributor.BtreeGistOf(resolver.Dialect) : null));
    }

    // What 5.x wrote, clause for clause: the statement of its differ's BuildAddTemporalConstraintSql
    // in 5.6.0, with the names written by the dialect. Npgsql writes the same for a key
    // WithoutOverlaps() under the same name.
    protected override void Create(ComplexIndexes5xTemporalDescriptor descriptor, SchemaSql sql)
        => sql.Statement(
            $"ALTER TABLE {descriptor.Table} ADD CONSTRAINT {descriptor.Name.Name} UNIQUE ({sql.List([.. descriptor.Keys, sql.Fragment($"{descriptor.Period} WITHOUT OVERLAPS")])})");

    // The constraint is named within its table; its index goes with it.
    protected override void Drop(ComplexIndexes5xTemporalDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"ALTER TABLE {descriptor.Table} DROP CONSTRAINT {descriptor.Name.Name}");

    // No model declares one, so nothing is ever paired with it: it is dropped or created.
    protected override SchemaChange Plan(ComplexIndexes5xTemporalDescriptor from, ComplexIndexes5xTemporalDescriptor to, SchemaSql sql)
        => new SchemaChange.Rebuild();

    // Asked of it on the source side of a diff, where it is dropped ahead of EF Core's operations
    // whatever the answer, unless the answer is that it is lost with one of them: then the
    // database drops it, as it does an exclusion constraint whose element column goes. Its index
    // is GiST's, as an exclusion constraint's is, and the package's table for that kind answers.
    protected override Impact ImpactOf(ComplexIndexes5xTemporalDescriptor descriptor, BaseChange change)
        => PgImpact.Of(PgObjectKind.ExclusionConstraint, descriptor.Dependencies, change);

    // The context's own model never holds one.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<ComplexIndexes5xTemporalConstraint, ComplexIndexes5xTemporalDescriptor> model) => [];

    // As an exclusion constraint: a name within its table, and its index a relation of the schema.
    protected override IEnumerable<NameClaim> Claims(ComplexIndexes5xTemporalDescriptor descriptor) =>
    [
        new NameClaim(PgNameKinds.Constraint, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name),
        new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Table.Schema), descriptor.Name.Name),
    ];
}
