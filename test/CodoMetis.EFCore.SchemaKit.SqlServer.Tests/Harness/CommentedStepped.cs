using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

// A context with migrations of indexes whose condition by hand ends with a comment and that have
// options behind it (#521), so that EF Core's Migrator writes the scripts and applies them, as
// TerminatedStepped does for a terminator.

/// <summary>The models the migrations lead to, and the one they are compared with.</summary>
public static class CommentedModels
{
    /// <summary>
    /// Each option behind a condition that ends with a line comment. The catalog keeps neither
    /// how an index was built, so the two that say so stand beside a fill factor. The last four
    /// end in what could keep the line break from ending the comment, or have it read as one
    /// inside a string: a backslash, a quote, a quote behind the end of an inner comment, and a
    /// terminator ahead of the comment.
    /// </summary>
    public sealed class WithThem : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- urgent"), fillFactor: 80, name: "IX_filled"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- urgent"), compression: Compression.Page, name: "IX_paged"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- urgent"), compression: Compression.Row, name: "IX_rowed"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- urgent"), fillFactor: 70, compression: Compression.Page, online: true, sortInTempDb: true, name: "IX_every"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- kept in c:\\"), fillFactor: 60, name: "IX_backslash"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 -- it's urgent"), fillFactor: 50, name: "IX_quote"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1 /* one /* in */ it's */"), fillFactor: 40, name: "IX_inner"),
            ss.Nonclustered(x => x.QueueId, where: x => Sql.Raw<bool>("{Rank} > 1; -- urgent"), fillFactor: 30, name: "IX_terminated"),
        ]);
    }

    /// <summary>The same indexes, declared with a lambda, whose statements have no line break.</summary>
    public sealed class WithoutThem : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Tickets.Table(modelBuilder).DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 80, name: "IX_filled"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, compression: Compression.Page, name: "IX_paged"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, compression: Compression.Row, name: "IX_rowed"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 70, compression: Compression.Page, online: true, sortInTempDb: true, name: "IX_every"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 60, name: "IX_backslash"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 50, name: "IX_quote"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 40, name: "IX_inner"),
            ss.Nonclustered(x => x.QueueId, where: x => x.Rank > 1, fillFactor: 30, name: "IX_terminated"),
        ]);
    }
}

/// <summary>The context the three migrations below belong to: the table, the indexes, and the indexes taken out again.</summary>
public sealed class CommentedStepped(DbContextOptions<CommentedStepped> options) : DbContext(options)
{
    public const string Tickets = "20261222200001_Tickets";

    public const string Ranked = "20261222200002_Ranked";

    public const string Unranked = "20261222200003_Unranked";

    protected override void OnModelCreating(ModelBuilder modelBuilder) => FilterModels.Bare.Build(modelBuilder);

    internal static CommentedStepped Of(string? connection = null)
        => new(new DbContextOptionsBuilder<CommentedStepped>()
            .ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning, RelationalEventId.PendingModelChangesWarning))
            .UseSqlServer(connection ?? Contexts.Offline, o => o.UseSchemaKit())
            .Options);
}

[DbContext(typeof(CommentedStepped))]
[Migration(CommentedStepped.Tickets)]
public sealed class CommentedTicketsMigration : Step<Nothing, FilterModels.Bare>;

[DbContext(typeof(CommentedStepped))]
[Migration(CommentedStepped.Ranked)]
public sealed class CommentedRankedMigration : Step<FilterModels.Bare, CommentedModels.WithThem>;

/// <summary>Takes the indexes out. Its way back creates them again.</summary>
[DbContext(typeof(CommentedStepped))]
[Migration(CommentedStepped.Unranked)]
public sealed class CommentedUnrankedMigration : Step<CommentedModels.WithThem, FilterModels.Bare>;
