using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

// The consumer's own namespace, as in LegacyFixture.cs: the scaffolded migrations name its context.
namespace Legacy5x.Replay
{
    /// <summary>
    /// The context of <c>test/Fixtures/ComplexIndexes5x/Generator/Replay.cs</c>. The migrations
    /// name it in an attribute and nothing reads its model: what is replayed is the operations.
    /// </summary>
    public sealed class ReplayContext(DbContextOptions<ReplayContext> options) : DbContext(options);

    public sealed class Money
    {
        public string Currency { get; set; } = "";
        public long Cents { get; set; }
    }

    public sealed class Entry
    {
        public int Id { get; set; }
        public string Code { get; set; } = "";
        public string Kind { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Note { get; set; }
        public int Rank { get; set; }
        public int? Score { get; set; }
        public NpgsqlRange<DateOnly> Period { get; set; }
        public Money Amount { get; set; } = new();
    }

    /// <summary>The table of that context's model, for a test that asks its snapshot.</summary>
    public static class ReplayTables
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Entry>().ToTable("entries", "ledger").ComplexProperty(x => x.Amount);
    }
}
