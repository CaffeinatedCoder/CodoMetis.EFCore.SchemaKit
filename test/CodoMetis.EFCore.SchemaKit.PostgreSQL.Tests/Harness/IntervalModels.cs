using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

public sealed class Turn
{
    public int Id { get; set; }
    public TimeSpan Took { get; set; }
    public TimeSpan? Maybe { get; set; }
    public NpgsqlRange<DateOnly> Period { get; set; }
}

/// <summary>Negative intervals of more than a day beside the ones whose literal was right (#665).</summary>
public static class IntervalModels
{
    /// <summary>An interval in the condition of each kind of object, which the golden corpus holds too.</summary>
    public sealed class Turns : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Turn>(turns =>
            {
                turns.ToTable("turns").Property(x => x.Id).ValueGeneratedNever();
                turns.DeclarePostgres(pg =>
                [
                    pg.BTree(x => x.Id, where: x => x.Took != -new TimeSpan(1, 2, 3, 4), name: "ix_named"),
                    pg.Unique(x => x.Id, where: x => x.Maybe < -new TimeSpan(3, 0, 0, 1)),
                    pg.Exclusion(pg.Equal(x => x.Id).Overlaps(x => x.Period), where: x => x.Took == -new TimeSpan(1, 2, 3, 4), name: "ex_took"),
                    pg.DeleteGuard("rc_took", when: x => x.Took == -new TimeSpan(1, 2, 3, 4)),
                    // Not touched: what the mapping writes for these is what they are.
                    pg.BTree(x => x.Id, where: x => x.Took > new TimeSpan(1, 2, 3, 4) && x.Took != -new TimeSpan(2, 3, 4) && x.Took != TimeSpan.FromDays(-1), name: "ix_right"),
                ]);
            });
        }
    }
}
