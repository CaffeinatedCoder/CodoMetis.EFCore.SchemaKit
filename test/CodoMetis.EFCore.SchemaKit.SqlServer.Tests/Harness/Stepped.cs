using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with migrations of the index's own, so that EF Core's Migrator writes the scripts
// and applies them: the history table, the batches, the transactions and, for an idempotent
// script, the IF NOT EXISTS around every command. Each migration holds what the differ scaffolds
// for its step and the compiled snapshot of the model it leads to, which is what a migration
// scaffolded by `dotnet ef` holds.

/// <summary>The context the three migrations below belong to. Its model is the last one's.</summary>
public sealed class Stepped(DbContextOptions<Stepped> options) : DbContext(options)
{
    public const string Invoices = "20261204100001_Invoices";

    public const string Indexes = "20261204100002_Indexes";

    public const string Renumbered = "20261204100003_Renumbered";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => IndexModels.Renumbered.Build(modelBuilder);

    internal static Stepped Of(string? connection = null)
        => new(new DbContextOptionsBuilder<Stepped>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

/// <summary>A model without a table: where the first migration starts.</summary>
public sealed class Nothing : ITestModel
{
    public static void Build(ModelBuilder modelBuilder)
    {
    }
}

/// <summary>One migration: what the differ scaffolds to get from one model to the other.</summary>
public abstract class Step<TFrom, TTo> : Migration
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

/// <summary>The table, with a primary key that is not its clustered index.</summary>
[DbContext(typeof(Stepped))]
[Migration(Stepped.Invoices)]
public sealed class InvoicesMigration : Step<Nothing, IndexModels.BareHeap>;

/// <summary>Adds the clustered index and the nonclustered one with every option.</summary>
[DbContext(typeof(Stepped))]
[Migration(Stepped.Indexes)]
public sealed class IndexesMigration : Step<IndexModels.BareHeap, IndexModels.Both>;

/// <summary>
/// Renames a key's column and changes the index that reads it: the index is dropped, the column
/// renamed, and the index created on the column's new name, all in one migration.
/// </summary>
[DbContext(typeof(Stepped))]
[Migration(Stepped.Renumbered)]
public sealed class RenumberedMigration : Step<IndexModels.Both, IndexModels.Renumbered>;
