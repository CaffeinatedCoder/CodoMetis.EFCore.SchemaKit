using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with two migrations, applied by EF Core's own Migrator: the second moves a table back
// to the default schema and then names it there, as a statement SchemaKit scaffolded for the
// moved table does.

/// <summary>The context the two migrations below belong to.</summary>
public sealed class MovedBack(DbContextOptions<MovedBack> options) : DbContext(options)
{
    public const string InASchema = "20261204000001_InASchema";

    public const string BackToTheDefault = "20261204000002_BackToTheDefault";

    /// <summary>
    /// Whether the second migration has its designer file, which is what builds its target model
    /// and says in it which EF Core scaffolded the migration. False is a migration whose designer
    /// file was deleted.
    /// </summary>
    internal static bool WithItsDesigner { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder) => Models.Bare.Build(modelBuilder);

    internal static MovedBack Of(string connection)
        => new(new DbContextOptionsBuilder<MovedBack>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection, o => o.UseSchemaKit())
            .Options);
}

/// <summary>The table, in a schema of its own.</summary>
[DbContext(typeof(MovedBack))]
[Migration(MovedBack.InASchema)]
public sealed class InASchemaMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema("sales");
        migrationBuilder.CreateTable(
            "Orders",
            schema: "sales",
            columns: table => new { Id = table.Column<int>(nullable: false) },
            constraints: table => table.PrimaryKey("PK_Orders", x => x.Id));
    }
}

/// <summary>
/// The move back to the default schema as EF Core's differ writes it, with no new schema, and a
/// statement for the table where the model has it then.
/// </summary>
[DbContext(typeof(MovedBack))]
[Migration(MovedBack.BackToTheDefault)]
public sealed class BackToTheDefaultMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(name: "Orders", schema: "sales", newName: "Orders", newSchema: null);
        migrationBuilder.Sql("CREATE INDEX [IX_Orders_Id] ON [Orders] ([Id]);");
    }

    // What a designer file holds of the target model that matters here: the version of EF Core
    // that scaffolded the migration.
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
        if (MovedBack.WithItsDesigner) modelBuilder.HasAnnotation("ProductVersion", "11.0.0");
    }
}
