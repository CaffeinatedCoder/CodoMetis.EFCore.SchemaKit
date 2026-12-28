using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Reflection;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.SqlServer;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CodoMetis.EFCore.SchemaKit.Tests.Translation;

/// <summary>
/// A value compared with a property is refused where it does not come back from the column (#766): over an <c>int</c> with
/// <c>HasConversion&lt;short&gt;()</c> 70000 is 4464, and the condition was true of the rows that hold that. No pair of types is refused for being one.
/// </summary>
[TestClass]
public sealed class ValueThatDoesNotComeBackTests
{
    public readonly record struct Box<T>(T Value);

    public sealed class One<T>
    {
        public int Id { get; set; }
        public T P { get; set; } = default!;
    }

    private static readonly Type[] Numbers =
        [typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(decimal)];

    private static IEnumerable<(Type From, Type To)> Pairs => from one in Numbers from other in Numbers where one != other select (one, other);

    // The ends of each type, what the next narrower one of each kind has no room for, and a value every type holds.
    private static object[] Values(Type type) => Type.GetTypeCode(type) switch
    {
        TypeCode.Byte    => [byte.MinValue, (byte)5, byte.MaxValue],
        TypeCode.SByte   => [sbyte.MinValue, (sbyte)-5, (sbyte)5, sbyte.MaxValue],
        TypeCode.Int16   => [short.MinValue, (short)-5, (short)5, (short)256, short.MaxValue],
        TypeCode.UInt16  => [ushort.MinValue, (ushort)5, (ushort)256, ushort.MaxValue],
        TypeCode.Int32   => [int.MinValue, -5, 5, 65536, 70000, 16777217, int.MaxValue],
        TypeCode.UInt32  => [uint.MinValue, 5u, 65536u, 16777217u, uint.MaxValue],
        TypeCode.Int64   => [long.MinValue, -5L, 5L, 4294967296L, 9007199254740993L, long.MaxValue],
        TypeCode.UInt64  => [ulong.MinValue, 5ul, 4294967296ul, 9007199254740993ul, ulong.MaxValue],
        TypeCode.Single  => [0.1f, 5f, -5.5f, 16777216f, float.MaxValue, float.NaN],
        TypeCode.Double  => [0.1, 5d, -5.5, 16777217d, double.MaxValue, double.NaN],
        // Behind the amounts: what .NET 11 reads back for 0.1 and 19.99, a number with an exponent to a double, and two powers of two that have fewer digits there.
        _                => [0.1m, 5m, 5.00m, 2.5m, 19.99m, 1.234567m, 0.1234567890123456789m, decimal.MaxValue,
                             0.1000000000000000055511151231m, 19.989999999999998436805981328m, 0.00005m, 9223372036854775808m, 2147483648m],
    };

    private const string Lost = "with a value that does not come back from its column";

    private static (string? Refusal, string? Where) Declared<T>(Provider provider, Action<PropertyBuilder<T>> configure, Expression<Func<One<T>, bool>> where)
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
            return (null, predicate!.Template.ToString());
        }
        catch (Exception refused) when (refused is NotSupportedException or InvalidOperationException)
        {
            return (refused.Message, null);
        }
    }

    private static string? Refused<T>(Provider provider, Action<PropertyBuilder<T>> configure, Expression<Func<One<T>, bool>> where) => Declared(provider, configure, where).Refusal;

    private static Expression<Func<One<T>, bool>> Is<T>(T value, ExpressionType node = ExpressionType.Equal)
    {
        var x = Expression.Parameter(typeof(One<T>), "x");
        return Expression.Lambda<Func<One<T>, bool>>(Expression.MakeBinary(node, Expression.Property(x, "P"), Expression.Constant(value, typeof(T))), x);
    }

    // ── Every pair of number types ──

    /// <summary>
    /// The judge is arithmetic over whole numbers, and neither the converter nor a cast of the runtime's. An integer keeps its low bits on the way there and on the way back, so 65535 of
    /// a <c>ushort</c> comes back from an <c>sbyte</c>. A number too large for an integer type is its largest one. A decimal comes back from a column of floats by its digits, or as the
    /// decimal nearest to the float, which is what .NET 11 makes of it.
    /// </summary>
    private static bool ComesBack(object value, Type to)
    {
        var from = value.GetType();
        if (value is decimal exact && to == typeof(double) && double.Parse(Text(exact), CultureInfo.InvariantCulture) is var wide) return HasTheDigits(wide, exact) || IsNearest(exact, wide);
        if (value is decimal digits && to == typeof(float) && float.Parse(Text(digits), CultureInfo.InvariantCulture) is var narrow) return HasTheDigits(narrow, digits) || IsNearest(digits, narrow);
        if (from == typeof(float) && to == typeof(double)) return true;
        if (value is double or float)
        {
            var number = value is float single ? single : (double)value;
            if (double.IsNaN(number)) return to == typeof(float);
            // Of the values there are: 5 and -5.5 a float holds, and 5 alone is whole and small.
            if (to == typeof(float)) return number is 5 or -5.5;
            if (to == typeof(decimal)) return Math.Abs(number) < 1e28;
            return IntegerOf(to) is var type && number is 5 or 16777217 or 16777216 && (BigInteger)number <= Largest(type);
        }

        if (value is decimal amount && amount % 1 != 0) return false;
        var whole = BigInteger.Parse(decimal.Truncate(Convert.ToDecimal(value, CultureInfo.InvariantCulture)).ToString("0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        if (to == typeof(decimal)) return true;
        if (to == typeof(double) || to == typeof(float))
        {
            // Its digits in base two, without the zeros behind them. The largest one of its type is rounded up, and is cut to itself on the way back.
            var significant = BigInteger.Abs(whole);
            while (!significant.IsZero && significant.IsEven) significant >>= 1;
            return (long)significant.GetBitLength() <= (to == typeof(double) ? 53 : 24) || whole == Largest(IntegerOf(from));
        }

        return value is decimal ? whole <= Largest(IntegerOf(to)) && whole >= Smallest(IntegerOf(to)) : Cut(Cut(whole, IntegerOf(to)), IntegerOf(from)) == whole;

        static BigInteger Cut(BigInteger number, (int Bits, bool IsSigned) type)
        {
            var low = number & (BigInteger.Pow(2, type.Bits) - 1);
            return low > Largest(type) ? low - BigInteger.Pow(2, type.Bits) : low;
        }

        static BigInteger Largest((int Bits, bool IsSigned) type) => BigInteger.Pow(2, type.IsSigned ? type.Bits - 1 : type.Bits) - 1;
        static BigInteger Smallest((int Bits, bool IsSigned) type) => type.IsSigned ? -BigInteger.Pow(2, type.Bits - 1) : 0;
        static bool HasTheDigits(IFormattable number, decimal exact) => decimal.TryParse(number.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var read) && read == exact;
        // The float is a whole number of halves of halves, so times ten to the 28th it is rounded once, and by fewer digits where a decimal has no room for as many.
        static bool IsNearest(decimal exact, double number)
        {
            var bits = BitConverter.DoubleToInt64Bits(Math.Abs(number));
            var (mantissa, exponent) = ((BigInteger)((bits & 0xFFFFFFFFFFFFF) | 0x10000000000000), (int)(bits >> 52) - 1075);
            for (var scale = 28; scale >= 0; scale--)
            {
                var (above, below) = (mantissa * BigInteger.Pow(10, scale) * BigInteger.Pow(2, Math.Max(exponent, 0)), BigInteger.Pow(2, Math.Max(-exponent, 0)));
                var rounded = (2 * above + below) / (2 * below);
                if (rounded >= BigInteger.Pow(2, 96)) continue;
                return new decimal((int)(uint)(rounded & uint.MaxValue), (int)(uint)((rounded >> 32) & uint.MaxValue), (int)(uint)(rounded >> 64), number < 0, (byte)scale) == exact;
            }

            return false;
        }

        static string Text(decimal number) => number.ToString(CultureInfo.InvariantCulture);
        static (int Bits, bool IsSigned) IntegerOf(Type type) => Type.GetTypeCode(type) switch
        {
            TypeCode.SByte => (8, true), TypeCode.Byte => (8, false), TypeCode.Int16 => (16, true), TypeCode.UInt16 => (16, false),
            TypeCode.Int32 => (32, true), TypeCode.UInt32 => (32, false), TypeCode.Int64 => (64, true), _ => (64, false),
        };
    }

    /// <summary>
    /// Every value beside a property by <c>HasConversion&lt;T&gt;()</c>, and beside a value object over the number in the column such a property has: taken where it comes
    /// back, as the text it is inside the marker, and refused otherwise.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Every_value_is_refused_exactly_where_it_does_not_come_back(Provider provider)
    {
        List<string> wrong = [];
        SortedDictionary<string, int> counts = new(StringComparer.Ordinal);
        foreach (var (from, to) in Pairs)
            typeof(ValueThatDoesNotComeBackTests).GetMethod(nameof(Ask), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(from, to).Invoke(null, [provider, wrong, counts]);

        foreach (var (name, count) in counts) TestContext.WriteLine($"{name}: {count}");
        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.IsGreaterThan(200, counts["taken"], "The premise: a grid.");
        Assert.IsGreaterThan(100, counts["refused"], "The premise: a grid.");
        Assert.AreEqual(Pairs.Count(), counts["pairs with a value that is taken"], "No pair is refused for being one.");
    }

    public TestContext TestContext { get; set; } = null!;

    private static void Ask<TFrom, TTo>(Provider provider, List<string> wrong, SortedDictionary<string, int> counts)
    {
        var store = StoreOf<TFrom>(provider, p => p.HasConversion<TTo>());
        var anyTaken = false;
        foreach (var value in Values(typeof(TFrom)))
        foreach (var node in new[] { ExpressionType.Equal, ExpressionType.NotEqual })
        {
            var name = $"{typeof(TFrom).Name} {value} {node} by {typeof(TTo).Name} in {store}";
            Hold(name, p => p.HasConversion<TTo>(), Is((TFrom)value, node), ComesBack(value, typeof(TTo)));

            // What the provider converts for the column's type, behind the converter somebody wrote.
            if (StoredAs(store) is { } held && !(provider == Provider.SqlServer && store.StartsWith("decimal", StringComparison.Ordinal)))
                Hold($"{name}, a value object", p => p.HasConversion(v => v.Value, v => new Box<TFrom>(v)).HasColumnType(store), Is(new Box<TFrom>((TFrom)value), node), typeof(TFrom) == held || ComesBack(value, held));
        }

        if (anyTaken) counts["pairs with a value that is taken"] = counts.GetValueOrDefault("pairs with a value that is taken") + 1;

        void Hold<T>(string name, Action<PropertyBuilder<T>> configure, Expression<Func<One<T>, bool>> where, bool comesBack)
        {
            var (refusal, text) = Declared(provider, configure, where);
            var (inside, written) = Declared(provider, configure, where.InMarker());
            var isLost = refusal?.Contains(Lost, StringComparison.Ordinal) is true;
            // What the converter, the mapping or the provider's spelling refuses is refused inside the marker as well, for a reason of its own.
            if (inside is not null)
            {
                counts["refused by an older rule"] = counts.GetValueOrDefault("refused by an older rule") + 1;
                if (refusal is null || isLost) wrong.Add($"{name}: refused inside the marker alone, {inside}");
                return;
            }

            counts[isLost ? "refused" : "taken"] = counts.GetValueOrDefault(isLost ? "refused" : "taken") + 1;
            if (refusal is null && text == written) anyTaken = true;
            if (comesBack ? refusal is not null || text != written : !isLost) wrong.Add($"{name}: {refusal ?? $"is taken as {text}"}");
        }
    }

    // The C# type a column of the provider's holds, by the type its mapping has for it.
    private static Type? StoredAs(string store) => store switch
    {
        "smallint" => typeof(short), "integer" or "int" => typeof(int), "bigint" => typeof(long), "real" => typeof(float), "double precision" or "float" => typeof(double), "tinyint" => typeof(byte),
        _ => null,
    };

    private static string StoreOf<T>(Provider provider, Action<PropertyBuilder<T>> configure)
    {
        using var context = Leaving.Context(
            options => _ = provider == Provider.Npgsql ? options.UseNpgsql("Host=nowhere") : options.UseSqlServer("Server=nowhere"),
            modelBuilder => configure(modelBuilder.Entity<One<T>>().Property(x => x.P)));
        return Leaving.Own(context).Model.FindEntityType(typeof(One<T>))!.FindProperty("P")!.GetColumnType();
    }

    /// <summary>
    /// Why the comparison with a value is all there is to refuse here: over a property with a number that does not come back an order, a <c>??</c> with a value and an expression are refused by
    /// rules of their own (#315, #338, #549), whatever the value is. Two properties stored alike are compared, and hold one number where C# reads one.
    /// </summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Every_other_place_beside_such_a_property_is_refused_by_an_older_rule(Provider provider)
    {
        List<string> wrong = [];
        var cutting = Pairs.Where(pair => Values(pair.From).Any(value => !ComesBack(value, pair.To))).ToList();
        foreach (var (from, to) in cutting)
            typeof(ValueThatDoesNotComeBackTests).GetMethod(nameof(AskElsewhere), BindingFlags.NonPublic | BindingFlags.Static)!.MakeGenericMethod(from, to).Invoke(null, [provider, wrong]);

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.IsGreaterThan(50, cutting.Count, "The premise: a grid.");
    }

    private static void AskElsewhere<TFrom, TTo>(Provider provider, List<string> wrong)
        where TFrom : struct
        where TTo : struct
    {
        var five = Values(typeof(TFrom)).First(value => Convert.ToDouble(value, CultureInfo.InvariantCulture) == 5);
        var x = Expression.Parameter(typeof(One<TFrom?>), "x");
        var property = Expression.Property(x, "P");
        Hold("an order", Expression.GreaterThan(property, Expression.Constant(five, typeof(TFrom?))));
        Hold("a ??", Expression.Equal(Expression.Coalesce(property, Expression.Constant(five, typeof(TFrom))), Expression.Constant(five, typeof(TFrom))));

        void Hold(string place, Expression body)
        {
            var refused = Refused<TFrom?>(provider, p => p.HasConversion<TTo?>(), Expression.Lambda<Func<One<TFrom?>, bool>>(body, x).InMarker());
            if (refused is null || refused.Contains(Lost, StringComparison.Ordinal)) wrong.Add($"{typeof(TFrom).Name} by {typeof(TTo).Name}, {place}: {refused ?? "is taken"}");
        }
    }

    // ── The message, and the shapes beside the pairs ──

    [TestMethod]
    public void The_message_names_the_value_the_converter_and_the_way_out()
    {
        var limit = 70000;
        Assert.AreEqual(
            "'(x.P == 70000)' on One compares 'P' with a value that does not come back from its column, a 'smallint'. Its converter makes an Int16 of 70000, and a row saved with it is read back with 4464. " +
            "Store the property in a type that holds the value, with HasConversion<T>() or HasColumnType(…). Or put Sql.Unchecked(…) around the comparison: the declaration then means what the same lambda means in an EF Core query on the database.",
            Refused<int>(Provider.Npgsql, p => p.HasConversion<short>(), x => x.P == limit));
        // Npgsql keeps a byte in a smallint, and the byte is what cuts.
        StringAssert.Contains(Refused<short>(Provider.Npgsql, p => p.HasConversion<byte>(), x => x.P == 256), "a 'smallint'. Its converter makes a Byte of 256, and a row saved with it is read back with 0.");
        // And a ushort in an integer, by a converter of its own behind the one that cuts.
        StringAssert.Contains(Refused<int>(Provider.Npgsql, p => p.HasConversion<ushort>(), x => x.P == 65536), "a 'integer'. Its converter makes a UInt16 of 65536, and a row saved with it is read back with 0.");
        StringAssert.Contains(Refused<Box<decimal>>(Provider.Npgsql, p => p.HasConversion(v => v.Value, v => new Box<decimal>(v)).HasColumnType("bigint"), Is(new Box<decimal>(5.5m))), "makes an Int64 of 5.5, and a row saved with it is read back with 5.");
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void The_same_converter_by_another_call_and_a_property_that_can_be_null_are_asked_too(Provider provider)
    {
        foreach (var configure in new Action<PropertyBuilder<int>>[] { p => p.HasConversion(new CastingConverter<int, short>()), p => p.HasConversion(typeof(short)), p => p.HasConversion<short>().HasColumnType("int") })
        {
            Assert.IsNull(Refused(provider, configure, x => x.P == 5));
            StringAssert.Contains(Refused(provider, configure, x => x.P == 70000), Lost);
        }

        Assert.IsNull(Refused<int?>(provider, p => p.HasConversion<short?>(), x => x.P == 5));
        Assert.IsNull(Refused<int?>(provider, p => p.HasConversion<short?>(), x => x.P != null));
        StringAssert.Contains(Refused<int?>(provider, p => p.HasConversion<short?>(), x => x.P == 70000), Lost);
        StringAssert.Contains(Refused<int?>(provider, p => p.HasConversion<short?>(), x => x.P != 70000), Lost);
        StringAssert.Contains(Refused<string>(provider, p => p.HasConversion(v => int.Parse(v), v => v.ToString()).HasColumnType("smallint"), x => x.P == "70000"), "makes an Int16 of 70000");
    }

    /// <summary>What a converter of the consumer's own computes is its author's word, a cast among it, and neither a text nor a character is a number.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_converter_somebody_wrote_and_what_is_no_number_are_taken(Provider provider)
    {
        Assert.IsNull(Refused<int>(provider, p => p.HasConversion(v => (short)v, v => v), x => x.P == 70000));
        Assert.IsNull(Refused<int>(provider, p => p.HasConversion(v => (short)v, v => Thrown()), x => x.P == 5));
        Assert.IsNull(Refused<decimal>(provider, p => p.HasConversion(v => (long)v, v => v), x => x.P == 5.5m));
        Assert.IsNull(Refused<int>(provider, p => p.HasConversion<string>(), x => x.P == 70000));
        Assert.IsNull(Refused<char>(provider, p => p.HasConversion<byte>(), x => x.P == '\u0142'));
        Assert.IsNull(Refused<string>(provider, p => p.HasConversion<int>(), x => x.P == "007"));
    }

    private static int Thrown() => throw new InvalidOperationException();

    /// <summary>A record: of a value object over what is no number the provider's conversion is not asked. Each of the four shapes is taken with a value that comes back as another where there is one.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void A_value_object_over_what_is_no_number_is_taken(Provider provider)
    {
        IsTaken(new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), "bigint");
        IsTaken(new TimeSpan(1, 2, 3, 4), "bigint");
        IsTaken('a', provider == Provider.Npgsql ? "integer" : "int");
        if (provider == Provider.SqlServer) IsTaken(Guid.Empty, "text");

        void IsTaken<T>(T value, string store)
            => Assert.IsNull(Refused(provider, p => p.HasConversion(v => v.Value, v => new Box<T>(v)).HasColumnType(store), Is(new Box<T>(value))), $"{typeof(T).Name} in {store}");
    }

    public sealed record Share
    {
        public Share(int percent) => Percent = percent is > 0 and < 100000 ? percent : throw new ArgumentOutOfRangeException(null, "A share is above 0.");

        public int Percent { get; }
    }

    /// <summary>Reading back runs the consumer's code. What it throws is the reason, and no exception of its own.</summary>
    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void What_the_consumers_code_throws_on_the_way_back_is_the_reason(Provider provider)
    {
        var (five, zero) = (new Share(5), new Share(65536));
        Assert.IsNull(Refused<Share>(provider, p => p.HasConversion(v => v.Percent, v => new Share(v)).HasColumnType("smallint"), x => x.P == five));
        StringAssert.Contains(Refused<Share>(provider, p => p.HasConversion(v => v.Percent, v => new Share(v)).HasColumnType("smallint"), x => x.P == zero), "makes an Int16 of 65536, and reading that back fails: A share is above 0. Store the property");
    }

    public sealed class Doc
    {
        public int Rank { get; set; }
    }

    public sealed class Filed
    {
        public int Id { get; set; }
        public Doc Doc { get; set; } = new();
    }

    /// <summary>A record: a member of a JSON document has no column, and no rule about a value beside a column asks it (#726). The rows are in <c>FloatLiteralTests</c> of the PostgreSQL package.</summary>
    [TestMethod]
    public void A_member_of_a_document_is_not_asked()
    {
        using var context = Leaving.Context(options => options.UseNpgsql("Host=nowhere", o => o.UseSchemaKit()), modelBuilder => modelBuilder.Entity<Filed>(filed =>
        {
            filed.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Rank).HasConversion<short>(); });
            filed.DeclarePostgres(pg => [pg.BTree(x => x.Id, where: x => x.Doc.Rank == 70000, name: "ix")]);
        }));
        Assert.AreEqual("{Doc.Rank} = 4464", Leaving.Own(context).Model.FindEntityType(typeof(Filed))!.FindDeclaration<PgIndex>("ix")!.Where!.Template.ToString());
    }

    // ── An enum ──

    public enum Kind { None, One, Far = 65536 }

    public enum Wide : uint { One = 1, Last = uint.MaxValue }

    public enum Huge : long { One = 1, Odd = 9007199254740993 }

    private const string Cut = "of Far, and a row saved with it is read back with None.";

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Of_an_enum_a_value_that_does_not_come_back_is_refused(Provider provider)
    {
        foreach (var configure in new Action<PropertyBuilder<Kind>>[] { p => p.HasColumnType("smallint"), p => p.HasConversion<short>(), p => p.HasConversion<byte>(), p => p.HasConversion(v => (short)v, v => (Kind)v) })
        {
            Assert.IsNull(Refused(provider, configure, x => x.P == Kind.One));
            StringAssert.Contains(Refused(provider, configure, x => x.P == Kind.Far), Cut);
            StringAssert.Contains(Refused(provider, configure, x => x.P != Kind.Far), Cut);
            StringAssert.StartsWith(Declared(provider, configure, ((Expression<Func<One<Kind>, bool>>)(x => x.P == Kind.Far)).InMarker()).Where, provider == Provider.Npgsql ? "{P} = 0" : "{P} = CAST(0 AS ");
        }

        // Its number in its own column, its name, and a number of as many bits, which comes back.
        Assert.IsNull(Refused<Kind>(provider, _ => { }, x => x.P == Kind.Far));
        Assert.IsNull(Refused<Kind>(provider, p => p.HasConversion<string>(), x => x.P == Kind.Far));
        Assert.IsNull(Refused<Wide>(provider, _ => { }, x => x.P == Wide.Last));
        Assert.IsNull(Refused<Wide>(provider, p => p.HasConversion<int>(), x => x.P == Wide.Last));

        // A double has no room for each long.
        Assert.IsNull(Refused<Huge>(provider, p => p.HasConversion<double>(), x => x.P == Huge.One));
        StringAssert.Contains(Refused<Huge>(provider, p => p.HasConversion<double>(), x => x.P == Huge.Odd), "is read back with 9007199254740992.");
    }

    [TestMethod]
    [DataRow(Provider.Npgsql), DataRow(Provider.SqlServer)]
    public void Every_way_to_an_enum_in_a_value_object_is_asked(Provider provider)
    {
        var (one, far) = (new Box<Kind>(Kind.One), new Box<Kind>(Kind.Far));
        foreach (var configure in new Action<PropertyBuilder<Box<Kind>>>[] { p => p.HasConversion(v => v.Value, v => new Box<Kind>(v)).HasColumnType("smallint"), p => p.HasConversion(v => (short)v.Value, v => new Box<Kind>((Kind)v)) })
        {
            Assert.IsNull(Refused(provider, configure, x => x.P == one));
            Assert.IsNull(Refused(provider, configure, x => x.P.Value == Kind.One));
            StringAssert.Contains(Refused(provider, configure, x => x.P == far), Cut);
            StringAssert.Contains(Refused(provider, configure, x => x.P.Value == Kind.Far), Cut);
            // The one order main takes over such a column.
            Assert.IsNull(Refused(provider, configure, x => x.P.Value > Kind.None));
            StringAssert.Contains(Refused(provider, configure, x => x.P.Value < Kind.Far), Cut);
        }

        Action<PropertyBuilder<Box<Kind>?>> nullable = p => p.HasConversion(v => v!.Value.Value, v => new Box<Kind>(v)).HasColumnType("smallint");
        Assert.IsNull(Refused(provider, nullable, x => x.P == one));
        StringAssert.Contains(Refused(provider, nullable, x => x.P == far), Cut);
        StringAssert.Contains(Refused(provider, nullable, x => x.P!.Value.Value == Kind.Far), Cut);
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
    public void Each_element_of_an_array_is_asked_as_a_value_is()
    {
        Assert.IsNull(RefusedList<int>(list => list.ElementType().HasConversion<short>(), [5, -5]));
        Assert.IsNull(RefusedList<int?>(list => list.ElementType().HasConversion<short>(), [null, 5]));
        StringAssert.Contains(RefusedList<int?>(list => list.ElementType().HasConversion<short>(), [null, 70000]), "Int16 of 70000");
        StringAssert.Contains(RefusedList<int>(list => list.ElementType().HasConversion<short>(), [5, 70000]), "a 'smallint[]'. Its converter makes an Int16 of 70000, and a row saved with it is read back with 4464.");
        Assert.IsNull(RefusedList<decimal>(list => list.ElementType().HasConversion<double>(), [0.1m, 19.99m]));
        StringAssert.Contains(RefusedList<decimal>(list => list.ElementType().HasConversion<double>(), [0.1234567890123456789m]), Lost);

        Assert.IsNull(RefusedList<Kind>(list => list.ElementType().HasConversion<short>(), [Kind.One, Kind.None]));
        StringAssert.Contains(RefusedList<Kind>(list => list.ElementType().HasConversion<short>(), [Kind.One, Kind.Far]), Cut);
        Assert.IsNull(RefusedList<Kind>(_ => { }, [Kind.Far]));
    }
}
