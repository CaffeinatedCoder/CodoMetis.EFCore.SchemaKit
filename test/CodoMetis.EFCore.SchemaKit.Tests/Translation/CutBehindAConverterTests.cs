using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// A column that holds less than the property does is one column, however the model comes to it (#766): an <c>int</c> with
/// <c>HasConversion&lt;short&gt;()</c> is refused beside a value as one with <c>HasColumnType("smallint")</c> is, and so is a value object over it.
/// Of an enum only a value that does not come back is refused.
/// </summary>
[TestClass]
public sealed class CutBehindAConverterTests
{
    public readonly record struct Box<T>(T Value);

    public sealed class One<T>
    {
        public int Id { get; set; }
        public T P { get; set; } = default!;
    }

    private static readonly Type[] Numbers =
        [typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal), typeof(char)];

    private static IEnumerable<(Type From, Type To)> Pairs => from one in Numbers from other in Numbers where one != other && other != typeof(char) select (one, other);

    // The ends of each type, and what the next narrower one of each kind has no room for.
    private static object[] Edges(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Byte    => [byte.MinValue, (byte)5, byte.MaxValue],
        TypeCode.SByte   => [sbyte.MinValue, (sbyte)-5, sbyte.MaxValue],
        TypeCode.Int16   => [short.MinValue, (short)-5, (short)256, short.MaxValue],
        TypeCode.UInt16  => [ushort.MinValue, (ushort)256, ushort.MaxValue],
        TypeCode.Int32   => [int.MinValue, -5, 65536, 16777217, int.MaxValue],
        TypeCode.UInt32  => [uint.MinValue, 65536u, 16777217u, uint.MaxValue],
        TypeCode.Int64   => [long.MinValue, -5L, 4294967296L, 9007199254740993L, long.MaxValue],
        TypeCode.UInt64  => [ulong.MinValue, 4294967296ul, 9007199254740993ul, ulong.MaxValue],
        TypeCode.Single  => [0.1f, -5.5f, 16777216f, float.MaxValue],
        TypeCode.Double  => [0.1, -5.5, 16777217d, double.MaxValue],
        TypeCode.Decimal => [0.1m, 2.5m, 0.1234567890123456789m, decimal.MaxValue],
        _                => ['\0', 'a', '\u0142', '\uffff'],
    };

    /// <summary>EF Core's own converter is the judge: a pair cuts when some value does not come back through it.</summary>
    [TestMethod]
    public void A_conversion_cuts_exactly_where_a_value_does_not_come_back_through_EF_Cores_converter()
    {
        var selector = new ValueConverterSelector(new ValueConverterSelectorDependencies());
        List<string> wrong = [];
        foreach (var (from, to) in Pairs)
        {
            var converter = selector.Select(from, to).First().Create();
            var lost = Edges(from).Where(value => !ComesBack(converter, value)).ToList();
            if (Conversions.Cuts(from, to) != lost.Count > 0) wrong.Add($"{from.Name} to {to.Name}: {(lost.Count > 0 ? $"{string.Join(", ", lost)} does not come back" : "every value comes back")}");
        }

        Assert.AreEqual("", string.Join("\n", wrong));
    }

    [TestMethod]
    public void What_is_no_number_is_never_cut()
    {
        foreach (var type in new[] { typeof(string), typeof(bool), typeof(Guid), typeof(DateTime), typeof(TimeSpan), typeof(Kind), typeof(byte[]) })
        foreach (var number in Numbers)
            Assert.IsFalse(Conversions.Cuts(type, number) || Conversions.Cuts(number, type), $"{type.Name} and {number.Name}");
    }

    // ── Through the packages ──

    private static string? RefusedAs<T>(Provider provider, Action<PropertyBuilder<T>> configure, Expression<Func<One<T>, bool>> where) => Declared(provider, configure, where).Refusal;

    private static (string? Refusal, string? Where, string? Store) Declared<T>(Provider provider, Action<PropertyBuilder<T>> configure, Expression<Func<One<T>, bool>> where)
    {
        try
        {
            using var context = Leaving.Context(
                options => _ = provider == Provider.Npgsql ? options.UseNpgsql("Host=nowhere", o => o.UseSchemaKit()) : options.UseSqlServer("Server=nowhere", o => o.UseSchemaKit()),
                modelBuilder => modelBuilder.Entity<One<T>>(one =>
                {
                    one.ToTable("t");
                    configure(one.Property(x => x.P));
                    if (provider == Provider.Npgsql) one.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: where, name: "ix")]);
                    else one.DeclareSqlServer(ss => [ss.Nonclustered(x => x.Id, where: where, name: "ix")]);
                }));
            var type = Leaving.Own(context).Model.FindEntityType(typeof(One<T>))!;
            var predicate = provider == Provider.Npgsql ? type.FindDeclaration<PgIndex>("ix")!.Where : ((SqlServerIndex.Nonclustered)type.FindDeclaration<SqlServerIndex>("ix")!).Where;
            return (null, predicate!.Template.ToString(), type.FindProperty("P")!.GetColumnType());
        }
        catch (Exception refused) when (refused is NotSupportedException or InvalidOperationException)
        {
            return (refused.Message, null, null);
        }
    }

    private static Expression<Func<One<T>, bool>> Is<T>(T value) => Of<T>(property => Expression.Equal(property, Expression.Constant(value, typeof(T))));

    private static Expression<Func<One<T>, bool>> Of<T>(Func<Expression, Expression> body)
    {
        var x = Expression.Parameter(typeof(One<T>), "x");
        return Expression.Lambda<Func<One<T>, bool>>(body(Expression.Property(x, "P")), x);
    }

    private static object? Call(string name, Type[] types, params object[] arguments)
        => typeof(CutBehindAConverterTests).GetMethod(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.MakeGenericMethod(types).Invoke(null, arguments);

    /// <summary>
    /// Every pair of number types. A property is taken beside a value where every value comes back through the converter its mapping has, and refused everywhere
    /// else, a value object over the number too, unless it is inside the marker. The column with its type stated and no converter is no better: it is refused as
    /// well, or writes another text for some value.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_cut_behind_a_converter_is_refused_for_every_pair_of_number_types(Provider provider)
    {
        List<string> wrong = [], refused = [];
        foreach (var (from, to) in Pairs)
            if ((bool)Call(nameof(IsRefused), [from, to], provider, wrong)!) refused.Add($"{from.Name} {to.Name}");

        Assert.AreEqual("", string.Join("\n", wrong));
        Assert.IsGreaterThan(50, refused.Count, "The premise: a grid.");
        // Behind one the column has room for more than the converter leaves.
        foreach (var hidden in new[] { "Int32 UInt16", "Int64 UInt32", "Decimal UInt64" }) CollectionAssert.Contains(refused, hidden);
    }

    // An operator of C#'s for each number; the comparison of two value objects is the struct's own.
    private static bool IsRefused<TFrom, TTo>(Provider provider, List<string> wrong)
    {
        // A value every type holds, so that nothing but the pair is refused.
        var five = (TFrom)(typeof(TFrom) == typeof(char) ? (object)'5' : Convert.ChangeType(5, typeof(TFrom), System.Globalization.CultureInfo.InvariantCulture));
        var name = $"{typeof(TFrom).Name} to {typeof(TTo).Name}";
        var (store, converter) = Mapped<TFrom>(provider, p => p.HasConversion<TTo>());

        var comesBack = Edges(typeof(TFrom)).All(value => ComesBack(converter!, value));
        var expected = !comesBack;
        if (expected && RefusedAs(provider, p => p.HasColumnType(store), Is(five)) is null && Edges(typeof(TFrom)).All(value => Text(p => p.HasColumnType(store), value) == Text(p => p.HasConversion<TTo>(), value)))
            wrong.Add($"{name}: refused, where the same column with its type stated is taken with the same texts");

        var stated = RefusedAs(provider, p => p.HasConversion<TTo>(), Is(five));
        if (stated is not null != expected) wrong.Add($"{name} in {store}: {stated ?? "is taken"}, and {(comesBack ? "every" : "not every")} value comes back");
        if (stated is null) return false;

        if (!stated.Contains($"which is stored as '{store}' and is", StringComparison.Ordinal) || !stated.Contains($"{typeof(TFrom).Name} in C#", StringComparison.Ordinal)) wrong.Add($"{name}: {stated}");
        if (RefusedAs(provider, p => p.HasConversion<TTo>(), Is(five).InMarker()) is { } inside) wrong.Add($"{name} inside the marker: {inside}");

        // Over a value object the provider's conversion alone is behind the one somebody wrote.
        if (RefusedAs(provider, p => p.HasColumnType(store), Is(five)) is not null && Mapped<TFrom>(provider, p => p.HasColumnType(store)).Converter is { } own && !Edges(typeof(TFrom)).All(value => ComesBack(own, value))
            && RefusedAs<Box<TFrom>>(provider, p => p.HasConversion(v => v.Value, v => new Box<TFrom>(v)).HasColumnType(store), Is(new Box<TFrom>(five)))?.Contains("in C#, of which its converter makes a", StringComparison.Ordinal) is not true)
            wrong.Add($"{name} in a value object is taken");
        return true;

        string Text(Action<PropertyBuilder<TFrom>> configure, object value)
            => Declared(provider, configure, Is((TFrom)value).InMarker()) is var (refusal, where, _) && refusal is null ? where! : "refused";
    }

    private static bool ComesBack(ValueConverter converter, object value)
    {
        try
        {
            return value.Equals(converter.ConvertFromProvider(converter.ConvertToProvider(value)));
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    private static (string Store, ValueConverter? Converter) Mapped<T>(Provider provider, Action<PropertyBuilder<T>> configure)
    {
        using var context = Leaving.Context(
            options => _ = provider == Provider.Npgsql ? options.UseNpgsql("Host=nowhere") : options.UseSqlServer("Server=nowhere"),
            modelBuilder => configure(modelBuilder.Entity<One<T>>().Property(x => x.P)));
        var property = Leaving.Own(context).Model.FindEntityType(typeof(One<T>))!.FindProperty("P")!;
        return (property.GetColumnType(), property.GetTypeMapping().Converter);
    }

    /// <summary>What a converter of the consumer's own computes is its author's word, a cast among it, and text is no number.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_converter_somebody_wrote_is_looked_through(Provider provider)
    {
        Assert.IsNull(RefusedAs<int>(provider, p => p.HasConversion(v => (short)v, v => v), x => x.P == 5));
        Assert.IsNull(RefusedAs<decimal>(provider, p => p.HasConversion(v => (long)(v * 100), v => v / 100m), x => x.P == 5m));
        Assert.IsNull(RefusedAs<int>(provider, p => p.HasConversion<string>(), x => x.P == 5));
        Assert.IsNull(RefusedAs<int?>(provider, p => p.HasConversion<long?>(), x => x.P == 5));
        StringAssert.Contains(RefusedAs<int?>(provider, p => p.HasConversion<short?>(), x => x.P == 5), "is an Int32 in C#, of which its converter makes an Int16. SchemaKit's package");

        // The same converter as an object is EF Core's own too. And behind one somebody wrote, the provider's cut is a cut.
        Assert.IsNotNull(RefusedAs<int>(provider, p => p.HasConversion(new CastingConverter<int, short>()), x => x.P == 5));
        // By its member the path has said so since #272.
        StringAssert.Contains(RefusedAs<Box<int>>(provider, p => p.HasConversion(v => v.Value, v => new Box<int>(v)).HasColumnType("smallint"), x => x.P.Value == 5), "stores it converted from Int32 to Int16, which does not keep every value");
        StringAssert.Contains(RefusedAs<string>(provider, p => p.HasConversion(v => int.Parse(v), v => v.ToString()).HasColumnType("smallint"), x => x.P == "5"), "is a String in C#, of which its converter makes an Int32");
    }

    /// <summary>
    /// A record: what is no number is not asked how the provider stores it behind a value object, a moment in a <c>bigint</c> among them. With no converter
    /// the pair is refused.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_value_object_over_what_is_no_number_is_taken(Provider provider)
    {
        var moment = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc);
        Assert.IsNull(RefusedAs(provider, p => p.HasConversion(v => v.Value, v => new Box<DateTime>(v)).HasColumnType("bigint"), Is(new Box<DateTime>(moment))));
        Assert.IsNotNull(RefusedAs<DateTime>(provider, p => p.HasColumnType("bigint"), x => x.P == moment));
    }

    // ── An enum ──

    public enum Kind { None, One, Far = 65536 }

    public enum Wide : uint { One = 1, Last = uint.MaxValue }

    public enum Huge : long { One = 1, Odd = 9007199254740993 }

    private const string Cut = "does not hold: a row saved with it is read back with None.";

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Of_an_enum_only_a_value_that_does_not_come_back_is_refused(Provider provider)
    {
        foreach (var configure in new Action<PropertyBuilder<Kind>>[] { p => p.HasColumnType("smallint"), p => p.HasConversion<short>(), p => p.HasConversion<byte>(), p => p.HasConversion(v => (short)v, v => (Kind)v) })
        {
            Assert.IsNull(RefusedAs(provider, configure, x => x.P == Kind.One));
            StringAssert.Contains(RefusedAs(provider, configure, x => x.P == Kind.Far), Cut);
            StringAssert.Contains(RefusedAs(provider, configure, x => x.P != Kind.Far), Cut);
            Assert.AreEqual("{P} = " + (provider == Provider.Npgsql ? "0" : "CAST(0 AS "), Declared(provider, configure, ((Expression<Func<One<Kind>, bool>>)(x => x.P == Kind.Far)).InMarker()).Where![..(provider == Provider.Npgsql ? 7 : 16)]);
        }

        // Its number in its own column, its name, and a number of as many bits, which comes back.
        Assert.IsNull(RefusedAs<Kind>(provider, _ => { }, x => x.P == Kind.Far));
        Assert.IsNull(RefusedAs<Kind>(provider, p => p.HasConversion<string>(), x => x.P == Kind.Far));
        Assert.IsNull(RefusedAs<Wide>(provider, _ => { }, x => x.P == Wide.Last));
        Assert.IsNull(RefusedAs<Wide>(provider, p => p.HasConversion<int>(), x => x.P == Wide.Last));

        // A double has no room for each long.
        Assert.IsNull(RefusedAs<Huge>(provider, p => p.HasConversion<double>(), x => x.P == Huge.One));
        StringAssert.Contains(RefusedAs<Huge>(provider, p => p.HasConversion<double>(), x => x.P == Huge.Odd), "is read back with 9007199254740992.");
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Every_way_to_an_enum_in_a_value_object_is_asked(Provider provider)
    {
        var (one, far) = (new Box<Kind>(Kind.One), new Box<Kind>(Kind.Far));
        foreach (var configure in new Action<PropertyBuilder<Box<Kind>>>[] { p => p.HasConversion(v => v.Value, v => new Box<Kind>(v)).HasColumnType("smallint"), p => p.HasConversion(v => (short)v.Value, v => new Box<Kind>((Kind)v)) })
        {
            Assert.IsNull(RefusedAs(provider, configure, x => x.P == one));
            Assert.IsNull(RefusedAs(provider, configure, x => x.P.Value == Kind.One));
            StringAssert.Contains(RefusedAs(provider, configure, x => x.P == far), Cut);
            StringAssert.Contains(RefusedAs(provider, configure, x => x.P.Value == Kind.Far), Cut);
        }

        Action<PropertyBuilder<Box<Kind>?>> nullable = p => p.HasConversion(v => v!.Value.Value, v => new Box<Kind>(v)).HasColumnType("smallint");
        Assert.IsNull(RefusedAs(provider, nullable, x => x.P == one));
        StringAssert.Contains(RefusedAs(provider, nullable, x => x.P == far), Cut);
    }

    // ── The elements of an array, which SQL Server has none of ──

    private static string? RefusedList<T>(Action<PrimitiveCollectionBuilder<T[]>> configure, T[] value)
    {
        try
        {
            using var context = Leaving.Context(options => options.UseNpgsql("Host=nowhere", o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<One<T[]>>(one =>
            {
                configure(one.PrimitiveCollection(x => x.P));
                one.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.P == value, name: "ix")]);
            }));
            _ = Leaving.Own(context);
            return null;
        }
        catch (NotSupportedException refused)
        {
            return refused.Message;
        }
    }

    [TestMethod]
    public void The_elements_of_an_array_are_asked_as_one_value_is()
    {
        StringAssert.Contains(RefusedList<int>(list => list.ElementType().HasConversion<short>(), [5]), "which is stored as 'smallint[]' and is an Int32[] in C#, of which its converter makes an Int16");
        StringAssert.Contains(RefusedList<decimal>(list => list.ElementType().HasConversion<double>(), [5m]), "which is stored as 'double precision[]' and is a Decimal[] in C#");
        Assert.IsNull(RefusedList<int>(list => list.ElementType().HasConversion<long>(), [5]));

        Assert.IsNull(RefusedList<Kind>(list => list.ElementType().HasConversion<short>(), [Kind.One, Kind.None]));
        StringAssert.Contains(RefusedList<Kind>(list => list.ElementType().HasConversion<short>(), [Kind.One, Kind.Far]), Cut);
        Assert.IsNull(RefusedList<Kind>(_ => { }, [Kind.Far]));
    }
}
