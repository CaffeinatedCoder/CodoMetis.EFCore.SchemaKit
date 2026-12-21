using CodoMetis.EFCore.SchemaKit;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Smoke;

// The consumer's own namespace and types, unchanged by the move: the scaffolded files name them.
// The model is test/Fixtures/ComplexIndexes5xSqlServer/Generator/Indexes.cs written with SchemaKit,
// as MovedIndexes.Declared in the SQL Server package's tests (Legacy/LegacyIndexFixture.cs) writes
// it, the filter IS NOT NULL 5.x gave a unique index over columns that can be null included. The
// three are kept alike by hand: the first row of this consumer in run.sh fails when they are not.
namespace Legacy5xSqlServer;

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
            account.Property(x => x.Email).HasMaxLength(200);
            account.Property(x => x.Nick).HasMaxLength(100);
            account.Property(x => x.Kind).HasMaxLength(50);
            account.Property(x => x.Title).HasMaxLength(200);
            account.ComplexProperty(x => x.Contact, contact =>
            {
                contact.Property(x => x.City).HasMaxLength(100);
                contact.Property(x => x.Phone).HasMaxLength(50);
                contact.Property(x => x.Fax).HasMaxLength(50);
            });
        });
        modelBuilder.Entity<Ledger>(ledger =>
        {
            ledger.ToTable("ledgers", "fin");
            ledger.HasKey(x => x.Id).IsClustered(false);
            ledger.Property(x => x.Memo).HasMaxLength(100);
        });
        modelBuilder.Entity<Member>(member =>
        {
            member.ToTable("members");
            member.Property(x => x.Handle).HasMaxLength(100);
            member.Property(x => x.Badge).HasMaxLength(100);
        });
        modelBuilder.Entity<Vehicle>(vehicle =>
        {
            vehicle.UseTpcMappingStrategy().ToTable("vehicles");
            vehicle.Property(x => x.Plate).HasMaxLength(20);
            vehicle.Property(x => x.Vin).HasMaxLength(20);
        });
        modelBuilder.Entity<Car>().ToTable("cars");
        modelBuilder.Entity<Boat>().ToTable("boats");

        modelBuilder.Entity<Account>().DeclareSqlServer(ss =>
        [
            // On a property. SQL 5.x took as written is SQL written by hand here.
            ss.Nonclustered(x => x.Contact.City),
            ss.Nonclustered(x => x.Contact.Phone, unique: true, where: x => Sql.Raw<bool>("{DeletedOn} IS NULL"), name: "ux_account_phone"),
            ss.Nonclustered(
                x => x.Contact.Fax,
                unique: true,
                where: x => x.Contact.Fax != null,
                include: [x => x.Rank],
                fillFactor: 80,
                online: true,
                sortInTempDb: true,
                compression: Compression.Row,
                name: "ux_account_fax"),

            // On the entity type.
            ss.Nonclustered(x => x.Email, unique: true, where: x => Sql.Raw<bool>("[DeletedOn] IS NULL"), name: "ux_account_email_active"),
            ss.Nonclustered(x => x.Email, name: "ix_account_email_all"),
            ss.Nonclustered([ss.Key(x => x.GranteeId), ss.Key(x => x.Kind)], unique: true),
            ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Rank).Desc()]),

            // Unique over columns that can be null: the filter 5.x gave them, as the lambda that says it.
            ss.Nonclustered(x => x.Nick, unique: true, where: x => x.Nick != null, name: "ux_account_nick"),
            ss.Nonclustered([ss.Key(x => x.Kind), ss.Key(x => x.Nick), ss.Key(x => x.Score)], unique: true, where: x => x.Nick != null && x.Score != null),
            ss.Nonclustered(x => x.Score, unique: true, where: x => Sql.Raw<bool>("{Rank} > 0"), name: "ux_account_score_ranked"),

            // SQL Server's options.
            ss.Nonclustered(
                [ss.Key(x => x.Title), ss.Key(x => x.Nick)],
                include: [x => x.Rank, x => x.Contact.City, x => x.Contact.Phone],
                fillFactor: 70,
                online: true,
                sortInTempDb: true,
                compression: Compression.Page),
            ss.Nonclustered(x => x.Rank, compression: Compression.None, name: "ix_account_rank"),
            ss.Nonclustered(
                [ss.Key(x => x.GranteeId), ss.Key(x => x.Rank)],
                where: x => Sql.Raw<bool>("{DeletedOn} IS NOT NULL AND {Kind} = 'federated'"),
                name: "ix_account_federated"),
            ss.Nonclustered([ss.Key(x => x.CreatedAt).Desc()], where: x => Sql.Raw<bool>("[Score] IS NOT NULL")),
        ]);

        modelBuilder.Entity<Ledger>().DeclareSqlServer(ss =>
        [
            ss.Clustered([ss.Key(x => x.BookedAt), ss.Key(x => x.Number).Desc()], unique: true, fillFactor: 90, sortInTempDb: true, compression: Compression.Page, name: "cx_ledger"),
            ss.Nonclustered(x => x.Memo),
        ]);

        modelBuilder.Entity<Member>().DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Handle, unique: true),
            ss.Nonclustered(x => x.Badge, unique: true),
            ss.Nonclustered([ss.Key(x => x.TeamId), ss.Key(x => x.Handle)], unique: true, where: x => Sql.Raw<bool>("{TeamId} > 0")),
            ss.Nonclustered(x => x.TeamId),
        ]);

        // The condition 5.x's AddComplexIndexFilter added to every unique index of Member.
        var stayed = SqlServerSchema.Where<object>(x => Sql.Raw<bool>("{LeftOn} IS NULL")).Predicate;
        modelBuilder.Entity<Member>().Metadata.Redeclare<SqlServerIndex>(index =>
            index is SqlServerIndex.Nonclustered { Unique: true } unique ? unique.AndWhereUnchecked(stayed) : index);

        modelBuilder.Entity<Vehicle>().DeclareSqlServer(ss =>
        [
            ss.Nonclustered(x => x.Plate, unique: true, name: "ux_vehicle_plate"),
            ss.Nonclustered(x => x.Vin, unique: true, where: x => x.Vin != null),
            ss.Nonclustered(x => x.OwnerId),
        ]);
    }
}

/// <summary>The factory the 5.x project had, with SchemaKit's registration in place of 5.x's.</summary>
public sealed class IndexesContextFactory : IDesignTimeDbContextFactory<IndexesContext>
{
    public IndexesContext CreateDbContext(string[] args)
        => new(new DbContextOptionsBuilder<IndexesContext>().UseServer().Options);
}

public static class Program
{
    // ensure-created: the database the model declared here builds, the oracle beside 5.x's script.
    public static int Main(string[] args)
    {
        if (args is not ["ensure-created"])
        {
            Console.Error.WriteLine("usage: ensure-created");
            return 2;
        }

        using var context = new IndexesContextFactory().CreateDbContext([]);
        context.Database.EnsureCreated();
        Console.WriteLine("DONE: ensure-created");
        return 0;
    }
}
