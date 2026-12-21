using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A context with migrations of its own for the declared guard, as <see cref="GuardedSteps" /> is
/// for its function: the tables, the function with a guard, and a change of the column the guard's
/// condition reads, which has the guard out of its way.
/// </summary>
public sealed class DeleteGuardSteps(DbContextOptions<DeleteGuardSteps> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => DeleteGuardModels.ColumnShortened.Build(modelBuilder);

    internal static DeleteGuardSteps Of(string? connection = null)
        => new(new DbContextOptionsBuilder<DeleteGuardSteps>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

[DbContext(typeof(DeleteGuardSteps))]
[Migration("20261221200001_Dossiers")]
public sealed class DossiersMigration : GuardStep<RowConstraintModels.Nothing, DeleteGuardModels.Plain>;

[DbContext(typeof(DeleteGuardSteps))]
[Migration("20261221200002_DossierGuard")]
public sealed class DossierGuardMigration : GuardStep<DeleteGuardModels.Plain, DeleteGuardModels.OnStatus>;

[DbContext(typeof(DeleteGuardSteps))]
[Migration("20261221200003_DossierStatus")]
public sealed class DossierStatusMigration : GuardStep<DeleteGuardModels.OnStatus, DeleteGuardModels.ColumnShortened>;
