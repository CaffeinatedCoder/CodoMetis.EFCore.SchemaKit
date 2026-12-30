using CodoMetis.EFCore.SchemaKit;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;

// Compiled twice: by a published version of the package, which writes the snapshot, and by the
// tests, which read what it wrote and declare the same model with the version in the source.
namespace Previews.PostgreSQL;

public enum Phase { Open, Closed }

public sealed class Preferences
{
    public int Rank { get; set; }
    public string Theme { get; set; } = "";
    public List<string> Tags { get; set; } = [];
    public Scores Scores { get; set; } = new();
}

public sealed class Scores
{
    public decimal Ratio { get; set; }
    public byte[] Digest { get; set; } = [];
}

public sealed class Address
{
    public string City { get; set; } = "";
}

/// <summary>A row with a column for every way an object reads one.</summary>
public sealed class Reservation
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public long Total { get; set; }
    public float Weight { get; set; }
    public string Name { get; set; } = "";
    public string? Note { get; set; }
    public bool Active { get; set; }
    public Phase Phase { get; set; }
    public DateOnly? GoneOn { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
    public string Payload { get; set; } = "{}";
    public string[] Labels { get; set; } = [];
    public Address Address { get; set; } = new();
    public Preferences Preferences { get; set; } = new();
}

/// <summary>A hierarchy with a table for each type, where a declaration on the root is one object in each.</summary>
public class Crate
{
    public int Id { get; set; }
    public int DepotId { get; set; }
    public NpgsqlRange<DateOnly> Stored { get; set; }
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
    public string? Label { get; set; }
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
    public static readonly string[] Versions =
    [
        "11.0.0-preview.2", "11.0.0-preview.3", "11.0.0-preview.4", "11.0.0-preview.5", "11.0.0-preview.6", "11.0.0-preview.7", "11.0.0-preview.8", "11.0.0-rc.1",
    ];

    /// <summary>How many declarations of each kind the model has for a version: what its snapshot has to hold, and the generator fails without.</summary>
    public static Dictionary<string, int> Declared(string version)
    {
        Dictionary<string, int> declared = new()
        {
            ["Pg.Index btree"] = 11,
            ["Pg.Index hash"] = 1,
            ["Pg.Index gist"] = 2,
            ["Pg.Index spgist"] = 1,
            ["Pg.Index gin"] = 2,
            ["Pg.Index brin"] = 2,
            ["Pg.Exclusion gist"] = 4,
            ["Pg.Exclusion spgist"] = 1,
        };

        if (Since(version, "11.0.0-preview.7"))
        {
            declared["Pg.Index btree"] += 2;
            declared["Pg.Index gin"] += 1;
            declared["Pg.RowConstraintFunction function"] = 1;
            declared["Pg.RowConstraint delete"] = 1;
        }

        return declared;
    }

    /// <summary>The tables without a declaration.</summary>
    public static void Tables(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Reservation>(e =>
        {
            e.ToTable("reservations", "booking");
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.Property(x => x.Phase).HasConversion<string>();
            e.Property(x => x.GoneOn).HasColumnName("gone_on");
            e.ComplexProperty(x => x.Address);
            e.ComplexProperty(x => x.Preferences, p => { p.ToJson(); p.ComplexProperty(x => x.Scores); });
        });
        modelBuilder.Entity<Crate>().UseTpcMappingStrategy().ToTable("crates");
        modelBuilder.Entity<SealedCrate>().ToTable("sealed_crates");
        modelBuilder.Entity<Guest>().ToTable("guests");
        modelBuilder.Entity<Member>();
        modelBuilder.Entity<Parcel>().ToTable("parcels").SplitToTable("parcel_labels", t => t.Property(x => x.Label));
    }

    /// <summary>The tables with everything the version can declare.</summary>
    public static void Build(ModelBuilder modelBuilder, string version)
    {
        Tables(modelBuilder);

        modelBuilder.Entity<Reservation>().DeclarePostgres(pg =>
        [
            // A B-tree index: its uniqueness, its keys' order and collation, its included columns, its parameters.
            pg.Unique(x => x.Name, where: x => x.GoneOn == null, nullsDistinct: false, name: "ux_name"),
            pg.BTree([pg.Key(x => x.RoomId).Desc().NullsLast(), pg.Key(x => x.Note).NullsFirst(), pg.Key(x => x.Name).Collate("C")],
                include: [x => x.Active], where: x => x.Note != "blocked" && !(x.Total > 5), fillFactor: 80, deduplicateItems: false, name: "ix_ordered"),
            pg.BTree([pg.Key(x => x.Name).Ops(BTreeOpClass.TextPatternOps)], name: "ix_pattern"),
            pg.BTree(x => x.Address.City),
            pg.BTree(x => x.Total, name: "ix_concurrently", concurrently: true),
            // Expressions: a lambda, SQL written by hand, a member of a document.
            pg.BTree(x => x.Name.ToLower() + "/" + x.RoomId),
            pg.BTree(x => x.Phase, where: x => x.Phase == Phase.Closed && x.Weight != 0.1f, name: "ix_phase"),
            pg.BTree(x => Sql.Raw<int>("length({Name})"), where: x => Sql.Raw<bool>("\"Note\" <> 'a;b'"), name: "ix_by_hand"),
            pg.BTree(x => x.Preferences.Scores.Ratio, where: x => x.Preferences.Theme == "dark"),
            // The other access methods.
            pg.Hash(x => x.Name, where: x => x.Active, fillFactor: 90),
            pg.Gist(x => x.During, include: [x => x.RoomId], fillFactor: 70, buffering: GistBuffering.Off),
            pg.SpGist(x => x.During, include: [x => x.RoomId], fillFactor: 60, name: "ix_spgist"),
            pg.Gin(x => x.Labels, fastUpdate: false, pendingListLimit: 512),
            pg.Gin([pg.Key(x => x.Payload).Ops(new GinOpClass("jsonb_path_ops"))], name: "ix_payload"),
            pg.Brin(x => x.Total, pagesPerRange: 32, autosummarize: true),
            pg.Brin([pg.Key(x => x.RoomId).Ops(new BrinOpClass("int4_minmax_multi_ops"))], name: "ix_brin"),
            // Exclusion constraints: what checks one and when, an expression, an operator nothing checks.
            pg.Exclusion(pg.Equal(x => x.RoomId).Overlaps(x => x.During), where: x => x.GoneOn == null, deferral: Deferral.InitiallyDeferred, name: "ex_room"),
            pg.Exclusion(pg.Equal(x => x.Name.ToLower()).Overlaps(x => x.During), deferral: Deferral.InitiallyImmediate),
            pg.Exclusion(pg.Equal(x => x.RoomId).WithUncheckedOperator(x => x.During, "-|-"), name: "ex_adjacent"),
        ]);

        Records(modelBuilder.Entity<Reservation>(),
            new PgExclusion.SpGist(new ExclusionElement(new KeyTarget.Column("During"), ExclusionOperator.Overlaps)) { Name = "ex_spgist" });

        modelBuilder.Entity<Crate>().DeclarePostgres(pg =>
        [
            pg.BTree(x => x.DepotId, name: "ix_depot"),
            pg.Gist(x => x.Stored),
            pg.Exclusion(pg.Equal(x => x.DepotId).Overlaps(x => x.Stored), name: "ex_depot"),
        ]);

        modelBuilder.Entity<Parcel>().DeclarePostgres(pg => [pg.BTree(x => x.Label, where: x => x.Label != null, name: "ix_label")]);

#if !BEFORE_PREVIEW_7
        if (!Since(version, "11.0.0-preview.7")) return;

        // The row guard with its function, a derived type's column, and a class and a collation in a schema.
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Reservation>().DeclarePostgres(pg =>
        [
            pg.DeleteGuard("rc_kept", when: x => x.GoneOn != null || x.Preferences.Rank > 3),
            pg.BTree([pg.Key(x => x.Name).Collate("note_c", schema: "extensions")], name: "ix_collation_in_a_schema"),
            pg.Gin([pg.Key(x => x.Name).Ops(new GinOpClass("gin_trgm_ops") { Schema = "extensions" })], name: "ix_class_in_a_schema"),
        ]);
        modelBuilder.Entity<Guest>().DeclarePostgres(pg => [pg.BTree(x => ((Member)x).CardNo, name: "ix_card")]);
#endif
    }

    /// <summary>Whether a version is <paramref name="first" /> or a later one. A version that is on no list is the one in the source.</summary>
    private static bool Since(string version, string first)
        => Array.IndexOf(Versions, version) is var at && (at < 0 || at >= Array.IndexOf(Versions, first));

    // A declaration as its record, for what no factory method of the first versions makes.
    private static void Records<TEntity>(EntityTypeBuilder<TEntity> builder, params IPostgresObject[] records)
        where TEntity : class
#if BEFORE_PREVIEW_5
        => builder.DeclarePostgres(_ => records);
#else
        => builder.DeclarePostgresUnchecked(records);
#endif
}
