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
}
