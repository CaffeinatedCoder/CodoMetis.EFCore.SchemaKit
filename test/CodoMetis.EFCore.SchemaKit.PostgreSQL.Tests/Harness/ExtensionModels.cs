using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A model whose context registers <see cref="TrigramIndexContributor" /> beside the package,
/// for an object that needs an extension other than <c>btree_gist</c> (#388).
/// </summary>
public interface ITrigramModel : ITestModel;

/// <summary>
/// The models of the suppression of extensions (#388): an object that needs <c>pg_trgm</c>, on
/// its own and beside an exclusion constraint that needs <c>btree_gist</c>.
/// </summary>
public static class ExtensionModels
{
    public const string IndexName = "ix_role_grants_note_trgm";

    public const string CreateTrigram = "CREATE EXTENSION IF NOT EXISTS pg_trgm;";

    public const string CreateIndex = """CREATE INDEX ix_role_grants_note_trgm ON role_grants USING gin ("Note" gin_trgm_ops);""";

    private static ModelBuilder Grants(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<RoleGrant>().ToTable("role_grants").Metadata.Declare([new TrigramIndex { Name = IndexName, Column = nameof(RoleGrant.Note) }]);
        return modelBuilder;
    }

    /// <summary>The index, and nothing said about extensions: the migration brings <c>pg_trgm</c>.</summary>
    public sealed class Trigram : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder);
    }

    /// <summary>The index in a model that says its extensions are installed some other way.</summary>
    public sealed class TrigramSuppressed : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder.SuppressExtensionCreation());
    }

    /// <summary>The index and the exclusion constraint of <see cref="Models.Scheduling" />: two extensions.</summary>
    public sealed class TrigramAndScheduling : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder).Entity<RoleGrant>().DeclarePostgres(_ => [Models.ActivePeriod]);
    }

    /// <summary>Both, suppressed: neither extension is created.</summary>
    public sealed class TrigramAndSchedulingSuppressed : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Grants(modelBuilder.SuppressExtensionCreation()).Entity<RoleGrant>().DeclarePostgres(_ => [Models.ActivePeriod]);
    }

    /// <summary>Both, suppressed by the former name, which is kept for <c>preview.7</c> alone.</summary>
    public sealed class TrigramAndSchedulingSuppressedByTheFormerName : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            // The alias is obsolete and every warning is an error here: this model is its test,
            // and goes with the alias at rc.1.
#pragma warning disable CS0618
            modelBuilder.SuppressBtreeGistInjection();
#pragma warning restore CS0618
            Grants(modelBuilder).Entity<RoleGrant>().DeclarePostgres(_ => [Models.ActivePeriod]);
        }
    }

    /// <summary>The index in a model that declares <c>pg_trgm</c> itself, as Npgsql creates it.</summary>
    public sealed class TrigramWithTheExtensionDeclared : ITrigramModel
    {
        public static void Build(ModelBuilder modelBuilder) => Grants(modelBuilder.HasPostgresExtension("pg_trgm"));
    }
}

// An object of a table that needs an extension nobody in this repository needs yet, written
// against the public contract alone: a GIN index under pg_trgm's operator class. It stands in for
// an object of a later package, which the suppression has to reach too.

/// <summary>A trigram index on one column.</summary>
public sealed record TrigramIndex : ISchemaDeclaration<TrigramIndex>
{
    public static string OwnerId => "Test.PgTrigramIndex";

    public string Owner => OwnerId;

    public string Kind => "gin_trgm";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    /// <summary>The property's path.</summary>
    public required string Column { get; init; }

    public void Write(SchemaJsonWriter writer) => writer.String("column", Column);

    public static TrigramIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new() { Name = header.Name, Epoch = header.Epoch, Column = reader.String("column") };
}

/// <param name="Extension"><c>pg_trgm</c>, which has the operator class.</param>
public sealed record TrigramIndexDescriptor(TableRef Table, QualifiedName Name, SqlFragment Key, BaseObject Extension) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => [.. Key.Dependencies, new Dependency.OnBaseObject(Extension)];

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

public sealed class TrigramIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<TrigramIndex, TrigramIndexDescriptor>(dependencies), ICatalogProbe
{
    public const string TrigramExtension = "pg_trgm";

    /// <summary>The index by its name, with its method and its class: enough for the live tests' verifier to judge the databases they leave.</summary>
    public async Task<IReadOnlyList<CatalogFinding>> ProbeAsync(IReadOnlyList<ISchemaDescriptor> objects, CatalogProbeContext context, CancellationToken cancellationToken)
    {
        List<CatalogFinding> findings = [];
        foreach (var index in objects.Cast<TrigramIndexDescriptor>())
        {
            await using var command = context.Connection.CreateCommand();
            command.Transaction = context.Transaction;
            command.CommandText =
                $"""
                SELECT pg_catalog.pg_get_indexdef(c.oid)
                FROM pg_catalog.pg_class c
                JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
                WHERE c.relkind = 'i' AND n.nspname = '{index.Table.Schema?.Name ?? "public"}' AND c.relname = '{index.Name.Name.Name}'
                """;
            var definition = (string?)await command.ExecuteScalarAsync(cancellationToken);
            findings.Add(definition is null ? new CatalogFinding.Missing()
                : definition.Contains("USING gin", StringComparison.Ordinal) && definition.Contains("gin_trgm_ops", StringComparison.Ordinal) ? new CatalogFinding.Present()
                : new CatalogFinding.Different([new CatalogDifference("definition", "USING gin (… gin_trgm_ops)", definition)]));
        }

        return findings;
    }

    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    protected override TrigramIndexDescriptor Resolve(TrigramIndex declaration, TableResolver resolver)
    {
        var key = resolver.Column(declaration.Column);
        return new(resolver.Table, resolver.Table.Qualify(resolver.Name(declaration.Name, "IX", [key])), key, new BaseObject(PgBaseObjectKinds.Extension, new SchemaScope.Database(), resolver.Dialect.Identifier(TrigramExtension)));
    }

    protected override void Create(TrigramIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"CREATE INDEX {descriptor.Name.Name} ON {descriptor.Table} USING gin ({descriptor.Key} gin_trgm_ops)");

    protected override void Drop(TrigramIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name}");

    protected override SchemaChange Plan(TrigramIndexDescriptor from, TrigramIndexDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(TrigramIndexDescriptor descriptor, BaseChange change) => change switch
    {
        BaseChange.TableRenamed or BaseChange.TableMoved or BaseChange.ColumnRenamed => new Impact.Follows(),
        BaseChange.ColumnAltered                                                     => new Impact.Unaffected(),
        _                                                                            => new Impact.Lost(),
    };

    protected override IEnumerable<NameClaim> Claims(TrigramIndexDescriptor descriptor)
        => [new NameClaim(PgNameKinds.Relation, new SchemaScope.Schema(descriptor.Name.Schema), descriptor.Name.Name)];

    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<TrigramIndex, TrigramIndexDescriptor> model) => [];
}

/// <summary>Registers <see cref="TrigramIndexContributor" />, as a package for the index would.</summary>
internal sealed class TrigramIndexExtension : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<TrigramIndexContributor>();

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:PgTrigramIndex"] = "1";
    }
}
