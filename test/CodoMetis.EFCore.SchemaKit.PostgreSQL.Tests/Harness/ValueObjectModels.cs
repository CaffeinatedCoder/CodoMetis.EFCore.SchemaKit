using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

public enum VoucherState { Open, Closed }

// Value objects that are structs, each with the one member its converter stores.
public readonly record struct VoucherCode(string Value);

public readonly record struct VoucherRank(VoucherState Value);

public readonly record struct VoucherFlag(bool Value);

public readonly record struct VoucherKey(Guid Value);

public readonly record struct VoucherPrice(decimal Value);

public readonly record struct VoucherWeight(double Value);

public readonly record struct VoucherRatio(float Value);

/// <summary>A struct for a complex property, with a member of its own that is named as <c>Nullable&lt;T&gt;</c> names its value, and is a value object.</summary>
public struct VoucherWrap
{
    public VoucherCode Value { get; set; }
}

/// <summary>A struct EF Core maps as a complex property, also where the property can be null.</summary>
public struct VoucherPlace
{
    public string City { get; set; }
}

/// <summary>A struct for a complex property, with a complex property of its own that is named <c>Value</c> and has a member of a name the struct has too.</summary>
public struct VoucherCrate
{
    public VoucherPlace Value { get; set; }
    public string City { get; set; }
}

/// <summary>A row whose columns are value objects, read through the member the converter stores.</summary>
public sealed class Voucher
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }

    public VoucherCode Code { get; set; }
    public VoucherRank Rank { get; set; }
    public VoucherFlag Used { get; set; }
    public VoucherKey Key { get; set; }
    public VoucherPrice Price { get; set; }
    public VoucherWeight Weight { get; set; }
    public VoucherRatio Ratio { get; set; }

    // Structs that can be null: a lambda reads the member through Nullable<T>.Value.
    public VoucherCode? Nick { get; set; }
    public VoucherRank? Second { get; set; }
    public VoucherPlace? Place { get; set; }
    public VoucherWrap? Wrap { get; set; }
    public VoucherCrate? Crate { get; set; }
}

/// <summary>What a library generates for a value object: the conversion is a call, and no member is named in it.</summary>
public static class GeneratedRank
{
    public static VoucherState Unwrap(VoucherRank rank) => rank.Value;
}

/// <summary>
/// Conditions through the member a converter stores (issues 261, 262 and 271), for
/// <c>ModelFactsBindingTests</c>. Here and public, since a snapshot EF Core scaffolds names the
/// model's type and is compiled outside the test class.
/// </summary>
public static class Vouchers
{
    public static readonly Guid Key = new("0f8fad5b-d9cb-469f-a165-70867728950e");

    // A converter over the struct, and for Second one written on the property, which takes the
    // Nullable<T> and reads the member through its value.
    public static EntityTypeBuilder<Voucher> Converted(EntityTypeBuilder<Voucher> voucher)
    {
        voucher.Property(x => x.Code).HasConversion(new ValueConverter<VoucherCode, string>(code => code.Value, text => new VoucherCode(text)));
        voucher.Property(x => x.Nick).HasConversion(new ValueConverter<VoucherCode, string>(code => code.Value, text => new VoucherCode(text)));
        voucher.Property(x => x.Rank).HasConversion(new ValueConverter<VoucherRank, VoucherState>(rank => rank.Value, state => new VoucherRank(state)));
        voucher.Property(x => x.Second).HasConversion(rank => rank!.Value.Value, state => new VoucherRank(state));
        voucher.Property(x => x.Used).HasConversion(new ValueConverter<VoucherFlag, bool>(flag => flag.Value, value => new VoucherFlag(value)));
        voucher.Property(x => x.Key).HasConversion(new ValueConverter<VoucherKey, Guid>(key => key.Value, value => new VoucherKey(value)));
        voucher.Property(x => x.Price).HasConversion(new ValueConverter<VoucherPrice, decimal>(price => price.Value, value => new VoucherPrice(value)));
        voucher.Property(x => x.Weight).HasConversion(new ValueConverter<VoucherWeight, double>(weight => weight.Value, value => new VoucherWeight(value)));
        voucher.Property(x => x.Ratio).HasConversion(new ValueConverter<VoucherRatio, float>(ratio => ratio.Value, value => new VoucherRatio(value)));
        voucher.ComplexProperty(x => x.Place);
        voucher.ComplexProperty(x => x.Wrap).Property<VoucherCode>(nameof(VoucherWrap.Value))
            .HasConversion(new ValueConverter<VoucherCode, string>(code => code.Value, text => new VoucherCode(text)));
        voucher.ComplexProperty(x => x.Crate).ComplexProperty<VoucherPlace>(nameof(VoucherCrate.Value));
        return voucher;
    }

    // The condition through the member, what it is bound to, and the same comparison on the
    // property, which is the one EF Core has a query for; null where it has none for that either.
    public static readonly (string Name, Expression<Func<Voucher, bool>> Condition, string Bound, Expression<Func<Voucher, bool>>? OnTheProperty)[] Members =
    [
        // The member of a struct that can be null (#261): null when the property is.
        ("by_nick",    x => x.Nick!.Value.Value != "none",                 "({Nick.Value} <> 'none' OR {Nick.Value} IS NULL)",  x => x.Nick != new VoucherCode("none")),
        ("nick_is",    x => x.Nick!.Value.Value == "none",                 "{Nick.Value} = 'none'",                             x => x.Nick == new VoucherCode("none")),

        // An enum (#262), and a value with no literal but the mapping's: written as the column stores it.
        ("by_rank",    x => x.Rank.Value == VoucherState.Closed,           "{Rank.Value} = 1",                                  x => x.Rank == new VoucherRank(VoucherState.Closed)),
        ("not_rank",   x => x.Rank.Value != VoucherState.Closed,           "{Rank.Value} <> 1",                                 x => x.Rank != new VoucherRank(VoucherState.Closed)),
        ("by_second",  x => x.Second!.Value.Value != VoucherState.Closed,  "({Second.Value} <> 1 OR {Second.Value} IS NULL)",   x => x.Second != new VoucherRank(VoucherState.Closed)),
        ("by_key",     x => x.Key.Value == Key,                            "{Key.Value} = '0f8fad5b-d9cb-469f-a165-70867728950e'", x => x.Key == new VoucherKey(Key)),

        // No query of EF Core's: a value object has no order of its own to write one with. The
        // enum's number orders as the enum does, as for a property that is the enum.
        ("above_rank", x => x.Rank.Value > VoucherState.Open,              "{Rank.Value} > 0",                                  null),

        // A boolean member by itself (#271), alone and in every place a condition can stand. On
        // the property EF Core compares with TRUE; PostgreSQL reads the two as one condition.
        ("used",       x => x.Used.Value,                                  "{Used.Value}",                                      null),
        ("unused",     x => !x.Used.Value,                                 "NOT ({Used.Value})",                                null),
        ("used_and",   x => x.Used.Value && x.Rank.Value == VoucherState.Closed, "({Used.Value} AND {Rank.Value} = 1)",         null),
        ("unused_or",  x => !x.Used.Value || x.Rank.Value == VoucherState.Closed, "(NOT ({Used.Value}) OR {Rank.Value} = 1)",   null),
        ("not_unused", x => !!x.Used.Value,                                "NOT (NOT ({Used.Value}))",                          null),
    ];

    // A value the translator has a literal of its own for, compared through the member: the
    // condition, what it is bound to, the same comparison on the property, and what EF Core
    // writes for that one. The text is what 11.0.0-preview.2 stores for each, and a snapshot
    // holds it. For a decimal and a double without a fraction the mapping writes another text
    // than the translator, so the two columns differ: #272 decides whether the first moves.
    public static readonly (string Name, Expression<Func<Voucher, bool>> Condition, string Bound, Expression<Func<Voucher, bool>> OnTheProperty, string Query)[] AsTheSpellingWritesThem =
    [
        ("by_code",   x => x.Code.Value == "a'b",   "{Code.Value} = 'a''b'",  x => x.Code == new VoucherCode("a'b"),      "v.\"Code\" = 'a''b'"),
        ("is_used",   x => x.Used.Value == true,    "{Used.Value} = TRUE",    x => x.Used == new VoucherFlag(true),       "v.\"Used\" = TRUE"),
        ("by_price",  x => x.Price.Value == 5m,     "{Price.Value} = 5",      x => x.Price == new VoucherPrice(5m),       "v.\"Price\" = 5.0"),
        ("by_weight", x => x.Weight.Value == 5d,    "{Weight.Value} = 5",     x => x.Weight == new VoucherWeight(5d),     "v.\"Weight\" = 5.0"),
        ("by_ratio",  x => x.Ratio.Value == 5f,     "{Ratio.Value} = 5",      x => x.Ratio == new VoucherRatio(5f),       "v.\"Ratio\" = 5"),
    ];

    public sealed class WrittenByTheSpelling : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var voucher = modelBuilder.Entity<Voucher>();
            voucher.DeclarePostgres(pg => [.. AsTheSpellingWritesThem.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name))]);
            Converted(voucher);
        }
    }

    /// <summary>
    /// A complex property that can be null, whose struct has a member of its own that is named
    /// <c>Value</c> and is a value object. <c>x.Wrap.Value.Value</c> is that member, the
    /// property <c>Wrap.Value</c>; one more <c>Value</c> is the member its converter stores.
    /// </summary>
    public sealed class ThroughAComplexMemberNamedValue : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Voucher>()).DeclarePostgres(pg =>
            [
                pg.Unique(x => x.Wrap!.Value.Value),
                pg.BTree(x => x.Id, where: x => x.Wrap!.Value.Value == new VoucherCode("a"), name: "ix_wrapped"),
                pg.BTree(x => x.Wrap!.Value.Value.Value.ToLower(), name: "ix_wrapped_member"),
            ]);
    }

    /// <summary>
    /// The first two declarations of <see cref="ThroughAComplexMemberNamedValue" /> as
    /// 11.0.0-preview.2 stored them, written as records: the nullable's <c>Value</c> was a
    /// segment, so the property was named by the path of the member its converter stores.
    /// </summary>
    public sealed class ThroughAComplexMemberNamedValueAsStoredBefore : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Voucher>()).DeclarePostgresUnchecked(
            [
                new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Wrap.Value.Value"))]) { Unique = new Uniqueness() },
                new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))])
                {
                    Name = "ix_wrapped", Where = new Predicate(SqlTemplate.FromPlaceholders("{Wrap.Value.Value} = 'a'")),
                },
            ]);
    }

    /// <summary>Two declarations whose stored form was a defect: the wrong column (issue 270), and a condition without its value (issue 271).</summary>
    public sealed class WhatWasStoredWrongly : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Voucher>()).DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Crate!.Value.City, name: "ix_crate"),
                pg.BTree(x => x.Id, where: x => x.Used.Value, name: "ix_used"),
            ]);
    }

    /// <summary><see cref="WhatWasStoredWrongly" /> as 11.0.0-preview.2 stored it, written as records.</summary>
    public sealed class WhatWasStoredWronglyAsStoredBefore : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Voucher>()).DeclarePostgresUnchecked(
            [
                new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Crate.Value.City"))]) { Name = "ix_crate" },
                new PgIndex.BTree([new BTreeKey(new KeyTarget.Column("Id"))])
                {
                    Name = "ix_used", Where = new Predicate(SqlTemplate.FromPlaceholders("{Used.Value} = ")),
                },
            ]);
    }

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Converted(modelBuilder.Entity<Voucher>());
    }

    /// <summary>Keys read through the value of a <c>Nullable&lt;T&gt;</c>: an expression, the member by itself, a member of a complex property.</summary>
    public sealed class KeysThroughANullable : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Converted(modelBuilder.Entity<Voucher>()).DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Nick!.Value.Value.ToLower(), name: "ix_nick"),
                pg.Unique(x => x.Nick!.Value.Value),
                pg.BTree(x => x.Place!.Value.City, name: "ix_city"),
            ]);
    }

    public sealed class ThroughTheMember : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var voucher = modelBuilder.Entity<Voucher>();
            voucher.DeclarePostgres(pg => [.. Members.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name))]);
            Converted(voucher);
        }
    }
}

// Value objects over a date or a time, each with the order of its member: the comparison a
// consumer can write on the property (issue 294).
public readonly record struct MeetingDate(DateOnly Value)
{
    public static bool operator >(MeetingDate left, MeetingDate right) => left.Value > right.Value;
    public static bool operator <(MeetingDate left, MeetingDate right) => left.Value < right.Value;
    public static bool operator >=(MeetingDate left, MeetingDate right) => left.Value >= right.Value;
    public static bool operator <=(MeetingDate left, MeetingDate right) => left.Value <= right.Value;
}

public readonly record struct MeetingTime(TimeOnly Value)
{
    public static bool operator >(MeetingTime left, MeetingTime right) => left.Value > right.Value;
    public static bool operator <(MeetingTime left, MeetingTime right) => left.Value < right.Value;
}

public readonly record struct MeetingStamp(DateTime Value)
{
    public static bool operator >(MeetingStamp left, MeetingStamp right) => left.Value > right.Value;
    public static bool operator <(MeetingStamp left, MeetingStamp right) => left.Value < right.Value;
}

public readonly record struct MeetingMoment(DateTimeOffset Value)
{
    public static bool operator >(MeetingMoment left, MeetingMoment right) => left.Value > right.Value;
    public static bool operator <(MeetingMoment left, MeetingMoment right) => left.Value < right.Value;
    public static bool operator >=(MeetingMoment left, MeetingMoment right) => left.Value >= right.Value;
    public static bool operator <=(MeetingMoment left, MeetingMoment right) => left.Value <= right.Value;
}

public readonly record struct MeetingLength(TimeSpan Value)
{
    public static bool operator >(MeetingLength left, MeetingLength right) => left.Value > right.Value;
    public static bool operator <(MeetingLength left, MeetingLength right) => left.Value < right.Value;
}

/// <summary>A row whose columns are value objects over a date or a time, read through the member the converter stores.</summary>
public sealed class Meeting
{
    public int Id { get; set; }

    public MeetingDate Starts { get; set; }
    public MeetingDate? Ends { get; set; }
    public MeetingTime Opens { get; set; }
    public MeetingStamp Booked { get; set; }
    public MeetingMoment Confirmed { get; set; }
    public MeetingLength Lasts { get; set; }

    // A DateTime whose converter makes it a DateTimeOffset on its way to the column.
    public MeetingStamp Moved { get; set; }
}

/// <summary>
/// An order through a member that is its property's whole column, of a date or a time (issue
/// 294), for <c>ModelFactsBindingTests</c>. Here and public, since a snapshot EF Core scaffolds
/// names the model's type and is compiled outside the test class.
/// </summary>
public static class Meetings
{
    public static readonly DateOnly Day = new(2026, 1, 1);
    public static readonly TimeOnly Nine = new(9, 30);
    public static readonly DateTime Noon = new(2026, 1, 2, 12, 0, 0, DateTimeKind.Utc);
    public static readonly DateTimeOffset Morning = new(2026, 1, 2, 8, 0, 0, TimeSpan.Zero);
    public static readonly TimeSpan Hour = TimeSpan.FromMinutes(90);

    // Each converter is written as the member, and stores the member's own type. Ends takes the
    // Nullable<T> and reaches the member through its value, as a converter on the property does.
    public static EntityTypeBuilder<Meeting> Converted(EntityTypeBuilder<Meeting> meeting)
    {
        meeting.Property(x => x.Starts).HasConversion(new ValueConverter<MeetingDate, DateOnly>(date => date.Value, value => new MeetingDate(value)));
        meeting.Property(x => x.Ends).HasConversion(date => date!.Value.Value, value => new MeetingDate(value));
        meeting.Property(x => x.Opens).HasConversion(new ValueConverter<MeetingTime, TimeOnly>(time => time.Value, value => new MeetingTime(value)));
        meeting.Property(x => x.Booked).HasConversion(new ValueConverter<MeetingStamp, DateTime>(stamp => stamp.Value, value => new MeetingStamp(value)));
        meeting.Property(x => x.Confirmed).HasConversion(new ValueConverter<MeetingMoment, DateTimeOffset>(moment => moment.Value, value => new MeetingMoment(value)));
        meeting.Property(x => x.Lasts).HasConversion(new ValueConverter<MeetingLength, TimeSpan>(length => length.Value, value => new MeetingLength(value)));
        meeting.Property(x => x.Moved).HasConversion(new ValueConverter<MeetingStamp, DateTimeOffset>(stamp => (DateTimeOffset)stamp.Value, value => new MeetingStamp(value.UtcDateTime)));
        return meeting;
    }

    // The condition through the member, what it is bound to, and the same comparison on the
    // property, which is the one EF Core has a query for; null where it has none.
    public static readonly (string Name, Expression<Func<Meeting, bool>> Condition, string Bound, Expression<Func<Meeting, bool>>? OnTheProperty)[] Ordered =
    [
        // The issue's two rows: the equality was bound and the order refused.
        ("starts_on",       x => x.Starts.Value == Day,               "{Starts.Value} = DATE '2026-01-01'",   x => x.Starts == new MeetingDate(Day)),
        ("starts_from",     x => x.Starts.Value >= Day,               "{Starts.Value} >= DATE '2026-01-01'",  x => x.Starts >= new MeetingDate(Day)),

        // The other four types, and a date that can be null.
        ("ends_before",     x => x.Ends!.Value.Value < Day,           "{Ends.Value} < DATE '2026-01-01'",     x => x.Ends < new MeetingDate(Day)),
        ("opens_after",     x => x.Opens.Value > Nine,                "{Opens.Value} > TIME '09:30:00'",      x => x.Opens > new MeetingTime(Nine)),
        ("booked_before",   x => x.Booked.Value < Noon,               "{Booked.Value} < TIMESTAMPTZ '2026-01-02T12:00:00Z'", x => x.Booked < new MeetingStamp(Noon)),
        ("confirmed_until", x => x.Confirmed.Value <= Morning,        "{Confirmed.Value} <= TIMESTAMPTZ '2026-01-02T08:00:00+00:00'", x => x.Confirmed <= new MeetingMoment(Morning)),
        ("lasts_over",      x => x.Lasts.Value > Hour,                "{Lasts.Value} > INTERVAL '01:30:00'",  x => x.Lasts > new MeetingLength(Hour)),

        // Two members ordered by each other.
        ("starts_first",    x => x.Starts.Value < x.Ends!.Value.Value, "{Starts.Value} < {Ends.Value}",      x => x.Starts < x.Ends),
    ];

    public sealed class Bare : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder) => Converted(modelBuilder.Entity<Meeting>());
    }

    public sealed class OrderedThroughTheMember : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var meeting = modelBuilder.Entity<Meeting>();
            meeting.DeclarePostgres(pg => [.. Ordered.Select(c => pg.BTree(x => x.Id, where: c.Condition, name: c.Name))]);
            Converted(meeting);
        }
    }

    /// <summary>An order through a member whose converter makes it another type on its way to the column: refused as before (issue 272).</summary>
    public sealed class OrderedThroughAMemberMadeAnotherType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var meeting = modelBuilder.Entity<Meeting>();
            meeting.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Moved.Value < Noon, name: "moved_before")]);
            Converted(meeting);
        }
    }
}
