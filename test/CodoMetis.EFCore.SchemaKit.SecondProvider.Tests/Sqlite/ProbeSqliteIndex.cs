using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Sqlite;

// SQLite, as far as it goes (#119): an index on an expression, which EF Core has no API for, and
// what becomes of it when the provider creates its table again. Written against the public
// contract alone, like the SQL Server probe beside it, and shipped nowhere.

/// <summary>An index of SQLite on one expression: SQL in which each <c>{Path}</c> stands for that path's column.</summary>
/// <param name="Key">The expression, or a column.</param>
public sealed record ProbeSqliteIndex(KeyTarget Key) : ISchemaDeclaration<ProbeSqliteIndex>
{
    public static string OwnerId => "Probe.SqliteIndex";

    public string Owner => OwnerId;

    public string Kind => "index";

    public string? Name { get; init; }

    public int Epoch { get; init; } = 1;

    public bool IsUnique { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.OptionalString("column", (Key as KeyTarget.Column)?.Path);
        writer.OptionalTemplate("sql", (Key as KeyTarget.Template)?.Sql);
        writer.Boolean("unique", IsUnique);
    }

    public static ProbeSqliteIndex Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
    {
        KeyTarget key = (reader.OptionalString("column"), reader.OptionalTemplate("sql")) switch
        {
            ({ } path, null)     => new KeyTarget.Column(path),
            (null, { } template) => new KeyTarget.Template(template),
            _                    => throw new InvalidOperationException("A stored index key has to hold exactly one of 'column' and 'sql'."),
        };

        return new ProbeSqliteIndex(key) { Name = header.Name, Epoch = header.Epoch, IsUnique = reader.Boolean("unique") };
    }
}

public static class ProbeSqliteIndexDeclarationExtensions
{
    public static EntityTypeBuilder<TEntity> DeclareProbe<TEntity>(this EntityTypeBuilder<TEntity> builder, params ProbeSqliteIndex[] indexes)
        where TEntity : class
    {
        builder.Metadata.Declare(indexes);
        return builder;
    }
}

/// <param name="Table">The table.</param>
/// <param name="Name">The index's name. SQLite names an index within its database, among the tables.</param>
/// <param name="IsUnique">Whether no two rows may share the key.</param>
/// <param name="Key">The key as it is written: a column, or an expression.</param>
internal sealed record ProbeSqliteIndexDescriptor(TableRef Table, QualifiedName Name, bool IsUnique, SqlFragment Key) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => Key.Dependencies;

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

internal sealed class ProbeSqliteIndexContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<ProbeSqliteIndex, ProbeSqliteIndexDescriptor>(dependencies)
{
    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 10);

    /// <summary>For the tests that break a rule to show its test failing.</summary>
    public Func<BaseChange, Impact?>? ImpactOverride { get; set; }

    protected override ProbeSqliteIndexDescriptor Resolve(ProbeSqliteIndex declaration, TableResolver resolver)
    {
        var key = declaration.Key switch
        {
            KeyTarget.Column column     => resolver.Column(column.Path),
            KeyTarget.Template template => resolver.Template(template.Sql),
        };

        return new ProbeSqliteIndexDescriptor(
            resolver.Table,
            new QualifiedName(null, resolver.Name(declaration.Name, "IX", [key])),
            declaration.IsUnique,
            key);
    }

    protected override void Create(ProbeSqliteIndexDescriptor descriptor, SchemaSql sql)
    {
        var unique = descriptor.IsUnique ? sql.Fragment($"UNIQUE ") : SqlFragment.Empty;
        sql.Statement($"CREATE {unique}INDEX {descriptor.Name.Name} ON {descriptor.Table} ({descriptor.Key})");
    }

    protected override void Drop(ProbeSqliteIndexDescriptor descriptor, SchemaSql sql)
        => sql.Statement($"DROP INDEX {descriptor.Name.Name}");

    // SQLite renames no index: ALTER has no such form.
    protected override SchemaChange Plan(ProbeSqliteIndexDescriptor from, ProbeSqliteIndexDescriptor to, SchemaSql sql)
        => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(ProbeSqliteIndexDescriptor descriptor, BaseChange change)
    {
        if (ImpactOverride?.Invoke(change) is { } forced) return forced;

        return change switch
        {
            // ALTER TABLE … RENAME COLUMN and RENAME TO rewrite the index's SQL.
            BaseChange.ColumnRenamed => new Impact.Follows(),
            BaseChange.TableRenamed  => new Impact.Follows(),

            // The provider writes both as a rebuild of the table, which is its own change below.
            BaseChange.ColumnAltered => new Impact.Unaffected(),
            BaseChange.ColumnDropped => new Impact.Unaffected(),

            // SQLite has no schemas, and EF Core's provider moves no table.
            BaseChange.TableMoved   => new Impact.Unaffected(),
            BaseChange.TableDropped => new Impact.Lost(),

            // The new table has none of the old one's indexes but those EF Core's model holds.
            BaseChange.TableRebuilt => new Impact.Lost(),

            // The index needs no object but its table and its columns.
            BaseChange.BaseObjectChanged => new Impact.RebuildAround(),
        };
    }

    // Nothing of the model as a whole: SQLite keeps any number of indexes on a table, and a
    // name taken twice is the kernel's to find.
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<ProbeSqliteIndex, ProbeSqliteIndexDescriptor> model) => [];

    // One namespace per database for tables and indexes alike: the dialect's own kind, in the
    // scope of the database (#396). The audit of #119 wrote it as a relation of no schema,
    // PostgreSQL's word, since the union had no scope for a database.
    protected override IEnumerable<NameClaim> Claims(ProbeSqliteIndexDescriptor descriptor)
        => [new NameClaim(ProbeSqliteDialect.TablesAndIndexes, new SchemaScope.Database(), descriptor.Name.Name)];
}

/// <summary>SQLite's dialect: where a name is taken, and whether two names are one.</summary>
internal sealed class ProbeSqliteDialect(SchemaDialectDependencies dependencies, int maxIdentifierLength)
    : SchemaDialect(dependencies, maxIdentifierLength)
{
    /// <summary>
    /// The one kind of name SQLite keeps once: a table's and an index's, in the whole database.
    /// A kind of this dialect's own, made once and handed out, as a package's is (#396).
    /// </summary>
    public static NameClaimKind TablesAndIndexes { get; } = new("tables and indexes");

    // A member of a JSON document as SQLite's queries write it: ->> with the name, or with a
    // path from the root for a member of a nested document, and no cast (JsonMemberParityTests).
    public override SqlFragment JsonMember(JsonMember member, SchemaSql sql)
    {
        var path = member.Path.Count == 1 ? Literal(member.Path[0]) : Literal("$." + string.Join(".", member.Path));
        return sql.Fragment($"{member.Container} ->> {path}");
    }

    // A table and an index share the database's one namespace, whatever table the index is on.
    // A constraint's name is taken nowhere: SQLite keeps it in the table's SQL and compares it
    // with nothing. EF Core's provider writes no schema, so none is compared.
    public override IEnumerable<NameClaim> Claims(SchemaModelObject kind, TableRef table, Identifier name) => kind switch
    {
        SchemaModelObject.Table or SchemaModelObject.Index => [new NameClaim(TablesAndIndexes, new SchemaScope.Database(), name)],
        _                                                  => [],
    };

    // SQLite folds the letters of ASCII and nothing else, whatever the database: IX_A and ix_a
    // are one name, IX_Ä and IX_ä two (SqliteExpressionIndexTests has the database's word for
    // both). A rule that decides every pair, written out: no culture's comparison folds exactly
    // these letters on every machine.
    public override NameComparison Compare(Identifier first, Identifier second)
    {
        var (one, other) = (first.Name, second.Name);
        if (one.Length != other.Length) return NameComparison.TwoNames;

        for (var i = 0; i < one.Length; i++)
        {
            if (Folded(one[i]) != Folded(other[i])) return NameComparison.TwoNames;
        }

        return NameComparison.OneName;

        static char Folded(char character) => character is >= 'A' and <= 'Z' ? (char)(character | 0x20) : character;
    }
}

internal sealed class ProbeSqliteOptionsExtension(bool dialect) : IDbContextOptionsExtension
{
    public bool Dialect => dialect;

    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
        if (dialect)
        {
            services.Replace(ServiceDescriptor.Scoped<ISchemaDialect>(provider => new ProbeSqliteDialect(
                new SchemaDialectDependencies(
                    provider.GetRequiredService<ISqlGenerationHelper>(),
                    provider.GetRequiredService<IRelationalTypeMappingSource>()),
                provider.GetRequiredService<IDesignTimeModel>().Model.GetMaxIdentifierLength())));
        }

        services.AddSchemaContributor<ProbeSqliteIndexContributor>();
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(ProbeSqliteOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "using SchemaKit.Probe.Sqlite ";

        public override int GetServiceProviderHashCode() => extension.Dialect ? 1 : 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other)
            => other is ExtensionInfo info && ((ProbeSqliteOptionsExtension)info.Extension).Dialect == extension.Dialect;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo)
            => debugInfo["CodoMetis:SchemaKit:Probe:Sqlite"] = extension.Dialect ? "dialect" : "kernel's dialect";
    }
}

internal static class ProbeSqliteRegistration
{
    public static SqliteDbContextOptionsBuilder UseSchemaKitProbe(this SqliteDbContextOptionsBuilder optionsBuilder, bool dialect = true)
    {
        var core = ((IRelationalDbContextOptionsBuilderInfrastructure)optionsBuilder).OptionsBuilder;
        core.UseSchemaKit();
        ((IDbContextOptionsBuilderInfrastructure)core).AddOrUpdateExtension(new ProbeSqliteOptionsExtension(dialect));
        return optionsBuilder;
    }
}
