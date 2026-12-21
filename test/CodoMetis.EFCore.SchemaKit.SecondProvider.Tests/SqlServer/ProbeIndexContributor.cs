using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;

/// <summary>
/// A filter that reads a computed column, which SQL Server refuses (Msg 10609): a finding of the
/// model as a whole, of a package's own kind, derived through the protected constructor of
/// <see cref="SchemaDiagnostic" /> with an id outside SchemaKit's ranges.
/// </summary>
/// <param name="Index">The index, as the kernel describes it.</param>
/// <param name="Table">Its table.</param>
/// <param name="Column">The computed column its filter reads.</param>
internal sealed record ProbeFilterOnAComputedColumn(string Index, string Table, string Column) : SchemaDiagnostic(ProbeFilterOnAComputedColumn.DiagnosticId)
{
    public const string DiagnosticId = "PROBE1001";

    public override string Message
        => $"{Id}: the filter of {Index} reads the column '{Column}' of '{Table}', which is computed, and SQL Server takes none in a filter (Msg 10609).";

    public override IReadOnlyDictionary<string, string> Details => new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["index"] = Index,
        ["table"] = Table,
        ["column"] = Column,
    };
}

/// <summary>A nonclustered index as SQL Server holds it.</summary>
/// <param name="Table">The table.</param>
/// <param name="Name">The index's name. Without a schema: SQL Server names an index within its table.</param>
/// <param name="IsUnique">Whether no two rows the index covers may share a key.</param>
/// <param name="Keys">The key columns, delimited.</param>
/// <param name="Include">The included columns, delimited.</param>
/// <param name="Where">The filter, or the empty fragment.</param>
internal sealed record ProbeIndexDescriptor(
    TableRef Table,
    QualifiedName Name,
    bool IsUnique,
    ValueList<SqlFragment> Keys,
    ValueList<SqlFragment> Include,
    SqlFragment Where) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies =>
        [.. Keys.Concat(Include).Append(Where).SelectMany(part => part.Dependencies).Distinct()];

    /// <summary>
    /// Whether the filter reads the column, which the dependency says by its role (issue 117).
    /// SQL without a placeholder is taken to read every column.
    /// </summary>
    /// <remarks>
    /// By the column's name alone. A <see cref="BaseChange" /> names its table as the target model
    /// has it and this descriptor names it as the source has it, so after a rename of the table in
    /// the same migration <c>new Dependency.Column(change.Table, change.From)</c> is in no list of
    /// this descriptor. The kernel carries the names forward before it asks; a contributor has
    /// nothing to do that with (<c>SqlServerIndexLiveTests.Renaming_the_table_and_a_column_the_filter_reads</c>).
    /// </remarks>
    public bool FilterReads(Identifier column) => Dependencies.Any(read => read switch
    {
        Dependency.Column named => named.Role == ColumnRole.Condition && named.Name.Equals(column),
        Dependency.WholeTable   => true,
        _                       => false,
    });

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// Renders <see cref="ProbeIndex" />: <c>CREATE NONCLUSTERED INDEX</c>, <c>DROP INDEX … ON</c>, a
/// rename through <c>sp_rename</c>.
/// </summary>
internal sealed class ProbeIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<ProbeIndex, ProbeIndexDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    /// <summary>
    /// For the tests that break a rule to show its test failing: an answer in place of this
    /// contributor's own, or null to leave it.
    /// </summary>
    public Func<ProbeIndexDescriptor, BaseChange, Impact?>? ImpactOverride { get; set; }

    /// <summary>For the same: the create written as the statement it is, not through <c>EXEC</c>.</summary>
    public bool CreateAsAPlainStatement { get; set; }

    /// <summary>
    /// For the tests of the dialect's answers alone: the namespaces this index's name is claimed
    /// in, in place of its own. No index is an object of the schema, and this contributor has no
    /// other object, so one stands in for an object that is when the dialect's claims for EF
    /// Core's tables, constraints and sequences are compared with something.
    /// </summary>
    public Func<ProbeIndexDescriptor, IEnumerable<NameClaim>>? ClaimedAs { get; set; }

    /// <summary>Every descriptor this contributor resolved, in order: what the kernel compares.</summary>
    public List<ProbeIndexDescriptor> Resolved { get; } = [];

    protected override ProbeIndexDescriptor Resolve(ProbeIndex declaration, TableResolver resolver)
    {
        var keys = declaration.Keys.Select(resolver.Column).ToList();

        var descriptor = new ProbeIndexDescriptor(
            resolver.Table,
            new QualifiedName(null, resolver.Name(declaration.Name, "IX", keys)),
            declaration.IsUnique,
            [.. keys],
            [.. declaration.Include.Select(column => resolver.Column(column).As(ColumnRole.Included))],
            declaration.Where is { } where ? resolver.Template(where.Template).As(ColumnRole.Condition) : SqlFragment.Empty);

        Resolved.Add(descriptor);
        return descriptor;
    }

    protected override void Create(ProbeIndexDescriptor descriptor, SchemaSql sql)
    {
        var unique = descriptor.IsUnique ? sql.Fragment($"UNIQUE ") : SqlFragment.Empty;
        var include = descriptor.Include.Count > 0 ? sql.Fragment($" INCLUDE ({sql.List(descriptor.Include)})") : SqlFragment.Empty;
        var where = descriptor.Where.IsEmpty ? SqlFragment.Empty : sql.Fragment($" WHERE {descriptor.Where}");
        var create = sql.Fragment(
            $"CREATE {unique}NONCLUSTERED INDEX {descriptor.Name.Name} ON {descriptor.Table} ({sql.List(descriptor.Keys)}){include}{where}");

        if (descriptor.Where.IsEmpty || CreateAsAPlainStatement)
        {
            sql.Statement($"{create}");
            return;
        }

        // EF Core writes a migration into a script as one batch, and SQL Server binds the columns
        // of a filter when it compiles the batch, before any statement of it has run. After a
        // rename of the filter's column in the same migration the batch does not compile
        // (Msg 207), and in an idempotent script neither does the batch of a migration that is
        // skipped, on a database a later migration took the column from. Inside EXEC the
        // statement is compiled when it runs. EF Core writes its own filtered index that way in
        // an idempotent script, and in no other (SqlServerScriptLiveTests).
        //
        // Audit: a statement is rendered where the migration is scaffolded, which is before
        // anyone has said whether it is applied by commands or as a script, so this has to be
        // written always. The constant is the contract's since issue 156, written by the
        // dialect: the way to it was the text "for messages and tests" and the provider's
        // literal, a CONCAT for a condition with a line break, which EXEC refuses (Msg 102).
        sql.Statement($"EXEC({sql.StatementConstant(create)})");
    }

    // No IF EXISTS: an index that is gone already is a database that differs from the snapshot.
    protected override void Drop(ProbeIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name.Name} ON {descriptor.Table}");

    protected override SchemaChange Plan(ProbeIndexDescriptor from, ProbeIndexDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        // SQL Server renames an index through a procedure and has no statement for it. The first
        // argument is a string that holds the index's qualified, delimited name; the second is the
        // new name as it is, since N'[IX_new]' would name the index with its brackets. Both
        // descriptors name the table as it is by then: the kernel hands this method the source
        // as EF Core's operations leave it.
        //
        // Audit: the same way round as in Create, from SQL to a literal through ToString().
        var index = sql.Fragment($"{to.Table}.{from.Name.Name}");
        sql.Statement($"EXEC sp_rename {sql.Literal(index.ToString())}, {sql.Literal(to.Name.Name.Name)}, N'INDEX'");
        return new SchemaChange.InPlace();
    }

    // As measured on SQL Server 2022: design/schemakit-core-plan.md, section 3.7, and
    // SqlServerIndexLiveTests, which holds the server's refusal for each row that is not "follows".
    protected override Impact ImpactOf(ProbeIndexDescriptor descriptor, BaseChange change)
    {
        if (ImpactOverride?.Invoke(descriptor, change) is { } forced) return forced;

        return change switch
        {
            // sp_rename of a column is refused while a filter reads it (Msg 5074, Msg 4922); an
            // index follows the rename of a key and of an included column.
            BaseChange.ColumnRenamed renamed => descriptor.FilterReads(renamed.From) ? new Impact.RebuildAround() : new Impact.Follows(),

            // A change of type is refused under any index that reads the column (Msg 5074), and
            // so is a column that has to be there from now on (issue 402). One that may be null
            // from now on is taken, and a default is a constraint of its own, for which EF Core
            // writes no ALTER COLUMN: the change says what was altered (issue 117), and for those
            // two the index stays, unless its filter reads the column.
            BaseChange.ColumnAltered altered
                => (altered.What & ~(ColumnAlteration.BecomesNullable | ColumnAlteration.Default)) == 0 && !descriptor.FilterReads(altered.Column)
                    ? new Impact.Unaffected()
                    : new Impact.RebuildAround(),

            // Refused while the index is there (Msg 5074, Msg 4922), in whatever way it reads the
            // column. PostgreSQL drops an index with its column in silence; that answer is Lost.
            BaseChange.ColumnDropped => new Impact.RebuildAround(),

            BaseChange.TableRenamed => new Impact.Follows(),
            BaseChange.TableMoved   => new Impact.Follows(),
            BaseChange.TableDropped => new Impact.Lost(),

            // Not something SQL Server's provider does.
            BaseChange.TableRebuilt => new Impact.Lost(),

            // The index needs no object but its table and its columns.
            BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
        };
    }

    // SQL Server takes no computed column in the filter of an index, persisted or not
    // (Msg 10609), and the resolver does not say that a column is computed: the relational model
    // does, which the kernel hands the check with the table each index landed on. Read through
    // the public contract alone, by the column's name the filter's fragment records. The finding
    // is a kind of this assembly's own, with an id of a range that is not SchemaKit's.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<ProbeIndex, ProbeIndexDescriptor> model)
    {
        foreach (var item in model.Objects)
        {
            if (item.Table is not { } table) continue;

            foreach (var read in item.Descriptor.Where.Dependencies.OfType<Dependency.Column>())
            {
                if (table.FindColumn(read.Name.Name) is { ComputedColumnSql: not null })
                    yield return new ProbeFilterOnAComputedColumn(item.Description, table.Name, read.Name.Name);
            }
        }
    }

    // An index is named within its table: the kernel's own kind for an index, which SQL Server's
    // dialect keeps. Whether two names are one is the dialect's to say, and no claim says it
    // (#396): SQL Server compares by the database's collation, which nothing here knows.
    protected override IEnumerable<NameClaim> Claims(ProbeIndexDescriptor descriptor)
        => ClaimedAs?.Invoke(descriptor) ?? [new NameClaim(DefaultNameKinds.Index, new SchemaScope.Table(descriptor.Table), descriptor.Name.Name)];
}
