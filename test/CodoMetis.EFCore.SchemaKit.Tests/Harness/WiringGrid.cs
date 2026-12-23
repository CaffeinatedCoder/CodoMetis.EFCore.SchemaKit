using CodoMetis.EFCore.SchemaKit.Migrations.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Internal;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>The two services SchemaKit decorates.</summary>
public enum Decorated { Differ, Generator }

/// <summary>What another package does to one of the two services, and on which side of SchemaKit's registration.</summary>
public enum Displacement
{
    None,
    ReplacedBefore, ReplacedAfter,
    KeyedOnEfCoresTypeBefore, KeyedOnEfCoresTypeAfter, KeyedOnSchemaKitsTypeAfter,
    RegisteredByTypeBefore, RegisteredByTypeAfter,
    RegisteredByFactoryBefore, RegisteredByFactoryAfter,
    DecoratingBefore, DecoratingAfter,
    AsASingletonBefore, AsASingletonAfter,
    KeyedBefore, KeyedAfter,
    KeyedSingletonBefore, KeyedSingletonAfter,
}

/// <summary>How the context comes to its options.</summary>
public enum Way
{
    Options, OnConfiguring, AddDbContext, ConfiguredElsewhere, Pool, Factory, PooledFactory,
    WithoutProviderCaching, BuilderCopied, DisplacedOnACopy, ProviderAgainWithout, ProviderFirstWithout,
    SchemaKitAgain, KernelsCallFirst, ModelPerTenant,
    OwnProvider, OwnProviderAddedTwice, OwnProviderOfACopiedCollection, OwnProviderTheOtherFirst,
    Unwired, UnwiredBesideAWiredOne,
}

/// <summary>Where the model the context reads comes from.</summary>
public enum ModelFrom
{
    ItsOwn, DesignTimeModelHandedIn, RuntimeModelHandedIn, SharedCache,
    ModelBuilderOfALivingContext, ModelBuilderOfADisposedContext, UnfinalizedModelOfADisposedContext, ConventionSetOfADisposedContext,
}

/// <summary>
/// Where the declaration is written. The last six are conventions added in
/// <c>ConfigureConventions</c>, whose finalizing ones run behind SchemaKit's binding (#600): one that
/// declares with a lambda or without one, one that adds a condition to what has no lambda, and one
/// that changes how an index is built, of a declaration with a lambda and of one without.
/// </summary>
public enum WrittenIn
{
    OnModelCreating, ConfigurationClass,
    EntityTypeAdded, FinalizingWithALambda, FinalizingWithout, ConditionAddedInFinalizing, ChangeOfALambdasInFinalizing, ChangeOfOneWithoutInFinalizing,
}

public sealed record WiringCell(Provider Provider, Way Way, ModelFrom Model, WrittenIn Site, Decorated Service, Displacement Displacement)
{
    public override string ToString() => $"{Provider} | {Way} | {Model} | {Site} | {(Displacement is Displacement.None ? "nothing" : $"{Service} {Displacement}")}";
}

public sealed class Ware
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Tag { get; set; }
}

/// <summary>The context of every cell. The cells are kept apart by their options, not by their type.</summary>
public class WiredContext(DbContextOptions options) : DbContext(options)
{
    public string? Tenant { get; init; }

    /// <summary>The provider and the site a cell is about, read back from the options as a consumer's context reads nothing of the kind.</summary>
    private WiringCell Cell => this.GetService<IDbContextOptions>().FindExtension<CellExtension>()!.Cell;

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        var (provider, site) = (Cell.Provider, Cell.Site);
        if (site is WrittenIn.EntityTypeAdded) configurationBuilder.Conventions.Add(_ => new WhenAdded(provider));
        else if (site > WrittenIn.EntityTypeAdded) configurationBuilder.Conventions.Add(_ => new WhenFinalized(provider, site));
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        if (Tenant is not null) modelBuilder.HasDefaultSchema(Tenant);
        switch (Cell.Site)
        {
            case WrittenIn.ConfigurationClass: modelBuilder.ApplyConfiguration(new WareConfiguration(Cell.Provider)); break;
            case WrittenIn.OnModelCreating or WrittenIn.ChangeOfALambdasInFinalizing: WiringGrid.Declare(modelBuilder.Entity<Ware>(), Cell.Provider); break;
            case WrittenIn.ConditionAddedInFinalizing or WrittenIn.ChangeOfOneWithoutInFinalizing: WiringGrid.DeclareWithout(modelBuilder.Entity<Ware>(), Cell.Provider); break;
            default: WiringGrid.Map(modelBuilder.Entity<Ware>()); break;
        }
    }

    private sealed class WhenAdded(Provider provider) : IEntityTypeAddedConvention
    {
        public void ProcessEntityTypeAdded(IConventionEntityTypeBuilder entityTypeBuilder, IConventionContext<IConventionEntityTypeBuilder> context)
            => WiringGrid.Declare(new EntityTypeBuilder<Ware>((IMutableEntityType)entityTypeBuilder.Metadata), provider);
    }

    private sealed class WhenFinalized(Provider provider, WrittenIn site) : IModelFinalizingConvention
    {
        public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
        {
            foreach (var entityType in modelBuilder.Metadata.GetEntityTypes().Cast<IMutableEntityType>().ToList())
            {
                switch (site)
                {
                    case WrittenIn.FinalizingWithALambda: WiringGrid.Declare(new EntityTypeBuilder<Ware>(entityType), provider); break;
                    case WrittenIn.FinalizingWithout:     WiringGrid.DeclareWithout(new EntityTypeBuilder<Ware>(entityType), provider); break;
                    default:                              WiringGrid.Change(entityType, provider, site is WrittenIn.ConditionAddedInFinalizing); break;
                }
            }
        }
    }

    private sealed class WareConfiguration(Provider provider) : IEntityTypeConfiguration<Ware>
    {
        public void Configure(EntityTypeBuilder<Ware> builder) => WiringGrid.Declare(builder, provider);
    }
}

/// <summary>The one a container makes: it takes the options of its own type.</summary>
public sealed class ContainedContext(DbContextOptions<ContainedContext> options) : WiredContext(options);

/// <summary>The one that configures itself.</summary>
public sealed class ConfiguringContext(Action<DbContextOptionsBuilder> configure) : WiredContext(new DbContextOptions<ConfiguringContext>())
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => configure(optionsBuilder);
}

/// <summary>
/// Says which cell a context is of, and keeps the cells' internal service providers apart, and with
/// them their model caches: no cell answers from what another one built.
/// </summary>
public sealed class CellExtension(WiringCell cell, int number) : IDbContextOptionsExtension
{
    public WiringCell Cell => cell;
    private int Number => number;

    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);
    public void ApplyServices(IServiceCollection services) { }
    public void Validate(IDbContextOptions options) { }

    private sealed class ExtensionInfo(CellExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;
        public override string LogFragment => "";
        public override int GetServiceProviderHashCode() => extension.Number;
        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo { Extension: CellExtension o } && o.Number == extension.Number;
        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) { }
    }
}

/// <summary>Another package that registers one of the two services in its extension's <c>ApplyServices</c>.</summary>
public sealed class DisplacingExtension(Provider provider, Decorated service, Displacement displacement) : IDbContextOptionsExtension
{
    public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);
    public void ApplyServices(IServiceCollection services) => WiringGrid.Register(services, provider, service, displacement);
    public void Validate(IDbContextOptions options) { }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;
        public override string LogFragment => "";
        public override int GetServiceProviderHashCode() => 0;
        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;
        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) { }
    }
}

/// <summary>A stranger's differ around another: what it decorates decides what it says, and its mark says it was asked.</summary>
public sealed class DecoratingDiffer(IMigrationsModelDiffer inner) : IMigrationsModelDiffer
{
    public bool HasDifferences(IRelationalModel? source, IRelationalModel? target) => inner.HasDifferences(source, target);

    public IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
        => [.. inner.GetDifferences(source, target), new SqlOperation { Sql = OtherDiffer.Marker }];
}

/// <summary>A stranger's differ with no state, as one is that is registered as a singleton: what it needs it takes when it is asked (#611).</summary>
public sealed class StatelessDiffer(IServiceProvider services) : IMigrationsModelDiffer
{
    public bool HasDifferences(IRelationalModel? source, IRelationalModel? target) => GetDifferences(source, target).Count > 0;
    public IReadOnlyList<MigrationOperation> GetDifferences(IRelationalModel? source, IRelationalModel? target)
        => ActivatorUtilities.CreateInstance<OtherDiffer>(services).GetDifferences(source, target);
}

/// <inheritdoc cref="StatelessDiffer" />
public sealed class StatelessGenerator(IServiceProvider services) : IMigrationsSqlGenerator
{
    public IReadOnlyList<MigrationCommand> Generate(IReadOnlyList<MigrationOperation> operations, IModel? model = null, MigrationsSqlGenerationOptions options = default)
        => ActivatorUtilities.CreateInstance<OtherGenerator>(services).Generate(operations, model, options);
}

/// <summary>A stranger's generator, which adds a statement of its own to what the provider's writes.</summary>
public sealed class OtherGenerator(IServiceProvider services, MigrationsSqlGeneratorDependencies dependencies) : IMigrationsSqlGenerator
{
    public const string Marker = "SELECT 2 /* other-generator */";

    private readonly IMigrationsSqlGenerator _inner = (IMigrationsSqlGenerator)ActivatorUtilities.CreateInstance(
        services, WiringGrid.EfCoresType(services.GetRequiredService<Microsoft.EntityFrameworkCore.Storage.IDatabaseProvider>().Name, Decorated.Generator));

    public IReadOnlyList<MigrationCommand> Generate(IReadOnlyList<MigrationOperation> operations, IModel? model = null, MigrationsSqlGenerationOptions options = default)
        => [.. _inner.Generate(operations, model, options), DecoratingGenerator.Marked(dependencies)];
}

public sealed class DecoratingGenerator(IMigrationsSqlGenerator inner, MigrationsSqlGeneratorDependencies dependencies) : IMigrationsSqlGenerator
{
    public IReadOnlyList<MigrationCommand> Generate(IReadOnlyList<MigrationOperation> operations, IModel? model = null, MigrationsSqlGenerationOptions options = default)
        => [.. inner.Generate(operations, model, options), Marked(dependencies)];

    internal static MigrationCommand Marked(MigrationsSqlGeneratorDependencies dependencies)
        => new(dependencies.CommandBuilderFactory.Create().Append(OtherGenerator.Marker).Build(), dependencies.CurrentContext.Context, dependencies.Logger);
}

/// <summary>
/// The ways a context can be built, by what else replaces the two services, by where its model comes
/// from and by where the declaration is written (#599, #601). <see cref="Cells" /> is the product;
/// <see cref="Expected" /> says of each cell which of two ends it has.
/// </summary>
public static class WiringGrid
{
    public const string Name = "ix_wired";

    private static int _numbers;

    // ---- the declaration ------------------------------------------------------------------------

    /// <summary>An index with a condition that is a lambda where the provider has a package: what is bound asks the mapping source.</summary>
    public static void Declare(EntityTypeBuilder<Ware> ware, Provider provider)
    {
        Map(ware);
        switch (provider)
        {
            case Provider.Npgsql:    ware.DeclarePostgres(pg => [pg.BTree(x => x.Name, where: x => x.Tag != null, name: Name)]); break;
            case Provider.SqlServer: ware.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name)], where: x => x.Tag != null, name: Name)]); break;
            default:                 ware.Metadata.Declare([new TestGuard.Unique([new GuardKey(nameof(Ware.Name))]) { Name = Name }]); break;
        }
    }

    public static void Map(EntityTypeBuilder<Ware> ware) => ware.ToTable("wares").Property(x => x.Name).HasMaxLength(50);

    /// <summary>The same index with no lambda left in it: a key that is a property is a path from where it is written.</summary>
    public static void DeclareWithout(EntityTypeBuilder<Ware> ware, Provider provider)
    {
        Map(ware);
        switch (provider)
        {
            case Provider.Npgsql:    ware.DeclarePostgres(pg => [pg.BTree(x => x.Name, name: Name)]); break;
            case Provider.SqlServer: ware.DeclareSqlServer(ss => [ss.Nonclustered([ss.Key(x => x.Name)], name: Name)]); break;
            default:                 ware.Metadata.Declare([new TestGuard.Unique([new GuardKey(nameof(Ware.Name))]) { Name = Name }]); break;
        }
    }

    /// <summary>What a convention's loop does to what is declared: a condition with a lambda, or how an index is built.</summary>
    public static void Change(IMutableEntityType entityType, Provider provider, bool condition) => _ = provider switch
    {
        Provider.Npgsql    => entityType.Redeclare<PgIndex>(index => condition
            ? index.AndWhereUnchecked(PgSchema.Where<object>(x => SchemaKit.Sql.Raw<bool>("{Tag} IS NOT NULL")).Predicate)
            : ((PgIndex.BTree)index) with { Concurrently = true }),
        Provider.SqlServer => entityType.Redeclare<SqlServerIndex>(index => condition
            ? ((SqlServerIndex.Nonclustered)index).AndWhereUnchecked(SqlServerSchema.Where<object>(x => SchemaKit.Sql.Raw<bool>("{Tag} IS NOT NULL")).Predicate)
            : ((SqlServerIndex.Nonclustered)index) with { Online = true }),
        _                  => entityType.Redeclare<TestGuard>(guard => ((TestGuard.Unique)guard) with { Concurrently = true }),
    };

    // ---- SchemaKit's registration ------------------------------------------------------------------

    public static void Wire(DbContextOptionsBuilder options, Provider provider, bool schemaKit = true)
    {
        _ = provider switch
        {
            Provider.Npgsql    => options.UseNpgsql("Host=localhost;Database=x", o => { if (schemaKit) o.UseSchemaKit(); }),
            Provider.SqlServer => options.UseSqlServer("Server=localhost;Database=x;TrustServerCertificate=true", o => { if (schemaKit) o.UseSchemaKit(); }),
            _                  => options.UseSqlite("Data Source=x.db"),
        };
        if (provider is not Provider.Sqlite || !schemaKit) return;

        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new SampleExtension());
        options.UseSchemaKit();
    }

    private static IServiceCollection AddSchemaKit(IServiceCollection services, Provider provider) => provider switch
    {
        Provider.Npgsql    => services.AddEntityFrameworkSchemaKitNpgsql(),
        Provider.SqlServer => services.AddEntityFrameworkSchemaKitSqlServer(),
        _                  => services.AddSchemaContributor<TestGuardContributor>().AddEntityFrameworkSchemaKit(),
    };

    private sealed class SampleExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);
        public void ApplyServices(IServiceCollection services) => services.AddSchemaContributor<TestGuardContributor>();
        public void Validate(IDbContextOptions options) { }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;
            public override string LogFragment => "";
            public override int GetServiceProviderHashCode() => 0;
            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;
            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) { }
        }
    }

    // ---- the other package's -----------------------------------------------------------------------

    public static bool IsAfter(Displacement displacement) => displacement.ToString().EndsWith("After", StringComparison.Ordinal);

    /// <summary>Whether it is an entry of the options' <c>ReplaceService</c>, and not a registration.</summary>
    public static bool IsReplacement(Displacement displacement) => displacement is
        Displacement.ReplacedBefore or Displacement.ReplacedAfter or
        Displacement.KeyedOnEfCoresTypeBefore or Displacement.KeyedOnEfCoresTypeAfter or Displacement.KeyedOnSchemaKitsTypeAfter;

    /// <summary>The type another package's service has in a cell, which is the one SchemaKit wraps or refuses.</summary>
    public static Type OtherType(Decorated service, Displacement displacement) => displacement switch
    {
        Displacement.DecoratingBefore or Displacement.DecoratingAfter => service is Decorated.Differ ? typeof(DecoratingDiffer) : typeof(DecoratingGenerator),
        Displacement.AsASingletonBefore or Displacement.AsASingletonAfter or Displacement.KeyedSingletonBefore or Displacement.KeyedSingletonAfter
            => service is Decorated.Differ ? typeof(StatelessDiffer) : typeof(StatelessGenerator),
        _ => service is Decorated.Differ ? typeof(OtherDiffer) : typeof(OtherGenerator),
    };

    /// <summary>A registration under a key is none of the service: who asks for the service never gets it (#611).</summary>
    public static bool IsKeyed(Displacement displacement) => displacement is
        Displacement.KeyedBefore or Displacement.KeyedAfter or Displacement.KeyedSingletonBefore or Displacement.KeyedSingletonAfter;

    /// <summary>EF Core's differ, or the provider's own generator.</summary>
    public static Type EfCoresType(string provider, Decorated service) => service is Decorated.Differ
        ? typeof(MigrationsModelDiffer)
        : provider switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL"   => typeof(Npgsql.EntityFrameworkCore.PostgreSQL.Migrations.NpgsqlMigrationsSqlGenerator),
            "Microsoft.EntityFrameworkCore.SqlServer" => typeof(SqlServerMigrationsSqlGenerator),
            _                                         => typeof(SqliteMigrationsSqlGenerator),
        };

    public static string NameOf(Provider provider) => provider switch
    {
        Provider.Npgsql    => "Npgsql.EntityFrameworkCore.PostgreSQL",
        Provider.SqlServer => "Microsoft.EntityFrameworkCore.SqlServer",
        _                  => "Microsoft.EntityFrameworkCore.Sqlite",
    };

    /// <summary>The other package's registration in a service collection.</summary>
    public static void Register(IServiceCollection services, Provider provider, Decorated service, Displacement displacement)
    {
        var registered = service is Decorated.Differ ? typeof(IMigrationsModelDiffer) : typeof(IMigrationsSqlGenerator);
        var other      = OtherType(service, displacement);
        var last       = services.LastOrDefault(d => d.ServiceType == registered);
        services.Add(displacement switch
        {
            Displacement.RegisteredByTypeBefore or Displacement.RegisteredByTypeAfter
                => ServiceDescriptor.Scoped(registered, other),
            Displacement.RegisteredByFactoryBefore or Displacement.RegisteredByFactoryAfter
                => ServiceDescriptor.Scoped(registered, p => ActivatorUtilities.CreateInstance(p, other)),
            Displacement.AsASingletonBefore or Displacement.AsASingletonAfter         => ServiceDescriptor.Singleton(registered, other),
            Displacement.KeyedBefore or Displacement.KeyedAfter                       => ServiceDescriptor.KeyedScoped(registered, "other", other),
            Displacement.KeyedSingletonBefore or Displacement.KeyedSingletonAfter     => ServiceDescriptor.KeyedSingleton(registered, "other", other),
            _   => ServiceDescriptor.Scoped(registered, p => ActivatorUtilities.CreateInstance(p, other, last switch
            {
                { ImplementationFactory: { } factory } => factory(p),
                { ImplementationType: { } type }       => ActivatorUtilities.CreateInstance(p, type),
                _                                      => ActivatorUtilities.CreateInstance(p, EfCoresType(NameOf(provider), service)),
            })),
        });
    }

    /// <summary>The other package's call on the options.</summary>
    private static void Displace(DbContextOptionsBuilder options, WiringCell cell)
    {
        var (service, implementation) = cell.Service is Decorated.Differ
            ? (typeof(IMigrationsModelDiffer), typeof(OtherDiffer))
            : (typeof(IMigrationsSqlGenerator), typeof(OtherGenerator));
        var schemaKits = cell.Service is Decorated.Differ ? typeof(SchemaKitModelDiffer) : typeof(SchemaKitSqlGenerator);

        switch (cell.Displacement)
        {
            case Displacement.None: break;
            case Displacement.ReplacedBefore or Displacement.ReplacedAfter: Replace(service, implementation); break;
            case Displacement.KeyedOnEfCoresTypeBefore or Displacement.KeyedOnEfCoresTypeAfter:
                Replace(service, EfCoresType(NameOf(cell.Provider), cell.Service), implementation); break;
            case Displacement.KeyedOnSchemaKitsTypeAfter: Replace(service, schemaKits, implementation); break;
            default:
                ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new DisplacingExtension(cell.Provider, cell.Service, cell.Displacement));
                break;
        }

        void Replace(params Type[] types) => typeof(DbContextOptionsBuilder).GetMethods()
            .Single(m => m.Name == nameof(DbContextOptionsBuilder.ReplaceService) && m.DeclaringType == typeof(DbContextOptionsBuilder) && m.GetGenericArguments().Length == types.Length)
            .MakeGenericMethod(types).Invoke(options, null);
    }

    // ---- the cells -----------------------------------------------------------------------------------

    public static bool IsOwnProvider(Way way) => way is Way.OwnProvider or Way.OwnProviderAddedTwice or Way.OwnProviderOfACopiedCollection or Way.OwnProviderTheOtherFirst;

    /// <summary>
    /// Every way with a model of its own, and every source of a model with the ways that differ in how
    /// EF Core comes to the context's services: options, a pool, and a provider the caller owns.
    /// </summary>
    public static IEnumerable<WiringCell> Cells(Provider provider)
        => from way in Enum.GetValues<Way>()
           from model in Enum.GetValues<ModelFrom>()
           from site in Enum.GetValues<WrittenIn>()
           from service in Enum.GetValues<Decorated>()
           from displacement in Enum.GetValues<Displacement>()
           let cell = new WiringCell(provider, way, model, site, service, displacement)
           where Exists(cell)
           select cell;

    /// <summary>Without SchemaKit nothing of it is displaced; the model it is handed all the same is the residual C18 and C23 hold.</summary>
    public static bool IsUnwired(Way way) => way is Way.Unwired or Way.UnwiredBesideAWiredOne;

    private static bool Exists(WiringCell cell)
        => (!IsUnwired(cell.Way) || cell is { Displacement: Displacement.None, Model: ModelFrom.ItsOwn })
           // Nothing displaced is one cell and not one for each service.
           && (cell.Displacement is not Displacement.None || cell.Service is Decorated.Differ)
           // These two make the other package's call on options SchemaKit is on already.
           && (cell.Way is not (Way.ConfiguredElsewhere or Way.DisplacedOnACopy) || cell.Displacement is Displacement.None || IsAfter(cell.Displacement))
           // A copy is about what is registered in the copy.
           && (cell.Way is not Way.OwnProviderOfACopiedCollection || cell.Displacement is Displacement.None || IsAfter(cell.Displacement))
           // The other package first is about what it registers ahead of the provider's services; OwnProvider has it between the two.
           && (cell.Way is not Way.OwnProviderTheOtherFirst || cell.Displacement is not Displacement.None && !IsAfter(cell.Displacement))
           // What a caller-owned provider and a ReplaceService entry are together is EF Core's to refuse (C16).
           && (!IsOwnProvider(cell.Way) || !IsReplacement(cell.Displacement))
           && (cell.Model is ModelFrom.ItsOwn || cell.Way is Way.Options or Way.Pool or Way.OwnProvider or Way.OwnProviderOfACopiedCollection or Way.OwnProviderTheOtherFirst)
           // The site is the context's own model's; a model builder of one's own is configured by the caller.
           && (cell.Site is WrittenIn.OnModelCreating || cell.Model is ModelFrom.ItsOwn || cell is { Site: WrittenIn.ConfigurationClass, Model: ModelFrom.DesignTimeModelHandedIn })
           // Beside a wired one there is a wired one only where its model is built.
           && (cell.Way is not Way.UnwiredBesideAWiredOne || !IsRefusedBehindTheBinding(cell.Site))
           // The sample contract has no lambda to write.
           && (cell.Provider is not Provider.Sqlite || !IsRefusedBehindTheBinding(cell.Site));

    /// <summary>A finalizing convention that declares with a lambda, adds one, or changes what was declared with one.</summary>
    public static bool IsRefusedBehindTheBinding(WrittenIn site)
        => site is WrittenIn.FinalizingWithALambda or WrittenIn.ConditionAddedInFinalizing or WrittenIn.ChangeOfALambdasInFinalizing;

    /// <summary>
    /// Whether the refusal comes while the services are registered, before there is a context: the
    /// collection of a caller-owned provider is read where SchemaKit is added to it (#617).
    /// </summary>
    public static bool IsRefusedAtTheRegistration(WiringCell cell) => cell.Way is Way.OwnProviderTheOtherFirst && IsKeyed(cell.Displacement);

    /// <summary>
    /// Whether a query runs in a cell that ends in a refusal. A keyed registration ahead of the
    /// provider leaves nothing to wrap, and that is asked where a model is built: a context that is
    /// handed its model, or finds it in a cache, is refused at its first diff (#617).
    /// </summary>
    public static bool QueriesBeforeTheRefusal(WiringCell cell)
        => !IsOwnProvider(cell.Way) && cell.Way is not Way.ProviderFirstWithout && cell.Model is not ModelFrom.ItsOwn
           && cell.Displacement is Displacement.KeyedBefore or Displacement.KeyedSingletonBefore;

    // ---- what each cell is to end in ---------------------------------------------------------------

    /// <summary>The refusal a cell is to end in, as a part of its message, or null for the object.</summary>
    public static string? Expected(WiringCell cell)
    {
        // Without SchemaKit what is refused is the declaration, wherever it is written.
        if (IsUnwired(cell.Way)) return "UseSchemaKit() is not on this context's options";

        // A displaced service is refused before the model is built, and so before a convention runs.
        if (Displaced(cell) is { } displaced) return displaced;
        return cell.Site switch
        {
            WrittenIn.FinalizingWithALambda => "has a lambda, and the convention that declares it runs when the model is finalized",
            WrittenIn.ConditionAddedInFinalizing or WrittenIn.ChangeOfALambdasInFinalizing => "and the convention that changes it runs when the model is finalized",
            _ => null,
        };
    }

    private static string? Displaced(WiringCell cell)
    {
        // In options the package's extension is ahead of the provider's unless the provider is called first, and
        // EF Core rewrites every registration of a service it has a replacement for, a keyed one too. A second
        // UseSchemaKit() leaves the extensions in the order they were in.
        var registered = cell.Service is Decorated.Differ ? nameof(IMigrationsModelDiffer) : nameof(IMigrationsSqlGenerator);
        var onlyKeyed  = $"No {registered} is registered for SchemaKit to wrap. Another package registers one under a key";
        if (IsRefusedAtTheRegistration(cell)) return onlyKeyed;
        if (!IsOwnProvider(cell.Way))
        {
            if (cell.Displacement is Displacement.AsASingletonAfter or Displacement.KeyedSingletonAfter) return $"Another package registers {registered} as a singleton behind SchemaKit";
            if (cell.Displacement is Displacement.KeyedBefore or Displacement.KeyedSingletonBefore && cell.Way is not Way.ProviderFirstWithout) return onlyKeyed;
        }
        if (!IsAfter(cell.Displacement) || IsKeyed(cell.Displacement)) return null;

        // SchemaKit is called again behind the other package, which makes that call the later one.
        if (cell.Way is Way.SchemaKitAgain && cell.Displacement is not Displacement.KeyedOnSchemaKitsTypeAfter) return null;

        var other = OtherType(cell.Service, cell.Displacement);
        if (cell.Displacement is Displacement.ReplacedAfter) return $"ReplaceService<{registered}, {other.Name}>() was called after UseSchemaKit() and displaced it";
        if (cell.Displacement is Displacement.KeyedOnSchemaKitsTypeAfter || IsOwnProvider(cell.Way)) return $"{registered} is '{other.FullName}', not SchemaKit's";
        return null;
    }

    // ---- making the contexts of a cell ----------------------------------------------------------------

    /// <summary>What makes the contexts of a cell, as often as it is called: a second one meets the caches the first one filled.</summary>
    public static Func<WiredContext> Contexts(WiringCell cell)
    {
        var number = Interlocked.Increment(ref _numbers);
        var model  = Model(cell);
        var cache  = cell.Model is ModelFrom.SharedCache ? SharedCache(cell) : null;

        void Base(DbContextOptionsBuilder o)
        {
            o.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning));
            ((IDbContextOptionsBuilderInfrastructure)o).AddOrUpdateExtension(new CellExtension(cell, number));
            if (model is not null) o.UseModel(model);
            if (cache is not null && !IsOwnProvider(cell.Way)) o.UseMemoryCache(cache);
        }
        void Displaced(DbContextOptionsBuilder o, Action<DbContextOptionsBuilder> wire)
        {
            if (!IsAfter(cell.Displacement)) Displace(o, cell);
            wire(o);
            if (IsAfter(cell.Displacement)) Displace(o, cell);
        }
        void All(DbContextOptionsBuilder o)
        {
            Base(o);
            Displaced(o, x => Wire(x, cell.Provider));
        }
        Func<WiredContext> From(Action<DbContextOptionsBuilder> configure)
        {
            var builder = new DbContextOptionsBuilder<WiredContext>();
            configure(builder);
            return () => new WiredContext(builder.Options);
        }
        Func<WiredContext> Contained(Func<IServiceCollection, IServiceCollection> add)
        {
            var services = add(new ServiceCollection()).BuildServiceProvider();
            return () => services.CreateScope().ServiceProvider.GetRequiredService<ContainedContext>();
        }
        Func<WiredContext> Made(Func<IServiceCollection, IServiceCollection> add)
        {
            var factory = add(new ServiceCollection()).BuildServiceProvider().GetRequiredService<IDbContextFactory<ContainedContext>>();
            return factory.CreateDbContext;
        }

        switch (cell.Way)
        {
            case Way.Options:                return From(All);
            case Way.OnConfiguring:          return () => new ConfiguringContext(All);
            case Way.AddDbContext:           return Contained(s => s.AddDbContext<ContainedContext>(All));
            case Way.ConfiguredElsewhere:    return Contained(s => s.ConfigureDbContext<ContainedContext>(o => { Base(o); Wire(o, cell.Provider); }).AddDbContext<ContainedContext>(o => Displace(o, cell)));
            case Way.Pool:                   return Contained(s => s.AddDbContextPool<ContainedContext>(All));
            case Way.Factory:                return Made(s => s.AddDbContextFactory<ContainedContext>(All));
            case Way.PooledFactory:          return Made(s => s.AddPooledDbContextFactory<ContainedContext>(All));
            case Way.WithoutProviderCaching: return From(o => { All(o); o.EnableServiceProviderCaching(false); });
            case Way.ProviderAgainWithout:   return From(o => { All(o); if (cell.Provider is not Provider.Sqlite) Wire(o, cell.Provider, schemaKit: false); });
            case Way.ProviderFirstWithout:   return From(o => { Wire(o, cell.Provider, schemaKit: false); All(o); });
            case Way.SchemaKitAgain:         return From(o => { All(o); Wire(o, cell.Provider); });
            case Way.Unwired:                return From(o => { Base(o); Wire(o, cell.Provider, schemaKit: false); });
            case Way.UnwiredBesideAWiredOne:
            {
                using var wired = From(All)();
                _ = wired.Model;
                return From(o => { Base(o); Wire(o, cell.Provider, schemaKit: false); });
            }
            case Way.KernelsCallFirst:       return From(o => { Base(o); if (!IsAfter(cell.Displacement)) Displace(o, cell); o.UseSchemaKit(); Wire(o, cell.Provider); if (IsAfter(cell.Displacement)) Displace(o, cell); });
            case Way.BuilderCopied:
            {
                var builder = new DbContextOptionsBuilder<WiredContext>();
                All(builder);
                var copy = new DbContextOptionsBuilder<WiredContext>(builder.Options).EnableSensitiveDataLogging();
                return () => new WiredContext(copy.Options);
            }
            case Way.DisplacedOnACopy:
            {
                var builder = new DbContextOptionsBuilder<WiredContext>();
                Base(builder);
                Wire(builder, cell.Provider);
                var copy = new DbContextOptionsBuilder<WiredContext>(builder.Options);
                Displace(copy, cell);
                return () => new WiredContext(copy.Options);
            }
            case Way.ModelPerTenant:
            {
                var tenants = 0;
                var builder = new DbContextOptionsBuilder<WiredContext>();
                All(builder);
                builder.ReplaceService<IModelCacheKeyFactory, TenantKey>();
                return () => new WiredContext(builder.Options) { Tenant = $"t{++tenants}" };
            }
            default:
            {
                IServiceCollection services = new ServiceCollection();
                var ahead = cell.Way is Way.OwnProviderTheOtherFirst;
                if (ahead) Register(services, cell.Provider, cell.Service, cell.Displacement);
                services.AddProvider(cell.Provider);
                if (cache is not null) services.AddSingleton(cache);
                if (!ahead && cell.Displacement is not Displacement.None && !IsAfter(cell.Displacement)) Register(services, cell.Provider, cell.Service, cell.Displacement);
                AddSchemaKit(services, cell.Provider);
                if (cell.Way is Way.OwnProviderAddedTwice) AddSchemaKit(services, cell.Provider);
                if (cell.Way is Way.OwnProviderOfACopiedCollection)
                {
                    IServiceCollection copy = new ServiceCollection();
                    foreach (var descriptor in services) copy.Add(descriptor);
                    services = copy;
                }
                if (IsAfter(cell.Displacement)) Register(services, cell.Provider, cell.Service, cell.Displacement);

                var provider = services.BuildServiceProvider();
                return From(o => { Base(o); o.UseInternalServiceProvider(provider); Wire(o, cell.Provider); });
            }
        }
    }

    public sealed class TenantKey : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.GetType(), ((WiredContext)context).Tenant, designTime);
    }

    // ---- where a model comes from: another context, wired and with nothing displaced ----------------

    private static WiringCell Plain(WiringCell cell) => new(cell.Provider, Way.Options, ModelFrom.ItsOwn, cell.Site, Decorated.Differ, Displacement.None);

    private static IModel? Model(WiringCell cell)
    {
        if (cell.Model is ModelFrom.ItsOwn or ModelFrom.SharedCache) return null;

        var first = Contexts(Plain(cell))();
        try
        {
            switch (cell.Model)
            {
                case ModelFrom.DesignTimeModelHandedIn: return first.GetService<IDesignTimeModel>().Model;
                case ModelFrom.RuntimeModelHandedIn:    return first.Model;
                case ModelFrom.ConventionSetOfADisposedContext:
                {
                    var conventions = ConventionSet.CreateConventionSet(first);
                    first.Dispose();
                    return Built(conventions, finalize: true);
                }
                case var from: return Built(ConventionSet.CreateConventionSet(first), finalize: from is not ModelFrom.UnfinalizedModelOfADisposedContext);
            }
        }
        finally
        {
            if (cell.Model is not ModelFrom.ModelBuilderOfALivingContext) first.Dispose();
        }

        IModel Built(ConventionSet conventions, bool finalize)
        {
            var builder = new ModelBuilder(conventions);
            Declare(builder.Entity<Ware>(), cell.Provider);
            return finalize ? builder.FinalizeModel() : (IModel)builder.Model;
        }
    }

    /// <summary>
    /// A cache another context of the same type filled. EF Core's key is the context's type, so this
    /// is a context of the type the cell makes, wired and with nothing displaced.
    /// </summary>
    private static IMemoryCache SharedCache(WiringCell cell)
    {
        var cache = new MemoryCache(new MemoryCacheOptions());
        if (cell.Way is Way.Pool) Fill<ContainedContext>(o => new ContainedContext(o));
        else Fill<WiredContext>(o => new WiredContext(o));
        return cache;

        void Fill<TContext>(Func<DbContextOptions<TContext>, WiredContext> make) where TContext : WiredContext
        {
            var builder = new DbContextOptionsBuilder<TContext>();
            ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new CellExtension(cell, Interlocked.Increment(ref _numbers)));
            builder.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning));
            builder.UseMemoryCache(cache);
            Wire(builder, cell.Provider);
            using var first = make(builder.Options);
            _ = first.Model;
            _ = first.GetService<IDesignTimeModel>().Model;
        }
    }
}
