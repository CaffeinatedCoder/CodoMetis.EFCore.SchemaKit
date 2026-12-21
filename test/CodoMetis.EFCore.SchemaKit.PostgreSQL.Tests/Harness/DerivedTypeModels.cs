using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// A hierarchy in one table (#85): three siblings that each have a <c>GuestId</c>, one of them
/// named like another with a digit behind it, and a type derived from a derived type. EF Core
/// gives each sibling's <c>GuestId</c> a column of its own, so a path has to say which it means.
/// </summary>
public abstract class Lodging
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public NpgsqlRange<DateOnly> Period { get; set; }
}

public class LodgingStay : Lodging
{
    public int GuestId { get; set; }
    public int? Nights { get; set; }
    public LodgingAddress Home { get; set; } = new();
}

public sealed class LodgingStay2 : Lodging
{
    public int GuestId { get; set; }
}

public sealed class LodgingHold : Lodging
{
    public int GuestId { get; set; }
}

public sealed class LodgingLongStay : LodgingStay
{
    public int Floor { get; set; }
}

public sealed class LodgingAddress
{
    public string City { get; set; } = "";
}

/// <summary>The models of the tests of a path that names a derived type (#85).</summary>
public static class DerivedTypeModels
{
    public const string Stay = "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.LodgingStay";

    public static EntityTypeBuilder<Lodging> Lodgings(ModelBuilder modelBuilder)
    {
        var lodgings = modelBuilder.Entity<Lodging>().ToTable("lodgings");
        modelBuilder.Entity<LodgingStay>().ComplexProperty(x => x.Home);
        modelBuilder.Entity<LodgingStay2>();
        modelBuilder.Entity<LodgingHold>();
        modelBuilder.Entity<LodgingLongStay>();
        return lodgings;
    }

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lodgings(modelBuilder);
    }

    /// <summary>Every kind of object over a derived type's property, declared on the type that owns the table.</summary>
    public sealed class Declared : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lodgings(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => ((LodgingStay)x).GuestId, name: "ix_stay_guest"),
            pg.Unique(x => ((LodgingStay2)x).GuestId),
            pg.BTree(x => x.RoomId, where: x => ((LodgingHold)x).GuestId != 5, name: "ix_hold"),
            pg.BTree(x => ((LodgingLongStay)x).Floor, name: "ix_floor"),
            pg.BTree(x => ((LodgingStay)x).Home.City, name: "ix_city"),
            pg.BTree(x => x.RoomId, where: x => (x as LodgingStay)!.Nights > 2, name: "ix_nights"),
            pg.Exclusion(pg.Equal(x => ((LodgingStay)x).GuestId).Overlaps(x => x.Period), name: "ex_stay"),
        ]);
    }

    /// <summary>One named index and one without a name: the two whose key and value are held verbatim.</summary>
    public sealed class TwoIndexes : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lodgings(modelBuilder).DeclarePostgres(pg =>
        [
            pg.BTree(x => ((LodgingStay)x).GuestId, name: "ix_stay_guest"),
            pg.Unique(x => ((LodgingStay2)x).GuestId),
        ]);
    }

    /// <summary>The same two as records, with the path as it is stored.</summary>
    public sealed class TwoIndexesAsRecords : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Lodgings(modelBuilder).DeclarePostgresUnchecked(
        [
            new PgIndex.BTree([new BTreeKey(new KeyTarget.Column($"({Stay}).GuestId"))]) { Name = "ix_stay_guest" },
            new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("(CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.LodgingStay2).GuestId"))]) { Unique = new Uniqueness() },
        ]);
    }
}
