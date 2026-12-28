using System.Linq.Expressions;
using System.Numerics;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;

#pragma warning disable CS0660, CS0661 // Each == is with another type; Equals and GetHashCode are the record's.

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

public readonly record struct OwnUShort(ushort Value)
{
    public static bool operator ==(OwnUShort a, ushort b) => a.Value == b;
    public static bool operator !=(OwnUShort a, ushort b) => a.Value != b;
    public static bool operator ==(ushort b, OwnUShort a) => a.Value == b;
    public static bool operator !=(ushort b, OwnUShort a) => a.Value != b;
}
public readonly record struct OwnUInt(uint Value) { public static bool operator ==(OwnUInt a, uint b) => a.Value == b; public static bool operator !=(OwnUInt a, uint b) => a.Value != b; }
public readonly record struct OwnInt(int Value) { public static bool operator ==(OwnInt a, long b) => a.Value == b; public static bool operator !=(OwnInt a, long b) => a.Value != b; }
public readonly record struct OwnRatio(double Value) { public static bool operator ==(OwnRatio a, double b) => a.Value == b; public static bool operator !=(OwnRatio a, double b) => a.Value != b; }

/// <summary>Equal to a text whatever its case, and to a number by its length.</summary>
public sealed record OwnText(string Value)
{
    public static bool operator ==(OwnText? a, string? b) => string.Equals(a?.Value, b, StringComparison.OrdinalIgnoreCase);
    public static bool operator !=(OwnText? a, string? b) => !(a == b);
    public static bool operator ==(OwnText? a, int length) => a?.Value.Length == length;
    public static bool operator !=(OwnText? a, int length) => !(a == length);
}

/// <summary>Whose operator takes both by reference.</summary>
public readonly record struct OwnByRef(int Value) { public static bool operator ==(in OwnByRef a, in int b) => a.Value == b; public static bool operator !=(in OwnByRef a, in int b) => a.Value != b; }

/// <summary>Whose operator is with a number, which a property may be.</summary>
public readonly record struct OwnNum(int Value) { public static bool operator ==(int a, OwnNum b) => a == b.Value; public static bool operator !=(int a, OwnNum b) => a != b.Value; }

/// <summary>Whose operator takes anything.</summary>
public sealed record OwnAny(string Value)
{
    public static bool operator ==(OwnAny? a, object? b) => a?.Value == b?.ToString();
    public static bool operator !=(OwnAny? a, object? b) => !(a == b);
}

/// <summary>Equal by its absolute value.</summary>
public readonly record struct OwnShift(int Value) { public static bool operator ==(OwnShift a, int b) => Math.Abs(a.Value) == b; public static bool operator !=(OwnShift a, int b) => !(a == b); }
public readonly record struct OwnOrder(Guid Value) { public static bool operator ==(OwnOrder a, string b) => a.Value.ToString() == b; public static bool operator !=(OwnOrder a, string b) => !(a == b); }
public readonly record struct OwnSpeed(float Value) { public static bool operator ==(OwnSpeed a, float b) => a.Value == b; public static bool operator !=(OwnSpeed a, float b) => !(a == b); }
public readonly record struct OwnLevel(KindLevel Value) { public static bool operator ==(OwnLevel a, int b) => (int)a.Value == b; public static bool operator !=(OwnLevel a, int b) => !(a == b); }

/// <summary>Made of a text and of a number by C# itself, so the operator beside either is the one between two of them.</summary>
public sealed record OwnMade(string Value)
{
    public static implicit operator OwnMade(string value) => new(value);
}

/// <summary>Its operator and its static initializer throw: nobody asks either.</summary>
public sealed record OwnThrowing(string Value) { public static bool operator ==(OwnThrowing? a, string? b) => throw new TimeoutException("No key yet."); public static bool operator !=(OwnThrowing? a, string? b) => !(a == b); }

public sealed class OwnBox { public OwnUShort Inside { get; set; } }

public sealed class OwnRow
{
    public int Id { get; set; }
    public long Long { get; set; }
    public OwnUShort UShort { get; set; }
    public OwnUInt? NUInt { get; set; }
    public OwnInt Int { get; set; }
    public OwnInt Tens { get; set; }
    public OwnRatio Ratio { get; set; }
    public OwnText Text { get; set; } = new("");
    public OwnText? NText { get; set; }
    public OwnText Prefixed { get; set; } = new("");
    public OwnAny Any { get; set; } = new("");
    public OwnShift Shift { get; set; }
    public OwnByRef ByRef { get; set; }
    public OwnOrder Order { get; set; }
    public OwnLevel Level { get; set; }
    public OwnSpeed Speed { get; set; }
    public OwnMade Made { get; set; } = new("");
    public OwnThrowing Throwing { get; set; } = new("");
    public float Factor { get; set; }
    public char Letter { get; set; }
    public char Coded { get; set; }
    public BigInteger Big { get; set; }
    public OwnBox Box { get; set; } = new();
}

/// <summary>
/// A value object compared by an operator of its own with a value of another type, <c>x.Name == "a"</c>
/// (#649, decided by the maintainer on 2026-12-27). What such an operator calls equal only its code says:
/// one that passes over case is true of <c>A</c>, and the condition was <c>"Name" = 'a'</c>. EF Core has no
/// query for it. Compared with an object of its own type the condition is the one of EF Core's query.
/// </summary>
[TestClass]
public sealed class OwnEqualityTests
{
    private sealed class Own(DbContextOptions options, bool isNpgsql) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<OwnRow>(row =>
        {
            row.Property(x => x.UShort).HasConversion(v => v.Value, v => new OwnUShort(v));
            row.Property(x => x.NUInt).HasConversion(v => v!.Value.Value, v => new OwnUInt(v));
            row.Property(x => x.Int).HasConversion(v => v.Value, v => new OwnInt(v));
            row.Property(x => x.Tens).HasConversion(v => v.Value * 10, v => new OwnInt(v / 10));
            row.Property(x => x.Ratio).HasConversion(v => v.Value, v => new OwnRatio(v));
            row.Property(x => x.Text).HasConversion(v => v.Value, v => new OwnText(v));
            row.Property(x => x.NText).HasConversion(v => v!.Value, v => new OwnText(v));
            row.Property(x => x.Prefixed).HasConversion(v => "p" + v.Value, v => new OwnText(v.Substring(1)));
            row.Property(x => x.Any).HasConversion(v => v.Value, v => new OwnAny(v));
            row.Property(x => x.ByRef).HasConversion(v => v.Value, v => new OwnByRef(v));
            row.Property(x => x.Shift).HasConversion(v => v.Value, v => new OwnShift(v));
            row.Property(x => x.Order).HasConversion(v => v.Value, v => new OwnOrder(v));
            row.Property(x => x.Level).HasConversion(v => v.Value, v => new OwnLevel(v));
            row.Property(x => x.Speed).HasConversion(v => v.Value, v => new OwnSpeed(v));
            row.Property(x => x.Made).HasConversion(v => v.Value, v => new OwnMade(v));
            row.Property(x => x.Throwing).HasConversion(v => v.Value, v => new OwnThrowing(v));
            row.Property(x => x.Factor).HasConversion(v => v * 10, v => v / 10);
            row.Property(x => x.Coded).HasConversion<int>();
            row.ComplexProperty(x => x.Box, box => { box.ToJson(); box.Property(x => x.Inside).HasConversion(v => v.Value, v => new OwnUShort(v)); });
            if (!isNpgsql) row.Property(x => x.Big).HasConversion(v => (long)v, v => v);
        });
    }

    private static SqlSpelling SpellingOf(Provider provider) => provider == Provider.SqlServer ? SqlServerSchema.Spelling : Shipped.Spelling;

    private static string Bound(Provider provider, Expression<Func<OwnRow, bool>> lambda, DbContextOptions? options = null)
    {
        using var context = new Own(options ?? new DbContextOptionsBuilder().UseProvider(provider).Options, provider == Provider.Npgsql);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(OwnRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        try
        {
            // SQLite is asked with PostgreSQL's spelling, whose list has none of its types (#715).
            return UnboundLambda.Of(provider == Provider.Sqlite ? lambda.InMarker() : lambda, SpellingOf(provider), isPredicate: true).Translate(facts);
        }
        catch (NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    /// <summary>
    /// Refused where the lambda is written, and so in the build (<c>SK2006</c>), whichever side the value is on
    /// and whatever the operator would answer: until then one was asked whether it calls the one value
    /// equal, and one that calls more equal passed. A text that says a value of the stored type is refused
    /// with the rest (#648). Nobody runs the operator, so what it throws is no matter.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_value_of_another_type_beside_an_own_operator_is_refused_where_it_is_written(Provider provider)
    {
        var length = 1;
        (Expression<Func<OwnRow, bool>> Lambda, string Path, string Type)[] rows =
        [
            (x => x.Text == "a", "Text", "OwnText"), (x => x.Text != "a", "Text", "OwnText"), (x => !(x.Text == "a"), "Text", "OwnText"), (x => x.NText == "a", "NText", "OwnText"), (x => x.Text == length, "Text", "OwnText"),
            (x => x.Id > 1 && x.Text == "a", "Text", "OwnText"), (x => x.Prefixed == "A", "Prefixed", "OwnText"), (x => x.Any == (object)"a", "Any", "OwnAny"), (x => x.Any == (object)5, "Any", "OwnAny"),
            (x => x.Shift == 5, "Shift", "OwnShift"), (x => x.ByRef == 5, "ByRef", "OwnByRef"), (x => x.Int == 5L, "Int", "OwnInt"), (x => x.Tens == 50L, "Tens", "OwnInt"), (x => x.Ratio == 0.1, "Ratio", "OwnRatio"), (x => x.Ratio != double.NaN, "Ratio", "OwnRatio"),
            (x => x.UShort == (ushort)5, "UShort", "OwnUShort"), (x => (ushort)5 != x.UShort, "UShort", "OwnUShort"), (x => x.NUInt!.Value == 5u, "NUInt", "OwnUInt"), (x => x.Box.Inside == (ushort)5, "Box.Inside", "OwnUShort"),
            (x => x.Order == "abcdef00-0000-0000-0000-000000000001", "Order", "OwnOrder"), (x => x.Level == 65, "Level", "OwnLevel"), (x => x.Speed == 0.1f, "Speed", "OwnSpeed"), (x => x.Throwing == "a", "Throwing", "OwnThrowing"),
        ];
        foreach (var (lambda, path, type) in rows)
        {
            var refused = Assert.ThrowsExactly<NotSupportedException>(() => UnboundLambda.Of(lambda, SpellingOf(provider), isPredicate: true), lambda.ToString());
            StringAssert.Contains(refused.Message, $"compares '{path}' with ", lambda.ToString());
            StringAssert.Contains(refused.Message, $"by an operator of {type}'s own.", lambda.ToString());
            StringAssert.Contains(refused.Message, $"EF Core has no query for it either. Compare the property with a value of its own type (x.{path} == new {type}(…))", lambda.ToString());
        }
    }

    /// <summary>
    /// The operator may be the value's type's: the message names whose it is, proposes no <c>new Int32(…)</c>, and
    /// does not say that EF Core has no query, which it has for the one of a <see cref="BigInteger" />.
    /// </summary>
    [TestMethod]
    public void The_message_names_whose_operator_it_is()
    {
        var refused = Assert.ThrowsExactly<NotSupportedException>(() => UnboundLambda.Of((Expression<Func<OwnRow, bool>>)(x => x.Id == new OwnNum(5)), Shipped.Spelling, isPredicate: true));
        StringAssert.Contains(refused.Message, "which is no Int32, by an operator of OwnNum's own.");
        StringAssert.Contains(refused.Message, "would cover. Compare the property with a value of its own type, or write");

        var number = Assert.ThrowsExactly<NotSupportedException>(() => UnboundLambda.Of((Expression<Func<OwnRow, bool>>)(x => x.Long == new BigInteger(5)), Shipped.Spelling, isPredicate: true));
        StringAssert.Contains(number.Message, "by an operator of BigInteger's own.");
        Assert.DoesNotContain("no query", number.Message);
        using var context = new Own(new DbContextOptionsBuilder().UseProvider(Provider.Npgsql).Options, isNpgsql: true);
        StringAssert.EndsWith(context.Set<OwnRow>().Where(x => x.Long == new BigInteger(5)).ToQueryString(), "\"Long\" = 5");
    }

    /// <summary>
    /// The premise, over rows: each lambda is true of a row its condition of before was not, and the way
    /// out is true in C# of the rows its condition is true of.
    /// </summary>
    [TestMethod]
    public void An_own_operator_calls_more_rows_equal_than_the_one_value()
    {
        OwnRow[] rows = [new() { Text = new("a"), Shift = new(5) }, new() { Text = new("A"), Shift = new(-5) }];
        Assert.HasCount(2, rows.Where(x => x.Text == "a"));
        Assert.HasCount(2, rows.Where(x => x.Shift == 5));
        Assert.HasCount(1, rows.Where(x => x.Text == new OwnText("a")));
        Assert.HasCount(1, rows.Where(x => x.Shift == new OwnShift(5)));
    }

    /// <summary>
    /// What stays taken: an object of the property's type, which its mapping writes as the column stores it,
    /// whether the lambda makes it or C# does by the type's own conversion, and a null, which is a null test.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void An_object_of_the_type_is_written_as_the_column_holds_it(Provider provider)
    {
        var quote = provider == Provider.SqlServer ? "N'" : "'";
        var order = new OwnOrder(new Guid("abcdef00-0000-0000-0000-000000000001"));
        object any = new OwnAny("a");
        (Expression<Func<OwnRow, bool>> Lambda, string Bound)[] rows =
        [
            (x => x.Text == new OwnText("a"), $"{{Text}} = {quote}a'"), (x => x.Text != new OwnText("a"), $"{{Text}} <> {quote}a'"), (x => x.NText != new OwnText("a"), $"({{NText}} <> {quote}a' OR {{NText}} IS NULL)"),
            (x => x.Prefixed == new OwnText("a"), $"{{Prefixed}} = {quote}pa'"), (x => x.Any == any, $"{{Any}} = {quote}a'"), (x => x.Shift == new OwnShift(5), "{Shift} = 5"), (x => x.Tens == new OwnInt(5), "{Tens} = 50"),
            (x => x.Made == "a", $"{{Made}} = {quote}a'"), (x => x.Level == new OwnLevel(KindLevel.Final), "{Level} = 65"), (x => x.NUInt == new OwnUInt(5), "{NUInt} = 5"),
            (x => x.NText == (string?)null, "{NText} IS NULL"), (x => x.NText != (string?)null, "{NText} IS NOT NULL"),
            (x => x.Order == order, provider == Provider.Sqlite ? "{Order} = 'ABCDEF00-0000-0000-0000-000000000001'" : "{Order} = 'abcdef00-0000-0000-0000-000000000001'"),
        ];
        foreach (var (lambda, bound) in rows)
            Assert.AreEqual(provider == Provider.SqlServer && bound is "{NUInt} = 5" ? "{NUInt} = CAST(5 AS bigint)" : bound, Bound(provider, lambda), lambda.ToString());
    }

    /// <summary>
    /// A <see cref="BigInteger" /> has an <c>==</c> for a <c>long</c> too, is equal to that very number, and EF Core's query
    /// has the comparison: it is taken where the provider maps the type, and refused through a converter,
    /// where nothing writes the number as the column stores it.
    /// </summary>
    [TestMethod]
    public void A_BigInteger_beside_a_long_is_the_number()
    {
        Assert.AreEqual("{Big} = 5", Bound(Provider.Npgsql, x => x.Big == 5L));
        using var context = new Own(new DbContextOptionsBuilder().UseProvider(Provider.Npgsql).Options, isNpgsql: true);
        StringAssert.EndsWith(context.Set<OwnRow>().Where(x => x.Big == 5L).ToQueryString(), "\"Big\" = 5");

        StringAssert.Contains(Bound(Provider.Sqlite, x => x.Big == 5L), "is stored through a value converter: nothing writes the value as the column stores it");
        Assert.AreEqual("{Big} = 5", Bound(Provider.Sqlite, x => x.Big == new BigInteger(5)));
    }

    /// <summary>
    /// A finite float is written as the number the column holds, whatever wrote it there (#664): a value object
    /// and a factor. By its shortest digits it is another number to PostgreSQL (#127).
    /// </summary>
    [TestMethod]
    public void A_float_behind_a_converter_is_written_as_one_without()
    {
        var speed = new OwnSpeed(0.1f);
        Assert.AreEqual("{Speed} = 0.10000000149011612", Bound(Provider.Npgsql, x => x.Speed == speed));
        Assert.AreEqual("{Factor} = 3.3000001907348633", Bound(Provider.Npgsql, x => x.Factor == 0.33f));
        Assert.AreEqual("{Factor} = 5", Bound(Provider.Npgsql, x => x.Factor == 0.5f));
        Assert.AreEqual("{Speed} = CAST(0.1 AS real)", Bound(Provider.SqlServer, x => x.Speed == speed));
    }

    /// <summary>An enum of PostgreSQL's in a value object is written as the enum's label.</summary>
    [TestMethod]
    public void An_enum_type_behind_a_value_object_is_its_label()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost", npgsql => npgsql.MapEnum<KindLevel>("kind_level"))
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        var final = new OwnLevel(KindLevel.Final);
        Assert.AreEqual("{Level} = 'final'::kind_level", Bound(Provider.Npgsql, x => x.Level == final, options));
    }

    /// <summary>A spelling that says nothing of an enum's order, PostgreSQL's otherwise.</summary>
    private sealed class SaysNothing() : SqlSpelling("PostgreSQL")
    {
        private static SqlSpelling Inner => Shipped.Spelling;

        public override IReadOnlyDictionary<System.Reflection.MethodInfo, SpelledCall> Methods => Inner.Methods;
        public override IReadOnlyDictionary<System.Reflection.MemberInfo, Func<string, string>> Members => Inner.Members;
        public override IReadOnlySet<Type> LiteralTypes => Inner.LiteralTypes;
        public override string Literal(object value) => Inner.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => Inner.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => Inner.Concatenation(left, right);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => Inner.Coalesce(operands);
        public override string Condition(string value, bool negated) => Inner.Condition(value, negated);
        public override string UnlessTrue(string comparison) => Inner.UnlessTrue(comparison);
    }

    /// <summary>
    /// Whether a database orders an enum it has a type for as C# does is its package's to say (#720), and a spelling that never heard of the question
    /// takes the order as before.
    /// </summary>
    [TestMethod]
    public void A_spelling_that_says_nothing_takes_the_order_of_an_enum_type()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost", npgsql => npgsql.MapEnum<KindLevel>("kind_level"))
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        using var context = new Own(options, isNpgsql: true);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(OwnRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        Expression<Func<OwnRow, bool>> above = x => x.Level.Value > KindLevel.Final;

        StringAssert.Contains(Bound(Provider.Npgsql, above, options), "PostgreSQL orders the enum 'kind_level' by its labels");
        Assert.AreEqual("{Level.Value} > 'final'::kind_level", UnboundLambda.Of(above, new SaysNothing(), isPredicate: true).Translate(facts));
    }

    /// <summary>
    /// A converter the model does not state is said to be somebody else's: SQL Server stores a char through
    /// one of its provider's, and the consumer who reads the message never wrote it.
    /// </summary>
    [TestMethod]
    public void A_converter_of_the_providers_is_not_said_to_be_the_models()
    {
        StringAssert.Contains(Bound(Provider.SqlServer, x => (object)x.Letter == (object)"AbC"), "'Letter' is stored through a value converter, which your provider or a library has for a Char: ");
        StringAssert.Contains(Bound(Provider.SqlServer, x => (object)x.Coded == (object)"AbC"), "'Coded' is stored through a value converter: ");
        Assert.AreEqual("{Letter} = 'AbC'", Bound(Provider.Npgsql, x => (object)x.Letter == (object)"AbC"));
    }
}
