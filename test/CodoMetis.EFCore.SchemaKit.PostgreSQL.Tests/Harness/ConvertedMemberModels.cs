using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

public enum ReviewState { Open, Closed }

// Value objects whose converter stores the member under a conversion that changes its value.
public readonly record struct ReviewRating(decimal Value);

public readonly record struct ReviewCount(uint Value);

public readonly record struct ReviewShare(float Value);

public readonly record struct ReviewGrade(char Value);

/// <summary>A type of the consumer's own with a conversion operator, the member of a value object.</summary>
public readonly record struct ReviewStars(int Number)
{
    public static explicit operator int(ReviewStars stars) => stars.Number;
}

public readonly record struct ReviewShelf(ReviewStars Value);

// Value objects whose converter stores the member as it is, under a conversion that keeps every value.
public readonly record struct ReviewWide(int Value);

public readonly record struct ReviewPoints(int Value);

public readonly record struct ReviewBig(ulong Value);

public readonly record struct ReviewRank(ReviewState Value);

/// <summary>A row whose columns are value objects behind converters that convert the member they store.</summary>
public sealed class Review
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }

    public ReviewRating Rating { get; set; }
    public ReviewRating? Maybe { get; set; }
    public ReviewCount Count { get; set; }
    public ReviewShare Share { get; set; }
    public ReviewGrade Grade { get; set; }
    public ReviewShelf Shelf { get; set; }

    public ReviewWide Wide { get; set; }
    public ReviewPoints Points { get; set; }
    public ReviewBig Big { get; set; }

    // An enum in a column of a narrower number, in one of a number that is no integer, and narrowed by hand.
    public ReviewRank Rank { get; set; }
    public ReviewRank Level { get; set; }
    public ReviewRank Tier { get; set; }
}

/// <summary>
/// Members behind a converter that converts them (issue 272), for <c>ConvertedMemberTests</c>.
/// Here and public, since a snapshot EF Core scaffolds names the model's type and is compiled
/// outside the test class.
/// </summary>
public static class Reviews
{
    public static EntityTypeBuilder<Review> Converted(EntityTypeBuilder<Review> review)
    {
        // The value is another one in the column: a part of it is gone, it is another number, or it is no number where it was a character.
        review.Property(x => x.Rating).HasConversion(new ValueConverter<ReviewRating, int>(rating => (int)rating.Value, stored => new ReviewRating(stored)));
        review.Property(x => x.Maybe).HasConversion(rating => (int)rating!.Value.Value, stored => new ReviewRating(stored));
        review.Property(x => x.Count).HasConversion(new ValueConverter<ReviewCount, int>(count => (int)count.Value, stored => new ReviewCount((uint)stored)));
        review.Property(x => x.Share).HasConversion(new ValueConverter<ReviewShare, double>(share => (double)share.Value, stored => new ReviewShare((float)stored)));
        review.Property(x => x.Grade).HasConversion(new ValueConverter<ReviewGrade, int>(grade => (int)grade.Value, stored => new ReviewGrade((char)stored)));
        review.Property(x => x.Shelf).HasConversion(new ValueConverter<ReviewShelf, int>(shelf => (int)shelf.Value, stored => new ReviewShelf(new ReviewStars(stored))));

        // The value is the same one in the column. The last is the provider's own: no cast is written.
        review.Property(x => x.Wide).HasConversion(new ValueConverter<ReviewWide, long>(wide => (long)wide.Value, stored => new ReviewWide((int)stored)));
        review.Property(x => x.Points).HasConversion(new ValueConverter<ReviewPoints, decimal>(points => (decimal)points.Value, stored => new ReviewPoints((int)stored)));
        review.Property(x => x.Big).HasConversion(new ValueConverter<ReviewBig, ulong>(big => big.Value, stored => new ReviewBig(stored)));

        // An enum: EF Core puts the conversion to the column's number around the member itself.
        review.Property(x => x.Rank).HasConversion(new ValueConverter<ReviewRank, ReviewState>(rank => rank.Value, state => new ReviewRank(state))).HasColumnType("smallint");
        review.Property(x => x.Level).HasConversion(new ValueConverter<ReviewRank, ReviewState>(rank => rank.Value, state => new ReviewRank(state))).HasColumnType("numeric");
        review.Property(x => x.Tier).HasConversion(new ValueConverter<ReviewRank, short>(rank => (short)rank.Value, stored => new ReviewRank((ReviewState)stored)));
        return review;
    }

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Converted(modelBuilder.Entity<Review>());
    }

    /// <summary>What a project on <c>11.0.0-preview.3</c> wrote: every declaration through the member.</summary>
    public sealed class ThroughTheMember : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Review>()).DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Rating.Value),
                pg.BTree(x => x.Id, where: x => x.Rating.Value == 2.5m, name: "ix_rated"),
                pg.BTree(x => x.Id, where: x => x.Count.Value == 5u, name: "ix_counted"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Rating.Value > 2.5m, name: "ex_above"),
            ]);
    }

    /// <summary>
    /// The same four objects with the property named, as the refusal says: the key by itself,
    /// a comparison with a value of the property's own type, and SQL for the order, which a
    /// value object has no comparison for.
    /// </summary>
    public sealed class OnTheProperty : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Review>()).DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Rating),
                pg.BTree(x => x.Id, where: x => x.Rating == new ReviewRating(2.5m), name: "ix_rated"),
                pg.BTree(x => x.Id, where: x => x.Count == new ReviewCount(5u), name: "ix_counted"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => Sql.Raw<bool>("{Rating} > 2.5"), name: "ex_above"),
            ]);
    }

    // The condition through a member that is still the column, what it is bound to, the same
    // comparison on the property, and what EF Core writes for that one; null where a value
    // object has no such comparison.
    public static readonly (string Name, Expression<Func<Review, bool>> Condition, string Bound, Expression<Func<Review, bool>>? OnTheProperty, string? Query)[] Kept =
    [
        // To a wider integer, written by hand.
        ("wide_is",     x => x.Wide.Value == 5,                    "{Wide.Value} = 5",    x => x.Wide == new ReviewWide(5),                   "r.\"Wide\" = 5"),
        ("wide_above",  x => x.Wide.Value > 5,                     "{Wide.Value} > 5",    null,                                               null),

        // An integer to a decimal, by hand and as the provider stores a ulong. The number is the
        // one the mapping writes, in the translator's text: the difference #272 records.
        ("points_is",   x => x.Points.Value == 5,                  "{Points.Value} = 5",  x => x.Points == new ReviewPoints(5),               "r.\"Points\" = 5.0"),
        ("big_is",      x => x.Big.Value == 5ul,                   "{Big.Value} = 5",     x => x.Big == new ReviewBig(5ul),                   "r.\"Big\" = 5.0"),
        ("big_above",   x => x.Big.Value > 5ul,                    "{Big.Value} > 5",     null,                                               null),

        // An enum: the model writes the value through the conversion the column has, whatever it is.
        ("rank_is",     x => x.Rank.Value == ReviewState.Closed,   "{Rank.Value} = 1",    x => x.Rank == new ReviewRank(ReviewState.Closed),  "r.\"Rank\" = 1"),
        ("rank_above",  x => x.Rank.Value > ReviewState.Open,      "{Rank.Value} > 0",    null,                                               null),
        ("level_is",    x => x.Level.Value == ReviewState.Closed,  "{Level.Value} = 1.0", x => x.Level == new ReviewRank(ReviewState.Closed), "r.\"Level\" = 1.0"),
        ("tier_is",     x => x.Tier.Value == ReviewState.Closed,   "{Tier.Value} = 1",    x => x.Tier == new ReviewRank(ReviewState.Closed),  "r.\"Tier\" = 1"),
    ];

    public sealed class ThroughAMemberThatIsKept : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var review = modelBuilder.Entity<Review>();
            review.DeclarePostgres(pg =>
            [
                .. Kept.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name)),
                pg.BTree(x => x.Wide.Value),
                pg.BTree(x => x.Big.Value),
                pg.BTree(x => x.Rank.Value),
            ]);
            Converted(review);
        }
    }

    /// <summary>
    /// The model snapshot <c>migrations add</c> wrote on <c>11.0.0-preview.3</c> for
    /// <see cref="ThroughTheMember" />, which that version took: scaffolded there, and here as
    /// EF Core wrote it. A snapshot has no converter, so nothing in it says what was done to
    /// the member; it describes a database that exists.
    /// </summary>
    public const string ScaffoldedByPreview3 = """
// <auto-generated />
using System;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using NpgsqlTypes;

#nullable disable

namespace Scaffolded.Migrations;

[DbContext(typeof(Db<Reviews.ThroughTheMember>))]
partial class DbModelSnapshot : ModelSnapshot
{
    // If you encounter a merge conflict in the line below, it means you need to
    // discard one of the migration branches and recreate its migrations on top of
    // the other branch. See https://aka.ms/efcore-docs-migrations-conflicts for more info.
    public override string LastMigrationId => "20261129213947_Initial";

    protected override void BuildModel(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
        modelBuilder
            .HasAnnotation("CodoMetis:SchemaKit", "1")
            .HasAnnotation("ProductVersion", "11.0.0")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);

        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.Review", b =>
            {
                var id = b.Property<int>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("integer");

                NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(id);

                b.Property<decimal>("Big")
                    .HasColumnType("numeric(20,0)");

                b.Property<int>("Count")
                    .HasColumnType("integer");

                b.Property<NpgsqlRange<DateOnly>>("During")
                    .HasColumnType("daterange");

                b.Property<int>("Grade")
                    .HasColumnType("integer");

                b.Property<decimal>("Level")
                    .HasColumnType("numeric");

                b.Property<int?>("Maybe")
                    .HasColumnType("integer");

                b.Property<decimal>("Points")
                    .HasColumnType("numeric");

                b.Property<short>("Rank")
                    .HasColumnType("smallint");

                b.Property<int>("Rating")
                    .HasColumnType("integer");

                b.Property<double>("Share")
                    .HasColumnType("double precision");

                b.Property<int>("Shelf")
                    .HasColumnType("integer");

                b.Property<short>("Tier")
                    .HasColumnType("smallint");

                b.Property<long>("Wide")
                    .HasColumnType("bigint");

                b.HasKey("Id");

                b.ToTable("Review");

                b
                    .HasAnnotation("CodoMetis:Pg.Exclusion:8dfc38da7417b352", "{\"$kind\":\"gist\",\"v\":3,\"r\":1,\"name\":\"ex_above\",\"elements\":[{\"column\":\"During\",\"op\":\"&&\"}],\"where\":[{\"col\":\"Rating.Value\"},\" > 2.5\"],\"deferral\":\"notDeferrable\"}")
                    .HasAnnotation("CodoMetis:Pg.Index:1f09745513d160ca", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"keys\":[{\"column\":\"Rating.Value\",\"desc\":false}],\"include\":[],\"concurrently\":false}")
                    .HasAnnotation("CodoMetis:Pg.Index:78333fab17a6026b", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_counted\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Count.Value\"},\" = 5\"],\"concurrently\":false}")
                    .HasAnnotation("CodoMetis:Pg.Index:c14c36d5566b9f3b", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_rated\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Rating.Value\"},\" = 2.5\"],\"concurrently\":false}");
            });

        modelBuilder.Entity("CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness.RoleGrant", b =>
            {
                var id = b.Property<int>("Id")
                    .ValueGeneratedOnAdd()
                    .HasColumnType("integer");

                NpgsqlPropertyBuilderExtensions.UseIdentityByDefaultColumn(id);

                b.Property<int>("GranteeId")
                    .HasColumnType("integer");

                b.Property<string>("Note")
                    .HasColumnType("text");

                b.Property<NpgsqlRange<DateOnly>>("Period")
                    .HasColumnType("daterange");

                b.Property<DateOnly?>("RevokedOn")
                    .HasColumnType("date");

                b.Property<int>("RoleId")
                    .HasColumnType("integer");

                b.HasKey("Id");

                b.ToTable("Grants");
            });
#pragma warning restore 612, 618
    }
}
""";
}
