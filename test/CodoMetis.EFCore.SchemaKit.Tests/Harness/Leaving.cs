using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design.Internal;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Design;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>A context whose model is a value of a test: each context builds its own.</summary>
public sealed class ModelOf(DbContextOptions<ModelOf> options, Action<ModelBuilder> build, IModel? snapshot = null) : DbContext(options)
{
    /// <summary>What the last migration left, for EF Core's scaffolder; none for a context that only builds a model.</summary>
    internal IModel? Snapshot { get; } = snapshot;

    protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);
}

/// <summary>
/// What a project asks of EF Core when it leaves the state a snapshot describes (#545). The
/// scaffolder asks for Down whenever Up is not empty, and Down goes to the snapshot, so a refusal
/// met there is a migration that cannot be added; <c>migrations remove</c> asks whether the
/// snapshot differs from the migration it was written with.
/// </summary>
internal static class Leaving
{
    /// <summary>The answer to one of the three questions: the operations, or the refusal in their place.</summary>
    public sealed record Answer(string Way, IReadOnlyList<MigrationOperation> Operations, Exception? Refusal)
    {
        public IReadOnlyList<string> Shape => [.. Operations.Select(operation => operation is SqlOperation sql ? sql.Sql : operation.GetType().Name)];
    }

    public static ModelOf Context(Action<DbContextOptionsBuilder<ModelOf>> provider, Action<ModelBuilder> build, IModel? snapshot = null)
    {
        var options = new DbContextOptionsBuilder<ModelOf>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));
        provider(options);
        options.ReplaceService<IModelCacheKeyFactory, PerContext>();
        if (snapshot is not null) options.ReplaceService<IMigrationsAssembly, OneSnapshot>();
        return new ModelOf(options.Options, build, snapshot);
    }

    /// <summary>The snapshot EF Core's generator writes for a model, compiled: also for one no migration can be made of.</summary>
    public static IModel Written(Action<DbContextOptionsBuilder<ModelOf>> provider, Action<ModelBuilder> build)
    {
        using var context = Context(provider, build);
        return Snapshots.Written(context).Model;
    }

    public static IRelationalModel Own(DbContext context) => context.GetService<IDesignTimeModel>().Model.GetRelationalModel();

    public static IRelationalModel Prepared(DbContext context, IModel snapshot)
        => context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

    /// <summary>Up to the model, Down to the snapshot, and what <c>migrations remove</c> asks, through the differ the context hands out.</summary>
    public static IReadOnlyList<Answer> Ask(DbContext now, IModel snapshot)
    {
        var differ = now.GetService<IMigrationsModelDiffer>();
        var before = Prepared(now, snapshot);
        return
        [
            Try("Up", () => differ.GetDifferences(before, Own(now))),
            Try("Down", () => differ.GetDifferences(Own(now), before)),
            Try("Remove", () => differ.HasDifferences(before, before)
                ? throw new AssertFailedException("The snapshot differs from itself: migrations remove would refuse to take the migration back.")
                : []),
        ];
    }

    private static Answer Try(string way, Func<IReadOnlyList<MigrationOperation>> ask)
    {
        try
        {
            return new Answer(way, ask(), null);
        }
        catch (Exception refused) when (refused is not AssertFailedException)
        {
            return new Answer(way, [], refused);
        }
    }

    /// <summary>The migration <c>dotnet ef migrations add</c> writes, by EF Core's own scaffolder over the snapshot.</summary>
    public static string MigrationsAdd(Action<DbContextOptionsBuilder<ModelOf>> provider, IModel snapshot, Action<ModelBuilder> now)
    {
        using var context = Context(provider, now, snapshot);
        return new DesignTimeServicesBuilder(typeof(Leaving).Assembly, typeof(Leaving).Assembly, new OperationReporter(handler: null), [])
            .Build(context)
            .GetRequiredService<IMigrationsScaffolder>()
            .ScaffoldMigration("Next", rootNamespace: "Scaffolded")
            .MigrationCode;
    }

    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    /// <summary>The migration the snapshot was written with. Nothing makes one: a project has it, and EF Core asks of no other whether its model has changed.</summary>
    private sealed class Last : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder) { }
    }

    /// <summary>A migrations assembly that holds one snapshot, and the name of the migration it was written with.</summary>
    private sealed class OneSnapshot(ICurrentDbContext current) : IMigrationsAssembly
    {
        private sealed class Held(IModel model) : ModelSnapshot
        {
            public override IModel Model => model;

            protected override void BuildModel(ModelBuilder modelBuilder) { }
        }

        public IReadOnlyDictionary<string, TypeInfo> Migrations { get; } = new Dictionary<string, TypeInfo> { ["20260101000000_Last"] = typeof(Last).GetTypeInfo() };

        public ModelSnapshot? ModelSnapshot { get; } = new Held(((ModelOf)current.Context).Snapshot!);

        public Assembly Assembly => typeof(ModelOf).Assembly;

        public void AddMigrations(Assembly additionalMigrationsAssembly) => throw new NotSupportedException();

        public string? FindMigrationId(string nameOrId) => null;

        public Migration CreateMigration(TypeInfo migrationClass, string activeProvider) => throw new NotSupportedException();
    }
}
