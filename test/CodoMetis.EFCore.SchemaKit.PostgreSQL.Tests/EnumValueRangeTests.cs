using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public enum GateState { Open, Closed }

public enum GateSpan : long { Near, Far }

public enum GateSize : byte { Small, Large }

public enum GateBits : uint { None, One }

public enum GateStep : sbyte { Down, Up }

public readonly record struct GateRank(GateState Value);

public readonly record struct GateFit(GateSize Value);

/// <summary>An enum over each kind of number, one stored as its name, one that can be null, and two behind a value object.</summary>
public sealed class Gate
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }

    public GateState State { get; set; }
    public GateState Named { get; set; }
    public GateState? Maybe { get; set; }
    public GateSpan Span { get; set; }
    public GateSize Size { get; set; }
    public GateBits Bits { get; set; }
    public GateStep Step { get; set; }
    public GateRank Rank { get; set; }
    public GateFit Fit { get; set; }
}

/// <summary>
/// An enum compared with a number through a cast that keeps its value (issue 299), on a model
/// and through the factory. A number the enum's type holds is written as the column stores
/// the enum; one it cannot hold was cut to its low bits first, so
/// <c>(long)x.State == 4294967297L</c>, false of every row, was the condition
/// <c>"State" = 1</c>, and for an enum stored as its name <c>"Named" = 'Closed'</c>.
/// </summary>
[TestClass]
public sealed class EnumValueRangeTests
{
    private static EntityTypeBuilder<Gate> Configured(EntityTypeBuilder<Gate> gate)
    {
        gate.Property(x => x.Named).HasConversion<string>();
        gate.Property(x => x.Rank).HasConversion(new ValueConverter<GateRank, GateState>(rank => rank.Value, state => new GateRank(state)));
        gate.Property(x => x.Fit).HasConversion(new ValueConverter<GateFit, GateSize>(fit => fit.Value, size => new GateFit(size)));
        return gate;
    }

    // The comparison with a number at an end of the enum's type, what it is bound to, and the
    // same comparison with the enum's own value, which EF Core has a query for; null through a
    // member, for which it has none.
    private static readonly (string Name, Expression<Func<Gate, bool>> Condition, string Bound, Expression<Func<Gate, bool>>? WithTheEnum)[] AtTheEnds =
    [
        ("state_max",  x => (long)x.State == 2147483647L,          "{State} = 2147483647",           x => x.State == (GateState)int.MaxValue),
        ("state_min",  x => (long)x.State == -2147483648L,         "{State} = -2147483648",          x => x.State == (GateState)int.MinValue),
        ("state_not",  x => (long)x.State != 2147483647L,          "{State} <> 2147483647",          x => x.State != (GateState)int.MaxValue),
        ("state_low",  x => (long)x.State < 2147483647L,           "{State} < 2147483647",           x => x.State < (GateState)int.MaxValue),
        ("maybe_max",  x => (long?)x.Maybe == 2147483647L,         "{Maybe} = 2147483647",           x => x.Maybe == (GateState)int.MaxValue),
        ("named_one",  x => (long)x.Named == 1L,                   "{Named} = 'Closed'",             x => x.Named == GateState.Closed),
        ("size_min",   x => (int)x.Size == 0,                      "{Size} = 0",                     x => x.Size == GateSize.Small),
        ("size_max",   x => (int)x.Size == 255,                    "{Size} = 255",                   x => x.Size == (GateSize)255),
        ("size_above", x => (int)x.Size > 0,                       "{Size} > 0",                     x => x.Size > GateSize.Small),
        ("bits_min",   x => (long)x.Bits == 0L,                    "{Bits} = 0",                     x => x.Bits == GateBits.None),
        ("bits_max",   x => (long)x.Bits == 4294967295L,           "{Bits} = 4294967295",            x => x.Bits == (GateBits)uint.MaxValue),
        ("step_min",   x => (int)x.Step == -128,                   "{Step} = -128",                  x => x.Step == (GateStep)sbyte.MinValue),
        ("step_max",   x => (int)x.Step == 127,                    "{Step} = 127",                   x => x.Step == (GateStep)sbyte.MaxValue),
        ("span_min",   x => x.Span == (GateSpan)long.MinValue,     "{Span} = -9223372036854775808",  x => x.Span == (GateSpan)long.MinValue),
        ("span_max",   x => x.Span == (GateSpan)long.MaxValue,     "{Span} = 9223372036854775807",   x => x.Span == (GateSpan)long.MaxValue),
        ("rank_max",   x => (long)x.Rank.Value == 2147483647L,     "{Rank.Value} = 2147483647",      null),
        ("rank_min",   x => (long)x.Rank.Value == -2147483648L,    "{Rank.Value} = -2147483648",     null),
        ("fit_max",    x => (int)x.Fit.Value == 255,               "{Fit.Value} = 255",              null),
    ];

    private sealed class AtTheEndsOfTheType : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var gate = modelBuilder.Entity<Gate>();
            gate.DeclarePostgres(pg => [.. AtTheEnds.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name))]);
            Configured(gate);
        }
    }

    /// <summary>
    /// The value at each end of the enum's own type stays taken, with the text it had: each is
    /// what the same comparison with the enum's own value is bound to, and what EF Core writes
    /// for that one in a query.
    /// </summary>
    [TestMethod]
    public void A_number_at_the_end_of_the_enums_type_is_bound_as_before_and_as_EF_Core_writes_the_enum()
    {
        using var context = Contexts.Of<AtTheEndsOfTheType>();
        var gate = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Gate))!;
        var compared = 0;

        foreach (var (name, _, bound, withTheEnum) in AtTheEnds)
        {
            Assert.AreEqual(bound, gate.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
            if (withTheEnum is null) continue;

            var query = context.Set<Gate>().Where(withTheEnum).ToQueryString();
            var where = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim();
            Assert.AreEqual(where, System.Text.RegularExpressions.Regex.Replace(bound, @"\{(\w+)\}", "g.\"$1\""), name);
            compared++;
        }

        Assert.AreEqual(15, compared);
    }

    private interface ICondition
    {
        static abstract Expression<Func<Gate, bool>> Where { get; }
    }

    private sealed class With<TCondition> : ITestModel
        where TCondition : ICondition
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Gate>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: TCondition.Where, name: "by_condition")]));
    }

    // The issue's rows: stored as {State} = 1 and {Named} = 'Closed'.
    private sealed class StateFar : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (long)x.State == 4294967297L;
    }

    private sealed class NamedFar : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (long)x.Named == 4294967297L;
    }

    // True of every row, and stored as {Size} > 255, true of none.
    private sealed class SizeAboveANegative : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (int)x.Size > -1;
    }

    private sealed class BitsNegative : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (long)x.Bits == -1L;
    }

    private sealed class StepPastTheEnd : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (int)x.Step == 128;
    }

    private sealed class MaybeFar : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (long?)x.Maybe != 4294967297L;
    }

    private sealed class RankFar : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (long)x.Rank.Value == 4294967297L;
    }

    private sealed class FitFar : ICondition
    {
        public static Expression<Func<Gate, bool>> Where => x => (int)x.Fit.Value == 300;
    }

    private static string Refused<TCondition>()
        where TCondition : ICondition
    {
        using var context = Contexts.Of<With<TCondition>>();
        return Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message;
    }

    /// <summary>
    /// Through the factory, as a consumer writes it: the declaration throws where it is
    /// written, for an enum stored as its number and as its name, for an enum that can be null
    /// and for the member of a value object.
    /// </summary>
    [TestMethod]
    public void A_number_the_enums_type_cannot_hold_is_refused_at_the_declaration()
    {
        (string Refusal, string Enum, string Number, string Type)[] refused =
        [
            (Refused<StateFar>(), "GateState", "4294967297", "Int32"),
            (Refused<NamedFar>(), "GateState", "4294967297", "Int32"),
            (Refused<MaybeFar>(), "GateState", "4294967297", "Int32"),
            (Refused<SizeAboveANegative>(), "GateSize", "-1", "Byte"),
            (Refused<BitsNegative>(), "GateBits", "-1", "UInt32"),
            (Refused<StepPastTheEnd>(), "GateStep", "128", "SByte"),
            (Refused<RankFar>(), "GateState", "4294967297", "Int32"),
            (Refused<FitFar>(), "GateSize", "300", "Byte"),
        ];

        foreach (var (refusal, enumType, number, type) in refused)
        {
            StringAssert.Contains(refusal, $"compares the enum {enumType} with {number}, which no {enumType} is: its type is {type}.");
            StringAssert.Contains(refusal, "Compare the property with a value of the enum.");
        }
    }
}
