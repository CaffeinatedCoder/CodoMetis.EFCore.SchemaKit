using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

// A contributor as a package outside SchemaKit would write it, against the public contract alone:
// its own closed declaration union with its codec, its descriptor, its contributor. The tests of
// the contract and of the declaration store are about the kernel, and this is what they hand it.

public sealed record GuardKey(string Column, bool Descending = false);

public sealed record GuardFilter(string Template);

/// <summary>
/// The declaration union. It has one of each thing the stored form has to carry: a list of
/// objects, a boolean whose default is not <c>false</c>, a list of strings, an optional number, an
/// optional nested object, and an operational flag.
/// </summary>
public closed record TestGuard : ISchemaDeclaration<TestGuard>
{
    public static string OwnerId => "Test.Guard";

    public string Owner => OwnerId;

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public string Kind => this switch
    {
        Unique  => "unique",
        Trigger => "trigger",
    };

    public void Write(SchemaJsonWriter writer)
    {
        _ = this switch
        {
            Unique u  => WriteUnique(writer, u),
            Trigger t => WriteTrigger(writer, t),
        };
    }

    public static TestGuard Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => header.Kind switch
    {
        "unique" => new Unique(reader.Array("keys", key => new GuardKey(key.String("column"), key.Boolean("descending"))))
        {
            Name = header.Name,
            Epoch = header.Epoch,
            NullsDistinct = reader.Boolean("nullsDistinct"),
            Include = reader.Strings("include"),
            FillFactor = reader.OptionalInt32("fillFactor"),
            Where = reader.OptionalObject("where", filter => new GuardFilter(filter.String("template"))),
            Concurrently = reader.Boolean("concurrently"),
        },
        "trigger" => new Trigger(reader.String("column")) { Name = header.Name, Epoch = header.Epoch, Calls = reader.OptionalString("calls") },
        var kind  => throw new InvalidOperationException($"Test.Guard has no kind '{kind}'."),
    };

    private static bool WriteUnique(SchemaJsonWriter writer, Unique unique)
    {
        writer.Array("keys", unique.Keys, (key, value) =>
        {
            key.String("column", value.Column);
            key.Boolean("descending", value.Descending);
        });
        writer.Boolean("nullsDistinct", unique.NullsDistinct);
        writer.Strings("include", unique.Include);
        writer.OptionalInt32("fillFactor", unique.FillFactor);
        writer.OptionalObject("where", unique.Where, (filter, value) => filter.String("template", value.Template));
        writer.Operational.Boolean("concurrently", unique.Concurrently);
        return true;
    }

    private static bool WriteTrigger(SchemaJsonWriter writer, Trigger trigger)
    {
        writer.String("column", trigger.Column);
        writer.OptionalString("calls", trigger.Calls);
        return true;
    }

    public sealed record Unique(ValueList<GuardKey> Keys) : TestGuard
    {
        /// <summary>True by default, as in PostgreSQL: the value a writer that omitted defaults would lose.</summary>
        public bool NullsDistinct { get; init; } = true;

        public ValueList<string> Include { get; init; } = [];

        public int? FillFactor { get; init; }

        public GuardFilter? Where { get; init; }

        /// <summary>Operational: how the index is built, not what it is.</summary>
        public bool Concurrently { get; init; }
    }

    public sealed record Trigger(string Column) : TestGuard
    {
        /// <summary>
        /// The routine of the model the trigger calls, <c>name</c> or <c>schema.name</c>, or null.
        /// An object of a table that needs one of the model (#445).
        /// </summary>
        public string? Calls { get; init; }
    }
}

/// <summary>A second union, with an owner and a contributor of its own.</summary>
public sealed record LooseGuard(string Column) : ISchemaDeclaration<LooseGuard>
{
    public static string OwnerId => "Test.Loose";

    public string Owner => OwnerId;

    public string Kind => "loose";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.String("column", Column);

    public static LooseGuard Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("column")) { Name = header.Name, Epoch = header.Epoch };
}

public sealed record TestGuardDescriptor(
    TableRef Table,
    QualifiedName Name,
    ValueList<Identifier> Columns,
    bool IsTrigger,
    Operational<bool> Concurrently,
    QualifiedName? Calls = null) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies
        => [.. Columns.Select(Dependency (column) => new Dependency.Column(Table, column)),
            .. Calls is { } routine ? [new Dependency.SchemaObject(TestRoutine.OwnerId, new SchemaScope.Schema(routine.Schema), routine)] : Array.Empty<Dependency>()];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class TestGuardContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<TestGuard, TestGuardDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    /// <summary>What the next <see cref="Plan" /> answers in place of its own judgement, for the tests of the base class.</summary>
    public Func<SchemaSql, SchemaChange>? PlanOverride { get; set; }

    /// <summary>True to write every statement with the transaction suppressed, for the tests of what such a statement says of itself.</summary>
    public bool OutsideTransaction { get; set; }

    /// <summary>The same for <see cref="ImpactOf" />.</summary>
    public Func<BaseChange, Impact>? ImpactOverride { get; set; }

    /// <summary>What <see cref="OrderOf" /> answers in place of the default, for the tests of a contributor's own order.</summary>
    public Func<TestGuardDescriptor, int>? OrderOverride { get; set; }

    protected override int OrderOf(TestGuardDescriptor descriptor) => OrderOverride?.Invoke(descriptor) ?? base.OrderOf(descriptor);

    /// <summary>Every change <see cref="ImpactOf" /> was asked about, in order.</summary>
    public List<BaseChange> Asked { get; } = [];

    protected override TestGuardDescriptor Resolve(TestGuard declaration, TableResolver resolver) => declaration switch
    {
        TestGuard.Unique unique => new(
            resolver.Table,
            // A stated name goes through the resolver, which knows which table's object this is; the
            // default is this sample's own and names no table.
            resolver.Table.Qualify(unique.Name is { } stated ? resolver.Name(stated, "UX", []) : resolver.Dialect.Identifier($"ux_{string.Join("_", unique.Keys.Select(k => k.Column))}")),
            [.. unique.Keys.Select(k => SampleColumns.Of(resolver, k.Column))],
            IsTrigger: false,
            new Operational<bool>(unique.Concurrently)),
        TestGuard.Trigger trigger => new(
            resolver.Table,
            new QualifiedName(null, trigger.Name is { } named ? resolver.Name(named, "TR", []) : resolver.Dialect.Identifier($"tr_{trigger.Column}")),
            [SampleColumns.Of(resolver, trigger.Column)],
            IsTrigger: true,
            new Operational<bool>(false),
            trigger.Calls is { } routine ? SampleNames.Qualified(routine, resolver) : null),
    };

    /// <summary>A finding that is attached to every column of a create, as a package says what is against a part of its statement.</summary>
    public SchemaDiagnostic? AgainstAColumn { get; set; }

    /// <summary>Whether a create says something of its columns in a second statement too.</summary>
    public bool InTwoStatements { get; set; }

    /// <summary>A finding on a fragment the create composes and does not write.</summary>
    public SchemaDiagnostic? AgainstWhatIsLeftOut { get; set; }

    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql)
    {
        if (AgainstWhatIsLeftOut is { } against) _ = sql.Fragment($" COLLATE {sql.Dialect.Collation("C")}").WithFinding(against);

        var columns = sql.List(descriptor.Columns.Select(column => AgainstAColumn is { } finding ? sql.Fragment($"{column}").WithFinding(finding) : sql.Fragment($"{column}")));
        if (descriptor.IsTrigger)
            sql.Statement($"CREATE TRIGGER {descriptor.Name.Name} ON {descriptor.Table} ({columns})", suppressTransaction: OutsideTransaction);
        else
            sql.Statement($"CREATE UNIQUE INDEX {descriptor.Name.Name} ON {descriptor.Table} ({columns})", suppressTransaction: OutsideTransaction);

        if (InTwoStatements) sql.Statement($"ANALYZE {descriptor.Table} ({columns})");
    }

    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql)
    {
        if (descriptor.IsTrigger)
            sql.Statement($"DROP TRIGGER {descriptor.Name.Name} ON {descriptor.Table}", suppressTransaction: OutsideTransaction);
        else
            sql.Statement($"DROP INDEX {descriptor.Name}", suppressTransaction: OutsideTransaction);
    }

    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql)
    {
        if (PlanOverride is not null) return PlanOverride(sql);
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER INDEX {from.Name} RENAME TO {to.Name.Name}", suppressTransaction: OutsideTransaction);
        return new SchemaChange.InPlace();
    }

    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change)
    {
        Asked.Add(change);
        return ImpactOverride is not null ? ImpactOverride(change) : Default(change);
    }

    private static Impact Default(BaseChange change) => change switch
    {
        BaseChange.ColumnRenamed => new Impact.Follows(),
        BaseChange.ColumnAltered => new Impact.Unaffected(),
        BaseChange.ColumnDropped => new Impact.Lost(),
        BaseChange.TableRenamed  => new Impact.Follows(),
        BaseChange.TableMoved    => new Impact.Follows(),
        BaseChange.TableDropped  => new Impact.Lost(),
        BaseChange.TableRebuilt  => new Impact.Lost(),
        BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
    };

    /// <summary>What <see cref="Claims" /> answers in place of its own, for the tests of what a claim's scope decides.</summary>
    public Func<TestGuardDescriptor, IEnumerable<NameClaim>>? ClaimsOverride { get; set; }

    /// <summary>
    /// What <see cref="Check" /> answers in place of nothing, for the tests of the check of the
    /// model as a whole; it is handed what the kernel handed the contributor.
    /// </summary>
    public Func<SchemaCheck<TestGuard, TestGuardDescriptor>, IEnumerable<SchemaDiagnostic>>? CheckOverride { get; set; }

    /// <summary>Every check the kernel asked of this contributor, in its order.</summary>
    public List<SchemaCheck<TestGuard, TestGuardDescriptor>> Checked { get; } = [];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestGuard, TestGuardDescriptor> model)
    {
        Checked.Add(model);
        return CheckOverride is { } answer ? answer(model) : [];
    }

    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor)
        => ClaimsOverride?.Invoke(descriptor) ?? (descriptor.IsTrigger
            ? [SampleClaims.Trigger(descriptor.Table, descriptor.Name.Name)]
            : [SampleClaims.Relation(descriptor.Name.Schema, descriptor.Name.Name)]);
}

/// <summary>
/// The names the samples take. A sample index is a relation of its schema, as PostgreSQL's is,
/// under the kind the kernel's own dialect claims a table under, so the two collide. A trigger
/// is named within its table under a kind of the samples' own: no dialect knows it, and it is in
/// nobody else's namespace.
/// </summary>
public static class SampleClaims
{
    /// <summary>The samples' own kind, made once and handed out, as a package's is.</summary>
    public static NameClaimKind Triggers { get; } = new("triggers");

    public static NameClaim Relation(Identifier? schema, Identifier name) => new(DefaultNameKinds.Relation, new SchemaScope.Schema(schema), name);

    public static NameClaim Trigger(TableRef table, Identifier name) => new(Triggers, new SchemaScope.Table(table), name);
}

/// <summary>How the samples of the model name what they are and what they need.</summary>
public static class SampleNames
{
    /// <summary>
    /// <c>name</c> or <c>schema.name</c> as the descriptor of an object of the model holds it: a
    /// name without a schema is in the resolver's <see cref="SchemaResolver.DefaultSchema" />, as
    /// the declaration of the model it names is.
    /// </summary>
    public static QualifiedName Qualified(string written, SchemaResolver resolver)
        => written.IndexOf('.') is var dot and >= 0
            ? new(resolver.Dialect.Identifier(written[..dot]), resolver.Dialect.Identifier(written[(dot + 1)..]))
            : Of(null, written, resolver);

    /// <summary>The name of an object of the model: in the schema it states, or in the one an object without a schema is in.</summary>
    public static QualifiedName Of(string? schema, string name, SchemaResolver resolver)
        => new(schema is null ? resolver.DefaultSchema : resolver.Dialect.Identifier(schema), resolver.Dialect.Identifier(name));
}

internal static class SampleColumns
{
    /// <summary>The column a path resolves to, as the samples' descriptors hold it.</summary>
    public static Identifier Of(TableResolver resolver, string path)
        => ((Dependency.Column)resolver.Column(path).Dependencies.Single()).Name;
}

/// <summary>A contributor placed before <see cref="TestGuardContributor" /> among those that come after the tables.</summary>
public sealed class LooseGuardContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<LooseGuard, TestGuardDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 5);

    /// <summary>Without a name it takes the kernel's default, built from the table and the column.</summary>
    protected override TestGuardDescriptor Resolve(LooseGuard declaration, TableResolver resolver) => new(
        resolver.Table,
        resolver.Table.Qualify(resolver.Name(declaration.Name, "lx", [resolver.Column(declaration.Column)])),
        [SampleColumns.Of(resolver, declaration.Column)],
        IsTrigger: false,
        new Operational<bool>(false));

    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE INDEX {descriptor.Name.Name} ON {descriptor.Table} ({sql.List(descriptor.Columns)})");

    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP INDEX {descriptor.Name}");

    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER INDEX {from.Name} RENAME TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }

    /// <summary>As PostgreSQL treats an index: it follows a rename and is otherwise left as it is.</summary>
    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change)
        => change is BaseChange.ColumnRenamed or BaseChange.TableRenamed or BaseChange.TableMoved ? new Impact.Follows() : new Impact.Unaffected();

    // Nothing of the model as a whole to hold.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<LooseGuard, TestGuardDescriptor> model) => [];

    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => [SampleClaims.Relation(descriptor.Name.Schema, descriptor.Name.Name)];
}

/// <summary>
/// A declaration of something tables are made of: it belongs to a schema, not to a table, and is
/// declared on the model (#445).
/// </summary>
public sealed record TestDomain(string Type) : ISchemaDeclaration<TestDomain>, IModelSchemaObject
{
    public static string OwnerId => "Test.Domain";

    public string Owner => OwnerId;

    public string Kind => "domain";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    /// <summary>A database extension the domain's type comes from, or null.</summary>
    public string? Extension { get; init; }

    /// <summary>
    /// A table the domain says it reads, <c>table</c> or <c>schema.table</c>, or null: so that an
    /// object of the model has a change of EF Core's to be asked about.
    /// </summary>
    public string? Reads { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.String("type", Type);
        writer.OptionalString("extension", Extension);
        writer.OptionalString("reads", Reads);
    }

    public static TestDomain Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.String("type"))
        {
            Schema = header.Schema,
            Name = header.Name,
            Epoch = header.Epoch,
            Extension = reader.OptionalString("extension"),
            Reads = reader.OptionalString("reads"),
        };
}

/// <param name="Extension">Not compared: it says how the domain comes to be, not what it is.</param>
/// <param name="Reads">The table it says it reads, as written: a table without a schema is EF Core's table without one.</param>
public sealed record TestDomainDescriptor(QualifiedName Name, SqlName Type, Operational<BaseObject?> Extension = default, TableRef? Reads = null) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies
        => [.. Reads is { } table ? [new Dependency.WholeTable(table)] : Array.Empty<Dependency>(),
            .. Extension.Value is { } extension ? [new Dependency.OnBaseObject(extension)] : Array.Empty<Dependency>()];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// The samples' own kind of object of the provider's, made once and handed out, as a package's is.
/// The kernel's dialect does not know it.
/// </summary>
public static class SampleBaseObjects
{
    public static BaseObjectKind Extension { get; } = new("extension");

    public static BaseObject Named(ISchemaDialect dialect, string extension) => new(Extension, new SchemaScope.Database(), dialect.Identifier(extension));
}

/// <summary>A contributor of the model whose objects are created before the tables and dropped after them.</summary>
public sealed class TestDomainContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestDomain, TestDomainDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;

    protected override TestDomainDescriptor Resolve(TestDomain declaration, SchemaResolver resolver)
        => new(
            SampleNames.Of(declaration.Schema, declaration.Name ?? "dom", resolver),
            resolver.Dialect.Name(declaration.Type),
            new Operational<BaseObject?>(declaration.Extension is { } extension ? SampleBaseObjects.Named(resolver.Dialect, extension) : null),
            declaration.Reads is { } reads
                ? reads.IndexOf('.') is var dot and >= 0
                    ? new TableRef(resolver.Dialect.Identifier(reads[..dot]), resolver.Dialect.Identifier(reads[(dot + 1)..]))
                    : new TableRef(null, resolver.Dialect.Identifier(reads))
                : null);

    public Func<BaseChange, Impact>? ImpactOverride { get; set; }

    /// <summary>True to write every statement with the transaction suppressed, for the tests of what such a statement says of itself.</summary>
    public bool OutsideTransaction { get; set; }

    protected override void Create(TestDomainDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE DOMAIN {descriptor.Name} AS {descriptor.Type}", suppressTransaction: OutsideTransaction);

    protected override void Drop(TestDomainDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP DOMAIN {descriptor.Name}", suppressTransaction: OutsideTransaction);

    protected override SchemaChange Plan(TestDomainDescriptor from, TestDomainDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER DOMAIN {from.Name} RENAME TO {to.Name.Name}", suppressTransaction: OutsideTransaction);
        return new SchemaChange.InPlace();
    }

    protected override Impact ImpactOf(TestDomainDescriptor descriptor, BaseChange change) => ImpactOverride?.Invoke(change) ?? new Impact.Unaffected();

    /// <summary>What <see cref="Claims" /> answers in place of nothing, for the tests that need a domain to hold a name.</summary>
    public Func<TestDomainDescriptor, IEnumerable<NameClaim>>? ClaimsOverride { get; set; }

    /// <summary>Every check the kernel asked of this contributor, in its order.</summary>
    public List<SchemaCheck<TestDomain, TestDomainDescriptor>> Checked { get; } = [];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestDomain, TestDomainDescriptor> model)
    {
        Checked.Add(model);
        return [];
    }

    protected override IEnumerable<NameClaim> Claims(TestDomainDescriptor descriptor) => ClaimsOverride?.Invoke(descriptor) ?? [];
}

/// <summary>A second contributor for the owner <see cref="TestGuardContributor" /> has.</summary>
public sealed class RivalGuardContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<TestGuard, TestGuardDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;
    protected override TestGuardDescriptor Resolve(TestGuard declaration, TableResolver resolver) => throw new NotSupportedException();
    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql) => throw new NotSupportedException();
    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change) => throw new NotSupportedException();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestGuard, TestGuardDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => throw new NotSupportedException();
}

/// <summary>A contributor that does not say where its operations go.</summary>
public sealed class UnplacedContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<LooseGuard, TestGuardDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => null!;
    protected override TestGuardDescriptor Resolve(LooseGuard declaration, TableResolver resolver) => throw new NotSupportedException();
    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql) => throw new NotSupportedException();
    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change) => throw new NotSupportedException();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<LooseGuard, TestGuardDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => throw new NotSupportedException();
}

/// <summary>A descriptor that is a class: it compares by reference.</summary>
public sealed class ReferenceDescriptor : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Database();
    public QualifiedName Name => throw new NotSupportedException();
    public ValueList<Dependency> Dependencies => [];
    public ISchemaDescriptor WithName(QualifiedName name) => this;
}

public sealed class ReferenceDescriptorContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<TestGuard, ReferenceDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;
    protected override ReferenceDescriptor Resolve(TestGuard declaration, TableResolver resolver) => new();
    protected override void Create(ReferenceDescriptor descriptor, SchemaSql sql) { }
    protected override void Drop(ReferenceDescriptor descriptor, SchemaSql sql) { }
    protected override SchemaChange Plan(ReferenceDescriptor from, ReferenceDescriptor to, SchemaSql sql) => new SchemaChange.None();
    protected override Impact ImpactOf(ReferenceDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestGuard, ReferenceDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(ReferenceDescriptor descriptor) => [];
}

/// <summary>
/// A contributor that implements the interface itself, so none of the base class's checks stands
/// between its answers and the kernel: an InPlace with no statement, and nulls.
/// </summary>
public sealed class DirectContributor : ISchemaContributor
{
    public string Owner => "Test.Direct";
    public SchemaPlacement Placement => SchemaPlacement.BeforeTables;
    public ISchemaDescriptor Resolve(ISchemaObject declaration, SchemaResolver resolver) => null!;
    public void Create(ISchemaDescriptor descriptor, SchemaSql sql) { }
    public void Drop(ISchemaDescriptor descriptor, SchemaSql sql) { }
    public SchemaChange Plan(ISchemaDescriptor from, ISchemaDescriptor to, SchemaSql sql) => new SchemaChange.InPlace();
    public Impact ImpactOf(ISchemaDescriptor descriptor, BaseChange change) => null!;
    public int OrderOf(ISchemaDescriptor descriptor) => 0;
    public IEnumerable<NameClaim> Claims(ISchemaDescriptor descriptor) => null!;
    public IReadOnlyList<SchemaDiagnostic> Check(SchemaCheck<ISchemaObject, ISchemaDescriptor> model) => null!;
}

/// <summary>A base of a package's own between its contributors and the kernel's base class.</summary>
public abstract class PackageContributor<TDeclaration>(SchemaContributorDependencies dependencies)
    : SchemaContributor<TDeclaration, TestGuardDescriptor>(dependencies)
    where TDeclaration : class, ISchemaDeclaration<TDeclaration>
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;
}

/// <summary>A contributor two classes away from the kernel's base class, which answers null where the others throw.</summary>
public sealed class DerivedTwiceContributor(SchemaContributorDependencies dependencies) : PackageContributor<LooseGuard>(dependencies)
{
    protected override TestGuardDescriptor Resolve(LooseGuard declaration, TableResolver resolver) => null!;
    protected override void Create(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override void Drop(TestGuardDescriptor descriptor, SchemaSql sql) => throw new NotSupportedException();
    protected override SchemaChange Plan(TestGuardDescriptor from, TestGuardDescriptor to, SchemaSql sql) => throw new NotSupportedException();
    protected override Impact ImpactOf(TestGuardDescriptor descriptor, BaseChange change) => throw new NotSupportedException();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<LooseGuard, TestGuardDescriptor> model) => null!;
    protected override IEnumerable<NameClaim> Claims(TestGuardDescriptor descriptor) => null!;
}

/// <summary>The resolver a test hands a contributor; the kernel's own arrives with issue 43.</summary>
internal sealed class TestResolver(TableRef table, ISchemaDialect dialect) : TableResolver
{
    public override TableRef Table => table;

    public override ISchemaDialect Dialect => dialect;

    public override Identifier? DefaultSchema => dialect.DefaultSchema;

    /// <summary>The path is the column: enough for the tests of the contract, which are not about resolution.</summary>
    public override SqlFragment Column(string path)
    {
        var column = dialect.Identifier(path);
        return new SqlFragment(dialect.Delimit(column), [new Dependency.Column(table, column)], path);
    }

    public override SqlFragment Template(SqlTemplate template) => throw new NotSupportedException();

    public override string StoreType(string path) => throw new NotSupportedException();

    public override string? Collation(string path) => throw new NotSupportedException();
}

/// <summary>A package's options extension that adds services, which is how a contributor is registered.</summary>
public sealed class ServicesExtension(string id, Action<IServiceCollection> add) : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this, id);

    public void ApplyServices(IServiceCollection services) => add(services);

    public void Validate(IDbContextOptions options) { }

    public static DbContextOptionsBuilder<TContext> Add<TContext>(DbContextOptionsBuilder<TContext> builder, string id, Action<IServiceCollection> add)
        where TContext : DbContext
    {
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new ServicesExtension(id, add));
        return builder;
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension, string id) : DbContextOptionsExtensionInfo(extension)
    {
        public string Id => id;
        public override bool IsDatabaseProvider => false;
        public override string LogFragment => $"using {id} ";
        public override int GetServiceProviderHashCode() => id.GetHashCode(StringComparison.Ordinal);
        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo o && o.Id == id;
        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:Services"] = id;
    }
}

// Two kinds of objects of the model that need other objects (#195, #445): a routine, created
// after the tables, and a type, created before them. What one needs is written as "owner:name",
// in the schema the object is in, or as "owner:schema.name". An object of a table that needs a
// routine is a trigger that calls one (TestGuard.Trigger.Calls).

/// <summary>A routine of a schema, created after the tables. It may need routines and types.</summary>
public sealed record TestRoutine(ValueList<string> Needs) : ISchemaDeclaration<TestRoutine>, IModelSchemaObject
{
    public static string OwnerId => "Test.Routine";

    public string Owner => OwnerId;

    public string Kind => "routine";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.Strings("needs", Needs);

    public static TestRoutine Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.Strings("needs")) { Schema = header.Schema, Name = header.Name, Epoch = header.Epoch };
}

/// <summary>A type of a schema, created before the tables. It may need types, and it may say it needs a routine.</summary>
public sealed record TestType(ValueList<string> Needs) : ISchemaDeclaration<TestType>, IModelSchemaObject
{
    public static string OwnerId => "Test.Type";

    public string Owner => OwnerId;

    public string Kind => "type";

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public ValueList<string>? Signature => null;

    public int Epoch { get; init; } = 1;

    public void Write(SchemaJsonWriter writer) => writer.Strings("needs", Needs);

    public static TestType Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.Strings("needs")) { Schema = header.Schema, Name = header.Name, Epoch = header.Epoch };
}

public sealed record TestNeedyDescriptor(QualifiedName Name, ValueList<Dependency> Needs) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => Needs;

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };

    public static TestNeedyDescriptor Of(string? schema, string name, ValueList<string> needs, SchemaResolver resolver)
    {
        var named = SampleNames.Of(schema, name, resolver);
        return new(
            named,
            [.. needs.Select(Dependency (need) =>
            {
                var (owner, needed) = (need[..need.IndexOf(':')], need[(need.IndexOf(':') + 1)..]);

                // One of a table's, Test.Guard:s.ledger/tr: by the table it is in and its own name.
                if (needed.Split('/') is [var table, var within])
                {
                    var on = SampleNames.Qualified(table, resolver);
                    return new Dependency.SchemaObject(owner, new SchemaScope.Table(new TableRef(on.Schema, on.Name)), new QualifiedName(null, resolver.Dialect.Identifier(within)));
                }

                var qualified = needed.Contains('.') ? SampleNames.Qualified(needed, resolver) : named with { Name = resolver.Dialect.Identifier(needed) };
                return new Dependency.SchemaObject(owner, new SchemaScope.Schema(qualified.Schema), qualified);
            })]);
    }
}

/// <remarks>Not sealed: the verifier's tests give it a probe.</remarks>
public class TestRoutineContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestRoutine, TestNeedyDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 5);

    protected override TestNeedyDescriptor Resolve(TestRoutine declaration, SchemaResolver resolver)
        => TestNeedyDescriptor.Of(declaration.Schema, declaration.Name ?? "routine", declaration.Needs, resolver);

    protected override void Create(TestNeedyDescriptor descriptor, SchemaSql sql) => sql.Statement($"CREATE ROUTINE {descriptor.Name}");

    protected override void Drop(TestNeedyDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP ROUTINE {descriptor.Name}");

    protected override SchemaChange Plan(TestNeedyDescriptor from, TestNeedyDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TestNeedyDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestRoutine, TestNeedyDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestNeedyDescriptor descriptor) => [];
}

/// <remarks>Not sealed: the verifier's tests give it a probe.</remarks>
public class TestTypeContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestType, TestNeedyDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.BeforeTables;

    protected override TestNeedyDescriptor Resolve(TestType declaration, SchemaResolver resolver)
        => TestNeedyDescriptor.Of(declaration.Schema, declaration.Name ?? "type", declaration.Needs, resolver);

    protected override void Create(TestNeedyDescriptor descriptor, SchemaSql sql) => sql.Statement($"CREATE TYPE {descriptor.Name}");

    protected override void Drop(TestNeedyDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP TYPE {descriptor.Name}");

    protected override SchemaChange Plan(TestNeedyDescriptor from, TestNeedyDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TestNeedyDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestType, TestNeedyDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestNeedyDescriptor descriptor) => [];
}

/// <summary>
/// A declaration whose numbers are 64 bits wide, as a sequence's start, increment and bounds are:
/// two that are always there and two that may be left unsaid.
/// </summary>
public sealed record TestSequence(long Start, long Increment) : ISchemaDeclaration<TestSequence>
{
    public static string OwnerId => "Test.Sequence";

    public string Owner => OwnerId;

    public string Kind => "sequence";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public long? MinValue { get; init; }

    public long? MaxValue { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.Int64("start", Start);
        writer.Int64("increment", Increment);
        writer.OptionalInt64("minValue", MinValue);
        writer.OptionalInt64("maxValue", MaxValue);
    }

    public static TestSequence Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(reader.Int64("start"), reader.Int64("increment"))
        {
            Name = header.Name,
            Epoch = header.Epoch,
            MinValue = reader.OptionalInt64("minValue"),
            MaxValue = reader.OptionalInt64("maxValue"),
        };
}

public sealed record TestSequenceDescriptor(QualifiedName Name, long Start, long Increment, long? MinValue, long? MaxValue) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => [];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>A contributor whose statements carry each number through the handler's hole for a <c>long</c>.</summary>
public sealed class TestSequenceContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<TestSequence, TestSequenceDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 20);

    protected override TestSequenceDescriptor Resolve(TestSequence declaration, TableResolver resolver) => new(
        resolver.Table.Qualify(resolver.Dialect.Identifier(declaration.Name ?? "seq")),
        declaration.Start,
        declaration.Increment,
        declaration.MinValue,
        declaration.MaxValue);

    protected override void Create(TestSequenceDescriptor descriptor, SchemaSql sql)
    {
        var options = sql.Fragment($"START WITH {descriptor.Start} INCREMENT BY {descriptor.Increment}");
        if (descriptor.MinValue is { } min) options = sql.Fragment($"{options} MINVALUE {min}");
        if (descriptor.MaxValue is { } max) options = sql.Fragment($"{options} MAXVALUE {max}");

        sql.Statement($"CREATE SEQUENCE {descriptor.Name} {options}");
    }

    protected override void Drop(TestSequenceDescriptor descriptor, SchemaSql sql) => sql.Statement($"DROP SEQUENCE {descriptor.Name}");

    protected override SchemaChange Plan(TestSequenceDescriptor from, TestSequenceDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TestSequenceDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestSequence, TestSequenceDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestSequenceDescriptor descriptor) => [SampleClaims.Relation(descriptor.Name.Schema, descriptor.Name.Name)];
}

// A union of the model's (#382): objects of a schema that are on no table. It has what the stored
// form of such a declaration has to carry: a kind the database keeps apart by more than its name
// (a function, by its arguments) beside one it keeps once (a collation), SQL, and an operational
// flag.

/// <summary>A declaration of the model, as a package outside SchemaKit would write it.</summary>
public closed record TestModelObject : ISchemaDeclaration<TestModelObject>, IModelSchemaObject
{
    public static string OwnerId => "Test.Model";

    public string Owner => OwnerId;

    public string? Schema { get; init; }

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public string Kind => this switch
    {
        Function  => "function",
        Collation => "collation",
    };

    public ValueList<string>? Signature => this switch
    {
        Function function => function.Arguments,
        Collation         => null,
    };

    public void Write(SchemaJsonWriter writer)
    {
        _ = this switch
        {
            Function function   => WriteFunction(writer, function),
            Collation collation => WriteCollation(writer, collation),
        };
    }

    public static TestModelObject Read(SchemaDeclarationHeader header, SchemaJsonReader reader) => header.Kind switch
    {
        "function" => new Function(header.Signature ?? throw new InvalidOperationException("A Test.Model function has a signature."), reader.String("returns"))
        {
            Schema = header.Schema,
            Name = header.Name,
            Epoch = header.Epoch,
            Body = reader.OptionalTemplate("body"),
            Replace = reader.Boolean("replace"),
        },
        "collation" => new Collation(reader.String("locale")) { Schema = header.Schema, Name = header.Name, Epoch = header.Epoch },
        var kind    => throw new InvalidOperationException($"Test.Model has no kind '{kind}'."),
    };

    private static bool WriteFunction(SchemaJsonWriter writer, Function function)
    {
        writer.String("returns", function.Returns);
        writer.OptionalTemplate("body", function.Body);
        writer.Operational.Boolean("replace", function.Replace);
        return true;
    }

    private static bool WriteCollation(SchemaJsonWriter writer, Collation collation)
    {
        writer.String("locale", collation.Locale);
        return true;
    }

    /// <param name="Arguments">The types of its arguments, which are its signature: a database that keeps overloads tells two functions of one name apart by them.</param>
    /// <param name="Returns">The type it returns.</param>
    public sealed record Function(ValueList<string> Arguments, string Returns) : TestModelObject
    {
        public SqlTemplate? Body { get; init; }

        /// <summary>Operational: how the function is created, not what it is.</summary>
        public bool Replace { get; init; }
    }

    /// <summary>A kind the database keeps once under a name: it has no signature.</summary>
    public sealed record Collation(string Locale) : TestModelObject;
}

/// <summary>An object of the model as the database will hold it: in a schema, and on no table.</summary>
/// <param name="Returns">A function's type, null for a collation.</param>
/// <param name="Locale">A collation's locale, null for a function.</param>
public sealed record TestModelObjectDescriptor(QualifiedName Name, string Kind, ValueList<string>? Signature, string? Returns = null, string? Locale = null) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Schema(Name.Schema);

    public ValueList<Dependency> Dependencies => [];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>
/// The contributor of <see cref="TestModelObject" />, of the model's (#444): it resolves with what
/// a resolver without a table has, the dialect and the schema an object without one is in, and
/// the planner lands what it resolves as one object in no table (#445).
/// </summary>
public sealed class TestModelObjectContributor(SchemaContributorDependencies dependencies)
    : ModelSchemaContributor<TestModelObject, TestModelObjectDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 1);

    /// <summary>How many times <see cref="Resolve" /> was asked, for the tests that hold what is refused before it.</summary>
    public int Resolved { get; private set; }

    /// <summary>A finding that is attached to the locale of every collation's create.</summary>
    public SchemaDiagnostic? AgainstALocale { get; set; }

    protected override TestModelObjectDescriptor Resolve(TestModelObject declaration, SchemaResolver resolver)
    {
        Resolved++;

        var schema = declaration.Schema is { } written ? resolver.Dialect.Identifier(written) : resolver.DefaultSchema;
        return new(
            new QualifiedName(schema, resolver.Dialect.Identifier(declaration.Name ?? declaration.Kind)),
            declaration.Kind,
            declaration.Signature,
            (declaration as TestModelObject.Function)?.Returns,
            (declaration as TestModelObject.Collation)?.Locale);
    }

    protected override void Create(TestModelObjectDescriptor descriptor, SchemaSql sql)
    {
        if (descriptor.Signature is { } signature)
            sql.Statement($"CREATE FUNCTION {descriptor.Name}({sql.List(signature.Select(sql.Dialect.TypeName))}) RETURNS {sql.Dialect.TypeName(descriptor.Returns!)}");
        else
            sql.Statement($"CREATE COLLATION {descriptor.Name} (locale = {(AgainstALocale is { } finding ? sql.Literal(descriptor.Locale!).WithFinding(finding) : sql.Literal(descriptor.Locale!))})");
    }

    protected override void Drop(TestModelObjectDescriptor descriptor, SchemaSql sql)
    {
        if (descriptor.Signature is { } signature)
            sql.Statement($"DROP FUNCTION {descriptor.Name}({sql.List(signature.Select(sql.Dialect.TypeName))})");
        else
            sql.Statement($"DROP COLLATION {descriptor.Name}");
    }

    /// <summary>A function's or a collation's name changes in place; anything else is a new object.</summary>
    protected override SchemaChange Plan(TestModelObjectDescriptor from, TestModelObjectDescriptor to, SchemaSql sql)
    {
        if (!from.WithName(to.Name).Equals(to) || !Equals(from.Name.Schema, to.Name.Schema)) return new SchemaChange.Rebuild();

        sql.Statement($"ALTER ROUTINE {from.Name} RENAME TO {to.Name.Name}");
        return new SchemaChange.InPlace();
    }

    /// <summary>Nothing of EF Core's touches an object that reads no table.</summary>
    protected override Impact ImpactOf(TestModelObjectDescriptor descriptor, BaseChange change) => new Impact.Unaffected();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TestModelObject, TestModelObjectDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(TestModelObjectDescriptor descriptor) => [SampleClaims.Relation(descriptor.Name.Schema, descriptor.Name.Name)];
}
