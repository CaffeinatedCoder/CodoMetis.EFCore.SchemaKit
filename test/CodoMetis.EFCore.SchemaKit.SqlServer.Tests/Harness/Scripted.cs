using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with a migration, so that EF Core's own Migrator writes the scripts: the history
// table, the batches, the transactions and, for an idempotent script, the IF NOT EXISTS around
// every command.

/// <summary>The context the migration below belongs to.</summary>
public sealed class Scripted(DbContextOptions<Scripted> options) : DbContext(options)
{
    public const string SnapshotIsolation = "20261203000001_SnapshotIsolation";

    /// <summary>The annotation SchemaKit puts on a statement of its own that runs outside a transaction; <c>migrations add</c> writes it into the migration.</summary>
    public const string Stamp = "CodoMetis:SchemaKit:Object";

    /// <summary>False for the control: the statement is then written into the migration's transaction.</summary>
    internal static bool OutsideATransaction { get; set; } = true;

    protected override void OnModelCreating(ModelBuilder modelBuilder) => Models.Bare.Build(modelBuilder);

    internal static Scripted Of(string? connection = null)
        => new(new DbContextOptionsBuilder<Scripted>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

/// <summary>
/// A table, and a statement SQL Server refuses inside a transaction (Msg 226), stamped as
/// SchemaKit stamps its own: the statement spike D measured.
/// </summary>
[DbContext(typeof(Scripted))]
[Migration(Scripted.SnapshotIsolation)]
public sealed class SnapshotIsolationMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            "Orders",
            table => new { Id = table.Column<int>(nullable: false) },
            constraints: table => table.PrimaryKey("PK_Orders", x => x.Id));

        var statement = migrationBuilder.Sql("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON;", suppressTransaction: Scripted.OutsideATransaction);
        if (Scripted.OutsideATransaction) statement.Annotation(Scripted.Stamp, "the statement of SnapshotIsolationMigration");
    }
}
