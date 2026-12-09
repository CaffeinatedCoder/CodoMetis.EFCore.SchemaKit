using EFCore.ComplexIndexes;
using EFCore.ComplexIndexes.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Legacy5xSqlServer;

// Every kind of index 5.x stored on SQL Server (CodoMetis.EFCore.SchemaKit#380): declared on a
// property and on the entity type, with keys in their order, each of the six options of SQL
// Server's that 5.x carried, conditions written as SQL, a condition a convention added, the
// filter IS NOT NULL that 5.x's third rendering version gave a unique nonclustered index over
// columns that can be null, and a TPC hierarchy.
//
// test/…SqlServer.Tests/Legacy/LegacyIndexFixture.cs declares the same model with SchemaKit. The
// two are kept alike by hand; LegacyIndexHandoverTests fails when they are not.

public sealed class Contact
{
    public string Phone { get; set; } = "";
    public string City { get; set; } = "";
    public string? Fax { get; set; }
}

public sealed class Account
{
    public int Id { get; set; }
    public string Email { get; set; } = "";
    public string? Nick { get; set; }
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";
    public int GranteeId { get; set; }
    public int Rank { get; set; }
    public int? Score { get; set; }
    public DateOnly? DeletedOn { get; set; }
    public DateTime CreatedAt { get; set; }
    public Contact Contact { get; set; } = new();
}

public sealed class Ledger
{
    public int Id { get; set; }
    public DateTime BookedAt { get; set; }
    public int? Number { get; set; }
    public string Memo { get; set; } = "";
}

public sealed class Member
{
    public int Id { get; set; }
    public string Handle { get; set; } = "";
    public string? Badge { get; set; }
    public int TeamId { get; set; }
    public DateOnly? LeftOn { get; set; }
}

public class Vehicle
{
    public int Id { get; set; }
    public string Plate { get; set; } = "";
    public string? Vin { get; set; }
    public int OwnerId { get; set; }
}

public sealed class Car : Vehicle;

public sealed class Boat : Vehicle;

public sealed class IndexesContext(DbContextOptions<IndexesContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Account>(account =>
        {
            account.ToTable("accounts");

            // SQL Server keys no nvarchar(max): every string that is a key has a length.
            account.Property(x => x.Email).HasMaxLength(200);
            account.Property(x => x.Nick).HasMaxLength(100);
            account.Property(x => x.Kind).HasMaxLength(50);
            account.Property(x => x.Title).HasMaxLength(200);

            // On a property: the default name, one with a condition and a name, and one with every
            // option of SQL Server's that a property's index took.
            account.ComplexProperty(x => x.Contact, contact =>
            {
                contact.Property(x => x.City).HasMaxLength(100).HasComplexIndex();
                contact.Property(x => x.Phone).HasMaxLength(50).HasComplexIndex(isUnique: true, filter: "{DeletedOn} IS NULL", indexName: "ux_account_phone");
                contact.Property(x => x.Fax).HasMaxLength(50).HasComplexIndex(idx => idx
                    .IsUnique()
                    .IncludeProperties("Rank")
                    .HasFillFactor(80)
                    .UseDataCompression(DataCompressionType.Row)
                    .IsCreatedOnline()
                    .SortInTempDb()
                    .HasName("ux_account_fax"));
            });

            // On the entity type: one column with a condition written as SQL, and the same column again.
            account.HasComplexIndex(x => x.Email, isUnique: true, filter: "[DeletedOn] IS NULL", indexName: "ux_account_email_active");
            account.HasComplexIndex(x => x.Email, indexName: "ix_account_email_all");

            // Several columns: unique over columns that cannot be null, and with an order.
            account.HasComplexCompositeIndex(x => new { x.GranteeId, x.Kind }, isUnique: true);
            account.HasComplexCompositeIndex(x => new { x.Kind, Rank = DbOrder.Desc(x.Rank) });

            // Unique over columns that can be null: 5.x gave each the filter IS NOT NULL.
            account.HasComplexIndex(x => x.Nick, isUnique: true, indexName: "ux_account_nick");
            account.HasComplexCompositeIndex(x => new { x.Kind, x.Nick, x.Score }, isUnique: true);

            // Unique over a column that can be null, with a condition of its own: no other.
            account.HasComplexIndex(x => x.Score, isUnique: true, filter: "{Rank} > 0", indexName: "ux_account_score_ranked");

            // SQL Server's options on the entity type, an included property path and an included
            // column's name, and a nonclustered index said as such.
            account.HasComplexCompositeIndex(x => new { x.Title, x.Nick }, idx => idx
                .IncludeProperties("Rank", "Contact.City", "Contact_Phone")
                .HasFillFactor(70)
                .UseDataCompression(DataCompressionType.Page)
                .IsCreatedOnline()
                .SortInTempDb());
            account.HasComplexIndex(x => x.Rank, idx => idx.IsClustered(false).UseDataCompression(DataCompressionType.None).HasName("ix_account_rank"));

            // A condition of two comparisons, and a descending key with a condition.
            account.HasComplexCompositeIndex(x => new { x.GranteeId, x.Rank }, idx => idx
                .HasFilter("{DeletedOn} IS NOT NULL AND {Kind} = 'federated'")
                .HasName("ix_account_federated"));
            account.HasComplexIndex(x => DbOrder.Desc(x.CreatedAt), idx => idx.HasFilter("[Score] IS NOT NULL"));
        });

        // A clustered index in a schema: the primary key gives up the table's order. Unique over a
        // column that can be null, which a clustered index gets no filter for.
        modelBuilder.Entity<Ledger>(ledger =>
        {
            ledger.ToTable("ledgers", "fin");
            ledger.HasKey(x => x.Id).IsClustered(false);
            ledger.Property(x => x.Memo).HasMaxLength(100);
            ledger.HasComplexCompositeIndex(x => new { x.BookedAt, Number = DbOrder.Desc(x.Number) }, idx => idx
                .IsClustered()
                .IsUnique()
                .HasFillFactor(90)
                .UseDataCompression(DataCompressionType.Page)
                .SortInTempDb()
                .HasName("cx_ledger"));
            ledger.HasComplexIndex(x => x.Memo);
        });

        // A condition a convention added to every unique index of a type, beside a condition of
        // the index's own and in place of the filter IS NOT NULL.
        modelBuilder.Entity<Member>(member =>
        {
            member.ToTable("members");
            member.Property(x => x.Handle).HasMaxLength(100);
            member.Property(x => x.Badge).HasMaxLength(100);
            member.HasComplexIndex(x => x.Handle, isUnique: true);
            member.HasComplexIndex(x => x.Badge, isUnique: true);
            member.HasComplexCompositeIndex(x => new { x.TeamId, x.Handle }, isUnique: true, filter: "{TeamId} > 0");
            member.HasComplexIndex(x => x.TeamId);
            member.Metadata.AddComplexIndexFilter("{LeftOn} IS NULL", declaration => declaration.IsUnique);
        });

        // A TPC hierarchy: a copy in every table, under a stated name and under the default one,
        // and the filter IS NOT NULL in each.
        modelBuilder.Entity<Vehicle>(vehicle =>
        {
            vehicle.UseTpcMappingStrategy().ToTable("vehicles");
            vehicle.Property(x => x.Plate).HasMaxLength(20);
            vehicle.Property(x => x.Vin).HasMaxLength(20);
            vehicle.HasComplexIndex(x => x.Plate, isUnique: true, indexName: "ux_vehicle_plate");
            vehicle.HasComplexIndex(x => x.Vin, isUnique: true);
            vehicle.HasComplexIndex(x => x.OwnerId);
        });
        modelBuilder.Entity<Car>().ToTable("cars");
        modelBuilder.Entity<Boat>().ToTable("boats");
    }
}

public sealed class IndexesContextFactory : IDesignTimeDbContextFactory<IndexesContext>
{
    // migrations add reaches no server; the connection string only has to parse.
    public IndexesContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<IndexesContext>()
            .UseSqlServer("Server=localhost;Database=legacy5x;TrustServerCertificate=True")
            .UseSqlServerComplexIndexes()
            .Options);
}

public static class Program
{
    public static void Main()
    {
    }
}
