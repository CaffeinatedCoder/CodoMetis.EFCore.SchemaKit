using Microsoft.EntityFrameworkCore;
using NpgsqlTypes;

// Compiled twice: by the consumer of the published 5.6.0 that scaffolds ../ScaffoldedLeaving, and
// by the tests, which move the project on. Nothing here is 5.x's.
namespace Legacy5x.Leaving;

public class Crate
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public string? Label { get; set; }
}

public sealed class SealedCrate : Crate;

public class Rental
{
    public int Id { get; set; }
    public int UnitId { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public sealed class CarRental : Rental;

/// <summary>An abstract root, whose one table is a derived type's.</summary>
public abstract class Pallet
{
    public int Id { get; set; }
    public int DepotId { get; set; }
}

public sealed class WoodenPallet : Pallet;

/// <summary>The same for a constraint.</summary>
public abstract class Loan
{
    public int Id { get; set; }
    public int UnitId { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public sealed class ToolLoan : Loan;

public sealed class Reading
{
    public int Id { get; set; }
    public string? State { get; set; }
}

public sealed class Order
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public string? Label { get; set; }
}

public sealed class Parcel
{
    public int Id { get; set; }
    public int Shelf { get; set; }
    public string? Label { get; set; }
}

public sealed class Sheet
{
    public int Id { get; set; }
    public SheetContent Content { get; set; } = new();
}

public sealed class SheetContent
{
    public int Rank { get; set; }
    public SheetCounts Counts { get; set; } = new();
}

public sealed class SheetCounts
{
    public int Null { get; set; }
}

public sealed class Booking
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public sealed class Slot
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
}

public sealed class Memo
{
    public int Id { get; set; }
    public string Text { get; set; } = "";
}

public static class LeavingTables
{
    /// <summary>33 letters, which EF Core counts, and 66 bytes, which PostgreSQL does.</summary>
    public const string LongInBytes = "ДатаПоследнегоИзмененияСостоянияЯ";

    public static readonly string LongCollation = new('c', 64);

    public static void Build(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Crate>().UseTpcMappingStrategy().ToTable("crates");
        modelBuilder.Entity<SealedCrate>().ToTable("crates_that_were_sealed_by_customs_before_departure");
        modelBuilder.Entity<Rental>().UseTpcMappingStrategy().ToTable("rentals");
        modelBuilder.Entity<CarRental>().ToTable("rentals_of_cars_that_were_booked_through_an_agency");
        modelBuilder.Entity<Pallet>().UseTpcMappingStrategy();
        modelBuilder.Entity<WoodenPallet>().ToTable("pallets_that_were_built_of_wood_by_the_depot");
        modelBuilder.Entity<Loan>().UseTpcMappingStrategy();
        modelBuilder.Entity<ToolLoan>().ToTable("loans_of_tools_that_were_paid_for_in_advance");
        modelBuilder.Entity<Reading>().ToTable("readings").Property(x => x.State).HasColumnName(LongInBytes);
        modelBuilder.Entity<Order>().ToTable("orders");
        modelBuilder.Entity<Parcel>().ToTable("parcels").SplitToTable("parcel_labels", t => t.Property(x => x.Label));
        modelBuilder.Entity<Sheet>().ToTable("sheets").ComplexProperty(x => x.Content, c => { c.ToJson(); c.ComplexProperty(x => x.Counts); });
        modelBuilder.Entity<Booking>().ToTable("bookings");
        modelBuilder.Entity<Slot>().ToTable("slots");
        modelBuilder.Entity<Memo>().ToTable("memos");
    }
}
