using CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SecondProvider.Tests.Harness;

// The trigger's models, and a context with two migrations for them, as Scripted is for the
// index: EF Core's own Migrator writes the scripts and runs the commands, which is how a script,
// an idempotent one and a bundle meet the statement (issue 156).

/// <summary>The models of the trigger's tests.</summary>
public static class Guards
{
    /// <summary>A name with a quote in it: inside the constant the quote is doubled once more.</summary>
    public const string Name = "TR_customer's_guard";

    public const string Refused = "blocked";

    /// <summary>The message, with a quote of its own: a literal inside the statement inside the constant.</summary>
    public const string Message = "it's refused";

    public static readonly ProbeTrigger Guard = new("Name", Refused, Message) { Name = Name };

    private static EntityTypeBuilder<Customer> Customers(ModelBuilder modelBuilder)
        => modelBuilder.Entity<Customer>().ToTable("Customers");

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Customers(modelBuilder);
    }

    public sealed class Guarded : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Customers(modelBuilder).DeclareProbeTrigger(Guard);
    }

    /// <summary>
    /// A trigger whose statement is longer than 4000 characters, more than an <c>nvarchar</c>
    /// of a length holds: the value it refuses is that long.
    /// </summary>
    public sealed class GuardedAtLength : ITestModel
    {
        public static readonly string Long = new('x', 4500);

        public static void Build(ModelBuilder modelBuilder)
            => Customers(modelBuilder).DeclareProbeTrigger(Guard with { Refused = Long });
    }
}

/// <summary>The context the two migrations below belong to. Its model is the last one's.</summary>
public sealed class Guarded(DbContextOptions<Guarded> options) : DbContext(options)
{
    public const string Customers = "20261221000001_Customers";

    public const string Guard = "20261221000002_Guard";

    /// <summary>How the trigger is written in the migration, for a test that shows what the form is for.</summary>
    internal static TriggerWritten Written { get; set; } = TriggerWritten.AsOneConstant;

    protected override void OnModelCreating(ModelBuilder modelBuilder) => Guards.Guarded.Build(modelBuilder);

    internal static Guarded Of(string? connection = null)
        => new(new DbContextOptionsBuilder<Guarded>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseSqlServer(connection ?? Contexts.OfflineSqlServer, o => o.UseSchemaKitProbe())
            .Options);

    /// <summary>The migrations script, or the idempotent one.</summary>
    internal static string Script(MigrationsSqlGenerationOptions options = MigrationsSqlGenerationOptions.Default)
    {
        using var context = Of();
        return context.GetService<IMigrator>().GenerateScript(options: options);
    }
}

/// <summary>One migration of <see cref="Guarded" />: what the differ scaffolds to get from one model to the other.</summary>
public abstract class GuardStep<TFrom, TTo> : Migration
    where TFrom : ITestModel
    where TTo : ITestModel
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        using var from = Contexts.SqlServer<TFrom>();
        using var to = Contexts.SqlServer<TTo>();
        to.Contributor<ProbeTriggerContributor>().Written = Guarded.Written;
        migrationBuilder.Operations.AddRange(from.DiffTo(to));
    }

    /// <summary>The snapshot as it was scaffolded for this step's model, compiled.</summary>
    public override IModel TargetModel
    {
        get
        {
            using var to = Contexts.SqlServer<TTo>();
            return field ??= Snapshots.Of(to).Model;
        }
    }
}

[DbContext(typeof(Guarded))]
[Migration(Guarded.Customers)]
public sealed class CustomersMigration : GuardStep<Nothing, Guards.Bare>;

/// <summary>Adds the trigger.</summary>
[DbContext(typeof(Guarded))]
[Migration(Guarded.Guard)]
public sealed class GuardMigration : GuardStep<Guards.Bare, Guards.Guarded>;
