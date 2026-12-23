namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>One element of an exclusion constraint.</summary>
/// <param name="Target">The column, or the expression without parentheses of its own.</param>
/// <param name="Operator">The operator no two rows may answer true to.</param>
/// <param name="CollationInTheModel">The collation the element's column states in the model, or null. Not compared: it is no part of what is created, and the verifier holds the constraint to it (#594).</param>
internal sealed record PgExclusionElement(SqlFragment Target, SqlOperator Operator, Operational<SqlName?> CollationInTheModel);

/// <summary>An exclusion constraint as the database holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The constraint's name. Without a schema: a constraint is named within its table.</param>
/// <param name="Method">The access method of the backing index.</param>
/// <param name="Elements">Each element: its column or expression, and its operator.</param>
/// <param name="Where">The condition, or the empty fragment.</param>
/// <param name="Deferral">When it is checked.</param>
/// <param name="Extension">
/// The extension the constraint cannot be created without, or null. Not compared: it says how the
/// constraint comes to be, and a constraint that is there needs nothing done for it.
/// </param>
internal sealed record PgExclusionDescriptor(
    TableRef Table,
    QualifiedName Name,
    SqlName Method,
    ValueList<PgExclusionElement> Elements,
    SqlFragment Where,
    Deferral Deferral,
    Operational<BaseObject?> Extension) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
    [
        .. ElementReads.Concat(Where.Dependencies).Distinct(),
        .. Extension.Value is { } extension ? new Dependency[] { new Dependency.OnBaseObject(extension) } : [],
    ];

    /// <summary>What the elements read, apart from the condition.</summary>
    public IEnumerable<Dependency> ElementReads => Elements.SelectMany(element => element.Target.Dependencies);

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="PgExclusion" />: a plain <c>ADD CONSTRAINT … EXCLUDE</c>, a drop that names
/// the constraint, a rename in place. And reads the catalog for one, for the verifier.
/// </summary>
internal sealed class PgExclusionContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<PgExclusion, PgExclusionDescriptor>(dependencies), ICatalogProbe
{
    public Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
        => PgCatalogProbe.ExclusionsAsync(
            [.. objects.Cast<PgExclusionDescriptor>()],
            context,
            constraint => context.Statements(sql => Create(constraint with { Table = PgShadow.Of(constraint.Table, sql.Dialect) }, sql)),
            cancellationToken);

    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 20);

    protected override PgExclusionDescriptor Resolve(PgExclusion declaration, TableResolver resolver)
    {
        var sql = resolver.Sql;
        var elements = declaration.ElementList;

        // The keys as the resolver returns them, before anything is written around them: a default
        // name is built from what each one carries for it, which is not its SQL.
        var keys = elements
            .Select(element => element.Target switch
            {
                KeyTarget.Column column     => resolver.Column(column.Path),
                KeyTarget.Template template => resolver.Template(template.Sql),
            })
            .ToList();

        var name = resolver.Name(declaration.Name, "EX", keys);

        // Said of the first element, which is in the statement that creates the constraint (#545).
        keys = keys.With(PgJsonMembers.NotImmutable(
            resolver,
            [.. elements.SelectMany(element => PgJsonMembers.PathsOf(element.Target)), .. declaration.Where is { } condition ? PgJsonMembers.PathsOf(condition.Template) : []],
            PgStrings.TheConstraint(name.Name)));

        return new PgExclusionDescriptor(
            resolver.Table,
            new QualifiedName(null, name),
            resolver.Dialect.Name(declaration.Kind),
            [.. elements.Select((element, index) => new PgExclusionElement(keys[index], resolver.Dialect.Operator(element.Operator.Token),
                new Operational<SqlName?>(PgCollations.OfItsColumn(element.Target, keys[index], resolver))))],
            // The resolver says how an element reads its columns, by itself or in an expression. The
            // condition's columns are read as a condition, which PostgreSQL treats as its own case
            // when one of them goes.
            declaration.Where is { } where ? resolver.Template(where.Template).As(ColumnRole.Condition) : SqlFragment.Empty,
            declaration.Deferral,
            new Operational<BaseObject?>(NeedsBtreeGist(declaration, resolver) ? BtreeGistOf(resolver.Dialect) : null));
    }

    internal const string BtreeGist = "btree_gist";

    internal static BaseObject BtreeGistOf(ISchemaDialect dialect) => new(PgBaseObjectKinds.Extension, new SchemaScope.Database(), dialect.Identifier(BtreeGist));

    // 5.x's rule, unchanged. Under GiST every element needs a default GiST operator class for its
    // type, whatever its operator. A scalar has one only through btree_gist, and without it
    // PostgreSQL refuses the constraint: "data type integer has no default operator class for
    // access method gist". A column is judged by its store type. An expression's type is not known
    // here, so it counts when it is compared with an operator B-tree has.
    private static bool NeedsBtreeGist(PgExclusion declaration, TableResolver resolver)
        => declaration is PgExclusion.Gist gist
           && gist.Elements.Any(element => element.Target switch
           {
               KeyTarget.Column column => !HasGistOperatorClass(resolver.StoreType(column.Path)),
               KeyTarget.Template      => BtreeOperators.Contains(element.Operator.Token),
           });

    private static readonly HashSet<string> BtreeOperators = ["=", "<>", "!=", "<", "<=", ">", ">="];

    // The types with a default GiST operator class of their own: the geometric and text-search
    // types of the core, and the types of the extensions that bring one. Ranges and multiranges
    // are told by their names' ending.
    private static readonly HashSet<string> GistTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "box", "circle", "point", "polygon", "tsvector", "tsquery",
        "geometry", "geography", "box2d", "box3d", "ltree", "cube", "hstore", "seg",
    };

    internal static bool HasGistOperatorClass(string storeType)
    {
        var parenthesis = storeType.IndexOf('(');
        var type = (parenthesis < 0 ? storeType : storeType[..parenthesis]).Trim();

        // An array, of ranges too, ends in "[]" and is in neither set: no array has such a class.
        return type.EndsWith("range", StringComparison.OrdinalIgnoreCase) || GistTypes.Contains(type);
    }

    // No DROP CONSTRAINT IF EXISTS in front, as 5.x wrote it to adopt a constraint that was there
    // already: that is how a constraint of the same name was replaced without a word. A name that
    // is taken fails here (42P07: the constraint's index is a relation of that name).
    protected override void Create(PgExclusionDescriptor descriptor, SchemaSql sql)
    {
        var where = descriptor.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE ({descriptor.Where})");
        var deferral = descriptor.Deferral switch
        {
            { IsInitiallyDeferred: true } => sql.Fragment($" DEFERRABLE INITIALLY DEFERRED"),
            { IsDeferrable: true }        => sql.Fragment($" DEFERRABLE"),
            _                             => SqlFragment.Empty,
        };

        sql.Statement(
            $"ALTER TABLE {descriptor.Table} ADD CONSTRAINT {descriptor.Name.Name} EXCLUDE USING {descriptor.Method} ({sql.List(descriptor.Elements.Select(element => Written(element, sql)))}){where}{deferral}");
    }

    // A column bare, everything else in parentheses: a member of a JSON document is a path in
    // the declaration and an expression here.
    private static SqlFragment Written(PgExclusionElement element, SchemaSql sql)
        => element.Target.IsColumn ? sql.Fragment($"{element.Target} WITH {element.Operator}") : sql.Fragment($"({element.Target}) WITH {element.Operator}");

    // A constraint is named within its table, so it is the table that carries the schema. The
    // backing index goes with the constraint.
    protected override void Drop(PgExclusionDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"ALTER TABLE {descriptor.Table} DROP CONSTRAINT {descriptor.Name.Name}");

    // PostgreSQL can rename an exclusion constraint, which renames its index with it, and can change
    // nothing else about one: ALTER CONSTRAINT is for foreign keys.
    protected override SchemaChange Plan(PgExclusionDescriptor from, PgExclusionDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER TABLE {to.Table} RENAME CONSTRAINT {from.Name.Name} TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }

    // As measured on PostgreSQL 16 and 18 (design/schemakit-core-plan.md, section 3.7; spikes/E.ImpactTable).
    // What PostgreSQL does is the package's one table's to say, not this contributor's.
    protected override Impact ImpactOf(PgExclusionDescriptor descriptor, BaseChange change)
        => PgImpact.Of(PgObjectKind.ExclusionConstraint, descriptor.Dependencies, change);

    // A line break inside a quote of the statement (#514), as for an index. PostgreSQL holds an
    // exclusion constraint within its own table, and a name it takes twice is the kernel's to find.
    // And what it takes no constraint of for a column's type or for a column that is not stored (#560).
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<PgExclusion, PgExclusionDescriptor> model)
        => model.Objects.SelectMany(item => PgLineBreaks.Findings(item.Table!, item.Description, PartsOf(item.Declaration, item.Descriptor))
            .Concat(PgKeyTypes.OfAConstraint(item.Table!, item.Description, ComparedByEquality(item.Declaration, item.Descriptor)))
            .Concat(PgKeyTypes.VirtualColumns(item.Table!, item.Description, item.Descriptor.Dependencies)));

    private static IEnumerable<PgStatedKey> ComparedByEquality(PgExclusion declaration, PgExclusionDescriptor constraint)
        => declaration.ElementList.Zip(constraint.Elements)
            .Where(element => element.Second.Operator.Token == "=")
            .Select(element => new PgStatedKey(element.First.Target, element.Second.Target, NamesAClass: false, Collation: null));

    private static IEnumerable<PgPart> PartsOf(PgExclusion declaration, PgExclusionDescriptor constraint) =>
    [
        new("name", declaration.Name ?? "", IsName: true),
        PgPart.Of("table", constraint.Table.Name),
        PgPart.Of("table's schema", constraint.Table.Schema),
        .. constraint.Elements.Select(element => PgPart.Sql("element", element.Target)),
        PgPart.Sql("condition", constraint.Where),
    ];

    // A constraint's name is unique within its table, and its backing index is a relation, whose
    // name is unique within the schema.
    protected override IEnumerable<NameClaim> Claims(PgExclusionDescriptor descriptor) =>
    [
        new NameClaim(PgNameKinds.Constraint, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name),
        new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Table.Schema), descriptor.Name.Name),
    ];
}
