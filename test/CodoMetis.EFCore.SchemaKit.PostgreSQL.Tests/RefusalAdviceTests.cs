using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public enum BadgeLevel { Bronze, Silver, Gold }

/// <summary>A value object over an enum, with an order of its own: the comparison a consumer can write on the property.</summary>
public readonly record struct BadgeTier(BadgeLevel Value)
{
    public static bool operator >(BadgeTier left, BadgeTier right) => left.Value > right.Value;
    public static bool operator <(BadgeTier left, BadgeTier right) => left.Value < right.Value;
}

/// <summary>A value object over a decimal, with an order of its own.</summary>
public readonly record struct BadgeScore(decimal Value)
{
    public static bool operator >(BadgeScore left, BadgeScore right) => left.Value > right.Value;
    public static bool operator <(BadgeScore left, BadgeScore right) => left.Value < right.Value;
}

/// <summary>A value object over a date, with an order of its own (issue 294).</summary>
public readonly record struct BadgeSince(DateOnly Value)
{
    public static bool operator >(BadgeSince left, BadgeSince right) => left.Value > right.Value;
    public static bool operator <(BadgeSince left, BadgeSince right) => left.Value < right.Value;
}

/// <summary>What a library generates for a value object: the conversion is a call, and no member is named in it.</summary>
public static class GeneratedBadge
{
    public static BadgeLevel Unwrap(BadgeTier tier) => tier.Value;

    public static DateOnly Unwrap(BadgeSince since) => since.Value;
}

/// <summary>A struct whose members are declared out of the order the model keeps them in: EF Core tests the first required one by that order.</summary>
public struct StopPlace
{
    public string? Aa { get; set; }
    public int Zeta { get; set; }
    public string Beta { get; set; }
}

public sealed class StopNote
{
    public string Text { get; set; } = "";
    public string? Remark { get; set; }
}

/// <summary>
/// The members of <see cref="StopPlace" /> with its middle one renamed: Alpha sorts first now,
/// and it is a number. The member named has to follow the names, not where a member stands.
/// </summary>
public struct StopSpot
{
    public string? Aa { get; set; }
    public int Alpha { get; set; }
    public string Beta { get; set; }
}

public struct StopInner
{
    public string X { get; set; }
}

/// <summary>A struct whose first property by name is a required complex property: EF Core passes over it, to the scalar Zz.</summary>
public struct StopNest
{
    public StopInner In { get; set; }
    public string? A { get; set; }
    public string Zz { get; set; }
}

/// <summary>No member has to have a value, so EF Core needs a discriminator for it, and tests that.</summary>
public struct StopOpen
{
    public string? Street { get; set; }
    public int? Floor { get; set; }
}

public struct StopLeg
{
    public StopPlace? To { get; set; }
}

/// <summary>Complex properties that can be null (issue 279): a struct, a class, and a struct inside another complex property.</summary>
public sealed class Stop
{
    public int Id { get; set; }
    public StopPlace? Place { get; set; }
    public StopNote? Note { get; set; }
    public StopLeg Leg { get; set; }
    public StopSpot? Spot { get; set; }
    public StopNest? Nest { get; set; }
    public StopOpen? Open { get; set; }
}

public sealed class Badge
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }
    public BadgeTier Tier { get; set; }
    public BadgeScore Score { get; set; }
    public BadgeSince Since { get; set; }
}

/// <summary>
/// A refusal that says what to write instead makes a claim about the API, and nothing held the
/// claims against each other: an order comparison through the member of a value object behind
/// a generated converter was sent to the comparison on the property, and that one, refused
/// too, to <c>==</c> or <c>!=</c>, which is another comparison (issue 286). Here each claim is
/// followed: for each kind of converter and each comparison, the lambda a consumer starts
/// with is bound; where it is refused, every form the message names for that comparison is
/// compiled and bound on the same model, has to be taken, and has to be the object the
/// consumer meant.
/// </summary>
[TestClass]
public sealed class RefusalAdviceTests
{
    // ── the three kinds of converter ──

    private interface IConverters
    {
        static abstract void Configure(EntityTypeBuilder<Badge> badge);
    }

    /// <summary>Written as the member: the lambda through the member is the column.</summary>
    private sealed class WrittenAsTheMember : IConverters
    {
        public static void Configure(EntityTypeBuilder<Badge> badge)
        {
            badge.Property(x => x.Tier).HasConversion(new ValueConverter<BadgeTier, BadgeLevel>(tier => tier.Value, level => new BadgeTier(level)));
            badge.Property(x => x.Score).HasConversion(new ValueConverter<BadgeScore, decimal>(score => score.Value, value => new BadgeScore(value)));
            badge.Property(x => x.Since).HasConversion(new ValueConverter<BadgeSince, DateOnly>(since => since.Value, value => new BadgeSince(value)));
        }
    }

    /// <summary>Generated: a call, which names no member (issue 248).</summary>
    private sealed class Generated : IConverters
    {
        public static void Configure(EntityTypeBuilder<Badge> badge)
        {
            badge.Property(x => x.Tier).HasConversion(new ValueConverter<BadgeTier, BadgeLevel>(tier => GeneratedBadge.Unwrap(tier), level => new BadgeTier(level)));
            badge.Property(x => x.Score).HasConversion(new ValueConverter<BadgeScore, decimal>(score => score.Value, value => new BadgeScore(value)));
            badge.Property(x => x.Since).HasConversion(new ValueConverter<BadgeSince, DateOnly>(since => GeneratedBadge.Unwrap(since), value => new BadgeSince(value)));
        }
    }

    /// <summary>Changing the member on its way to the column (issue 272).</summary>
    private sealed class ChangingTheMember : IConverters
    {
        public static void Configure(EntityTypeBuilder<Badge> badge)
        {
            badge.Property(x => x.Tier).HasConversion(new ValueConverter<BadgeTier, BadgeLevel>(tier => tier.Value, level => new BadgeTier(level)));
            badge.Property(x => x.Score).HasConversion(new ValueConverter<BadgeScore, int>(score => (int)score.Value, value => new BadgeScore(value)));
            badge.Property(x => x.Since).HasConversion(new ValueConverter<BadgeSince, DateOnly>(since => since.Value, value => new BadgeSince(value)));
        }
    }

    // ── what a consumer writes: one index each, compiled as it stands here ──

    private interface IWritten
    {
        static abstract IPgDeclaration<Badge> Index(PgSchema<Badge> pg);
    }

    private sealed class Model<TConverters, TWritten> : ITestModel
        where TConverters : IConverters
        where TWritten : IWritten
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var badge = modelBuilder.Entity<Badge>();
            badge.DeclarePostgres(pg => [TWritten.Index(pg)]);
            TConverters.Configure(badge);
        }
    }

    // Through the member of Tier.
    private sealed class TierIs : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier.Value == BadgeLevel.Gold, name: "ix"); }
    private sealed class TierIsNot : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier.Value != BadgeLevel.Gold, name: "ix"); }
    private sealed class TierAbove : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier.Value > BadgeLevel.Bronze, name: "ix"); }
    private sealed class TierAlone : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Tier.Value, name: "ix"); }

    // The same on the property, and as SQL with the property's path.
    private sealed class TierIsOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier == new BadgeTier(BadgeLevel.Gold), name: "ix"); }
    private sealed class TierIsNotOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier != new BadgeTier(BadgeLevel.Gold), name: "ix"); }
    private sealed class TierAboveOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Tier > new BadgeTier(BadgeLevel.Bronze), name: "ix"); }
    private sealed class TierAboveAsSql : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Tier} > 0"), name: "ix"); }
    private sealed class TierAloneOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Tier, name: "ix"); }

    // Through the member of Score.
    private sealed class ScoreIs : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score.Value == 2.5m, name: "ix"); }
    private sealed class ScoreIsNot : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score.Value != 2.5m, name: "ix"); }
    private sealed class ScoreAbove : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score.Value > 2.5m, name: "ix"); }
    private sealed class ScoreAlone : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Score.Value, name: "ix"); }

    private sealed class ScoreIsOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score == new BadgeScore(2.5m), name: "ix"); }
    private sealed class ScoreIsNotOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score != new BadgeScore(2.5m), name: "ix"); }
    private sealed class ScoreAboveOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Score > new BadgeScore(2.5m), name: "ix"); }
    private sealed class ScoreAboveAsSql : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Score} > 2"), name: "ix"); }
    private sealed class ScoreAloneOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Score, name: "ix"); }

    // Through the member of Since, a date (issue 294), on the property, and as SQL.
    private sealed class SinceAbove : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Since.Value > new DateOnly(2026, 1, 1), name: "ix"); }
    private sealed class SinceAboveOnTheProperty : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => x.Since > new BadgeSince(new DateOnly(2026, 1, 1)), name: "ix"); }
    private sealed class SinceAboveAsSql : IWritten { public static IPgDeclaration<Badge> Index(PgSchema<Badge> pg) => pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Since} > DATE '2026-01-01'"), name: "ix"); }

    // ── binding ──

    /// <summary>What becomes of what a consumer wrote: the statement that creates it, or the refusal.</summary>
    private sealed record Outcome(string? Statement, string? Refusal)
    {
        public bool Taken => Statement is not null;

        public override string ToString() => Statement ?? "refused: " + Refusal;
    }

    private static Outcome Bind<TConverters, TWritten>()
        where TConverters : IConverters
        where TWritten : IWritten
    {
        using var context = Contexts.Of<Model<TConverters, TWritten>>();

        try
        {
            return new Outcome(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql().Single(), null);
        }
        catch (Exception refused) when (refused is InvalidOperationException or NotSupportedException)
        {
            return new Outcome(null, refused.Message);
        }
    }

    // ── what a message says to write ──

    [Flags]
    private enum Advice
    {
        None = 0,

        /// <summary>The property by itself.</summary>
        ThePropertyAlone = 1,

        /// <summary>The property compared by == or != with a value of its own type.</summary>
        EqualityOnTheProperty = 2,

        /// <summary>The property compared with a value of its own type, whatever the comparison.</summary>
        AnyComparisonOnTheProperty = 4,

        /// <summary>SQL with the property's path.</summary>
        Sql = 8,

        /// <summary>== or != in place of the comparison that was written.</summary>
        EqualityInPlaceOfIt = 16,
    }

    /// <summary>
    /// The forms a refusal names. This reads words, which is all that says what a message
    /// claims; what is asserted is never the words but that the form they name binds.
    /// </summary>
    private static Advice Advised(string refusal, string property)
    {
        var advice = Advice.None;

        if (refusal.Contains($"x.{property} where the member stands by itself", StringComparison.Ordinal)) advice |= Advice.ThePropertyAlone;
        if (refusal.Contains($"x.{property} compared by == or != with a value of the property's own type", StringComparison.Ordinal)) advice |= Advice.EqualityOnTheProperty;
        else if (refusal.Contains($"x.{property} compared with a value of the property's own type", StringComparison.Ordinal)) advice |= Advice.AnyComparisonOnTheProperty;
        if (refusal.Contains("Sql.Raw<", StringComparison.Ordinal) && refusal.Contains($"{{{property}}}", StringComparison.Ordinal)) advice |= Advice.Sql;
        if (refusal.Contains("Compare it with == or !=", StringComparison.Ordinal)) advice |= Advice.EqualityInPlaceOfIt;

        return advice;
    }

    private enum Comparison { Equal, NotEqual, Order, Alone }

    /// <summary>One thing a consumer writes on one kind of converter, and each form a message may send them to.</summary>
    private sealed record Case(
        string Name,
        string Property,
        Comparison Comparison,
        Func<Outcome> Written,
        Func<Outcome> OnTheProperty,
        Func<Outcome>? AsSql,
        string Meant);

    private static Case Of<TConverters, TWritten, TOnTheProperty, TAsSql>(string property, Comparison comparison, string meant)
        where TConverters : IConverters
        where TWritten : IWritten
        where TOnTheProperty : IWritten
        where TAsSql : IWritten
        => new($"{typeof(TWritten).Name} on {typeof(TConverters).Name}", property, comparison, Bind<TConverters, TWritten>, Bind<TConverters, TOnTheProperty>,
            typeof(TAsSql) == typeof(TOnTheProperty) ? null : Bind<TConverters, TAsSql>, meant);

    // The statement each case means. For Tier it is what the lambda through the member creates
    // where the converter is written as the member, which is the first three cases; for Score
    // behind a cast it is what EF Core's query writes for the comparison on the property (the
    // mapping converts 2.5 as the converter converts the column), and for the order the SQL as
    // the consumer wrote it.
    private const string Is = """CREATE INDEX ix ON "Badge" ("Id") WHERE "Tier" = 2;""";
    private const string IsNot = """CREATE INDEX ix ON "Badge" ("Id") WHERE "Tier" <> 2;""";
    private const string Above = """CREATE INDEX ix ON "Badge" ("Id") WHERE "Tier" > 0;""";
    private const string Alone = """CREATE INDEX ix ON "Badge" ("Tier");""";
    private const string SinceAboveMeant = """CREATE INDEX ix ON "Badge" ("Id") WHERE "Since" > DATE '2026-01-01';""";

    private static readonly Case[] Cases =
    [
        // Written as the member: the lambda through the member is taken, and says what each of the others means.
        Of<WrittenAsTheMember, TierIs, TierIsOnTheProperty, TierIsOnTheProperty>("Tier", Comparison.Equal, Is),
        Of<WrittenAsTheMember, TierIsNot, TierIsNotOnTheProperty, TierIsNotOnTheProperty>("Tier", Comparison.NotEqual, IsNot),
        Of<WrittenAsTheMember, TierAbove, TierAboveOnTheProperty, TierAboveAsSql>("Tier", Comparison.Order, Above),
        Of<WrittenAsTheMember, TierAlone, TierAloneOnTheProperty, TierAloneOnTheProperty>("Tier", Comparison.Alone, Alone),

        // Generated: the member is refused, and the message sends the consumer on.
        Of<Generated, TierIs, TierIsOnTheProperty, TierIsOnTheProperty>("Tier", Comparison.Equal, Is),
        Of<Generated, TierIsNot, TierIsNotOnTheProperty, TierIsNotOnTheProperty>("Tier", Comparison.NotEqual, IsNot),
        Of<Generated, TierAbove, TierAboveOnTheProperty, TierAboveAsSql>("Tier", Comparison.Order, Above),
        Of<Generated, TierAlone, TierAloneOnTheProperty, TierAloneOnTheProperty>("Tier", Comparison.Alone, Alone),

        // Changing the member: refused with the conversion named.
        Of<ChangingTheMember, ScoreIs, ScoreIsOnTheProperty, ScoreIsOnTheProperty>("Score", Comparison.Equal, """CREATE INDEX ix ON "Badge" ("Id") WHERE "Score" = 2;"""),
        Of<ChangingTheMember, ScoreIsNot, ScoreIsNotOnTheProperty, ScoreIsNotOnTheProperty>("Score", Comparison.NotEqual, """CREATE INDEX ix ON "Badge" ("Id") WHERE "Score" <> 2;"""),
        Of<ChangingTheMember, ScoreAbove, ScoreAboveOnTheProperty, ScoreAboveAsSql>("Score", Comparison.Order, """CREATE INDEX ix ON "Badge" ("Id") WHERE "Score" > 2;"""),
        Of<ChangingTheMember, ScoreAlone, ScoreAloneOnTheProperty, ScoreAloneOnTheProperty>("Score", Comparison.Alone, """CREATE INDEX ix ON "Badge" ("Score");"""),

        // The order written on the property to begin with, which every kind of converter refuses.
        Of<WrittenAsTheMember, TierAboveOnTheProperty, TierAboveOnTheProperty, TierAboveAsSql>("Tier", Comparison.Order, Above),
        Of<Generated, TierAboveOnTheProperty, TierAboveOnTheProperty, TierAboveAsSql>("Tier", Comparison.Order, Above),
        Of<ChangingTheMember, ScoreAboveOnTheProperty, ScoreAboveOnTheProperty, ScoreAboveAsSql>("Score", Comparison.Order, """CREATE INDEX ix ON "Badge" ("Id") WHERE "Score" > 2;"""),

        // An order through a date member: taken where the converter is written as the member,
        // which it was not until #294, and sent to SQL where the converter is generated.
        Of<WrittenAsTheMember, SinceAbove, SinceAboveOnTheProperty, SinceAboveAsSql>("Since", Comparison.Order, SinceAboveMeant),
        Of<Generated, SinceAbove, SinceAboveOnTheProperty, SinceAboveAsSql>("Since", Comparison.Order, SinceAboveMeant),
        Of<WrittenAsTheMember, SinceAboveOnTheProperty, SinceAboveOnTheProperty, SinceAboveAsSql>("Since", Comparison.Order, SinceAboveMeant),
    ];

    /// <summary>
    /// The rule. What a consumer writes is taken and is the statement they meant, or it is
    /// refused, and then: every form the message names that fits the comparison is taken, at
    /// least one form does fit it, and each is the statement they meant. A message that names a
    /// form for a comparison the form does not take fails the first; one that names nothing
    /// for the comparison at hand, or another comparison in its place, the second.
    /// </summary>
    [TestMethod]
    public void What_a_refusal_says_to_write_is_taken_and_is_what_was_meant()
    {
        var failures = new List<string>();
        var refusals = 0;

        foreach (var @case in Cases)
        {
            var written = @case.Written();

            if (written.Taken)
            {
                if (written.Statement != @case.Meant) failures.Add($"{@case.Name}: taken as {written}, and {@case.Meant} was meant.");
                continue;
            }

            refusals++;
            var advice = Advised(written.Refusal!, @case.Property);
            var followed = new List<(string Form, Outcome Outcome)>();

            if (@case.Comparison == Comparison.Alone)
            {
                if (advice.HasFlag(Advice.ThePropertyAlone)) followed.Add(("the property by itself", @case.OnTheProperty()));
            }
            else
            {
                var equality = @case.Comparison is Comparison.Equal or Comparison.NotEqual;

                // The comparison on the property is advised for this comparison when the message
                // names it for every comparison, or names == and != and this is one of them.
                if (advice.HasFlag(Advice.AnyComparisonOnTheProperty) || (equality && advice.HasFlag(Advice.EqualityOnTheProperty)))
                    followed.Add(("the comparison on the property", @case.OnTheProperty()));

                // SQL is what a message names for what has no lambda: an order here.
                if (!equality && advice.HasFlag(Advice.Sql))
                    followed.Add(("SQL with the property's path", @case.AsSql!()));

                // == or != where another comparison was written is no form of that comparison.
                if (!equality && advice.HasFlag(Advice.EqualityInPlaceOfIt))
                    failures.Add($"{@case.Name}: the refusal names == or != in place of an order: {written.Refusal}");
            }

            if (followed.Count == 0 && !advice.HasFlag(Advice.EqualityInPlaceOfIt))
                failures.Add($"{@case.Name}: the refusal names no form that is this comparison: {written.Refusal}");

            foreach (var (form, outcome) in followed)
            {
                if (!outcome.Taken)
                    failures.Add($"{@case.Name}: the refusal names {form}, which is refused too: {outcome.Refusal}");
                else if (outcome.Statement != @case.Meant)
                    failures.Add($"{@case.Name}: {form} is {outcome.Statement}, and {@case.Meant} was meant.");
            }
        }

        // The premise: the cases that are refused are the ones this test is about.
        Assert.AreEqual(13, refusals, "The lambdas through a member written as the member are taken, and nothing else here is.");
        Assert.AreEqual(0, failures.Count, string.Join("\n", failures));
    }

    // ── a null test on a complex property that can be null (issue 279) ──

    private interface INullTest
    {
        static abstract void Declare(EntityTypeBuilder<Stop> stop);

        /// <summary>The same condition in a query of EF Core's, whose text is what the index is to be.</summary>
        static abstract IQueryable<Stop> Query(IQueryable<Stop> stops);
    }

    private sealed class StopModel<T> : ITestModel
        where T : INullTest
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var stop = modelBuilder.Entity<Stop>();
            stop.ComplexProperty(x => x.Place);
            stop.ComplexProperty(x => x.Note);
            stop.ComplexProperty(x => x.Leg, leg => leg.ComplexProperty(x => x.To));
            stop.ComplexProperty(x => x.Spot);
            stop.ComplexProperty<StopNest>(x => x.Nest, nest => nest.ComplexProperty(x => x.In));
            stop.ComplexProperty<StopOpen>(x => x.Open, open => open.HasDiscriminator());
            T.Declare(stop);
        }
    }

    // What a consumer writes.
    private sealed class PlaceHasValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Place.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Place.HasValue); }
    private sealed class PlaceIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Place != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Place != null); }
    private sealed class PlaceIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Place == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Place == null); }
    private sealed class PlaceHasNoValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => !x.Place.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => !x.Place.HasValue); }
    private sealed class NoteIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Note != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Note != null); }
    private sealed class NoteIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Note == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Note == null); }
    private sealed class LegToHasValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Leg.To.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Leg.To.HasValue); }
    private sealed class LegToIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Leg.To == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Leg.To == null); }

    private sealed class SpotHasValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Spot.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Spot.HasValue); }
    private sealed class NestHasValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Nest.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Nest.HasValue); }
    private sealed class OpenHasValue : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Open.HasValue, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Open.HasValue); }
    private sealed class OpenIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Open == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q.Where(x => x.Open == null); }

    // What the message says to write, each compiled here as the message spells it.
    private sealed class PlaceMemberIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Place!.Value.Beta != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class PlaceMemberIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Place!.Value.Beta == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class NoteMemberIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Note!.Text != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class NoteMemberIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Note!.Text == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class LegToMemberIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Leg.To!.Value.Beta != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class LegToMemberIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Leg.To!.Value.Beta == null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }

    // A number compared with null: the warning says it is always true in C#, and over a struct that can be null it is not.
#pragma warning disable CS0472
    private sealed class SpotMemberIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Spot!.Value.Alpha != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
#pragma warning restore CS0472
    private sealed class NestMemberIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Nest!.Value.Zz != null, name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class OpenDiscriminatorIsNotNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Open.Discriminator} IS NOT NULL"), name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }
    private sealed class OpenDiscriminatorIsNull : INullTest { public static void Declare(EntityTypeBuilder<Stop> s) => s.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => Sql.Raw<bool>("{Open.Discriminator} IS NULL"), name: "ix")]); public static IQueryable<Stop> Query(IQueryable<Stop> q) => q; }

    private static Outcome BindStop<T>()
        where T : INullTest
    {
        using var context = Contexts.Of<StopModel<T>>();

        try
        {
            return new Outcome(context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational()).Sql().Single(), null);
        }
        catch (Exception refused) when (refused is InvalidOperationException or NotSupportedException)
        {
            return new Outcome(null, refused.Message);
        }
    }

    /// <summary>
    /// The index EF Core's query for the lambda that was written means: its condition, without
    /// the query's alias. Asked of the model with the form in its place, which is the same
    /// model to EF Core and one that is built.
    /// </summary>
    private static string Meant<TWritten, TFollowed>()
        where TWritten : INullTest
        where TFollowed : INullTest
    {
        using var context = Contexts.Of<StopModel<TFollowed>>();
        var query = TWritten.Query(context.Set<Stop>()).ToQueryString();
        var condition = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + "WHERE ".Length)..].Trim().Replace("s.\"", "\"", StringComparison.Ordinal);
        return $"""CREATE INDEX ix ON "Stop" ("Id") WHERE {condition};""";
    }

    private sealed record NullTestCase(string Name, Func<Outcome> Written, Func<string> Meant, string Form, Func<Outcome> Followed);

    private static NullTestCase NullTestOf<TWritten, TFollowed>(string form)
        where TWritten : INullTest
        where TFollowed : INullTest
        => new(typeof(TWritten).Name, BindStop<TWritten>, Meant<TWritten, TFollowed>, form, BindStop<TFollowed>);

    private static readonly NullTestCase[] NullTests =
    [
        NullTestOf<PlaceHasValue, PlaceMemberIsNotNull>("x.Place!.Value.Beta != null"),
        NullTestOf<PlaceIsNotNull, PlaceMemberIsNotNull>("x.Place!.Value.Beta != null"),
        NullTestOf<PlaceIsNull, PlaceMemberIsNull>("x.Place!.Value.Beta == null"),
        NullTestOf<PlaceHasNoValue, PlaceMemberIsNull>("x.Place!.Value.Beta == null"),
        NullTestOf<NoteIsNotNull, NoteMemberIsNotNull>("x.Note!.Text != null"),
        NullTestOf<NoteIsNull, NoteMemberIsNull>("x.Note!.Text == null"),
        NullTestOf<LegToHasValue, LegToMemberIsNotNull>("x.Leg.To!.Value.Beta != null"),
        NullTestOf<LegToIsNull, LegToMemberIsNull>("x.Leg.To!.Value.Beta == null"),

        // Renamed so that another member sorts first, a number: the one named follows the names.
        NullTestOf<SpotHasValue, SpotMemberIsNotNull>("x.Spot!.Value.Alpha != null"),

        // A required complex property sorts first and is passed over, as EF Core passes over it.
        NullTestOf<NestHasValue, NestMemberIsNotNull>("x.Nest!.Value.Zz != null"),

        // No member has to have a value: the discriminator EF Core tests, which only SQL names.
        NullTestOf<OpenHasValue, OpenDiscriminatorIsNotNull>("Sql.Raw<bool>(\"{Open.Discriminator} IS NOT NULL\")"),
        NullTestOf<OpenIsNull, OpenDiscriminatorIsNull>("Sql.Raw<bool>(\"{Open.Discriminator} IS NULL\")"),
    ];

    /// <summary>
    /// A null test on a complex property that can be null is refused, since the path ends on
    /// several columns (issue 279), and the refusal names the null test on one member in its
    /// place. That member has to be the one EF Core's query tests for the same lambda: a member
    /// that can itself be null selects other rows, and another required one the same rows
    /// under another condition, which serves no query. So the form the message names is
    /// compiled as it is spelled, bound on the same model, and has to be the index whose
    /// condition is EF Core's for the lambda the consumer wrote. The struct declares its
    /// members out of the model's order, so the first by declaration is not the one.
    /// </summary>
    [TestMethod]
    public void A_null_test_on_a_complex_property_is_refused_with_the_member_EF_Core_tests_named()
    {
        var failures = new List<string>();

        foreach (var @case in NullTests)
        {
            var written = @case.Written();
            if (written.Taken)
            {
                failures.Add($"{@case.Name}: taken as {written.Statement}; the premise is that it is refused.");
                continue;
            }

            if (!written.Refusal!.Contains(@case.Form, StringComparison.Ordinal))
            {
                failures.Add($"{@case.Name}: the refusal does not name {@case.Form}: {written.Refusal}");
                continue;
            }

            var followed = @case.Followed();
            var meant = @case.Meant();
            if (!followed.Taken)
                failures.Add($"{@case.Name}: the refusal names {@case.Form}, which is refused too: {followed.Refusal}");
            else if (followed.Statement != meant)
                failures.Add($"{@case.Name}: {@case.Form} is {followed.Statement}, and EF Core's query means {meant}.");
        }

        Assert.AreEqual(0, failures.Count, string.Join("\n", failures));
    }
}
