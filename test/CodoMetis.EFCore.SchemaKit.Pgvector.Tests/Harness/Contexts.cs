using CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Hnsw;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.Pgvector.Tests.Harness;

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
    public const string Offline = "Host=localhost;Database=schemakit_tests";

    /// <summary>
    /// A context wired as a consumer of pgvector and the satellite wires it. Without a connection
    /// string it builds models and scripts and reaches no server.
    /// </summary>
    public static Db<TModel> Of<TModel>(string? connection = null)
        where TModel : ITestModel
        => new(new DbContextOptionsBuilder<Db<TModel>>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(connection ?? Offline, o => o.UseVector().UseSchemaKitHnsw())
            .Options);

    public static IRelationalModel Relational(this DbContext context)
        => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    /// <summary>
    /// The model as the next diff reads it: scaffolded into a snapshot by EF Core's design-time
    /// services, compiled, loaded and initialized.
    /// </summary>
    public static IRelationalModel Snapshot(this DbContext context)
        => context.GetService<IModelRuntimeInitializer>()
            .Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null)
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

    /// <summary>What the first migration of a model holds.</summary>
    public static IReadOnlyList<MigrationOperation> Initial<TModel>()
        where TModel : ITestModel
    {
        using var context = Of<TModel>();
        return context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational());
    }

    /// <summary>The statements SchemaKit wrote, among EF Core's operations, in their order.</summary>
    public static List<string> Sql(this IEnumerable<MigrationOperation> operations)
        => [.. operations.OfType<SqlOperation>().Select(o => o.Sql)];

    /// <summary>Each operation in its order: SchemaKit's as its SQL, EF Core's as its type.</summary>
    public static List<string> Shape(this IEnumerable<MigrationOperation> operations)
        => [.. operations.Select(o => o is SqlOperation sql ? sql.Sql : o.GetType().Name)];
}
