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
