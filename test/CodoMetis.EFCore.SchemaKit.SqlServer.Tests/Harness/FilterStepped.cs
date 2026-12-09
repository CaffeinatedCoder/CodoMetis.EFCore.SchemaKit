using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with migrations of a filtered index's own, so that EF Core's Migrator writes the
// scripts and applies them, as Stepped does for an index without a condition. The third
// migration renames the column the filter reads, which is the step a script fails at when the
// index is created by a plain statement.

/// <summary>The models the three migrations lead to.</summary>
public static class FilterModels
{
    public const string TaggedName = "IX_tickets_tagged";

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder);
    }

    /// <summary>A key, a column the index carries, and a condition on a third column.</summary>
    public sealed class Tagged : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Tickets.Table(modelBuilder).DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: TaggedName)]);
    }

    /// <summary>The same index after the column its filter reads was renamed.</summary>
    public sealed class Relabelled : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var tickets = Tickets.Table(modelBuilder);
            tickets.Property(x => x.Tag).HasColumnName("Label");
            tickets.DeclareSqlServer(ss => [ss.Nonclustered(x => x.QueueId, where: x => x.Tag != null, include: [x => x.Title], name: TaggedName)]);
        }
    }
}

/// <summary>The context the three migrations below belong to. Its model is the last one's.</summary>
public sealed class FilterStepped(DbContextOptions<FilterStepped> options) : DbContext(options)
{
    public const string Tickets = "20261205100001_Tickets";

    public const string Tagged = "20261205100002_Tagged";

    public const string Relabelled = "20261205100003_Relabelled";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => FilterModels.Relabelled.Build(modelBuilder);

    internal static FilterStepped Of(string? connection = null)
        => new(new DbContextOptionsBuilder<FilterStepped>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

[DbContext(typeof(FilterStepped))]
[Migration(FilterStepped.Tickets)]
public sealed class TicketsMigration : Step<Nothing, FilterModels.Bare>;

[DbContext(typeof(FilterStepped))]
[Migration(FilterStepped.Tagged)]
public sealed class TaggedMigration : Step<FilterModels.Bare, FilterModels.Tagged>;

/// <summary>Renames the column the filter reads: the index is dropped, the column renamed, and the index created on the new name, in one migration.</summary>
[DbContext(typeof(FilterStepped))]
[Migration(FilterStepped.Relabelled)]
public sealed class RelabelledMigration : Step<FilterModels.Tagged, FilterModels.Relabelled>;
