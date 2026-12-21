using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>A hierarchy in one table whose siblings each have a GuestId (#85).</summary>
public abstract class Berth
{
    public int Id { get; set; }
    public int DockId { get; set; }
}

public sealed class BerthStay : Berth
{
    public int GuestId { get; set; }
}

public sealed class BerthHold : Berth
{
    public int GuestId { get; set; }
}

public static class DerivedTypeModels
{
    /// <summary>A key and a carried column of a derived type, and a filter on a sibling's column, declared on the base type.</summary>
    public sealed class Declared : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Berth>().ToTable("Berths").DeclareSqlServer(ss =>
            [
                ss.Nonclustered(x => ((BerthStay)x).GuestId, include: [x => (x as BerthHold)!.GuestId], where: x => ((BerthHold)x).GuestId > 0, name: "IX_stay_guest"),
            ]);
            modelBuilder.Entity<BerthStay>();
            modelBuilder.Entity<BerthHold>();
        }
    }
}
