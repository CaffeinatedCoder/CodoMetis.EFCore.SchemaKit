using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with migrations of an index whose condition by hand ends with a statement terminator
// (#511), so that EF Core's Migrator writes the scripts and applies them, as FilterStepped does
// for a condition that is a lambda.

/// <summary>The models the migrations lead to, and the one they are compared with.</summary>
public static class TerminatedModels
{
    /// <summary>The condition with the terminator, with options behind it and without, and a second one with a line break behind it.</summary>
    public sealed class WithIt : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1;"), name: "IX_ranked"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1; ;\n"), fillFactor: 80, name: "IX_ranked_filled"),
        ]);
    }

    /// <summary>The same two indexes, declared without it.</summary>
    public sealed class WithoutIt : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1"), name: "IX_ranked"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1"), fillFactor: 80, name: "IX_ranked_filled"),
        ]);
    }
}

/// <summary>The context the three migrations below belong to: the table, the indexes, and the indexes taken out again.</summary>
public sealed class TerminatedStepped(DbContextOptions<TerminatedStepped> options) : DbContext(options)
{
    public const string Tickets = "20261222100001_Tickets";

    public const string Ranked = "20261222100002_Ranked";

    public const string Unranked = "20261222100003_Unranked";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => FilterModels.Bare.Build(modelBuilder);

    internal static TerminatedStepped Of(string? connection = null)
        => new(new DbContextOptionsBuilder<TerminatedStepped>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

[DbContext(typeof(TerminatedStepped))]
[Migration(TerminatedStepped.Tickets)]
public sealed class TerminatedTicketsMigration : Step<Nothing, FilterModels.Bare>;

[DbContext(typeof(TerminatedStepped))]
[Migration(TerminatedStepped.Ranked)]
public sealed class TerminatedRankedMigration : Step<FilterModels.Bare, TerminatedModels.WithIt>;

/// <summary>Takes the indexes out. Its way back creates them again, which is what could not be scaffolded.</summary>
[DbContext(typeof(TerminatedStepped))]
[Migration(TerminatedStepped.Unranked)]
public sealed class TerminatedUnrankedMigration : Step<TerminatedModels.WithIt, FilterModels.Bare>;
