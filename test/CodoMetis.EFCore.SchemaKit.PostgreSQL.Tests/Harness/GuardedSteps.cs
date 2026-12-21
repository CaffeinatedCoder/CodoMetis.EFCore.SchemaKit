using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

// A context with migrations of its own, so that EF Core's Migrator writes the scripts and applies
// them: the history table, the transactions and, for an idempotent script, the DO block and its
// IF around every command, which indents every line of a statement (spike D). Each migration holds
// what the differ scaffolds for its step and the compiled snapshot of the model it leads to, which
// is what a migration `dotnet ef` scaffolded holds.

/// <summary>The context the two migrations below belong to. Its model is the last one's.</summary>
public sealed class GuardedSteps(DbContextOptions<GuardedSteps> options) : DbContext(options)
{
    public const string Tickets = "20261221100001_Tickets";

    public const string Guard = "20261221100002_Guard";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => RowConstraintModels.Guarded.Build(modelBuilder);

    internal static GuardedSteps Of(string? connection = null)
    {
        var builder = new DbContextOptionsBuilder<GuardedSteps>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit());
        ((IDbContextOptionsBuilderInfrastructure)builder).AddOrUpdateExtension(new RowTriggerExtension());
        return new(builder.Options);
    }
}

/// <summary>One migration: what the differ scaffolds to get from one model to the other.</summary>
public abstract class GuardStep<TFrom, TTo> : Migration
    where TFrom : ITestModel
    where TTo : ITestModel
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(Contexts.Diff<TFrom, TTo>());

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Operations.AddRange(Contexts.Diff<TTo, TFrom>());

    /// <summary>The snapshot as it was scaffolded for this step's model, compiled.</summary>
    public override IModel TargetModel
    {
        get
        {
            using var to = Contexts.Of<TTo>();
            return field ??= Snapshots.Of(to).Model;
        }
    }
}

/// <summary>The table.</summary>
[DbContext(typeof(GuardedSteps))]
[Migration(GuardedSteps.Tickets)]
public sealed class TicketsMigration : GuardStep<RowConstraintModels.Nothing, RowConstraintModels.GuardedBare>;

/// <summary>The function and the guard that calls it.</summary>
[DbContext(typeof(GuardedSteps))]
[Migration(GuardedSteps.Guard)]
public sealed class GuardMigration : GuardStep<RowConstraintModels.GuardedBare, RowConstraintModels.Guarded>;
