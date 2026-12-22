using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>
/// What the package's spelling writes for a lambda, read the only way the contract shows it: from
/// a model that declared it and was finalized, resolved as the first migration resolves it. A
/// declaration of this project's own carries the lambda, since an index of SQL Server takes few
/// of the forms the spelling writes (<c>SqlServerFilters</c>): the spelling is held for every
/// lambda, the index for what the server takes.
/// </summary>
internal static class Spelled
{
    /// <summary>The condition as SQL, each column delimited as the dialect delimits it.</summary>
    /// <param name="condition">The condition.</param>
    /// <param name="model">What the model says of the entity type beyond its properties.</param>
    public static string Condition<TEntity>(Expression<Func<TEntity, bool>> condition, Action<EntityTypeBuilder<TEntity>>? model = null)
        where TEntity : class
        => Sql(new SpelledSql("spelled") { Where = Predicate.Of(condition, SqlServerSchema.Spelling) }, model);

    /// <summary>A value as SQL: what a query selects for the lambda.</summary>
    public static string Value<TEntity>(LambdaExpression value, Action<EntityTypeBuilder<TEntity>>? model = null)
        where TEntity : class
        => Sql(new SpelledSql("spelled") { Value = KeyTarget.Of(value, SqlServerSchema.Spelling) }, model);

    /// <summary>The declarations a model is configured with, as they are once it is finalized: each lambda as SQL, with a column as <c>{Path}</c>.</summary>
    public static IReadOnlyList<SpelledSql> Bound<TEntity>(Action<EntityTypeBuilder<TEntity>> model)
        where TEntity : class
    {
        using var context = new OneEntity<TEntity>(model);
        return [.. context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(TEntity))!.GetDeclarations<SpelledSql>()];
    }

    private static string Sql<TEntity>(SpelledSql declaration, Action<EntityTypeBuilder<TEntity>>? model)
        where TEntity : class
    {
        using var context = new OneEntity<TEntity>(entity =>
        {
            model?.Invoke(entity);
            entity.Metadata.Declare([declaration]);
        });

        var operations = context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational());
        return operations.Sql().Single(sql => sql.StartsWith(SpelledSqlContributor.Prefix, StringComparison.Ordinal))[SpelledSqlContributor.Prefix.Length..].TrimEnd(';');
    }

    /// <summary>The package's registration, and this project's declaration beside it.</summary>
    public static DbContextOptionsBuilder UseSpelled(this DbContextOptionsBuilder options, string? connection = null)
    {
        options
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit());
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new SpelledExtension());
        return options;
    }

    private sealed class OneEntity<TEntity>(Action<EntityTypeBuilder<TEntity>> declare) : DbContext
        where TEntity : class
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSpelled().ReplaceService<IModelCacheKeyFactory, PerContext>();

        protected override void OnModelCreating(ModelBuilder modelBuilder) => declare(modelBuilder.Entity<TEntity>());

        // One model for each lambda: the model would otherwise be the first lambda's.
        private sealed class PerContext : IModelCacheKeyFactory
        {
            public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
        }
    }

    private sealed class SpelledExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);

        public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<SpelledSqlContributor>();

        public void Validate(IDbContextOptions options)
        {
        }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;

            public override string LogFragment => "using Spelled ";

            public override int GetServiceProviderHashCode() => 0;

            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;

            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) => debugInfo["Test:Spelled"] = "1";
        }
    }
}

/// <summary>A lambda as the spelling wrote it, and nothing a database holds: a condition, or a value.</summary>
/// <param name="Named">The declaration's name.</param>
public sealed record SpelledSql(string Named) : ISchemaDeclaration<SpelledSql>
{
    public static string OwnerId => "Test.Spelled";

    public string Owner => OwnerId;

    public string Kind => "spelled";

    public string? Name => Named;

    public int Epoch { get; init; } = 1;

    public Predicate? Where { get; init; }

    public KeyTarget? Value { get; init; }

    public void Write(SchemaJsonWriter writer)
    {
        writer.OptionalTemplate("where", Where?.Template);
        writer.OptionalString("column", (Value as KeyTarget.Column)?.Path);
        writer.OptionalTemplate("sql", (Value as KeyTarget.Template)?.Sql);
    }

    public static SpelledSql Read(SchemaDeclarationHeader header, SchemaJsonReader reader)
        => new(header.Name!)
        {
            Epoch = header.Epoch,
            Where = reader.OptionalTemplate("where") is { } where ? new Predicate(where) : null,
            Value = (reader.OptionalString("column"), reader.OptionalTemplate("sql")) switch
            {
                ({ } path, null)     => new KeyTarget.Column(path),
                (null, { } template) => new KeyTarget.Template(template),
                _                    => null,
            },
        };
}

internal sealed record SpelledSqlDescriptor(TableRef Table, QualifiedName Name, SqlFragment Sql) : ISchemaDescriptor
{
    public SchemaScope Scope => new SchemaScope.Table(Table);

    public ValueList<Dependency> Dependencies => Sql.Dependencies;

    public ISchemaDescriptor WithName(QualifiedName name) => this with { Name = name };
}

/// <summary>Writes the lambda's SQL behind a word of its own, where a test reads it. Nothing applies the statement.</summary>
internal sealed class SpelledSqlContributor(SchemaContributorDependencies dependencies)
    : SchemaContributor<SpelledSql, SpelledSqlDescriptor>(dependencies)
{
    public const string Prefix = "SPELLED ";

    public override SchemaPlacement Placement => SchemaPlacement.AfterTables(order: 90);

    protected override SpelledSqlDescriptor Resolve(SpelledSql declaration, TableResolver resolver)
        => new(
            resolver.Table,
            new QualifiedName(null, resolver.Dialect.Identifier(declaration.Named)),
            declaration switch
            {
                { Where: { } where }                 => resolver.Template(where.Template),
                { Value: KeyTarget.Column column }   => resolver.Column(column.Path),
                { Value: KeyTarget.Template value }  => resolver.Template(value.Sql),
                _                                    => throw new InvalidOperationException("Nothing to spell."),
            });

    protected override void Create(SpelledSqlDescriptor descriptor, SchemaSql sql) => sql.Statement($"SPELLED {descriptor.Sql}");

    protected override void Drop(SpelledSqlDescriptor descriptor, SchemaSql sql) => sql.Statement($"UNSPELLED {descriptor.Name.Name}");

    protected override SchemaChange Plan(SpelledSqlDescriptor from, SpelledSqlDescriptor to, SchemaSql sql) => new SchemaChange.Rebuild();

    protected override Impact ImpactOf(SpelledSqlDescriptor descriptor, BaseChange change) => new Impact.RebuildAround();
    protected override IEnumerable<SchemaDiagnostic> Check(SchemaCheck<SpelledSql, SpelledSqlDescriptor> model) => [];
    protected override IEnumerable<NameClaim> Claims(SpelledSqlDescriptor descriptor) => [];
}
