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

/// <summary>A struct EF Core maps as a complex property, also where the property can be null.</summary>
public struct VoucherPlace
{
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

    // Structs that can be null: a lambda reads the member through Nullable<T>.Value.
    public VoucherCode? Nick { get; set; }
    public VoucherRank? Second { get; set; }
    public VoucherPlace? Place { get; set; }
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
        voucher.ComplexProperty(x => x.Place);
        return voucher;
    }

    // The condition through the member, what it is bound to, and the same comparison on the
    // property, which is the one EF Core has a query for; null where it has none for that either.
    public static readonly (string Name, Expression<Func<Voucher, bool>> Condition, string Bound, Expression<Func<Voucher, bool>>? OnTheProperty)[] Members =
    [
        // As they were: a value the translator has a literal of its own for (#272 has what that leaves open).
        ("by_code",    x => x.Code.Value == "a'b",                         "{Code.Value} = 'a''b'",                             x => x.Code == new VoucherCode("a'b")),
        ("is_used",    x => x.Used.Value == true,                          "{Used.Value} = TRUE",                               x => x.Used == new VoucherFlag(true)),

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

        // A boolean member by itself (#271). On the property EF Core compares with TRUE, which is
        // the row is_used; PostgreSQL reads the two as one condition.
        ("used",       x => x.Used.Value,                                  "{Used.Value}",                                      null),
        ("unused",     x => !x.Used.Value,                                 "NOT ({Used.Value})",                                null),
    ];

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
