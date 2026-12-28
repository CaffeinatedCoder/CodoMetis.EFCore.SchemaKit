using System;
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
/// The factory takes the marker out and evaluates what is left as an expression tree, and so does this,
/// a node at a time: the tree's own arithmetic is the oracle's, and no second table of it is kept here.
/// An enum is its number, as the compiler has it. What has no answer in C#, an overflow that is
/// checked or a null handed to an <c>int</c>, is not decided, and neither is what C# leaves open: an
/// integer made of a number it cannot hold, and the text of a number, which is the culture's.
/// </remarks>
internal static class Folding
{
    /// <summary>Whether the code says what a value is, and the value: a null too.</summary>
    public static bool IsDecided(IOperation value, out object? result)
    {
        value = Operations.AsCompiled(value);
        if (value.ConstantValue.HasValue)
        {
            result = value.ConstantValue.Value;
            return true;
        }

        result = null;
        switch (value)
        {
            case IDefaultValueOperation { Type: { } type }:
                return type.IsReferenceType || TypeRules.IsNullable(type);

            case IConversionOperation { Conversion.IsUserDefined: false, Type: { } to } conversion:
                return IsDecided(conversion.Operand, out var from) && IsConverted(conversion, from, to, out result);

            case IUnaryOperation { OperatorMethod: null } unary when IsDecided(unary.Operand, out var operand):
                return operand is null || IsEvaluated(() => Unary(unary, Expression.Constant(operand)), out result);

            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String } text:
                return IsText([text.LeftOperand, text.RightOperand], out result);

            case IBinaryOperation { OperatorMethod: null } binary when IsDecided(binary.LeftOperand, out var left) && IsDecided(binary.RightOperand, out var right):
                return left is not null && right is not null && IsEvaluated(() => Binary(binary, Expression.Constant(left), Expression.Constant(right)), out result);

            case IInterpolatedStringOperation { Type.SpecialType: SpecialType.System_String } text when text.Parts.All(part => part is IInterpolatedStringTextOperation or IInterpolationOperation { Alignment: null, FormatString: null }):
                return IsText([.. text.Parts.Select(part => part is IInterpolationOperation hole ? hole.Expression : ((IInterpolatedStringTextOperation)part).Text)], out result);

            case IConditionalOperation { WhenFalse: { } otherwise } choice:
                return IsDecided(choice.Condition, out var chosen) && IsDecided(chosen is true ? choice.WhenTrue : otherwise, out result);

            case ICoalesceOperation { ValueConversion.IsUserDefined: false, Type: { } type } coalesce when IsDecided(coalesce.Value, out var first):
                return first is null ? IsDecided(coalesce.WhenNull, out result) : IsMade(first, TypeRules.Underlying(type), isChecked: false, out result);

            // new int?(5) is the number in a Nullable<T>, and new int?() a null.
            case IObjectCreationOperation { Type: { } wrapped } made when TypeRules.IsNullable(wrapped):
                return made.Arguments.Length == 0 || IsDecided(made.Arguments[0].Value, out result);

            // new decimal(65.5) is no constant to C#, and says its number all the same. A runtime rounds a double to
            // 15 digits or, from .NET 11 on, to more, which is what the lambda is then translated on.
            case IObjectCreationOperation { Type.SpecialType: SpecialType.System_Decimal, Arguments.Length: > 0 } made:
            {
                var arguments = new object[made.Arguments.Length];
                foreach (var argument in made.Arguments)
                    if (argument.Parameter is { Ordinal: var at } && IsDecided(argument.Value, out var part) && part is not null)
                        arguments[at] = part;
                    else
                        return false;

                return typeof(decimal).GetConstructor([.. arguments.Select(argument => argument.GetType())]) is { } constructor
                       && IsEvaluated(() => Expression.New(constructor, arguments.Select(Expression.Constant)), out result);
            }

            default:
                return false;
        }
    }

    private static bool IsConverted(IConversionOperation conversion, object? value, ITypeSymbol to, out object? result)
    {
        result = value;

        // A null stays one, and C# throws for one that becomes a value.
        if (value is null)
            return !to.IsValueType || TypeRules.IsNullable(to);

        // In a box, behind an interface or a base class it is the object it was; what an as makes a null of is not asked.
        if (!to.IsValueType)
            return to.TypeKind != TypeKind.TypeParameter && (!conversion.IsTryCast || ValueRules.IsAlwaysTaken(conversion));

        // Out of a box C# takes the type that is in it and no other.
        if (conversion.Operand.Type is { IsValueType: false })
            return Clr(TypeRules.Underlying(to)) == value.GetType();

        return IsMade(value, TypeRules.Underlying(to), conversion.IsChecked, out result);
    }

    private static bool IsMade(object value, ITypeSymbol to, bool isChecked, out object? result)
    {
        result = value;
        if (Clr(to) is not { } type)
            return !to.IsValueType;
        if (type == value.GetType())
            return true;

        // An integer of a number it cannot hold is unspecified in C#, and one runtime makes another of it than
        // the next: asked with a check, which throws for exactly those.
        return IsEvaluated(() => isChecked || (value is double or float && type != typeof(double) && type != typeof(float)) ? Expression.ConvertChecked(Expression.Constant(value), type) : Expression.Convert(Expression.Constant(value), type), out result);
    }

    private static Expression Unary(IUnaryOperation unary, Expression operand) => unary.OperatorKind switch
    {
        UnaryOperatorKind.Plus            => operand,
        UnaryOperatorKind.Minus           => unary.IsChecked ? Expression.NegateChecked(operand) : Expression.Negate(operand),
        UnaryOperatorKind.BitwiseNegation => Expression.OnesComplement(operand),
        UnaryOperatorKind.Not             => Expression.Not(operand),
        _                                 => throw new InvalidOperationException(),
    };

    private static Expression Binary(IBinaryOperation binary, Expression left, Expression right)
        => Expression.MakeBinary((binary.OperatorKind, binary.IsChecked) switch
        {
            (BinaryOperatorKind.Add, false)           => ExpressionType.Add,
            (BinaryOperatorKind.Add, true)            => ExpressionType.AddChecked,
            (BinaryOperatorKind.Subtract, false)      => ExpressionType.Subtract,
            (BinaryOperatorKind.Subtract, true)       => ExpressionType.SubtractChecked,
            (BinaryOperatorKind.Multiply, false)      => ExpressionType.Multiply,
            (BinaryOperatorKind.Multiply, true)       => ExpressionType.MultiplyChecked,
            (BinaryOperatorKind.Divide, _)            => ExpressionType.Divide,
            (BinaryOperatorKind.Remainder, _)         => ExpressionType.Modulo,
            (BinaryOperatorKind.LeftShift, _)         => ExpressionType.LeftShift,
            (BinaryOperatorKind.RightShift, _)        => ExpressionType.RightShift,
            (BinaryOperatorKind.And, _)               => ExpressionType.And,
            (BinaryOperatorKind.Or, _)                => ExpressionType.Or,
            (BinaryOperatorKind.ExclusiveOr, _)       => ExpressionType.ExclusiveOr,
            (BinaryOperatorKind.ConditionalAnd, _)    => ExpressionType.AndAlso,
            (BinaryOperatorKind.ConditionalOr, _)     => ExpressionType.OrElse,
            (BinaryOperatorKind.Equals, _)            => ExpressionType.Equal,
            (BinaryOperatorKind.NotEquals, _)         => ExpressionType.NotEqual,
            (BinaryOperatorKind.LessThan, _)          => ExpressionType.LessThan,
            (BinaryOperatorKind.LessThanOrEqual, _)   => ExpressionType.LessThanOrEqual,
            (BinaryOperatorKind.GreaterThan, _)       => ExpressionType.GreaterThan,
            (BinaryOperatorKind.GreaterThanOrEqual, _) => ExpressionType.GreaterThanOrEqual,
            _                                         => throw new InvalidOperationException(),
        }, left, right);

    // A text of texts and characters, in which a null is nothing.
    private static bool IsText(IOperation[] parts, out object? result)
    {
        var texts = new object?[parts.Length];
        result = null;
        for (var i = 0; i < parts.Length; i++)
            if (!IsDecided(parts[i], out texts[i]) || texts[i] is not (null or string or char))
                return false;

        result = string.Concat(texts);
        return true;
    }

    private static bool IsEvaluated(Func<Expression> expression, out object? result)
    {
        result = null;
        try
        {
            result = Expression.Lambda<Func<object>>(Expression.Convert(expression(), typeof(object))).Compile()();
            return true;
        }
        // C# throws too, or the tree has no such operator, as of an enum over a byte.
        catch (Exception e) when (e is ArithmeticException or ArgumentException or InvalidOperationException)
        {
            return false;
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
