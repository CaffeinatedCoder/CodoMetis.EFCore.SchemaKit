using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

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

    /// <summary>The same provider with the kernel alone: the kernel's own dialect, which is what SQL Server had before this package.</summary>
    public static Db<TModel> KernelAlone<TModel>()
        where TModel : ITestModel
        => new(new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(Offline)
            .UseSchemaKit()
            .Options);

    public static ISchemaDialect Dialect(this DbContext context) => context.GetService<ISchemaDialect>();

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
