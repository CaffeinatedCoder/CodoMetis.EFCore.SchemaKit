using CodoMetis.EFCore.SchemaKit;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using Microsoft.EntityFrameworkCore;

// Compiled twice: by a published version of the package, which writes the snapshot, and by the
// tests, which read what it wrote and declare the same model with the version in the source.
namespace Previews.SqlServer;

public enum Phase { Open, Closed }

public sealed class Address
{
    public string City { get; set; } = "";
}

/// <summary>A row with a column for every way an index reads one.</summary>
public sealed class Shipment
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public int? CourierId { get; set; }
    public long Total { get; set; }
    public decimal Fee { get; set; }
    public string Number { get; set; } = "";
    public string? Note { get; set; }
    public bool Active { get; set; }
    public Phase Phase { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ShippedAt { get; set; }
    public Address Address { get; set; } = new();
}

/// <summary>A hierarchy with a table for each type, where a declaration on the root is one index in each.</summary>
public class Crate
{
    public int Id { get; set; }
    public int DepotId { get; set; }
}

public sealed class SealedCrate : Crate
{
    public int SealNo { get; set; }
}

/// <summary>A hierarchy in one table, where a declaration names a derived type's column from preview.7 on.</summary>
public class Guest
{
    public int Id { get; set; }
}

public sealed class Member : Guest
{
    public int CardNo { get; set; }
}

/// <summary>An entity split over two tables, where a declaration is in the one that has its columns.</summary>
public sealed class Parcel
{
    public int Id { get; set; }
    public int Shelf { get; set; }
    public int LabelNo { get; set; }
}

/// <summary>What the snapshots' <c>[DbContext]</c> names. The generator makes one of it; a test makes none.</summary>
public sealed class PreviewContext(DbContextOptions<PreviewContext> options, string version) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => PreviewModel.Build(modelBuilder, version);
}

/// <summary>
/// One model with every kind of declaration a version of the package has, and every option of each.
/// A version that brings a kind or an option gets it here behind <see cref="Since" />, and behind a
/// constant of the project file where an earlier package does not compile it.
/// </summary>
public static class PreviewModel
{
    /// <summary>The versions there is a snapshot of, oldest first. A version just published is added at the end, and generate.sh run for it.</summary>
    public static readonly string[] Versions = ["11.0.0-preview.6", "11.0.0-preview.7", "11.0.0-preview.8", "11.0.0-rc.1"];

    /// <summary>How many declarations of each kind the model has for a version: what its snapshot has to hold, and the generator fails without.</summary>
    public static Dictionary<string, int> Declared(string version) => new()
    {
        ["SqlServer.Index clustered"] = 1,
        ["SqlServer.Index nonclustered"] = Since(version, "11.0.0-preview.7") ? 13 : 12,
    };

    /// <summary>The tables without a declaration.</summary>
    public static void Tables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Shipment>(e =>
        {
            e.ToTable("Shipments", "sales");
            e.HasKey(x => x.Id).IsClustered(false);
            e.Property(x => x.Number).HasMaxLength(40);
            e.Property(x => x.Note).HasMaxLength(200);
            e.Property(x => x.Phase).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Fee).HasPrecision(9, 2);
            e.ComplexProperty(x => x.Address, a => a.Property(x => x.City).HasMaxLength(100));
        });
        modelBuilder.Entity<Crate>().UseTpcMappingStrategy().ToTable("Crates");
        modelBuilder.Entity<SealedCrate>().ToTable("SealedCrates");
        modelBuilder.Entity<Guest>().ToTable("Guests");
        modelBuilder.Entity<Member>();
        modelBuilder.Entity<Parcel>().ToTable("Parcels").SplitToTable("ParcelLabels", t => t.Property(x => x.LabelNo));
    }

    /// <summary>The tables with everything the version can declare.</summary>
    public static void Build(ModelBuilder modelBuilder, string version)
    {
        Tables(modelBuilder);

        modelBuilder.Entity<Shipment>().DeclareSqlServer(ss =>
        [
            // The table's rows, with every option a clustered index has.
            ss.Clustered([ss.Key(x => x.CreatedAt).Desc(), ss.Key(x => x.Id)],
                unique: true, fillFactor: 90, online: true, sortInTempDb: true, compression: Compression.Page, name: "CIX_Created"),
            // Every option a nonclustered one has.
            ss.Nonclustered([ss.Key(x => x.DepotId), ss.Key(x => x.Total).Desc()],
                unique: true, where: x => x.Active, include: [x => x.Number, x => x.Fee],
                fillFactor: 80, online: true, sortInTempDb: true, compression: Compression.Row, name: "UX_Depot"),
            ss.Nonclustered(x => x.Number, compression: Compression.None),
            ss.Nonclustered(x => x.Address.City),
            // The forms of a filter.
            ss.Nonclustered(x => x.CourierId, unique: true, where: x => x.CourierId != null, name: "UX_Courier"),
            ss.Nonclustered(x => x.ShippedAt, where: x => x.ShippedAt == null && x.Fee > 1.5m && x.Total >= 7, name: "IX_Open"),
            ss.Nonclustered(x => x.Phase, where: x => x.Phase == Phase.Closed && x.Number != "it's", name: "IX_Phase"),
            ss.Nonclustered(x => x.Note, where: x => Sql.Raw<bool>("{DepotId} IN (1, 2)"), name: "IX_ByHand"),
            ss.Nonclustered(x => x.Note, where: x => Sql.Raw<bool>("[Note] <> N'a;b' AND [DepotId] > 1"), name: "IX_ByHandAlone"),
            ss.Nonclustered(x => x.Total, where: x => x.CreatedAt > new DateTime(2026, 1, 1), name: "IX_Dated"),
        ]);

        modelBuilder.Entity<Crate>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.DepotId, name: "IX_Depot"), ss.Nonclustered(x => x.DepotId, where: x => x.DepotId > 5)]);
        modelBuilder.Entity<Parcel>().DeclareSqlServer(ss => [ss.Nonclustered(x => x.LabelNo, name: "IX_Label")]);

#if !BEFORE_PREVIEW_7
        if (!Since(version, "11.0.0-preview.7")) return;

        // A derived type's column.
        modelBuilder.Entity<Guest>().DeclareSqlServer(ss => [ss.Nonclustered(x => ((Member)x).CardNo, name: "IX_Card")]);
#endif
    }

    /// <summary>Whether a version is <paramref name="first" /> or a later one. A version that is on no list is the one in the source.</summary>
    private static bool Since(string version, string first)
        => Array.IndexOf(Versions, version) is var at && (at < 0 || at >= Array.IndexOf(Versions, first));
}
