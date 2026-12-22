using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A context with migrations of its own for a row of <c>HasData</c> under a delete guard (#517):
/// the guarded table, the row the guard's condition holds for, and the row taken out again. The
/// Down of the second migration and the Up of the third are the delete the guard stops.
/// </summary>
public sealed class DeleteGuardSeedSteps(DbContextOptions<DeleteGuardSeedSteps> options) : DbContext(options)
{
    public const string Guarded = "20261222200001_GuardedDossiers";

    public const string RowAdded = "20261222200002_ClosedDossierAdded";

    public const string RowTakenOut = "20261222200003_ClosedDossierTakenOut";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => DeleteGuardModels.OnClosedDossiers.Build(modelBuilder);

    internal static DeleteGuardSeedSteps Of(string connection)
        => new(new DbContextOptionsBuilder<DeleteGuardSeedSteps>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseNpgsql(connection, o => o.UseSchemaKit())
            .Options);
}

[DbContext(typeof(DeleteGuardSeedSteps))]
[Migration(DeleteGuardSeedSteps.Guarded)]
public sealed class GuardedDossiersMigration : GuardStep<RowConstraintModels.Nothing, DeleteGuardModels.OnClosedDossiers>;

[DbContext(typeof(DeleteGuardSeedSteps))]
[Migration(DeleteGuardSeedSteps.RowAdded)]
public sealed class ClosedDossierAddedMigration : GuardStep<DeleteGuardModels.OnClosedDossiers, DeleteGuardModels.WithAClosedRow>;

[DbContext(typeof(DeleteGuardSeedSteps))]
[Migration(DeleteGuardSeedSteps.RowTakenOut)]
public sealed class ClosedDossierTakenOutMigration : GuardStep<DeleteGuardModels.WithAClosedRow, DeleteGuardModels.OnClosedDossiers>;
