using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using Microsoft.EntityFrameworkCore.Metadata.Conventions.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public enum TicketState { Open, Closed }

public sealed record Mail(string Value);

public sealed class Ticket
{
    public int Id { get; set; }
    public NpgsqlRange<DateOnly> During { get; set; }

    // An enum as the provider stores it by itself, and one stored as its name.
    public TicketState State { get; set; }
    public TicketState Stage { get; set; }

    // The same two, which can be null.
    public TicketState? Reason { get; set; }
    public TicketState? Cause { get; set; }

    public Mail Mail { get; set; } = new("");

    // A boolean stored as text.
    public bool Active { get; set; }
    public bool? Archived { get; set; }

    // Not nullable in C# and nullable in the model, and the other way round.
    public string Tag { get; set; } = "";
    public string? Note { get; set; }

    public DateTime OpenedAt { get; set; }
    public Guid Key { get; set; }

    // Two numbers, stored as text in one model.
    public int Low { get; set; }
    public int High { get; set; }

    // A number that can be null, stored as ten times itself in one model.
    public int? Tens { get; set; }
}

/// <summary>
/// What a lambda is bound from when its model is finalized (issue 180): a column's nullability
/// and a value as the column stores it are the model's facts, not the C# types'. Every condition
/// here is also what EF Core writes for the same lambda in a query on the same model, which is
/// what makes an index of it one a query uses.
/// </summary>
[TestClass]
public sealed class ModelFactsBindingTests
{
    private static readonly Guid Key = new("0f8fad5b-d9cb-469f-a165-70867728950e");
    private static readonly TicketState? Unknown = null;
    private static readonly DateTime Opened = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

    // Every fact is set after the declaration that needs it: at the call nothing knows it yet.
    private static EntityTypeBuilder<Ticket> Configured(EntityTypeBuilder<Ticket> ticket)
    {
        ticket.Property(x => x.Stage).HasConversion<string>();
        ticket.Property(x => x.Cause).HasConversion<string>();
        ticket.Property(x => x.Mail).HasConversion(mail => mail.Value, text => new Mail(text));
        ticket.Property(x => x.Active).HasConversion(new BoolToStringConverter("N", "Y"));
        ticket.Property(x => x.Tag).IsRequired(false);
        ticket.Property(x => x.Note).IsRequired();
        return ticket;
    }

    private static readonly (string Name, Expression<Func<Ticket, bool>> Condition, string Bound)[] Cases =
    [
        ("by_state",    x => x.State == TicketState.Open,   "{State} = 0"),
        ("not_state",   x => x.State != TicketState.Closed, "{State} <> 1"),
        ("above_state", x => x.State > TicketState.Open,    "{State} > 0"),
        ("by_stage",    x => x.Stage == TicketState.Closed, "{Stage} = 'Closed'"),
        ("not_stage",   x => x.Stage != TicketState.Closed, "{Stage} <> 'Closed'"),

        // A null test is one however the enum is stored (#605).
        ("no_reason",     x => x.Reason == null,       "{Reason} IS NULL"),
        ("reason",        x => x.Reason != null,       "{Reason} IS NOT NULL"),
        ("no_cause",      x => x.Cause == null,        "{Cause} IS NULL"),
        ("cause",         x => null != x.Cause,        "{Cause} IS NOT NULL"),
        ("captured_null", x => x.Cause == Unknown,     "{Cause} IS NULL"),
        ("has_no_cause",  x => !x.Cause.HasValue,      "{Cause} IS NULL"),
        ("either",        x => (x.Reason ?? x.Cause) == null, "({Reason} IS NULL AND {Cause} IS NULL)"),

        ("by_mail",     x => x.Mail == new Mail("a@b.c"),   "{Mail} = 'a@b.c'"),
        ("active",      x => x.Active,                      "{Active} = 'Y'"),
        ("inactive",    x => !x.Active,                     "{Active} = 'N'"),
        ("is_active",   x => x.Active == true,              "{Active} = 'Y'"),
        ("by_tag",      x => x.Tag != "blocked",            "({Tag} <> 'blocked' OR {Tag} IS NULL)"),
        ("by_note",     x => x.Note != "none",              "{Note} <> 'none'"),
        ("by_opened",   x => x.OpenedAt > Opened,           "{OpenedAt} > TIMESTAMPTZ '2026-01-02T03:04:05Z'"),
        ("by_key",      x => x.Key == Key,                  "{Key} = '0f8fad5b-d9cb-469f-a165-70867728950e'"),
    ];

    private sealed class Facts : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>();
            ticket.DeclarePostgres(pg => [.. Cases.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name))]);
            Configured(ticket);
        }
    }

    [TestMethod]
    public void A_condition_is_bound_from_the_models_facts()
    {
        using var context = Contexts.Of<Facts>();
        var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;

        foreach (var (name, _, bound) in Cases)
            Assert.AreEqual(bound, ticket.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
    }

    /// <summary>
    /// The oracle: the same lambda in a query on the same model. EF Core writes the column with
    /// its table's alias and leaves the outermost parentheses out; nothing else may differ.
    /// </summary>
    [TestMethod]
    public void Each_is_what_EF_Core_writes_for_the_lambda_in_a_query()
    {
        using var context = Contexts.Of<Facts>();
        var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;

        foreach (var (name, condition, _) in Cases)
        {
            var bound = ticket.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString();
            var ours = System.Text.RegularExpressions.Regex.Replace(bound, @"\{(\w+)\}", "t.\"$1\"");
            if (ours.StartsWith('(') && ours.EndsWith(')')) ours = ours[1..^1];

            var query = context.Set<Ticket>().Where(condition).ToQueryString();
            var where = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim();

            Assert.AreEqual(where, ours, name);
        }
    }

    // ---- a null handed to a function of the spelling (#228) ------------------------------------------

    private sealed class NullAtTheCall : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            string? fill = null;
            Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Note!.Replace("x", fill) == "a", name: "filled")]));
        }
    }

    private sealed class NullAfterTheCall : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            string? fill = "";
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Note!.Replace("x", fill) == "a", name: "filled")]);
            fill = null;
            Configured(ticket);
        }
    }

    /// <summary>
    /// A null handed to a function of the spelling is refused where the lambda is written, and no
    /// value becomes null only when the model is finalized: the declaration holds every value its
    /// lambda read as it was at the call. A variable that is null at the call is refused there;
    /// one set to null after the call is bound as it was, the empty string, which is also what
    /// EF Core writes for the lambda in a query.
    /// </summary>
    [TestMethod]
    public void A_null_handed_to_a_function_is_refused_at_the_call_and_none_becomes_null_when_the_model_is_finalized()
    {
        using (var context = Contexts.Of<NullAtTheCall>())
        {
            var refused = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model);
            StringAssert.Contains(refused.Message, "hands null to String.Replace as its argument 'newValue'");
            StringAssert.Contains(refused.StackTrace, nameof(PgSchema<Ticket>.Exclusion), "Refused at the call, not when the model is finalized.");
        }

        using (var context = Contexts.Of<NullAfterTheCall>())
        {
            var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;
            var bound = ticket.FindDeclaration<PgExclusion>("filled")!.Where!.Template.ToString();
            Assert.AreEqual("replace({Note}, 'x', '') = 'a'", bound);

            var empty = "";
            var query = context.Set<Ticket>().Where(x => x.Note!.Replace("x", empty) == "a").ToQueryString();
            StringAssert.Contains(query, "WHERE replace(t.\"Note\", 'x', @empty) = 'a'", "EF Core's query of the same lambda, with the value as a parameter.");
        }
    }

    // ---- what the model cannot write is refused when it is finalized --------------------------------

    private sealed class OrderedByWhatIsStoredAsText : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Stage > TicketState.Open)]));
    }

    private sealed class TwoPropertiesOrderedByWhatIsStoredAsText : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low < x.High)]));
            ticket.Property(x => x.Low).HasConversion<string>();
            ticket.Property(x => x.High).HasConversion<string>();
        }
    }

    private sealed class TwoPropertiesEqualAsStored : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low != x.High)]));
            ticket.Property(x => x.Low).HasConversion<string>();
            ticket.Property(x => x.High).HasConversion<string>();
        }
    }

    private sealed class ADateTheColumnCannotHold : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.OpenedAt > new DateTime(2026, 1, 1))]);
    }

    /// <summary>
    /// An enum stored as its name orders as text, <c>Closed</c> before <c>Open</c>, where C# orders
    /// by the number. The comparison is accepted where it is written, since nothing there knows how
    /// the enum is stored, and refused when the model says.
    /// </summary>
    [TestMethod]
    public void An_order_by_what_a_converter_stores_as_text_is_refused()
    {
        using var context = Contexts.Of<OrderedByWhatIsStoredAsText>();

        var refused = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model);
        StringAssert.Contains(refused.Message, "orders by 'Stage', which is stored through a value converter");
    }

    /// <summary>
    /// Two properties ordered by each other order as what is stored too: two ints stored as text
    /// compared '10' with '2', and the condition said otherwise than the lambda (#242). Equality
    /// keeps its meaning through the converter, and is taken.
    /// </summary>
    [TestMethod]
    public void An_order_of_two_properties_stored_as_text_is_refused()
    {
        using (var context = Contexts.Of<TwoPropertiesOrderedByWhatIsStoredAsText>())
        {
            var refused = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model);
            StringAssert.Contains(refused.Message, "orders by 'Low', which is stored through a value converter");
        }

        using (var context = Contexts.Of<TwoPropertiesEqualAsStored>())
            Assert.IsNotNull(context.GetService<IDesignTimeModel>().Model);
    }

    private sealed class OrderedThroughAConverterThatReverses : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low > 5)]))
                .Property(x => x.Low).HasConversion(v => -v, v => -v);
    }

    private sealed class TwoPropertiesOrderedThroughAConverterThatReverses : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.High > x.Low)]))
                .Property(x => x.Low).HasConversion(v => -v, v => -v);
    }

    private sealed class EqualThroughAConverterThatReverses : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low == 5)]))
                .Property(x => x.Low).HasConversion(v => -v, v => -v);
    }

    private sealed class OrderedThroughAConverterThatKeepsEveryValue : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg =>
            [
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low > 5, name: "wider"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.High > 5, name: "by_hand"),
            ]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion<long>();
            ticket.Property(x => x.High).HasConversion(v => (long)v, v => (int)v);
        }
    }

    // Each condition writes a value beside a property, not compared with the property itself.
    private static readonly (string Name, Expression<Func<Ticket, bool>> Condition, string Property, string Plain)[] BesideAProperty =
    [
        ("coalesced",      x => (x.Tens ?? 5) == 7,               "Tens", "coalesce({Tens}, 5) = 7"),
        ("coalesced_text", x => (x.Note ?? "z") == "q",           "Note", "{Note} = 'q'"), // The note cannot be null (#548).
        ("lowered",        x => x.Tag.ToLower() == "q",           "Tag",  "lower({Tag}) = 'q'"),
        ("joined",         x => x.Tag + "!" == "q",               "Tag",  "(coalesce({Tag}, '') || '!') = 'q'"),
    ];

    // One model for each row: a model is built once for its context type.
    private sealed class BesideConverted0 : ITestModel { public static void Build(ModelBuilder modelBuilder) => BesideConverted(modelBuilder, 0); }
    private sealed class BesideConverted1 : ITestModel { public static void Build(ModelBuilder modelBuilder) => BesideConverted(modelBuilder, 1); }
    private sealed class BesideConverted2 : ITestModel { public static void Build(ModelBuilder modelBuilder) => BesideConverted(modelBuilder, 2); }
    private sealed class BesideConverted3 : ITestModel { public static void Build(ModelBuilder modelBuilder) => BesideConverted(modelBuilder, 3); }

    private static void BesideConverted(ModelBuilder modelBuilder, int at)
    {
        {
            var row = BesideAProperty[at];
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: row.Condition, name: row.Name)]);
            Configured(ticket);
            ticket.Property(x => x.Tens).HasConversion(v => v * 10, v => v / 10);
            ticket.Property(x => x.Note).HasConversion(v => "p:" + v, v => v.Substring(2));
            ticket.Property(x => x.Tag).HasConversion(v => "p:" + v, v => v.Substring(2));
        }
    }

    private sealed class ValuesBesidePlainProperties : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [.. BesideAProperty.Select(row => pg.Exclusion(pg.Overlaps(x => x.During), where: row.Condition, name: row.Name))]));
    }

    /// <summary>
    /// A value is written as the column stores it only where it is compared with the property
    /// itself (#338). Beside a property stored through a converter, in a <c>??</c> fallback, as a
    /// method's argument, or compared with a call, it was written as it is in C#: over a number
    /// stored as ten times itself, <c>(x.Tens ?? 5) == 7</c> was <c>coalesce("Tens", 5) = 7</c>, true of
    /// no row the lambda keeps. Each is refused when the model is built, with the property named;
    /// over properties without a converter the same conditions are bound as before.
    /// </summary>
    [TestMethod]
    public void A_value_beside_a_property_stored_through_a_converter_is_refused()
    {
        DbContext[] models = [Contexts.Of<BesideConverted0>(), Contexts.Of<BesideConverted1>(), Contexts.Of<BesideConverted2>(), Contexts.Of<BesideConverted3>()];
        Assert.HasCount(BesideAProperty.Length, models);
        for (var row = 0; row < BesideAProperty.Length; row++)
        {
            using var context = models[row];
            var refused = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model, BesideAProperty[row].Name);
            StringAssert.Contains(refused.Message, $"writes a value beside '{BesideAProperty[row].Property}', which is stored through a value converter", BesideAProperty[row].Name);
        }

        using var plain = Contexts.Of<ValuesBesidePlainProperties>();
        var ticket = plain.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;
        foreach (var (name, _, _, bound) in BesideAProperty)
            Assert.AreEqual(bound, ticket.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
    }

    private sealed class EqualThroughTwoConverters : ITestModel
    {
        internal static Expression<Func<Ticket, bool>> Condition = x => x.Low == x.High;

        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: Condition, name: "same_number")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion(v => v.ToString("D3"), v => int.Parse(v));
            ticket.Property(x => x.High).HasConversion(v => v.ToString(), v => int.Parse(v));
        }
    }

    private sealed class EqualThroughTwoConvertersBySql : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => Sql.Raw<bool>("{Low}::int = {High}::int"), name: "same_number")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion(v => v.ToString("D3"), v => int.Parse(v));
            ticket.Property(x => x.High).HasConversion(v => v.ToString(), v => int.Parse(v));
        }
    }

    private sealed class EqualThroughAConverterAndNone : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low != x.High, name: "other_number")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion(v => v.ToString(), v => int.Parse(v));
        }
    }

    private sealed class EqualThroughOneConverter : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg =>
            [
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low == x.High, name: "same_number"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low != x.High, name: "other_number"),
            ]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion(v => v.ToString(), v => int.Parse(v));
            ticket.Property(x => x.High).HasConversion(v => v.ToString(), v => int.Parse(v));
        }
    }

    private sealed class EqualThroughConvertersThatKeepTheValue : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low == x.High, name: "same_number")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion<long>();
        }
    }

    private sealed class OrderedThroughAnIntStoredAsADouble : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low > 5, name: "as_double")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion<double>();
        }
    }

    private sealed class OrderedThroughAnIntStoredAsAFloat : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Low > 5, name: "as_float")]);
            Configured(ticket);
            ticket.Property(x => x.Low).HasConversion<float>();
        }
    }

    /// <summary>
    /// Two properties compared by <c>==</c> or <c>!=</c> are compared as what their columns hold
    /// (#335). Through two converters that store one value two ways, an int as <c>'007'</c> and as
    /// <c>'7'</c>, <c>{Low} = {High}</c> was false of a row the lambda keeps, and EF Core's query
    /// writes the same text, so no oracle saw it. It is refused when the model is built, and so is
    /// one converted property against one stored as it is. One converter for both, and a
    /// converter that keeps every value, stay taken.
    /// </summary>
    [TestMethod]
    public void Two_properties_stored_differently_are_not_compared_by_equality()
    {
        // The premise: the two columns hold different text for one value.
        Assert.AreNotEqual(7.ToString("D3"), 7.ToString());
        Assert.IsTrue(EqualThroughTwoConverters.Condition.Compile()(new Ticket { Low = 7, High = 7 }));

        foreach (var refused in new Func<DbContext>[] { () => Contexts.Of<EqualThroughTwoConverters>(), () => Contexts.Of<EqualThroughAConverterAndNone>() })
        {
            using var context = refused();
            var message = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message;
            StringAssert.Contains(message, "compares 'Low' with 'High', which are stored differently");
            StringAssert.Contains(message, "Sql.Raw<bool>");
        }

        // The way the message names is taken.
        using (var context = Contexts.Of<EqualThroughTwoConvertersBySql>())
            Assert.AreEqual("{Low}::int = {High}::int", context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!
                .FindDeclaration<PgExclusion>("same_number")!.Where!.Template.ToString());

        using (var context = Contexts.Of<EqualThroughOneConverter>())
        {
            var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;
            Assert.AreEqual("{Low} = {High}", ticket.FindDeclaration<PgExclusion>("same_number")!.Where!.Template.ToString());
            Assert.AreEqual("{Low} <> {High}", ticket.FindDeclaration<PgExclusion>("other_number")!.Where!.Template.ToString());
        }

        using (var context = Contexts.Of<EqualThroughConvertersThatKeepTheValue>())
            Assert.AreEqual("{Low} = {High}", context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!
                .FindDeclaration<PgExclusion>("same_number")!.Where!.Template.ToString());
    }

    private sealed class ANullableFlagStoredAsText : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>().DeclarePostgres(pg =>
            [
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => !x.Archived!.Value, name: "not_archived"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => !(x.Archived!.Value && x.Low == 1), name: "not_both"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Archived!.Value, name: "archived"),
                pg.Exclusion(pg.Overlaps(x => x.During), where: x => !x.Active, name: "not_active"),
            ]);
            Configured(ticket);
            ticket.Property(x => x.Archived).HasConversion<string>();
        }
    }

    /// <summary>
    /// The negated Value of a <c>bool?</c> stored as text keeps the rows whose flag is null, as C#
    /// and EF Core's query do (#340). It was compared with what false is stored as, which is NULL
    /// for such a row. Not negated, and for a flag that cannot be null, nothing changes.
    /// </summary>
    [TestMethod]
    public void The_negated_value_of_a_nullable_flag_keeps_the_null_rows()
    {
        using var context = Contexts.Of<ANullableFlagStoredAsText>();
        var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;
        string Where(string name) => ticket.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString();

        Assert.AreEqual("({Archived} <> '1' OR {Archived} IS NULL)", Where("not_archived"));
        Assert.AreEqual("(({Archived} <> '1' OR {Archived} IS NULL) OR {Low} <> 1)", Where("not_both"));
        Assert.AreEqual("{Archived} = '1'", Where("archived"));

        // The oracle: EF Core's query for the same lambdas.
        StringAssert.EndsWith(context.Set<Ticket>().Where(x => !x.Archived!.Value).ToQueryString(), "WHERE t.\"Archived\" <> '1' OR t.\"Archived\" IS NULL");
        StringAssert.EndsWith(context.Set<Ticket>().Where(x => !(x.Archived!.Value && x.Low == 1)).ToQueryString(), "WHERE t.\"Archived\" <> '1' OR t.\"Archived\" IS NULL OR t.\"Low\" <> 1");
        StringAssert.EndsWith(context.Set<Ticket>().Where(x => x.Archived!.Value).ToQueryString(), "WHERE t.\"Archived\" = '1'");
    }

    /// <summary>
    /// An integer stored as a floating-point type whose mantissa holds every value of it keeps
    /// the order: an <c>int</c> as a <c>double</c> is <c>preview.4</c>'s <c>{Low} &gt; 5.0</c>, which #315
    /// refused (#333). An <c>int</c> as a <c>float</c> loses values above 2^24, two ints are one float,
    /// and stays refused.
    /// </summary>
    [TestMethod]
    public void An_order_through_an_integer_a_floating_point_type_holds_exactly_is_bound_as_in_preview_4()
    {
        using (var context = Contexts.Of<OrderedThroughAnIntStoredAsADouble>())
            Assert.AreEqual("{Low} > 5.0", context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!
                .FindDeclaration<PgExclusion>("as_double")!.Where!.Template.ToString());

        using (var context = Contexts.Of<OrderedThroughAnIntStoredAsAFloat>())
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message,
                "orders by 'Low', which is stored through a value converter");
    }

    /// <summary>
    /// A converter between two numbers was taken to store what orders as the property does,
    /// whatever it computes (#315). One written by hand that reverses the order,
    /// <c>v => -v</c>, stored <c>x.Low > 5</c> as <c>{Low} > -5</c>: a row of 8 holds -8, and was
    /// outside the constraint the lambda puts it in, with nothing refused. An order through it is
    /// refused when the model is built, and so is one against another property. Equality is the
    /// same through any converter that keeps values apart, and is taken. A converter that is the
    /// property under a conversion that keeps every value, EF Core's own or one written by hand,
    /// keeps the order and is bound as before.
    /// </summary>
    [TestMethod]
    public void An_order_through_a_converter_not_known_to_keep_it_is_refused()
    {
        using (var context = Contexts.Of<OrderedThroughAConverterThatReverses>())
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message,
                "orders by 'Low', which is stored through a value converter");

        using (var context = Contexts.Of<TwoPropertiesOrderedThroughAConverterThatReverses>())
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message,
                "orders by 'Low', which is stored through a value converter");

        using (var context = Contexts.Of<EqualThroughAConverterThatReverses>())
            Assert.AreEqual("{Low} = -5", context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!
                .GetDeclarations<PgExclusion>().Single().Where!.Template.ToString());

        using (var context = Contexts.Of<OrderedThroughAConverterThatKeepsEveryValue>())
        {
            var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;
            Assert.AreEqual("{Low} > 5", ticket.FindDeclaration<PgExclusion>("wider")!.Where!.Template.ToString());
            Assert.AreEqual("{High} > 5", ticket.FindDeclaration<PgExclusion>("by_hand")!.Where!.Template.ToString());
        }
    }

    /// <summary>The mapping's own refusal reaches the consumer with the property it is about.</summary>
    [TestMethod]
    public void A_value_the_columns_type_cannot_hold_is_refused()
    {
        using var context = Contexts.Of<ADateTheColumnCannotHold>();

        var refused = Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model);
        StringAssert.Contains(refused.Message, "A value compared with 'OpenedAt' on Ticket cannot be written as that column stores it");
        StringAssert.Contains(refused.Message, "UTC");
    }

    // ---- a conversion around an enum ----------------------------------------------------------------

    // A cast that keeps the enum's value, and what the enum itself is bound to: the same condition.
    private static readonly (string Name, Expression<Func<Ticket, bool>> Condition, string Bound)[] Widened =
    [
        ("own_state",  x => (int)x.State == 1,   "{State} = 1"),
        ("wide_state", x => (long)x.State == 1L, "{State} = 1"),
        ("wide_stage", x => (long)x.Stage == 1L, "{Stage} = 'Closed'"),
        ("wide_above", x => (long)x.State > 0L,  "{State} > 0"),
    ];

    private sealed class AnEnumUnderAConversionThatKeepsIt : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var ticket = modelBuilder.Entity<Ticket>();
            ticket.DeclarePostgres(pg => [.. Widened.Select(c => pg.Exclusion(pg.Overlaps(x => x.During), where: c.Condition, name: c.Name))]);
            Configured(ticket);
        }
    }

    private sealed class AnEnumNarrowed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Configured(modelBuilder.Entity<Ticket>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => unchecked((byte)x.State) == 1)]));
    }

    private sealed class AnEnumMemberNarrowed : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => Vouchers.Converted(modelBuilder.Entity<Voucher>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => unchecked((byte)x.Rank.Value) == 1)]));
    }

    /// <summary>
    /// Through the factory, as a consumer writes it (issue 287). A cast around an enum that
    /// keeps its value is the comparison of the enum: the mapping writes the value as the
    /// column stores it. One that does not was left out, and <c>(byte)x.State == 1</c> was
    /// stored as <c>{State} = 1</c>, which leaves a state of 257 out of the constraint the
    /// lambda puts it in. It is refused where it is written, on a property and on the member
    /// of a value object.
    /// </summary>
    [TestMethod]
    public void A_cast_around_an_enum_is_the_enums_comparison_or_is_refused()
    {
        using (var context = Contexts.Of<AnEnumUnderAConversionThatKeepsIt>())
        {
            var ticket = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!;

            foreach (var (name, _, bound) in Widened)
                Assert.AreEqual(bound, ticket.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
        }

        using (var context = Contexts.Of<AnEnumNarrowed>())
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message,
                "'Convert(x.State, Byte)' converts TicketState to Byte.");

        using (var context = Contexts.Of<AnEnumMemberNarrowed>())
            StringAssert.Contains(
                Assert.ThrowsExactly<NotSupportedException>(() => context.GetService<IDesignTimeModel>().Model).Message,
                "'Convert(x.Rank.Value, Byte)' converts VoucherState to Byte.");
    }

    // ---- through the member a converter stores ------------------------------------------------------

    /// <summary>
    /// A member that is its property's whole column answers for itself: whether it can be null is
    /// the property's, and a value compared with it is written as the column stores it. An enum
    /// was refused when the model was finalized, in the words of the call (issue 262); the member
    /// of a struct that can be null named a path nothing resolves (issue 261); and a boolean by
    /// itself was a comparison with nothing behind the sign (issue 271).
    /// </summary>
    [TestMethod]
    public void A_condition_through_the_member_a_converter_stores_is_bound_from_the_models_facts()
    {
        using var context = Contexts.Of<Vouchers.ThroughTheMember>();
        var voucher = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!;

        foreach (var (name, _, bound, _) in Vouchers.Members)
            Assert.AreEqual(bound, voucher.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);
    }

    /// <summary>
    /// The oracle. EF Core has no query for a member of a converted property, so the lambda
    /// itself cannot be asked: the same comparison on the property is, and it is the query a
    /// consumer writes. The first assertion holds that premise; when EF Core translates the
    /// member, it fails, and the lambda itself is the one to compare with.
    /// </summary>
    [TestMethod]
    public void Each_is_what_EF_Core_writes_for_the_comparison_on_the_property()
    {
        using var context = Contexts.Of<Vouchers.ThroughTheMember>();
        var voucher = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!;
        var compared = 0;

        foreach (var (name, condition, _, onTheProperty) in Vouchers.Members)
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => context.Set<Voucher>().Where(condition).ToQueryString(), name);
            if (onTheProperty is null) continue;

            var bound = voucher.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString();
            var ours = System.Text.RegularExpressions.Regex.Replace(bound, @"\{(\w+)\.Value\}", "v.\"$1\"");
            if (ours.StartsWith('(') && ours.EndsWith(')')) ours = ours[1..^1];

            var query = context.Set<Voucher>().Where(onTheProperty).ToQueryString();
            var where = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim();

            Assert.AreEqual(where, ours, name);
            compared++;
        }

        Assert.AreEqual(6, compared);
    }

    /// <summary>
    /// The statements, and the model against the snapshot EF Core scaffolds for it. A snapshot
    /// holds the property as what its converter stored and has no converter to ask: an answer
    /// that differs from the model's is a migration nobody asked for.
    /// </summary>
    [TestMethod]
    public void Through_the_member_the_model_and_its_snapshot_are_one_and_the_statements_name_the_column()
    {
        using var context = Contexts.Of<Vouchers.ThroughTheMember>();
        var created = Contexts.Diff<Vouchers.Bare, Vouchers.ThroughTheMember>().Sql();

        CollectionAssert.AreEqual(created, TheSnapshotIsTheModel(context).Where(sql => sql.StartsWith("ALTER TABLE", StringComparison.Ordinal)).ToList());

        string Created(string name) => created.Single(sql => sql.Contains($"ADD CONSTRAINT {name} ", StringComparison.Ordinal));
        StringAssert.EndsWith(Created("by_nick"), """EXCLUDE USING gist ("During" WITH &&) WHERE (("Nick" <> 'none' OR "Nick" IS NULL));""");
        StringAssert.EndsWith(Created("by_rank"), """EXCLUDE USING gist ("During" WITH &&) WHERE ("Rank" = 1);""");
        StringAssert.EndsWith(Created("by_second"), """EXCLUDE USING gist ("During" WITH &&) WHERE (("Second" <> 1 OR "Second" IS NULL));""");
        StringAssert.EndsWith(Created("above_rank"), """EXCLUDE USING gist ("During" WITH &&) WHERE ("Rank" > 0);""");
        StringAssert.EndsWith(Created("used"), """EXCLUDE USING gist ("During" WITH &&) WHERE ("Used");""");
        StringAssert.EndsWith(Created("unused"), """EXCLUDE USING gist ("During" WITH &&) WHERE (NOT ("Used"));""");
    }

    /// <summary>
    /// A value the translator has a literal of its own for is written through a member as it
    /// was: the mapping is asked only for what the translator cannot write. Each text is what
    /// 11.0.0-preview.2 stores, which a snapshot holds: written another way, the model differs
    /// from that snapshot and the next migration rebuilds the object. The last column is EF
    /// Core's query for the comparison on the property, which a number without a fraction shows
    /// to be another text than the stored one (issue 272). This test fails when either moves.
    /// </summary>
    [TestMethod]
    public void A_value_the_translator_writes_is_written_through_a_member_as_before()
    {
        using var context = Contexts.Of<Vouchers.WrittenByTheSpelling>();
        var voucher = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!;

        foreach (var (name, _, bound, onTheProperty, expected) in Vouchers.AsTheSpellingWritesThem)
        {
            Assert.AreEqual(bound, voucher.FindDeclaration<PgExclusion>(name)!.Where!.Template.ToString(), name);

            var query = context.Set<Voucher>().Where(onTheProperty).ToQueryString();
            Assert.AreEqual(expected, query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim(), name);
        }

        TheSnapshotIsTheModel(context);
    }

    /// <summary>
    /// An order through a member that is its property's whole column, of a date or a time (issue
    /// 294). The rule asked for two numbers, so <c>x.Starts.Value &gt;= day</c> was refused where
    /// <c>x.Starts.Value == day</c> was bound; a member stored as its own type is the column,
    /// whatever the type, and orders as the column does. The value is written by the property's
    /// mapping, as the equality's is (issue 262).
    /// </summary>
    [TestMethod]
    public void An_order_through_a_member_stored_as_its_own_type_is_bound_whatever_the_type()
    {
        using var context = Contexts.Of<Meetings.OrderedThroughTheMember>();
        var meeting = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Meeting))!;

        foreach (var (name, _, bound, _) in Meetings.Ordered)
            Assert.AreEqual(bound, meeting.FindDeclaration<PgIndex>(name)!.Where!.Template.ToString(), name);
    }

    /// <summary>
    /// The oracle, as for the equality: EF Core has no query for a member of a converted
    /// property, so the same comparison on the property is asked, through the value object's own
    /// operator, which is the query a consumer writes.
    /// </summary>
    [TestMethod]
    public void Each_order_is_what_EF_Core_writes_for_the_comparison_on_the_property()
    {
        using var context = Contexts.Of<Meetings.OrderedThroughTheMember>();
        var meeting = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Meeting))!;
        var compared = 0;

        foreach (var (name, condition, _, onTheProperty) in Meetings.Ordered)
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => context.Set<Meeting>().Where(condition).ToQueryString(), name);
            if (onTheProperty is null) continue;

            var bound = meeting.FindDeclaration<PgIndex>(name)!.Where!.Template.ToString();
            var ours = System.Text.RegularExpressions.Regex.Replace(bound, @"\{(\w+)\.Value\}", "m.\"$1\"");
            if (ours.StartsWith('(') && ours.EndsWith(')')) ours = ours[1..^1];

            var query = context.Set<Meeting>().Where(onTheProperty).ToQueryString();
            var where = query[(query.IndexOf("WHERE ", StringComparison.Ordinal) + 6)..].Trim();

            Assert.AreEqual(where, ours, name);
            compared++;
        }

        Assert.AreEqual(Meetings.Ordered.Length, compared);
    }

    /// <summary>The statements, and the model against the snapshot EF Core scaffolds for it, which has no converter to ask.</summary>
    [TestMethod]
    public void An_order_through_a_member_is_the_same_on_the_model_and_on_its_snapshot()
    {
        using var context = Contexts.Of<Meetings.OrderedThroughTheMember>();
        var created = Contexts.Diff<Meetings.Bare, Meetings.OrderedThroughTheMember>().Sql();

        CollectionAssert.AreEqual(created, TheSnapshotIsTheModel(context).Where(sql => sql.StartsWith("CREATE INDEX", StringComparison.Ordinal)).ToList());
        CollectionAssert.Contains(created, """CREATE INDEX starts_from ON "Meeting" ("Id") WHERE "Starts" >= DATE '2026-01-01';""");
        CollectionAssert.Contains(created, """CREATE INDEX starts_first ON "Meeting" ("Id") WHERE "Starts" < "Ends";""");
    }

    /// <summary>
    /// What stays refused: a member whose converter makes it another type on its way to the
    /// column, a DateTime stored as a DateTimeOffset, is refused as a converter that changes the
    /// member (issue 272), and not taken for one that stores it as it is.
    /// </summary>
    [TestMethod]
    public void An_order_through_a_member_its_converter_makes_another_type_is_refused()
    {
        using var context = Contexts.Of<Meetings.OrderedThroughAMemberMadeAnotherType>();

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IDesignTimeModel>().Model);
        StringAssert.Contains(refused.Message, "stores it converted from DateTime to DateTimeOffset");
    }

    /// <summary>
    /// The server's word: the index is created, and the planner takes it for the query EF Core
    /// writes for the same comparison on the property.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    [DoNotParallelize]
    public void The_planner_takes_an_index_ordered_through_a_member_for_the_query_EF_Core_writes()
    {
        using var database = new LiveDatabase();
        database.Create<Meetings.OrderedThroughTheMember>();
        using var context = Contexts.Of<Meetings.OrderedThroughTheMember>(database.ConnectionString);

        using var connection = database.Open();
        // An empty table is read in sequence whatever indexes it has; without that choice the plan says whether the index can serve the query.
        connection.Execute("SET enable_seqscan = off");

        foreach (var (name, _, _, onTheProperty) in Meetings.Ordered)
        {
            var query = context.Set<Meeting>().Where(onTheProperty!).Select(x => x.Id).ToQueryString();
            StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), name, query);
        }
    }

    /// <summary>
    /// A complex property that can be null whose struct has a member of its own named
    /// <c>Value</c>, a value object. With the nullable's <c>Value</c> a segment,
    /// <c>x.Wrap.Value.Value</c> was stored as the path <c>Wrap.Value.Value</c>, the member the
    /// value object's converter stores; it is <c>Wrap.Value</c> now, the property the lambda
    /// names. Both are the one column. So the stored path moved, and with it the key of a
    /// declaration without a name, and nothing else: a model stored before diffs to nothing
    /// against the model as it is bound now, both ways, from the model and from its snapshot.
    /// </summary>
    [TestMethod]
    public void A_path_stored_with_the_nullables_value_in_it_is_the_same_object()
    {
        using var before = Contexts.Of<Vouchers.ThroughAComplexMemberNamedValueAsStoredBefore>();
        using var now = Contexts.Of<Vouchers.ThroughAComplexMemberNamedValue>();
        var voucher = now.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!;
        var storedBefore = before.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!;

        // What is stored now, and that it is not what was stored: the premise of the test.
        var unique = voucher.GetDeclarations<PgIndex>().OfType<PgIndex.BTree>().Single(index => index.Unique is not null);
        Assert.AreEqual(new KeyTarget.Column("Wrap.Value"), unique.Keys[0].Target);
        Assert.AreEqual("{Wrap.Value} = 'a'", voucher.FindDeclaration<PgIndex>("ix_wrapped")!.Where!.Template.ToString());
        Assert.AreEqual("lower({Wrap.Value.Value})", ((KeyTarget.Template)((PgIndex.BTree)voucher.FindDeclaration<PgIndex>("ix_wrapped_member")!).Keys[0].Target).Sql.ToString());

        string[] Keys(Microsoft.EntityFrameworkCore.Metadata.IReadOnlyEntityType entity)
            => [.. entity.GetAnnotations().Select(a => a.Name).Where(n => n.StartsWith("CodoMetis:Pg.Index:", StringComparison.Ordinal)).Order()];
        Assert.AreEqual(2, Keys(storedBefore).Length);
        Assert.AreEqual(1, Keys(storedBefore).Except(Keys(voucher)).Count(), "The declaration without a name has another key; the named one's key is its name.");

        // The statements, which name one column whichever path is stored.
        string[] created =
        [
            """CREATE UNIQUE INDEX "IX_Voucher_Wrap_Value" ON "Voucher" ("Wrap_Value");""",
            """CREATE INDEX ix_wrapped ON "Voucher" ("Id") WHERE "Wrap_Value" = 'a';""",
        ];
        CollectionAssert.AreEquivalent(created, Contexts.Diff<Vouchers.Bare, Vouchers.ThroughAComplexMemberNamedValueAsStoredBefore>().Sql());
        CollectionAssert.AreEquivalent(
            (string[])[.. created, """CREATE INDEX ix_wrapped_member ON "Voucher" ((lower("Wrap_Value")));"""],
            Contexts.Diff<Vouchers.Bare, Vouchers.ThroughAComplexMemberNamedValue>().Sql());

        // From what was stored to what is bound now: the third index, which nothing stored before could say, and nothing else.
        string[] added = ["""CREATE INDEX ix_wrapped_member ON "Voucher" ((lower("Wrap_Value")));"""];
        string[] dropped = ["DROP INDEX ix_wrapped_member;"];
        var differ = now.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        CollectionAssert.AreEqual(added, differ.GetDifferences(before.Relational(), now.Relational()).Shape());
        CollectionAssert.AreEqual(dropped, differ.GetDifferences(now.Relational(), before.Relational()).Shape());

        var snapshot = now.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Of(before).Model, designTime: true, validationLogger: null).GetRelationalModel();
        CollectionAssert.AreEqual(added, differ.GetDifferences(snapshot, now.Relational()).Shape());
        CollectionAssert.AreEqual(dropped, differ.GetDifferences(now.Relational(), snapshot).Shape());
    }

    /// <summary>
    /// The two shapes whose stored form was a defect are rebuilt by the first migration after
    /// the upgrade: an index that was built on the column of the struct's own member
    /// <c>Value</c> where the lambda names the struct's (issue 270), and a condition that was
    /// stored without the value it compares with, which no server took (issue 271).
    /// </summary>
    [TestMethod]
    public void What_was_stored_wrongly_is_dropped_and_created_as_the_lambda_says()
    {
        CollectionAssert.AreEquivalent(
            new[]
            {
                "DROP INDEX ix_crate;",
                "DROP INDEX ix_used;",
                """CREATE INDEX ix_crate ON "Voucher" ("Crate_City");""",
                """CREATE INDEX ix_used ON "Voucher" ("Id") WHERE "Used";""",
            },
            Contexts.Diff<Vouchers.WhatWasStoredWronglyAsStoredBefore, Vouchers.WhatWasStoredWrongly>().Shape());

        // What stood there before, from the same reading: the other column, and no statement.
        CollectionAssert.AreEquivalent(
            new[] { """CREATE INDEX ix_crate ON "Voucher" ("Crate_Value_City");""", """CREATE INDEX ix_used ON "Voucher" ("Id") WHERE "Used" =;""" },
            Contexts.Diff<Vouchers.Bare, Vouchers.WhatWasStoredWronglyAsStoredBefore>().Sql());
    }

    /// <summary>No operations between the model and the snapshot EF Core scaffolds for it, either way; and what the snapshot creates from nothing.</summary>
    private static List<string> TheSnapshotIsTheModel(DbContext context)
    {
        var differ = context.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsModelDiffer>();
        var (snapshot, code) = Snapshots.Of(context);
        var stored = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot, designTime: true, validationLogger: null).GetRelationalModel();

        Assert.AreEqual(0, differ.GetDifferences(stored, context.Relational()).Count, code);
        Assert.AreEqual(0, differ.GetDifferences(context.Relational(), stored).Count, code);
        Assert.IsFalse(differ.HasDifferences(stored, context.Relational()));

        return differ.GetDifferences(null, stored).Sql();
    }

    /// <summary>
    /// A key read through the value of a <c>Nullable&lt;T&gt;</c>, which is no property of a
    /// model: an expression over the member a converter stores and that member by itself (issue
    /// 261), and a member of a struct mapped as a complex property (issue 270). Each is the
    /// column, and the snapshot, which has no struct and no converter, says the same.
    /// </summary>
    [TestMethod]
    public void A_key_through_a_nullables_value_is_the_column_on_the_model_and_on_its_snapshot()
    {
        string[] indexes =
        [
            """CREATE INDEX ix_nick ON "Voucher" ((lower("Nick")));""",
            """CREATE UNIQUE INDEX "IX_Voucher_Nick" ON "Voucher" ("Nick");""",
            """CREATE INDEX ix_city ON "Voucher" ("Place_City");""",
        ];

        CollectionAssert.AreEquivalent(indexes, Contexts.Diff<Vouchers.Bare, Vouchers.KeysThroughANullable>().Sql());

        using var context = Contexts.Of<Vouchers.KeysThroughANullable>();
        CollectionAssert.AreEquivalent(indexes, TheSnapshotIsTheModel(context).Where(sql => sql.StartsWith("CREATE ", StringComparison.Ordinal) && sql.Contains("INDEX", StringComparison.Ordinal)).ToList());
    }

    private sealed class ThroughTheMemberOfAGeneratedConverter : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var voucher = Vouchers.Converted(modelBuilder.Entity<Voucher>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Rank.Value == VoucherState.Closed)]));
            voucher.Property(x => x.Rank).HasConversion(new ValueConverter<VoucherRank, VoucherState>(rank => GeneratedRank.Unwrap(rank), state => new VoucherRank(state)));
        }
    }

    private sealed class ThroughTheMemberOfAnEnumStoredAsItsName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var voucher = Vouchers.Converted(modelBuilder.Entity<Voucher>().DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Rank.Value == VoucherState.Closed)]));
            voucher.Property(x => x.Rank).HasColumnType("text");
        }
    }

    private sealed class OnThePropertyOfAnEnumStoredAsItsName : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
        {
            var voucher = Vouchers.Converted(modelBuilder.Entity<Voucher>().DeclarePostgres(pg =>
                [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Rank == new VoucherRank(VoucherState.Closed), name: "by_rank")]));
            voucher.Property(x => x.Rank).HasColumnType("text");
        }
    }

    /// <summary>
    /// Where the member is not what the column holds, the enum is not taken, and the refusal
    /// names the comparison that is: on the property, with a value of its own type. A converter
    /// a library generates names no member (issue 248). And an enum stored as its name is stored
    /// through a second conversion EF Core adds, so the column holds the name and not the member:
    /// compared on the property, the mapping writes the name.
    /// </summary>
    [TestMethod]
    public void An_enum_member_that_is_not_what_the_column_holds_is_refused_with_the_comparison_on_the_property()
    {
        foreach (var context in new DbContext[] { Contexts.Of<ThroughTheMemberOfAGeneratedConverter>(), Contexts.Of<ThroughTheMemberOfAnEnumStoredAsItsName>() })
        {
            using var _ = context;

            var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IDesignTimeModel>().Model).Message;
            StringAssert.StartsWith(refused, "The path 'Rank.Value' on Voucher goes past the property 'Rank' to 'Value'.");
            StringAssert.Contains(refused, "x.Rank compared by == or != with a value of the property's own type");
        }

        using var onTheProperty = Contexts.Of<OnThePropertyOfAnEnumStoredAsItsName>();
        Assert.AreEqual(
            "{Rank} = 'Closed'",
            onTheProperty.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Voucher))!.FindDeclaration<PgExclusion>("by_rank")!.Where!.Template.ToString());
    }

    // ---- a fact that changes after the binding -------------------------------------------------------

    private sealed class Tagged : ITestModel
    {
        public static void Build(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Ticket>()
                .DeclarePostgres(pg => [pg.Exclusion(pg.Overlaps(x => x.During), where: x => x.Tag != "blocked", name: "by_tag")])
                .Property(x => x.Mail).HasConversion(mail => mail.Value, text => new Mail(text));
    }

    /// <summary>Another package's convention, registered after SchemaKit's and so run after its binding.</summary>
    private sealed class LatePlugin : IConventionSetPlugin
    {
        public ConventionSet ModifyConventions(ConventionSet conventionSet)
        {
            conventionSet.ModelFinalizingConventions.Add(new MakesTagNullable());
            return conventionSet;
        }

        private sealed class MakesTagNullable : IModelFinalizingConvention
        {
            public void ProcessModelFinalizing(IConventionModelBuilder modelBuilder, IConventionContext<IConventionModelBuilder> context)
                => modelBuilder.Metadata.FindEntityType(typeof(Ticket))?.FindProperty(nameof(Ticket.Tag))?.Builder.IsRequired(false, fromDataAnnotation: true);
        }
    }

    private sealed class LateExtension : IDbContextOptionsExtension
    {
        public DbContextOptionsExtensionInfo Info => field ??= new ExtensionInfo(this);
        public void ApplyServices(IServiceCollection services) => services.AddScoped<IConventionSetPlugin, LatePlugin>();
        public void Validate(IDbContextOptions options) { }

        private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
        {
            public override bool IsDatabaseProvider => false;
            public override string LogFragment => "";
            public override int GetServiceProviderHashCode() => 0;
            public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) => other is ExtensionInfo;
            public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) { }
        }
    }

    /// <summary>
    /// SchemaKit's binding is the last finalizing convention it can see; a package registered after
    /// it runs its own behind that. One that makes a column nullable leaves a stored condition
    /// that drops the rows the lambda keeps. The declaration is bound a second time on the
    /// finalized model, and the difference is refused.
    /// </summary>
    [TestMethod]
    public void A_fact_that_changes_after_the_binding_is_refused_on_the_finalized_model()
    {
        using (var untouched = Contexts.Of<Tagged>())
            Assert.AreEqual("{Tag} <> 'blocked'", untouched.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Ticket))!.FindDeclaration<PgExclusion>("by_tag")!.Where!.Template.ToString());

        var options = new DbContextOptionsBuilder<Db<Tagged>>()
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning))
            .UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());
        ((IDbContextOptionsBuilderInfrastructure)options).AddOrUpdateExtension(new LateExtension());
        using var context = new Db<Tagged>(options.Options);

        var refused = Assert.ThrowsExactly<InvalidOperationException>(() => context.GetService<IDesignTimeModel>().Model);
        StringAssert.Contains(refused.Message, "The model changed after the declaration Pg.Exclusion gist 'by_tag' on Ticket was bound");
        StringAssert.Contains(refused.Message, "IS NULL");
    }
}
