using EFCore.ComplexIndexes;
using EFCore.ComplexIndexes.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Legacy5x.Leaving;

// What 5.6.0 scaffolds and a declaration of CodoMetis.EFCore.SchemaKit is refused for
// (CodoMetis.EFCore.SchemaKit#545): a project that holds one of these has to get off it all the
// same. One entity type for each, so that a test can ask about one at a time.

public sealed class LeavingContext(DbContextOptions<LeavingContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        LeavingTables.Build(modelBuilder);

        // The copy in the derived type's table has a name over 63 bytes, which 5.x shortens with '~':
        // a stated name with the table's behind it, a default name, and a constraint's.
        modelBuilder.Entity<Crate>().HasComplexIndex(x => x.DepotId, indexName: "ix_crates_by_depot_for_the_inventory_of_the_whole_warehouse");
        modelBuilder.Entity<Crate>().HasComplexCompositeIndex(x => new { x.DepotId, x.Label });
        modelBuilder.Entity<Rental>().HasExclusionConstraint(c => c.WithEquality(x => x.UnitId).WithOverlaps(x => x.During).HasName("ex_no_two_rentals_of_one_unit_at_the_same_time"));

        // An abstract root with one table below it: the stated name gets the table's behind it all the same.
        modelBuilder.Entity<Pallet>().HasComplexIndex(x => x.DepotId, indexName: "ix_pallets_by_depot_for_the_inventory");
        modelBuilder.Entity<Loan>().HasExclusionConstraint(c => c.WithEquality(x => x.UnitId).WithOverlaps(x => x.During).HasName("ex_no_two_loans_of_one_unit_at_the_same_time"));

        // A short name of its own on a column whose name is 66 bytes long.
        modelBuilder.Entity<Reading>().HasComplexIndex(x => x.State, indexName: "ix_reading_state");

        // A filter with a terminator at its end: the statement has two, and the server takes both.
        modelBuilder.Entity<Order>().HasComplexIndex(x => x.DepotId, filter: "\"Label\" IS NULL;", indexName: "ix_order_open");

        // The key of an entity split over two tables, with SQL that names no table. 5.x built it in the first.
        modelBuilder.Entity<Parcel>().HasComplexIndex(x => x.Id, filter: "\"Id\" > 5", indexName: "ix_parcel");

        // A member the path literal reads as NULL.
        modelBuilder.Entity<Sheet>().HasComplexIndex(x => x.Content.Counts.Null, indexName: "ix_sheet_null");

        // An operator with its schema, and one with a blank in front of it: written as they are.
        modelBuilder.Entity<Booking>().HasExclusionConstraint(c => c.WithColumn(x => x.During, "OPERATOR(pg_catalog.&&)").HasName("ex_booking"));
        modelBuilder.Entity<Slot>().HasExclusionConstraint(c => c.WithColumn(x => x.During, " &&").HasName("ex_slot"));

        // A collation of 64 letters, of which the server keeps 63.
        modelBuilder.Entity<Memo>().HasComplexIndex(x => x.Text, idx => idx.UseCollation(LeavingTables.LongCollation).HasName("ix_memo_text"));
    }
}

public sealed class LeavingContextFactory : IDesignTimeDbContextFactory<LeavingContext>
{
    public LeavingContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<LeavingContext>()
            .UseNpgsql("Host=localhost;Database=legacy5x")
            .UseNpgsqlComplexIndexes()
            .Options);
}
