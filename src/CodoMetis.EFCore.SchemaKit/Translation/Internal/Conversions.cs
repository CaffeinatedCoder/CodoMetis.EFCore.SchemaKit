using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// The rules for a conversion in a lambda or in a converter's expression, in one place: which
/// conversions keep a value, an enum's value, a member's value, the order, and how a node is
/// taken out of the conversions and the <c>Nullable&lt;T&gt;.Value</c> around it.
/// </summary>
/// <remarks>
/// <para>
/// No model is in here, and nothing that writes SQL: each rule is decided from the types and the
/// tree alone. The translator, the model's facts and the resolver's walk ask it, and so does the
/// analyzer, which has to say what the translator says and reads the rules from this one file.
/// </para>
/// <para>
/// A conversion is matched through <see cref="Converted" />, never by its node type: a checked
/// context writes every numeric conversion as <c>ConvertChecked</c> (#126).
/// </para>
/// </remarks>
internal static class Conversions
{
    /// <summary>
    /// The conversions between two different types that are left out of a template, source to
    /// target: the ones that keep every value and that every database compares as C# does. The
    /// compiler writes them without being asked (<c>x.Short == 5</c> arrives as
    /// <c>Convert(x.Short, Int32) == 5</c>), so refusing one would refuse the comparison. A
    /// <c>Nullable&lt;T&gt;</c> on either side is looked through, and a conversion to a type the
    /// source already is (itself, <c>object</c>, an interface) needs no entry:
    /// <see cref="IsSilentConversion" /> is the whole rule.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Not here, and so refused where the lambda is written: everything else. A conversion that can
    /// change the value was left out all the same, and <c>(int)x.Amount == 2</c> was stored as
    /// <c>{Amount} = 2</c>, which is false for 2.5 where the lambda is true. That holds for an
    /// integer to a floating point too (<c>(float)x.Count == 16777216f</c> is true for 16777217),
    /// and what a database does with the two sides of such a comparison is its own rule, not C#'s.
    /// An integer to a decimal keeps every value, but how the two then compare is the database's
    /// typing of a decimal; it is refused with the rest until a provider says how it writes one.
    /// </para>
    /// <para>
    /// <c>char</c> to <c>int</c> is no widening the database knows of. It is here because C#
    /// compares chars as ints, so every comparison of a char column carries it, and the comparison
    /// puts the constant back to the char it was written as (<c>LambdaTranslator.VisitOperands</c>).
    /// </para>
    /// </remarks>
    internal static readonly IReadOnlySet<(Type From, Type To)> SilentConversions = new HashSet<(Type, Type)>
    {
        (typeof(sbyte), typeof(short)), (typeof(sbyte), typeof(int)), (typeof(sbyte), typeof(long)),
        (typeof(short), typeof(int)), (typeof(short), typeof(long)),
        (typeof(int), typeof(long)),

        (typeof(byte), typeof(short)), (typeof(byte), typeof(ushort)), (typeof(byte), typeof(int)),
        (typeof(byte), typeof(uint)), (typeof(byte), typeof(long)), (typeof(byte), typeof(ulong)),
        (typeof(ushort), typeof(int)), (typeof(ushort), typeof(uint)), (typeof(ushort), typeof(long)), (typeof(ushort), typeof(ulong)),
        (typeof(uint), typeof(long)), (typeof(uint), typeof(ulong)),

        (typeof(char), typeof(int)),
    };

    /// <summary>
    /// The conversions from an integer type to a floating-point one that holds every value of it,
    /// source to target: a <c>float</c> has 24 bits of mantissa and a <c>double</c> 53, so up to 16 bits
    /// to the one and up to 32 to the other. Values stay apart and in their order.
    /// </summary>
    /// <remarks>
    /// They are what a <c>??</c> may make of its left side (#603): <c>x.Count ?? 0.5</c> is
    /// <c>coalesce("Count", 0.5)</c>, true of the rows C# says, which was measured pair by pair on
    /// PostgreSQL 18. Not here: a <c>long</c> to a <c>double</c> and an <c>int</c> to a <c>float</c>,
    /// which C# rounds and the database keeps beside a constant; a <c>float</c> to a <c>double</c>,
    /// which keeps the value, but of whose constant PostgreSQL makes a <c>real</c>, another number
    /// than C#'s; and a <c>char</c>, which is no number to a database.
    /// </remarks>
    internal static readonly IReadOnlySet<(Type From, Type To)> ExactWidenings = new HashSet<(Type, Type)>
    {
        (typeof(sbyte), typeof(float)), (typeof(byte), typeof(float)), (typeof(short), typeof(float)), (typeof(ushort), typeof(float)),
        (typeof(sbyte), typeof(double)), (typeof(byte), typeof(double)), (typeof(short), typeof(double)), (typeof(ushort), typeof(double)),
        (typeof(int), typeof(double)), (typeof(uint), typeof(double)),
    };

    /// <summary>The integer types of C#, signed and unsigned.</summary>
    internal static readonly IReadOnlySet<Type> Integers = new HashSet<Type>
    {
        typeof(sbyte), typeof(byte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
    };

    /// <summary>
    /// Whether a conversion of what a lambda reads from the entity is left out of the template: one
    /// to the type itself or its <c>Nullable&lt;T&gt;</c> (and back, which is <c>.Value</c>), to a
    /// type the source already is, or one of <see cref="SilentConversions" />. Decided from the two
    /// types alone.
    /// </summary>
    internal static bool IsSilentConversion(Type from, Type to)
    {
        var source = Nullable.GetUnderlyingType(from) ?? from;
        var target = Nullable.GetUnderlyingType(to) ?? to;

        return source == target || to.IsAssignableFrom(from) || target.IsAssignableFrom(source) || SilentConversions.Contains((source, target));
    }

    /// <summary>
    /// Whether C# may convert the left side of a <c>??</c> to the type of the whole: a conversion
    /// that is left out anywhere, or one of <see cref="ExactWidenings" />. The compiler writes a
    /// widening there into no node of the tree: only the two types say it.
    /// </summary>
    internal static bool IsKeptByCoalesce(Type from, Type to)
        => IsSilentConversion(from, to) || ExactWidenings.Contains((Nullable.GetUnderlyingType(from) ?? from, Nullable.GetUnderlyingType(to) ?? to));

    /// <summary>
    /// Whether an operand of a <c>??</c> that is a number is a char C# reads the code of, under a cast
    /// to the number or without one, <c>x.Grade ?? 0</c>: a database has the character, and puts it
    /// beside no number (PostgreSQL 16 and 18 say 42804). A char's conversion to an <c>int</c> is one of
    /// <see cref="SilentConversions" /> for a comparison, whose number becomes the character (#603).
    /// </summary>
    internal static bool IsCharBesideANumber(System.Linq.Expressions.Expression operand, Type result)
        => ReadsAChar(operand) && IsNumber(result);

    /// <summary>
    /// Whether a node is a char under conversions and the <c>Value</c> of a nullable, <c>((int?)x.Grade)!.Value</c>.
    /// SQL written by hand is none, whatever its type says: what it yields is the consumer's own word.
    /// </summary>
    internal static bool ReadsAChar(System.Linq.Expressions.Expression node)
        => Peel(node).Core is var core && IsChar(core.Type) && !RawSql.Is(core);

    /// <summary>
    /// Whether one side of a comparison is a char and the other a number, under the conversions C# puts
    /// around both, <c>x.Grade == x.Count</c>. C# compares the code, and the column holds the
    /// character: PostgreSQL has no operator for the two (42883), and SQLite compares them as a text
    /// and a number and is true of other rows (#619). Asked of two sides that both read the entity;
    /// a value beside a char is written as the character.
    /// </summary>
    internal static bool ComparesACharWithANumber(System.Linq.Expressions.Expression left, System.Linq.Expressions.Expression right)
    {
        var (one, other) = (Peel(left).Core, Peel(right).Core);
        return (ReadsAChar(one) && IsNumber(other.Type) && !RawSql.Is(other)) || (IsNumber(one.Type) && !RawSql.Is(one) && ReadsAChar(other));
    }

    /// <summary>
    /// Whether a conversion makes a number of a char, the code C# reads of it, <c>(int)x.Grade</c>. It is
    /// left out of the template, and the column stores the character. That is right in one place, a
    /// comparison with a value, which is then written as the character (or with another char);
    /// anywhere else the database joins, or hands to a function, another thing than C# does (#623).
    /// </summary>
    internal static bool MakesTheCodeOfAChar(Type from, Type to) => IsChar(from) && IsNumber(to);

    /// <summary>
    /// What a value is to a database, for the types every one of them keeps apart: C# takes any two
    /// things beside each other under <c>object</c>, and a database a text and a number not. Null for
    /// a type nothing is said of: an enum, a value object, whose converter says what it is stored as.
    /// </summary>
    internal static string? Kind(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type == typeof(string) || type == typeof(char)                                          ? "text"
             : type.IsEnum                                                                             ? null
             : IsNumber(type)                                                                          ? "number"
             : type == typeof(bool)                                                                    ? "bool"
             : type == typeof(Guid)                                                                    ? "Guid"
             : type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(DateOnly)  ? "date"
             : type == typeof(TimeOnly)                                                                ? "time"
             : type == typeof(TimeSpan)                                                                ? "duration"
             :                                                                                           null;
    }

    /// <summary>
    /// Whether a comparison goes through an operator a type has between itself and another type, beside a
    /// value that is no object of the type: <c>x.Name == "a"</c> over a value object with an <c>==</c> for a string.
    /// </summary>
    /// <remarks>
    /// Told by the operator's parameter, which takes the property as it is: where C# converts the property
    /// first, the conversion is what is judged. A <see cref="BigInteger" /> has such operators for a
    /// <c>long</c>, is equal to that very number, and is what EF Core's query takes.
    /// </remarks>
    /// <param name="parameter">The operator's parameter on the property's side.</param>
    /// <param name="type">The property's type, without its <c>Nullable&lt;T&gt;</c>.</param>
    /// <param name="value">The value on the other side, never null.</param>
    internal static bool IsOwnOperator(Type parameter, Type type, object value)
    {
        // An in parameter is one by reference.
        if (parameter.IsByRef) parameter = parameter.GetElementType()!;
        return (Nullable.GetUnderlyingType(parameter) ?? parameter).IsAssignableFrom(type) && !type.IsInstanceOfType(value) && type != typeof(BigInteger);
    }

    internal static bool IsChar(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(char);

    /// <summary>
    /// Whether a number is one an integer can be, 65m and 65.0 and no 65.5 (#625): beside an integer property
    /// under <c>object</c> a fraction was rounded to another number, and a NaN is none a column of integers is
    /// compared with. One too large for the type is whole, is written as it is and is true of no row.
    /// Asked of the number alone: to convert it there and back has another answer on another runtime.
    /// </summary>
    internal static bool IsWhole(object number) => number switch
    {
        decimal exact => decimal.Truncate(exact) == exact,
        double wide   => double.IsFinite(wide) && Math.Truncate(wide) == wide,
        float narrow  => float.IsFinite(narrow) && MathF.Truncate(narrow) == narrow,
        _             => true,
    };

    /// <summary>The char a number is the code of, or null for one no char has: 70000, -1, 65.5.</summary>
    internal static char? CharOf(object number)
    {
        try
        {
            var code = Convert.ToDecimal(number, CultureInfo.InvariantCulture);
            return code is >= char.MinValue and <= char.MaxValue && decimal.Truncate(code) == code ? (char)code : null;
        }
        catch (OverflowException)
        {
            return null;
        }
    }

    internal static bool IsNumber(Type type) => Type.GetTypeCode(Nullable.GetUnderlyingType(type) ?? type) is >= TypeCode.SByte and <= TypeCode.Decimal;

    /// <summary>
    /// Whether a value is a NaN or an infinity. A column of integers has none, and beside one a database reads
    /// the literal as the integer's type (22P02 on PostgreSQL 16 and 18).
    /// </summary>
    internal static bool IsNotFinite(object? value) => value is double wide ? !double.IsFinite(wide) : value is float narrow && !float.IsFinite(narrow);

    /// <summary>
    /// Whether the literal of a value is one an integer can be, so that a database takes what stands beside it
    /// in a <c>??</c> for an integer: an integer, and a double or a float without a fraction, 5.0, which is
    /// written 5. A decimal keeps its fraction in an expression, 5.0.
    /// </summary>
    internal static bool IsWrittenAsAnInteger(object value) => value is not decimal && IsNumber(value.GetType()) && IsWhole(value);

    /// <summary>
    /// Whether a conversion on the enum's side of a comparison with a value keeps the enum's value:
    /// to and from <c>Nullable&lt;T&gt;</c>, to the enum's underlying type, and from there one of
    /// <see cref="SilentConversions" />. To another enum, to <c>object</c> and to a narrower
    /// number it does not: what is compared is then another value than the one the column holds.
    /// </summary>
    internal static bool KeepsEnum(Type from, Type to)
    {
        var source = Nullable.GetUnderlyingType(from) ?? from;
        var target = Nullable.GetUnderlyingType(to) ?? to;
        if (source == target)
            return true;

        var number = source.IsEnum ? Enum.GetUnderlyingType(source) : source;
        return number == target || SilentConversions.Contains((number, target));
    }

    /// <summary>
    /// Whether a value an enum is compared with is one the enum's underlying type holds: a value
    /// of the enum itself, or an integer within that type's range. Anything that is no integer
    /// is not judged here: no conversion that passes <see cref="KeepsEnum" /> compares an enum
    /// with one.
    /// </summary>
    internal static bool EnumHolds(Type enumType, object value)
    {
        if (value.GetType() == enumType || Integer(value) is not { } number)
            return true;

        var (min, max) = Type.GetTypeCode(Enum.GetUnderlyingType(enumType)) switch
        {
            TypeCode.SByte  => ((BigInteger)sbyte.MinValue, (BigInteger)sbyte.MaxValue),
            TypeCode.Byte   => (byte.MinValue, byte.MaxValue),
            TypeCode.Int16  => (short.MinValue, short.MaxValue),
            TypeCode.UInt16 => (ushort.MinValue, ushort.MaxValue),
            TypeCode.Int32  => (int.MinValue, int.MaxValue),
            TypeCode.UInt32 => (uint.MinValue, uint.MaxValue),
            TypeCode.Int64  => (long.MinValue, long.MaxValue),
            _               => (ulong.MinValue, ulong.MaxValue),
        };

        return number >= min && number <= max;

        static BigInteger? Integer(object value) => value switch
        {
            sbyte or byte or short or ushort or int or uint or long => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            ulong unsigned                                         => unsigned,
            Enum other                                             => Integer(Convert.ChangeType(other, Enum.GetUnderlyingType(other.GetType()), CultureInfo.InvariantCulture)),
            _                                                      => null,
        };
    }

    /// <summary>
    /// Whether a conversion a converter has around the member it stores leaves the column
    /// holding the member's value, so that a value compared with the member can be written as
    /// it is: to and from <c>Nullable&lt;T&gt;</c>, from an integer type to a wider one
    /// (<see cref="SilentConversions" />), and from an integer type to <c>decimal</c>, which is
    /// how PostgreSQL and SQL Server store a <c>ulong</c>. Decided from the two types alone.
    /// </summary>
    /// <remarks>
    /// Not among them, and so a converter that is written otherwise: a conversion that loses a
    /// part of the value (a decimal to an int), one that makes another number of it (a float to
    /// a double: 0.1f is 0.10000000149011612 there), an operator of the consumer's own, and a
    /// char to its number, which the table has for a comparison alone: the value would be
    /// written as the character against a column of numbers.
    /// </remarks>
    internal static bool KeepsTheMember(Type from, Type to)
    {
        var source = Nullable.GetUnderlyingType(from) ?? from;
        var target = Nullable.GetUnderlyingType(to) ?? to;

        return source == target
               || (source != typeof(char) && SilentConversions.Contains((source, target)))
               || (target == typeof(decimal) && Integers.Contains(source));
    }

    /// <summary>
    /// Whether a conversion between two number types, a <c>char</c> among them, makes one value of two: 65536 is 0 to a <c>short</c>, 2.5 is
    /// 2 to an <c>int</c>. One integer type to another that has as many bits does not, though the number is another one: the
    /// <c>uint</c> 4294967295 is -1 to an <c>int</c> and comes back. False where one of the two is no number.
    /// </summary>
    internal static bool Cuts(Type from, Type to)
    {
        var (source, target) = (Bits(from), Bits(to));
        if (source is null || target is null || from == to) return false;

        return (source, target) switch
        {
            ( > 0, > 0) => target < source,
            ( > 0, _)   => to != typeof(decimal) && !ExactWidenings.Contains((from == typeof(char) ? typeof(ushort) : from, to)),
            (_, > 0)    => true,
            _           => !(from == typeof(float) && to == typeof(double)),
        };

        // Of an integer; 0 for a number that is none, and null for what is no number.
        static int? Bits(Type type) => type.IsEnum ? null : Type.GetTypeCode(type) switch
        {
            TypeCode.SByte or TypeCode.Byte                         => 8,
            TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Char      => 16,
            TypeCode.Int32 or TypeCode.UInt32                       => 32,
            TypeCode.Int64 or TypeCode.UInt64                       => 64,
            TypeCode.Single or TypeCode.Double or TypeCode.Decimal  => 0,
            _                                                       => null,
        };
    }

    /// <summary>
    /// Whether a converter's expression is the member it stores, as it is: no conversion around
    /// it but to and from <c>Nullable&lt;T&gt;</c>, so that the column holds the member's own type
    /// and orders as the member does, whatever that type is (#294). A conversion to another type,
    /// a wider number included, is no such converter; whether it keeps the order is asked
    /// otherwise.
    /// </summary>
    /// <param name="conversion">The converter's expression to the provider's type.</param>
    /// <param name="access">The member in that expression.</param>
    internal static bool StoresTheMemberAsItIs(LambdaExpression conversion, MemberExpression access)
    {
        var (core, around) = Around(conversion.Body);
        return ReferenceEquals(core, access)
               && around.All(converted => (Nullable.GetUnderlyingType(converted.Operand.Type) ?? converted.Operand.Type) == (Nullable.GetUnderlyingType(converted.Type) ?? converted.Type));
    }

    /// <summary>
    /// A converter's expression over a <c>Nullable&lt;T&gt;</c> as it is over a <c>T</c>: its parameter
    /// where it reads the parameter's <c>Value</c>, and its result without the conversion to a
    /// <c>Nullable&lt;T&gt;</c>. As it was where it does anything else with the parameter.
    /// </summary>
    internal static LambdaExpression Unlifted(LambdaExpression conversion)
    {
        var body = conversion.Body;
        while (Converted(body) is { } inner && Nullable.GetUnderlyingType(body.Type) == inner.Type)
            body = inner;

        if (conversion.Parameters is not [var lifted] || Nullable.GetUnderlyingType(lifted.Type) is not { } type)
            return ReferenceEquals(body, conversion.Body) ? conversion : Expression.Lambda(body, conversion.Parameters);

        var unlifting = new Unlifting(lifted, Expression.Parameter(type, lifted.Name));
        var over = unlifting.Visit(body);
        return unlifting.Failed ? conversion : Expression.Lambda(over, unlifting.Value);
    }

    private sealed class Unlifting(ParameterExpression lifted, ParameterExpression value) : ExpressionVisitor
    {
        public ParameterExpression Value => value;

        public bool Failed { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
            => IsValueOfNullable(node) && ReferenceEquals(node.Expression, lifted) ? value : base.VisitMember(node);

        protected override Expression VisitUnary(UnaryExpression node)
            => Converted(node) is { } operand && ReferenceEquals(operand, lifted) && node.Type == value.Type ? value : base.VisitUnary(node);

        protected override Expression VisitParameter(ParameterExpression node)
        {
            Failed |= ReferenceEquals(node, lifted);
            return node;
        }
    }

    /// <summary>
    /// Whether a converter's expression is its parameter under conversions that keep every value,
    /// and so the order: those that keep a member (<see cref="KeepsTheMember" />), a float to a
    /// double, and an enum to its own number or a wider one.
    /// </summary>
    /// <param name="conversion">The converter's expression to the provider's type.</param>
    /// <param name="exactFloats">
    /// Also an integer to a floating-point type whose mantissa holds every value of it: up to
    /// 16 bits to a <c>float</c>, up to 32 to a <c>double</c>. <c>HasConversion&lt;double&gt;()</c>
    /// on an <c>int</c> keeps the order, which <c>preview.4</c> took and #315 refused (#333). Asked
    /// for the order alone: the widening of a compared column (#125) reads the column's own
    /// store type, and a column stored as a number of another kind is no integer column there.
    /// </param>
    internal static bool StoresTheValue(LambdaExpression conversion, bool exactFloats = false)
    {
        var (body, around) = Around(conversion.Body);
        foreach (var converted in around)
        {
            var from = converted.Operand.Type;
            var to = converted.Type;
            var source = Nullable.GetUnderlyingType(from) ?? from;
            var target = Nullable.GetUnderlyingType(to) ?? to;
            if (!(KeepsTheMember(from, to)
                  || (source == typeof(float) && target == typeof(double))
                  || (exactFloats && ExactWidenings.Contains((source, target)))
                  || (source.IsEnum && KeepsEnum(from, to))))
                return false;
        }

        return body is ParameterExpression parameter && conversion.Parameters is [var only] && ReferenceEquals(parameter, only);
    }

    // A conversion, and what is under it. In a checked context, a project's
    // <CheckForOverflowUnderflow> or a checked(…), the compiler writes every numeric conversion
    // of an expression tree as ConvertChecked, the ones it adds unasked included: x.Small == 5 is
    // ConvertChecked(x.Small, Int32) == 5 there. Matched as Convert alone, every promoted
    // comparison of such a project was refused (#126). The two nodes mean the same wherever one
    // is taken off: of what the lambda reads from the entity only a conversion that keeps every
    // value passed the translator's check, and that one cannot overflow. Every place that takes a
    // conversion off asks here, so that none knows one node and not the other.
    /// <summary>What is under the node when it is a conversion; null when it is none.</summary>
    internal static Expression? Converted(Expression node)
        => node is UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } conversion ? conversion.Operand : null;

    /// <summary>What is under every conversion around the node.</summary>
    internal static Expression Unconverted(Expression node)
    {
        while (Converted(node) is { } operand)
            node = operand;

        return node;
    }

    /// <summary>
    /// What is under the conversions around the node that no provider's query writes anything
    /// for: one between a type and its <c>Nullable&lt;T&gt;</c>, in either direction, and C#'s
    /// promotion of a narrow integer to <c>int</c>, which the compiler adds to every operator over
    /// one (EF Core's <c>TryRemoveImplicitConvert</c>). So <c>(int?)(a ?? 5)</c> is
    /// <c>a ?? 5</c>, and in <c>x.Count ?? x.Small ?? 5</c>, where C# makes a <c>short</c> of the
    /// second <c>??</c>, that one is no operand by itself. Any other conversion is kept: a query
    /// writes a cast there, and what is under the cast is an operand by itself.
    /// </summary>
    internal static Expression WithoutPromotion(Expression node)
    {
        while (Converted(node) is { } operand)
        {
            var from = Nullable.GetUnderlyingType(operand.Type) ?? operand.Type;
            var to = Nullable.GetUnderlyingType(node.Type) ?? node.Type;
            if (from.IsEnum) from = Enum.GetUnderlyingType(from);
            if (from != to && !(to == typeof(int) && (from == typeof(byte) || from == typeof(sbyte) || from == typeof(char) || from == typeof(short) || from == typeof(ushort))))
                break;

            node = operand;
        }

        return node;
    }

    /// <summary>
    /// A cast of the lambda's parameter to a class derived from its type, by <c>(Stay)x</c> or
    /// <c>x as Stay</c>: no conversion of a value but a step of a property path, to a property
    /// of a derived type that shares the table (#85). Neither silent nor refused: what it names
    /// is held to the model by the walk. Null for any other node.
    /// </summary>
    internal static Type? DerivedStep(Expression node, out ParameterExpression parameter)
    {
        parameter = null!;
        if (node is not UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked or ExpressionType.TypeAs, Operand: ParameterExpression operand } cast
            || !operand.Type.IsClass || !cast.Type.IsClass || cast.Type == operand.Type || !operand.Type.IsAssignableFrom(cast.Type))
            return null;

        parameter = operand;
        return cast.Type;
    }

    /// <summary>
    /// <c>Value</c> of a <c>Nullable&lt;T&gt;</c>: C#'s way to the value, told by the member's
    /// declaring type and not by its name, since a struct may have a member of its own that is
    /// named <c>Value</c>.
    /// </summary>
    internal static bool IsValueOfNullable(MemberExpression member)
        => member.Member.Name == nameof(Nullable<int>.Value) && Nullable.GetUnderlyingType(member.Member.DeclaringType!) is not null;

    /// <summary>A node taken out of what was around it, and what that was: the conversions, outermost first.</summary>
    internal readonly record struct Peeled(Expression Core, IReadOnlyList<UnaryExpression> Conversions);

    /// <summary>The node under the conversions directly around it, and those conversions, outermost first.</summary>
    internal static Peeled Around(Expression node)
    {
        List<UnaryExpression> conversions = [];
        while (Converted(node) is { } operand)
        {
            conversions.Add((UnaryExpression)node);
            node = operand;
        }

        return new Peeled(node, conversions);
    }

    /// <summary>
    /// The node under the conversions and the <c>Nullable&lt;T&gt;.Value</c> around it, in any
    /// order, and the conversions on the way, outermost first. That is how a property path is
    /// found under what C# puts around it.
    /// </summary>
    internal static Peeled Peel(Expression node)
    {
        List<UnaryExpression> conversions = [];
        while (true)
        {
            if (Converted(node) is { } operand)
            {
                conversions.Add((UnaryExpression)node);
                node = operand;
            }
            else if (node is MemberExpression { Expression: { } target } value && IsValueOfNullable(value))
                node = target;
            else
                return new Peeled(node, conversions);
        }
    }
}
