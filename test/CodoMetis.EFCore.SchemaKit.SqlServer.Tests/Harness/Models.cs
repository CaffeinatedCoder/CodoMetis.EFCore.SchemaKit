using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

public sealed class Customer
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class Order
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public string Number { get; set; } = "";
    public decimal Total { get; set; }
    public DateTime? ShippedAt { get; set; }
}

/// <summary>One model of a test. A context type per model, so no test reads a model another cached.</summary>
public interface ITestModel
{
    static abstract void Build(ModelBuilder modelBuilder);
}

public sealed class Db<TModel>(DbContextOptions<Db<TModel>> options) : DbContext(options)
    where TModel : ITestModel
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => TModel.Build(modelBuilder);
}

internal static class Contexts
{
    public const string Offline = "Server=localhost;Database=schemakit_tests;TrustServerCertificate=True";

    /// <summary>A context wired the way a consumer wires it. Without a connection string it can build models and scripts, and reach no server.</summary>
    public static Db<TModel> Of<TModel>(string? connection = null)
        where TModel : ITestModel
        => new(new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(connection ?? Offline, o => o.UseSchemaKit())
            .Options);

    /// <summary>
    /// The same, with a model of its own for every context: EF Core caches a model by its context
    /// type, and a test that varies one declaration of a model needs each of them built.
    /// </summary>
    public static Db<TModel> Uncached<TModel>()
        where TModel : ITestModel
        => new(new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(Offline, o => o.UseSchemaKit())
            .ReplaceService<IModelCacheKeyFactory, PerContext>()
            .Options);

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    /// <summary>The same provider with the kernel alone: the kernel's own dialect, which is what SQL Server had before this package.</summary>
    public static Db<TModel> KernelAlone<TModel>()
        where TModel : ITestModel
        => new(new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(Offline)
            .UseSchemaKit()
            .Options);

    public static ISchemaDialect Dialect(this DbContext context) => context.GetService<ISchemaDialect>();

    public static IRelationalModel Relational(this DbContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    /// <summary>
    /// The model as the next diff reads it: scaffolded into a snapshot by EF Core's design-time
    /// services, compiled, loaded and initialized. A property bag without CLR types.
    /// </summary>
    public static IRelationalModel Snapshot(this DbContext context)
        => context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();

    /// <summary>
    /// The model's snapshot as EF Core's snapshot generator writes it, compiled, loaded and
    /// initialized, without a migration scaffolded beside it: for a model SchemaKit refuses at the
    /// diff, whose snapshot an earlier version scaffolded.
    /// </summary>
    public static IRelationalModel WrittenSnapshot(this DbContext context)
        => context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Written(context).Model, designTime: true, validationLogger: null)
            .GetRelationalModel();

    /// <summary>What <c>migrations add</c> would scaffold to get from one model to the other.</summary>
    public static IReadOnlyList<MigrationOperation> Diff<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Of<TFrom>();
        using var to = Of<TTo>();
        return to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), to.Relational());
    }

    /// <summary>The same from the first model's snapshot, which is what a consumer's second <c>migrations add</c> diffs.</summary>
    public static IReadOnlyList<MigrationOperation> DiffFromSnapshot<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Of<TFrom>();
        using var to = Of<TTo>();
        return to.GetService<IMigrationsModelDiffer>().GetDifferences(from.Snapshot(), to.Relational());
    }

    /// <summary>And back to the snapshot, which is how EF Core's scaffolder asks for a migration's Down.</summary>
    public static IReadOnlyList<MigrationOperation> DiffToSnapshot<TFrom, TTo>()
        where TFrom : ITestModel
        where TTo : ITestModel
    {
        using var from = Of<TFrom>();
        using var to = Of<TTo>();
        return from.GetService<IMigrationsModelDiffer>().GetDifferences(from.Relational(), to.Snapshot());
    }

    /// <summary>Each operation in its order: SchemaKit's as its SQL, EF Core's as its type.</summary>
    public static List<string> Shape(this IEnumerable<MigrationOperation> operations)
        => [.. operations.Select(o => o is SqlOperation sql ? sql.Sql : o.GetType().Name)];

    /// <summary>The statements SchemaKit wrote, among EF Core's operations, in their order.</summary>
    public static List<string> Sql(this IEnumerable<MigrationOperation> operations)
        => [.. operations.OfType<SqlOperation>().Select(o => o.Sql)];

    public static IModel DesignTimeModel(this DbContext context) => context.GetService<IDesignTimeModel>().Model;
}

public static class Models
{
    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => modelBuilder.Entity<Order>().ToTable("Orders");
    }

    /// <summary>Every kind of object EF Core names itself: a table, a sequence, a primary and an alternate key, a foreign key, an index and a check constraint.</summary>
    public sealed class Sales : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.HasSequence<int>("OrderNumbers");
            modelBuilder.Entity<Customer>().ToTable("Customers");
            modelBuilder.Entity<Order>(order =>
            {
                order.ToTable("Orders", table => table.HasCheckConstraint("CK_Orders_Total", "[Total] >= 0"));
                order.HasAlternateKey(x => x.Number);
                order.HasIndex(x => x.ShippedAt);
                order.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId);
            });
        }
    }

    /// <summary>A model that says the database keeps more of a name than SQL Server does.</summary>
    public sealed class ALongerLimitOfItsOwn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(200);
            modelBuilder.Entity<Order>().ToTable("Orders");
        }
    }

    /// <summary>A model that keeps its own names shorter than the server would.</summary>
    public sealed class AShorterLimitOfItsOwn : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Model.SetMaxIdentifierLength(30);
            modelBuilder.Entity<Order>().ToTable("Orders");
        }
    }
}
