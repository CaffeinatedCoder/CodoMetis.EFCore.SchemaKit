using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// What a value made of constants alone is when the lambda is run, also where the compiler calls the whole
/// none: with <c>Sql.Unchecked</c> anywhere in it, a call the compiler does not fold through (#772), or a
/// box or a <c>Nullable&lt;T&gt;</c> on the way.
/// </summary>
/// <remarks>
/// <para>
/// Arithmetic, comparisons and conversions of numbers are evaluated as an expression tree, a node at a time,
/// as the factory evaluates them, so no second table of C#'s arithmetic is kept here. An enum is its number, as
/// the compiler has it, and the type of the object is kept beside it: an <c>as</c> asks the type and not the
/// number, and so does a comparison of two boxes.
/// </para>
/// <para>
/// Not decided, and so the factory's to judge: what C# throws for, an overflow that is checked or a null handed
/// to an <c>int</c>; what it leaves open, an integer made of a number it cannot hold; whether two texts under
/// <c>object</c> are one object; the text of a number, which is the culture's; and a decimal made of a
/// <c>double</c> or a <c>float</c>, and one made of a decimal, whose last digits are each runtime's own (#625).
/// Of such a decimal only that it is no whole number is said, where it is none on any runtime.
/// </para>
/// <para>
/// One overflow that is checked is not seen: of a conversion to or from an enum or a <c>Nullable&lt;T&gt;</c> the
/// operation does not say that it is checked, so <c>checked((byte)(int?)300)</c> is folded to 44, where C# throws. No
/// verdict is wrong for it, since the factory throws too.
/// </para>
/// </remarks>
internal static class Folding
{
    /// <summary>Whether the code says what a value is, and the value: a null too.</summary>
    public static bool IsDecided(IOperation value, out object? result)
    {
        var folded = Fold(value);
        result = folded?.Value;
        return folded is not null;
    }

    /// <summary>The object a value is, where the code says it, and null where it does not.</summary>
    public static Folded? Fold(IOperation value)
    {
        // The left side of a + b + c is a + b: walked in a loop, or a long text ends the compiler with its stack.
        Stack<IBinaryOperation>? outer = null;
        while ((value = Operations.AsCompiled(value)) is IBinaryOperation { ConstantValue.HasValue: false, OperatorMethod: null } binary)
        {
            (outer ??= new Stack<IBinaryOperation>()).Push(binary);
            value = binary.LeftOperand;
        }

        var folded = One(value);
        while (folded is { } left && outer is { Count: > 0 })
        {
            var binary = outer.Pop();
            folded = Fold(binary.RightOperand) is { } right ? Computed(binary, left, right) : null;
        }

        return folded;
    }

    private static Folded? One(IOperation value)
    {
        if (value.ConstantValue.HasValue)
            return value.ConstantValue.Value is { } constant && value.Type is { } said ? new Folded(constant, TypeRules.Underlying(said)) : Folded.Null;

        switch (value)
        {
            case IDefaultValueOperation { Type: { } type }:
                return type.IsReferenceType || TypeRules.IsNullable(type) ? Folded.Null : null;

            // A field to C#, and no constant.
            case IFieldReferenceOperation { Field: { IsStatic: true, Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String }, Type: { } text }:
                return new Folded("", text);

            case IConversionOperation { Conversion.IsUserDefined: false, Type: { } to } conversion:
                return Fold(conversion.Operand) is { } from ? Converted(conversion, from, to) : null;

            case IUnaryOperation { OperatorMethod: null, Type: { } type } unary when Fold(unary.Operand) is { } operand:
                return operand.Value is not { } number ? Folded.Null
                       : operand.IsOpen                ? null
                       :                                 Evaluated(() => Unary(unary, Expression.Constant(number)), type);

            case IInterpolatedStringOperation { Type: { SpecialType: SpecialType.System_String } text } interpolated:
                return Interpolated(interpolated, text);

            case IConditionalOperation { WhenFalse: { } otherwise } choice:
                return Fold(choice.Condition) is { } chosen ? Fold(chosen.Value is true ? choice.WhenTrue : otherwise) : null;

            case ICoalesceOperation { ValueConversion.IsUserDefined: false, Type: { } type } coalesce when Fold(coalesce.Value) is { } first:
                return first.Value is null ? Fold(coalesce.WhenNull) : type.IsValueType ? Made(first, TypeRules.Underlying(type), isChecked: false) : first;

            // What a Nullable<T> of a value says of it. C# throws for the Value of a null.
            case IPropertyReferenceOperation { Property: { ContainingType: var owner } property, Instance: { } instance, Type: { } type } when TypeRules.IsNullable(owner) && Fold(instance) is { } held:
                return property.Name == "HasValue" ? new Folded(held.Value is not null, type) : held.Value is null ? null : held;
            case IInvocationOperation { TargetMethod: { Name: "GetValueOrDefault", ContainingType: var owner }, Instance: { } instance, Type: { } type } call when TypeRules.IsNullable(owner) && Fold(instance) is { } held:
                return held.Value is not null      ? held
                       : call.Arguments.Length > 0 ? Fold(call.Arguments[0].Value)
                       : Clr(type) is { } none     ? Evaluated(() => Expression.Default(none), type)
                       :                             null;

            // new int?(5) is the number in a Nullable<T>, and new int?() a null.
            case IObjectCreationOperation { Type: { } wrapped } made when TypeRules.IsNullable(wrapped):
                return made.Arguments.Length == 0 ? Folded.Null : Fold(made.Arguments[0].Value);

            // new decimal(65.5) is no constant to C#, and says its number all the same.
            case IObjectCreationOperation { Type: { SpecialType: SpecialType.System_Decimal } type, Arguments.Length: > 0 } made:
                return Decimal(made, type);

            default:
                return null;
        }
    }

    private static Folded? Converted(IConversionOperation conversion, Folded from, ITypeSymbol to)
    {
        // A null stays one, and C# throws for one that becomes a value.
        if (from.Value is not { } value || from.Type is not { } type)
            return !to.IsValueType || TypeRules.IsNullable(to) ? Folded.Null : null;

        // In a box, behind an interface or a base class it is the object it was, and so it is out of a box of its own type.
        // An as makes a null of every other object: what a constant is, its type says to the last, so whether it is one is known.
        if (!to.IsValueType || conversion.IsTryCast)
            return IsOne(type, to, conversion.SemanticModel?.Compilation) switch
            {
                true                              => from,
                false when conversion.IsTryCast   => Folded.Null,
                _                                 => null,
            };

        // Out of a box C# takes the type that is in it, and an enum for its number, and no other.
        if (conversion.Operand.Type is { IsValueType: false })
            return SymbolEqualityComparer.Default.Equals(type, TypeRules.Underlying(to)) || (!TypeRules.IsNullable(to) && Clr(to) == value.GetType())
                       ? new Folded(value, TypeRules.Underlying(to), from.IsOpen)
                       : null;

        return Made(from, TypeRules.Underlying(to), conversion.IsChecked);
    }

    // Whether an object of a type is one of another. Of a type parameter, IComparable<T> among them, the code does not say.
    private static bool? IsOne(ITypeSymbol type, ITypeSymbol to, Compilation? compilation)
        => SymbolEqualityComparer.Default.Equals(type, TypeRules.Underlying(to)) ? true
           : compilation is null || IsOpen(to)                                   ? null
           :                                                                       TypeRules.IsA(type, to, compilation);

    private static bool IsOpen(ITypeSymbol type) => type switch
    {
        ITypeParameterSymbol or IDynamicTypeSymbol => true,
        IArrayTypeSymbol array                     => IsOpen(array.ElementType),
        INamedTypeSymbol named                     => named.TypeArguments.Any(IsOpen) || (named.ContainingType is { } outer && IsOpen(outer)),
        _                                          => false,
    };

    private static Folded? Made(Folded from, ITypeSymbol to, bool isChecked)
    {
        if (from.Value is not { } value || Clr(to) is not { } type)
            return null;
        if (type == value.GetType())
            return new Folded(value, to, from.IsOpen);
        if (from.IsOpen)
            return null;
        if (type == typeof(decimal) && value is double or float)
            return OfAFloatingPoint(value, to);

        // The other way round the last digit is the runtime's too, but where there is none to round.
        if (value is decimal exact && (type == typeof(double) || type == typeof(float)))
            return type == typeof(double) ? (Exactly((double)exact, 15) == exact ? new Folded((double)exact, to) : null)
                                          : (Exactly((float)exact, 7) == exact ? new Folded((float)exact, to) : null);

        // An integer of a number it cannot hold is unspecified in C#, and one runtime makes another of it than
        // the next: asked with a check, which throws for exactly those.
        return Evaluated(() => isChecked || (value is double or float && type != typeof(double) && type != typeof(float)) ? Expression.ConvertChecked(Expression.Constant(value), type) : Expression.Convert(Expression.Constant(value), type), to);
    }

    // The decimal of a double or a float. A runtime rounds one to 15 digits or 7, or, from .NET 11 on, writes more of
    // them out: 65.00000000000001 is 65 on the one and none on the other. So nothing is computed with one that has
    // more, and it is said to be a fraction only where it is one however it is rounded.
    private static Folded? OfAFloatingPoint(object value, ITypeSymbol type)
    {
        var (number, digits, near) = value is float narrow ? (narrow, 7, 1e-5) : ((double)value, 15, 1e-13);
        if (Exactly(number, digits) is { } exact)
            return new Folded(exact, type);

        return Math.Abs(number) is > 1e-10 and < 1e15 && Math.Abs(number - Math.Round(number)) > Math.Abs(number) * near ? new Folded(value is float single ? new decimal(single) : new decimal(number), type, isOpen: true) : null;
    }

    // The number to its last digit, where it has no more than so many. Doubling a double is exact, and so is a decimal below 2^50 times 5^15.
    private static decimal? Exactly(double number, int digits)
    {
        var halves = 0;
        for (; halves < digits && Math.Floor(number) != number; halves++)
            number *= 2;
        if (!(Math.Abs(number) < 1e15) || Math.Floor(number) != number)
            return null;

        var (all, scale, most) = ((decimal)(long)number, 1m, 1m);
        for (var i = 0; i < halves; i++) (all, scale) = (all * 5, scale * 10);
        for (var i = 0; i < digits; i++) most *= 10;
        return Math.Abs(all) < most ? all / scale : null;
    }

    private static Folded? Decimal(IObjectCreationOperation made, ITypeSymbol type)
    {
        // In the order they are written, which is the parameters': C# takes a name out of its position in no expression tree (CS9307).
        var arguments = new object[made.Arguments.Length];
        for (var i = 0; i < arguments.Length; i++)
            if (Fold(made.Arguments[i].Value) is { Value: { } part, IsOpen: false })
                arguments[i] = part;
            else
                return null;

        if (arguments.Length == 1 && arguments[0] is double or float)
            return OfAFloatingPoint(arguments[0], type);

        return typeof(decimal).GetConstructor([.. arguments.Select(argument => argument.GetType())]) is { } constructor
                   ? Evaluated(() => Expression.New(constructor, arguments.Select(Expression.Constant)), type)
                   : null;
    }

    private static Expression Unary(IUnaryOperation unary, Expression operand) => unary.OperatorKind switch
    {
        UnaryOperatorKind.Minus           => unary.IsChecked ? Expression.NegateChecked(operand) : Expression.Negate(operand),
        UnaryOperatorKind.BitwiseNegation => Expression.OnesComplement(operand),
        UnaryOperatorKind.Not             => Expression.Not(operand),
        _                                 => throw new InvalidOperationException(),
    };

    private static Folded? Computed(IBinaryOperation binary, Folded left, Folded right)
    {
        if (binary.Type is not { } type)
            return null;
        if (binary is { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String })
            return Text(left) is { } one && Text(right) is { } other ? new Folded(one + other, type) : null;

        if (binary.OperatorKind is BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals && AreOne(binary, left, right) is var same && (same is not null || IsAReference(binary)))
            return same is null ? null : new Folded(same == (binary.OperatorKind == BinaryOperatorKind.Equals), type);

        if (left.IsOpen || right.IsOpen)
            return null;

        return Evaluated(() => Expression.MakeBinary((binary.OperatorKind, binary.IsChecked) switch
        {
            (BinaryOperatorKind.Add, false)            => ExpressionType.Add,
            (BinaryOperatorKind.Add, true)             => ExpressionType.AddChecked,
            (BinaryOperatorKind.Subtract, false)       => ExpressionType.Subtract,
            (BinaryOperatorKind.Subtract, true)        => ExpressionType.SubtractChecked,
            (BinaryOperatorKind.Multiply, false)       => ExpressionType.Multiply,
            (BinaryOperatorKind.Multiply, true)        => ExpressionType.MultiplyChecked,
            (BinaryOperatorKind.Divide, _)             => ExpressionType.Divide,
            (BinaryOperatorKind.Remainder, _)          => ExpressionType.Modulo,
            (BinaryOperatorKind.LeftShift, _)          => ExpressionType.LeftShift,
            (BinaryOperatorKind.RightShift, _)         => ExpressionType.RightShift,
            (BinaryOperatorKind.And, _)                => ExpressionType.And,
            (BinaryOperatorKind.Or, _)                 => ExpressionType.Or,
            (BinaryOperatorKind.ExclusiveOr, _)        => ExpressionType.ExclusiveOr,
            (BinaryOperatorKind.ConditionalAnd, _)     => ExpressionType.AndAlso,
            (BinaryOperatorKind.ConditionalOr, _)      => ExpressionType.OrElse,
            (BinaryOperatorKind.Equals, _)             => ExpressionType.Equal,
            (BinaryOperatorKind.NotEquals, _)          => ExpressionType.NotEqual,
            (BinaryOperatorKind.LessThan, _)           => ExpressionType.LessThan,
            (BinaryOperatorKind.LessThanOrEqual, _)    => ExpressionType.LessThanOrEqual,
            (BinaryOperatorKind.GreaterThan, _)        => ExpressionType.GreaterThan,
            (BinaryOperatorKind.GreaterThanOrEqual, _) => ExpressionType.GreaterThanOrEqual,
            _                                          => throw new InvalidOperationException(),
        }, Operand(binary.LeftOperand, left), Operand(binary.RightOperand, right)), type);
    }

    // An operand as it is typed, so that a null among numbers is what the tree makes of one: false and null is false.
    private static Expression Operand(IOperation operand, Folded folded)
        => operand.Type is { } type && TypeRules.IsNullable(type) && Clr(TypeRules.Underlying(type)) is { } number
               ? Expression.Constant(folded.Value, typeof(Nullable<>).MakeGenericType(number))
               : Expression.Constant(folded.Value ?? throw new InvalidOperationException());

    // Whether == is true of two that are no two numbers, and null where they are, or the code does not say. A null is one with
    // a null alone. Two texts are compared as texts where both are typed so. Under object C# compares two references: of
    // two values each has a box of its own, and of two texts only the runtime knows whether they are one object.
    private static bool? AreOne(IBinaryOperation binary, Folded left, Folded right)
    {
        if (left.Value is null || right.Value is null)
            return left.Value is null && right.Value is null;
        if (!IsAReference(binary))
            return null;
        if (binary is { LeftOperand.Type.SpecialType: SpecialType.System_String, RightOperand.Type.SpecialType: SpecialType.System_String })
            return left.Value.Equals(right.Value);

        return left.Value is string && right.Value is string ? null : false;
    }

    private static bool IsAReference(IBinaryOperation binary) => binary is { LeftOperand.Type.IsReferenceType: true, RightOperand.Type.IsReferenceType: true };

    // A text of texts and characters, in which a null is nothing.
    private static string? Text(Folded part) => part.Value switch
    {
        null           => "",
        string text    => text,
        char character => character.ToString(),
        _              => null,
    };

    private static Folded? Interpolated(IInterpolatedStringOperation interpolated, ITypeSymbol type)
    {
        var text = new System.Text.StringBuilder();
        foreach (var part in interpolated.Parts)
            switch (part)
            {
                case IInterpolatedStringTextOperation literal when Fold(literal.Text) is { } said && Text(said) is { } between:
                    text.Append(between);
                    break;

                // No format says anything to a text or to a character.
                case IInterpolationOperation hole when Fold(hole.Expression) is { } held && Text(held) is { } inside:
                    var width = hole.Alignment?.ConstantValue is { HasValue: true, Value: int stated } ? stated : 0;
                    text.Append(width < 0 ? inside.PadRight(-width) : inside.PadLeft(width));
                    break;

                default:
                    return null;
            }

        return new Folded(text.ToString(), type);
    }

    private static Folded? Evaluated(Func<Expression> expression, ITypeSymbol type)
    {
        try
        {
            return Expression.Lambda<Func<object>>(Expression.Convert(expression(), typeof(object))).Compile()() is { } result ? new Folded(result, TypeRules.Underlying(type)) : Folded.Null;
        }
        // C# throws too, or the tree has no such operator, as of an enum over a byte.
        catch (Exception e) when (e is ArithmeticException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    // The runtime type a constant of a type has: of an enum its number's.
    private static Type? Clr(ITypeSymbol type) => (type is INamedTypeSymbol { EnumUnderlyingType: { } number } ? number.SpecialType : type.SpecialType) switch
    {
        SpecialType.System_Boolean => typeof(bool),
        SpecialType.System_Char    => typeof(char),
        SpecialType.System_SByte   => typeof(sbyte),
        SpecialType.System_Byte    => typeof(byte),
        SpecialType.System_Int16   => typeof(short),
        SpecialType.System_UInt16  => typeof(ushort),
        SpecialType.System_Int32   => typeof(int),
        SpecialType.System_UInt32  => typeof(uint),
        SpecialType.System_Int64   => typeof(long),
        SpecialType.System_UInt64  => typeof(ulong),
        SpecialType.System_Single  => typeof(float),
        SpecialType.System_Double  => typeof(double),
        SpecialType.System_Decimal => typeof(decimal),
        _                          => null,
    };
}

/// <summary>An object the code decides: a null, or a constant, an enum as its number, with the type C# has it of.</summary>
/// <param name="value">The constant, or null.</param>
/// <param name="type">The type of the object, never a <c>Nullable&lt;T&gt;</c>; null of a null.</param>
/// <param name="isOpen">Whether its last digits are the runtime's, so that nothing is computed with it.</param>
internal readonly struct Folded(object? value, ITypeSymbol? type, bool isOpen = false)
{
    public static readonly Folded Null = new(null, null);

    public object? Value => value;
    public ITypeSymbol? Type => type;
    public bool IsOpen => isOpen;
}
