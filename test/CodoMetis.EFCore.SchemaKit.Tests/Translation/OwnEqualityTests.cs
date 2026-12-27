using System.ComponentModel;
using System.Globalization;
using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;

#pragma warning disable CS0660, CS0661 // Each == is with another type; Equals and GetHashCode are the record's.

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

public readonly record struct OwnSByte(sbyte Value) { public static bool operator ==(OwnSByte a, sbyte b) => a.Value == b; public static bool operator !=(OwnSByte a, sbyte b) => a.Value != b; }
public readonly record struct OwnUShort(ushort Value)
{
    public static bool operator ==(OwnUShort a, ushort b) => a.Value == b;
    public static bool operator !=(OwnUShort a, ushort b) => a.Value != b;
    public static bool operator ==(ushort b, OwnUShort a) => a.Value == b;
    public static bool operator !=(ushort b, OwnUShort a) => a.Value != b;
}
public readonly record struct OwnUInt(uint Value) { public static bool operator ==(OwnUInt a, uint b) => a.Value == b; public static bool operator !=(OwnUInt a, uint b) => a.Value != b; }
public readonly record struct OwnULong(ulong Value) { public static bool operator ==(OwnULong a, ulong b) => a.Value == b; public static bool operator !=(OwnULong a, ulong b) => a.Value != b; }
public readonly record struct OwnInt(int Value)
{
    public static bool operator ==(OwnInt a, long b) => a.Value == b;
    public static bool operator !=(OwnInt a, long b) => a.Value != b;
    public static bool operator ==(OwnInt a, double b) => a.Value == b;
    public static bool operator !=(OwnInt a, double b) => a.Value != b;
}
public readonly record struct OwnAmount(decimal Value) { public static bool operator ==(OwnAmount a, decimal b) => a.Value == b; public static bool operator !=(OwnAmount a, decimal b) => a.Value != b; }
public readonly record struct OwnRatio(double Value) { public static bool operator ==(OwnRatio a, double b) => a.Value == b; public static bool operator !=(OwnRatio a, double b) => a.Value != b; }
public readonly record struct OwnLetter(char Value) { public static bool operator ==(OwnLetter a, char b) => a.Value == b; public static bool operator !=(OwnLetter a, char b) => a.Value != b; }
public readonly record struct OwnFlag(bool Value) { public static bool operator ==(OwnFlag a, bool b) => a.Value == b; public static bool operator !=(OwnFlag a, bool b) => a.Value != b; }

public sealed record OwnText(string Value)
{
    public string Get() => Value;
    public static OwnText Checked(string value) => value.Length < 5 ? new OwnText(value) : throw new FormatException("Too long.");
    public static bool operator ==(OwnText? a, string? b) => a?.Value == b;
    public static bool operator !=(OwnText? a, string? b) => a?.Value != b;
    public static bool operator ==(OwnText? a, int length) => a?.Value.Length == length;
    public static bool operator !=(OwnText? a, int length) => a?.Value.Length != length;
}

public readonly record struct OwnOrder(Guid Value) { public static bool operator ==(OwnOrder a, string b) => a.Value.ToString() == b; public static bool operator !=(OwnOrder a, string b) => !(a == b); }
public readonly record struct OwnSign(char Value) { public static bool operator ==(OwnSign a, string b) => a.Value.ToString() == b; public static bool operator !=(OwnSign a, string b) => !(a == b); }
/// <summary>Each compared with the text it has in the invariant culture.</summary>
public readonly record struct OwnPrice(decimal Value) { public static bool operator ==(OwnPrice a, string b) => a.Value.ToString(CultureInfo.InvariantCulture) == b; public static bool operator !=(OwnPrice a, string b) => !(a == b); }
public readonly record struct OwnWidth(double Value) { public static bool operator ==(OwnWidth a, string b) => a.Value.ToString(CultureInfo.InvariantCulture) == b; public static bool operator !=(OwnWidth a, string b) => !(a == b); }
public readonly record struct OwnSpeed(float Value)
{
    public static bool operator ==(OwnSpeed a, string b) => a.Value.ToString(CultureInfo.InvariantCulture) == b;
    public static bool operator !=(OwnSpeed a, string b) => !(a == b);
    public static bool operator ==(OwnSpeed a, float b) => a.Value == b;
    public static bool operator !=(OwnSpeed a, float b) => !(a == b);
}
public readonly record struct OwnSwitch(bool Value) { public static bool operator ==(OwnSwitch a, string b) => a.Value.ToString() == b; public static bool operator !=(OwnSwitch a, string b) => !(a == b); }
public readonly record struct OwnMoment(DateTimeOffset Value) { public static bool operator ==(OwnMoment a, string b) => a.Value == DateTimeOffset.Parse(b, CultureInfo.InvariantCulture); public static bool operator !=(OwnMoment a, string b) => !(a == b); }
public readonly record struct OwnDay(DateOnly Value) { public static bool operator ==(OwnDay a, string b) => a.Value.ToString("O", CultureInfo.InvariantCulture) == b; public static bool operator !=(OwnDay a, string b) => !(a == b); }

/// <summary>An enum whose own converter from a text throws.</summary>
[TypeConverter(typeof(ThrowingConverter))]
public enum OwnMoodKind { Sad, Happy }
public sealed class ThrowingConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) => true;
    public override object ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) => throw new InvalidOperationException("Nobody asks this one.");
}
public readonly record struct OwnMood(OwnMoodKind Value) { public static bool operator ==(OwnMood a, string b) => a.Value.ToString() == b; public static bool operator !=(OwnMood a, string b) => !(a == b); }

public readonly record struct OwnLevel(KindLevel Value) { public static bool operator ==(OwnLevel a, int b) => (int)a.Value == b; public static bool operator !=(OwnLevel a, int b) => !(a == b); }
public readonly record struct OwnNumber(int Value)
{
    public static bool operator ==(OwnNumber a, string b) => a.Value.ToString() == b;
    public static bool operator !=(OwnNumber a, string b) => !(a == b);
}

/// <summary>Its operator, its static initializer and what makes one of a text each throw, one in each type.</summary>
public sealed record OwnThrowing(string Value) { public static bool operator ==(OwnThrowing? a, string? b) => throw new TimeoutException("No key yet."); public static bool operator !=(OwnThrowing? a, string? b) => !(a == b); }
public sealed record OwnUnready(string Value)
{
    private static readonly string Key = Environment.GetEnvironmentVariable("SCHEMAKIT_NO_SUCH_KEY") ?? throw new KeyNotFoundException("The key is not there.");
    public string Get() => Value + Key;
    public static bool operator ==(OwnUnready? a, string? b) => a?.Value == b;
    public static bool operator !=(OwnUnready? a, string? b) => !(a == b);
}

public sealed class OwnBox { public OwnUShort Inside { get; set; } }

public sealed class OwnRow
{
    public int Id { get; set; }
    public OwnSByte SByte { get; set; }
    public OwnUShort UShort { get; set; }
    public OwnUInt? NUInt { get; set; }
    public OwnUInt UInt { get; set; }
    public OwnULong ULong { get; set; }
    public OwnInt Int { get; set; }
    public OwnInt AsLong { get; set; }
    public OwnInt AsText { get; set; }
    public OwnInt Tens { get; set; }
    public OwnAmount Cents { get; set; }
    public OwnRatio Ratio { get; set; }
    public OwnFlag YesNo { get; set; }
    public char Letter { get; set; }
    public char Coded { get; set; }
    public OwnText Text { get; set; } = new("");
    public OwnText ByMethod { get; set; } = new("");
    public OwnText ByCheck { get; set; } = new("");
    public OwnText? NullTested { get; set; }
    public OwnText Prefixed { get; set; } = new("");
    public OwnText Lowered { get; set; } = new("");
    public OwnLetter Initial { get; set; }
    public OwnInt Nullable { get; set; }
    public OwnFlag NullableFlag { get; set; }
    public OwnOrder Order { get; set; }
    public OwnSign Sign { get; set; }
    public OwnNumber Number { get; set; }
    public OwnLevel Level { get; set; }
    public OwnPrice Price { get; set; }
    public OwnWidth Width { get; set; }
    public OwnSpeed Speed { get; set; }
    public float Factor { get; set; }
    public OwnSwitch Switch { get; set; }
    public OwnMoment Moment { get; set; }
    public OwnDay Day { get; set; }
    public OwnMood Mood { get; set; }
    public OwnThrowing Throwing { get; set; } = new("");
    public OwnUnready Unready { get; set; } = null!;
    public OwnText OneWay { get; set; } = new("");
    public OwnText NothingBack { get; set; } = new("");
    public OwnBox Box { get; set; } = new();
}

/// <summary>
/// A value object compared by an operator of its own with what its converter stores, <c>x.Rank == 5</c>. No
/// mapping writes such a value, so the translator does, and it is right where the column holds that very
/// value for the value object it is equal to. That is asked of the converter and of the operator, and not
/// read from the converter's expression: a provider puts a widening around a member it has no type for
/// (Npgsql stores a <c>ushort</c> as an <c>int</c>), and a converter may call a method (#626).
/// </summary>
[TestClass]
public sealed class OwnEqualityTests
{
    private sealed class Own(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<OwnRow>(row =>
        {
            row.Property(x => x.SByte).HasConversion(v => v.Value, v => new OwnSByte(v));
            row.Property(x => x.UShort).HasConversion(v => v.Value, v => new OwnUShort(v));
            row.Property(x => x.NUInt).HasConversion(v => v!.Value.Value, v => new OwnUInt(v));
            row.Property(x => x.UInt).HasConversion(v => v.Value, v => new OwnUInt(v));
            row.Property(x => x.ULong).HasConversion(v => v.Value, v => new OwnULong(v));
            row.Property(x => x.Int).HasConversion(v => v.Value, v => new OwnInt(v));
            row.Property(x => x.AsLong).HasConversion(v => (long)v.Value, v => new OwnInt((int)v));
            row.Property(x => x.AsText).HasConversion(v => v.Value.ToString(), v => new OwnInt(int.Parse(v)));
            row.Property(x => x.Tens).HasConversion(v => v.Value * 10, v => new OwnInt(v / 10));
            row.Property(x => x.Cents).HasConversion(v => (long)(v.Value * 100), v => new OwnAmount(v / 100m));
            row.Property(x => x.Ratio).HasConversion(v => v.Value, v => new OwnRatio(v));
            row.Property(x => x.YesNo).HasConversion(v => v.Value ? "Y" : "N", v => new OwnFlag(v == "Y"));
            row.Property(x => x.Coded).HasConversion<int>();
            row.Property(x => x.Text).HasConversion(v => v.Value, v => new OwnText(v));
            row.Property(x => x.ByMethod).HasConversion(v => v.Get(), v => new OwnText(v));
            row.Property(x => x.ByCheck).HasConversion(v => v.Value, v => OwnText.Checked(v));
            row.Property(x => x.NullTested).HasConversion(v => v == (OwnText?)null ? null : v.Value, v => v == null ? null : new OwnText(v));
            row.Property(x => x.Lowered).HasConversion(v => v.Value.ToLower(), v => new OwnText(v));
            row.Property(x => x.Initial).HasConversion(v => v.Value, v => new OwnLetter(v));
            row.Property(x => x.Prefixed).HasConversion(v => "p" + v.Value, v => new OwnText(v.Substring(1)));
            row.Property(x => x.Nullable).HasConversion(v => (int?)v.Value, v => new OwnInt(v!.Value));
            row.Property(x => x.NullableFlag).HasConversion(v => (bool?)v.Value, v => new OwnFlag(v!.Value));
            row.Property(x => x.Order).HasConversion(v => v.Value, v => new OwnOrder(v));
            row.Property(x => x.Sign).HasConversion(v => v.Value, v => new OwnSign(v));
            row.Property(x => x.Number).HasConversion(v => v.Value, v => new OwnNumber(v));
            row.Property(x => x.Price).HasConversion(v => v.Value, v => new OwnPrice(v));
            row.Property(x => x.Width).HasConversion(v => v.Value, v => new OwnWidth(v));
            row.Property(x => x.Speed).HasConversion(v => v.Value, v => new OwnSpeed(v));
            row.Property(x => x.Factor).HasConversion(v => v * 10, v => v / 10);
            row.Property(x => x.Switch).HasConversion(v => v.Value, v => new OwnSwitch(v));
            row.Property(x => x.Moment).HasConversion(v => v.Value, v => new OwnMoment(v));
            row.Property(x => x.Day).HasConversion(v => v.Value, v => new OwnDay(v));
            row.Property(x => x.Mood).HasConversion(v => v.Value, v => new OwnMood(v));
            row.Property(x => x.Level).HasConversion(v => v.Value, v => new OwnLevel(v));
            row.Property(x => x.Throwing).HasConversion(v => v.Value, v => new OwnThrowing(v));
            row.Property(x => x.Unready).HasConversion(v => v.Get(), v => new OwnUnready(v));
            row.Property(x => x.OneWay).HasConversion(v => v.Value, v => OneWayAlone(v));
            row.Property(x => x.NothingBack).HasConversion(v => v.Value, v => null!);
            row.ComplexProperty(x => x.Box, box => { box.ToJson(); box.Property(x => x.Inside).HasConversion(v => v.Value, v => new OwnUShort(v)); });
        });
    }

    private static OwnText OneWayAlone(string value) => throw new NotImplementedException("Written and never read.");

    private static string Bound(Provider provider, Expression<Func<OwnRow, bool>> lambda) => Asked(provider, lambda, out _);

    private static string Asked(Provider provider, Expression<Func<OwnRow, bool>> lambda, out Exception? inner, DbContextOptions? options = null)
    {
        inner = null;
        using var context = new Own(options ?? new DbContextOptionsBuilder().UseProvider(provider).Options);
        var facts = new ModelFacts(context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(OwnRow))!, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        try
        {
            return UnboundLambda.Of(lambda.InMarker(), provider == Provider.SqlServer ? SqlServerSchema.Spelling : Shipped.Spelling, isPredicate: true).Translate(facts);
        }
        catch (NotSupportedException refused)
        {
            inner = refused.InnerException;
            return refused.Message;
        }
    }

    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.Sqlite)]
    public void A_value_the_column_holds_for_the_value_object_it_is_equal_to_is_taken(Provider provider)
    {
        (Expression<Func<OwnRow, bool>> Lambda, string Bound)[] rows =
        [
            (x => x.SByte == (sbyte)-5, "{SByte} = -5"), (x => x.UShort == (ushort)5, "{UShort} = 5"), (x => x.UShort != (ushort)5, "{UShort} <> 5"), (x => (ushort)5 == x.UShort, "5 = {UShort}"),
            (x => !(x.UShort == (ushort)5), "NOT ({UShort} = 5)"), (x => x.NUInt!.Value == 5u, "{NUInt} = 5"), (x => x.NUInt!.Value != 5u, "({NUInt} <> 5 OR {NUInt} IS NULL)"),
            (x => x.UInt == 5u, "{UInt} = 5"), (x => x.ULong == ulong.MaxValue, "{ULong} = 18446744073709551615"), (x => x.Box.Inside == (ushort)5, "{Box.Inside} = 5"),
            (x => x.Int == 5L, "{Int} = 5"), (x => x.Int == 5.0, "{Int} = 5"), (x => x.AsLong == 5L, "{AsLong} = 5"), (x => x.Ratio == 0.1, "{Ratio} = 0.1"), (x => x.Ratio != double.NaN, "{Ratio} <> 'NaN'"),
            (x => x.Text == "A", "{Text} = 'A'"), (x => x.ByMethod == "A", "{ByMethod} = 'A'"), (x => x.ByMethod != "A", "{ByMethod} <> 'A'"),
            (x => x.NullTested == "A", "{NullTested} = 'A'"), (x => x.NullTested != "A", "({NullTested} <> 'A' OR {NullTested} IS NULL)"), (x => x.ByCheck == "A", "{ByCheck} = 'A'"), (x => x.Lowered == "a", "{Lowered} = 'a'"), (x => x.Nullable == 5L, "{Nullable} = 5"), (x => x.NullableFlag == true, "{NullableFlag} = TRUE"), (x => x.Sign == "a", "{Sign} = 'a'"), (x => x.Number == "5", "{Number} = 5"), (x => x.Initial == 'A', "{Initial} = 'A'"),
        ];
        foreach (var (lambda, bound) in rows)
            Assert.AreEqual(bound, Bound(provider, lambda), lambda.ToString());
    }

    /// <summary>
    /// A text that says a value of the type the column holds is written as the property's mapping writes that
    /// value, and as beside a value of the property's own type (#648): SQLite holds a <c>Guid</c> in capitals.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_text_that_says_what_the_column_holds_is_written_as_the_column_holds_it(Provider provider)
    {
        var id = new OwnOrder(new Guid("abcdef00-0000-0000-0000-000000000001"));
        var own = Bound(provider, x => x.Order == id);
        Assert.AreEqual(provider == Provider.Sqlite ? "{Order} = 'ABCDEF00-0000-0000-0000-000000000001'" : "{Order} = 'abcdef00-0000-0000-0000-000000000001'", own);
        Assert.AreEqual(own, Bound(provider, x => x.Order == "abcdef00-0000-0000-0000-000000000001"));
        Assert.AreEqual(own.Replace(" = ", " <> "), Bound(provider, x => x.Order != "abcdef00-0000-0000-0000-000000000001"));
        Assert.AreEqual("{Number} = 5", Bound(provider, x => x.Number == "5"));

        // The operator compares the text a Guid has in C#, and calls none of these equal to it.
        foreach (var lambda in new Expression<Func<OwnRow, bool>>[] { x => x.Order == "ABCDEF00-0000-0000-0000-000000000001", x => x.Order == "{abcdef00-0000-0000-0000-000000000001}", x => x.Order == "none", x => x.Number == "05", x => x.Sign == "ab" })
            StringAssert.Contains(Bound(provider, lambda), "nothing writes the value as the column stores it", lambda.ToString());
    }

    /// <summary>
    /// A text is read for the types that have one text on every machine (#648): a <c>Guid</c>, the integers, a
    /// <c>decimal</c>, a <c>double</c>, a <c>bool</c>, a <c>char</c> and an enum. It is read in the invariant culture, or 1.5 was
    /// 15 on a German machine, and by no converter of the type's own.
    /// </summary>
    [TestMethod, DataRow("en-US"), DataRow("de-DE")]
    public void A_text_is_read_for_the_types_that_have_one_text_everywhere(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo(culture);
        try
        {
            Assert.AreEqual("{Price} = 1.5", Bound(Provider.Npgsql, x => x.Price == "1.5"));
            Assert.AreEqual("{Width} = 0.10000000000000001", Bound(Provider.Npgsql, x => x.Width == "0.1"));
            Assert.AreEqual("{Switch} = TRUE", Bound(Provider.Npgsql, x => x.Switch == "True"));

            var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost", npgsql => npgsql.MapEnum<OwnMoodKind>("mood"))
                .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
            Assert.AreEqual("{Mood} = 'happy'::mood", Asked(Provider.Npgsql, x => x.Mood == "Happy", out _, options));

            // A date's text is another moment in another zone, and a time without a date is today's. Of two texts
            // that are one number to a database the operator tells the rows apart and the column does not.
            foreach (var lambda in new Expression<Func<OwnRow, bool>>[]
                     {
                         x => x.Moment == "2024-05-03", x => x.Moment == "10:30", x => x.Day == "2024-05-03", x => x.Speed == "0.1", x => x.Speed == "0.5",
                         x => x.Price == "1.50", x => x.Price == "5.0", x => x.Price == "1,5", x => x.Width == "-0", x => x.Width == "NaN", x => x.Switch == "true", x => x.Mood == "Happy",
                     })
                StringAssert.Contains(Bound(Provider.Npgsql, lambda), "nothing writes the value as the column stores it", lambda.ToString());
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    /// <summary>
    /// A finite float is written as the number the column holds, whatever wrote it there (#664): a value object,
    /// a factor, and an operator of the object's own. By its shortest digits it is another number to PostgreSQL (#127).
    /// </summary>
    [TestMethod]
    public void A_float_behind_a_converter_is_written_as_one_without()
    {
        var speed = new OwnSpeed(0.1f);
        Assert.AreEqual("{Speed} = 0.10000000149011612", Bound(Provider.Npgsql, x => x.Speed == speed));
        Assert.AreEqual("{Speed} = 0.10000000149011612", Bound(Provider.Npgsql, x => x.Speed == 0.1f));
        Assert.AreEqual("{Factor} = 3.3000001907348633", Bound(Provider.Npgsql, x => x.Factor == 0.33f));
        Assert.AreEqual("{Factor} = 5", Bound(Provider.Npgsql, x => x.Factor == 0.5f));
        Assert.AreEqual("{Speed} = CAST(0.1 AS real)", Bound(Provider.SqlServer, x => x.Speed == speed));
    }

    /// <summary>
    /// What the consumer's own code throws is said and handed on (#648): the value was called none of the
    /// type's, and a converter that reads a key which is only there at run time left no hint.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void What_the_types_own_code_throws_is_the_reason_of_the_refusal(Provider provider)
    {
        (Expression<Func<OwnRow, bool>> Lambda, Type Thrown, string Says)[] rows =
        [
            (x => x.Throwing == "a", typeof(TimeoutException), "OwnThrowing or of its value converter threw TimeoutException when it was asked whether the column holds that value: No key yet."),
            (x => x.Unready == "a", typeof(TypeInitializationException), "threw TypeInitializationException"),
            (x => x.OneWay == "a", typeof(NotImplementedException), "Written and never read."),
            (x => x.ByCheck == "too long", typeof(FormatException), "Too long."),
        ];
        foreach (var (lambda, thrown, says) in rows)
        {
            StringAssert.Contains(Asked(provider, lambda, out var inner), says, lambda.ToString());
            Assert.IsInstanceOfType(inner, thrown, lambda.ToString());
        }

        Asked(provider, x => x.Prefixed == "A", out var none);
        Assert.IsNull(none);
    }

    /// <summary>A number is what an enum stored as its number is compared with, and is no value of an enum type of PostgreSQL's (42883).</summary>
    [TestMethod]
    public void A_number_is_taken_beside_a_stored_number_and_not_beside_an_enum_type()
    {
        Assert.AreEqual("{Level} = 65", Bound(Provider.Npgsql, x => x.Level == 65));

        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost", npgsql => npgsql.MapEnum<KindLevel>("kind_level"))
            .ConfigureWarnings(warnings => warnings.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.CoreEventId.ManyServiceProvidersCreatedWarning)).Options;
        StringAssert.Contains(Asked(Provider.Npgsql, x => x.Level == 65, out _, options), "nothing writes the value as the column stores it");
        var final = new OwnLevel(KindLevel.Final);
        Assert.AreEqual("{Level} = 'final'::kind_level", Asked(Provider.Npgsql, x => x.Level == final, out _, options));
    }

    /// <summary>SQL Server's spelling has no literal of the unsigned types and the signed byte; the others are bound there too.</summary>
    [TestMethod]
    public void On_SQL_Server_what_has_a_literal_is_taken()
    {
        Assert.AreEqual("{Int} = CAST(5 AS bigint)", Bound(Provider.SqlServer, x => x.Int == 5L));
        Assert.AreEqual("{AsLong} = CAST(5 AS bigint)", Bound(Provider.SqlServer, x => x.AsLong == 5L));
        Assert.AreEqual("{Text} = N'A'", Bound(Provider.SqlServer, x => x.Text == "A"));
        Assert.AreEqual("{ByMethod} = N'A'", Bound(Provider.SqlServer, x => x.ByMethod == "A"));
        Assert.AreEqual("{NullTested} = N'A'", Bound(Provider.SqlServer, x => x.NullTested == "A"));
        Assert.AreEqual("{Initial} = N'A'", Bound(Provider.SqlServer, x => x.Initial == 'A'));
        StringAssert.Contains(Bound(Provider.SqlServer, x => x.UShort == (ushort)5), "cannot be written as a SQL literal");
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

    /// <summary>
    /// Refused where the column holds something else for it, where no value object is it, and where the
    /// operator compares another thing than what is stored: a text's length.
    /// </summary>
    [TestMethod, DataRow(Provider.Npgsql), DataRow(Provider.SqlServer), DataRow(Provider.Sqlite)]
    public void A_value_the_column_holds_otherwise_is_refused(Provider provider)
    {
        Expression<Func<OwnRow, bool>>[] rows =
        [
            x => x.Prefixed == "A", x => x.Prefixed == "pA", x => x.Lowered == "A", x => x.AsText == 5L, x => x.Tens == 50L, x => x.Tens == 5L, x => x.Cents == 5m, x => x.Cents == 500m, x => x.YesNo == true,
            x => x.Int == 5000000000L, x => x.Int == 5.5, x => x.Text == 1, x => x.NothingBack == "a", x => (object)x.Text == (object)"A", x => (object)x.Int == (object)5,
        ];
        foreach (var lambda in rows)
            StringAssert.Contains(Bound(provider, lambda), "is stored through a value converter: nothing writes the value as the column stores it", lambda.ToString());
    }
}
