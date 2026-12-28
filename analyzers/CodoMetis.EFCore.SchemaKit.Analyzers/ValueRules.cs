using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// What the code says of a value: a part of a lambda that reads nothing from the entity (#602).
/// </summary>
/// <remarks>
/// The translator never sees how a value was written. The compiler folds a constant, and a
/// declaration reads what a lambda captured before it is translated (<c>UnboundLambda</c>), so
/// <c>(int)Kind.Final</c> is the number 1 there and no enum. A value is therefore judged by the
/// type it has as it is written, and only what leaves the object the same is looked through: a
/// box, a cast to an interface or a base class, and the way into a <c>Nullable&lt;T&gt;</c>. What a
/// variable of <c>object</c>, an interface or a type parameter holds, and whether one that can
/// hold null does, the code does not say, and the translator answers when the lambda is run.
/// A conversion that is an operator of the consumer's own runs before the translator sees the value,
/// so the value is what the operator makes and not what it was written as (#743): the operator says
/// the type, and whether it can hand out a null by its signature.
/// </remarks>
internal static class ValueRules
{
    /// <summary>The type of the object a value is, without its <c>Nullable&lt;T&gt;</c>, where the code says it, and whether the value can be null.</summary>
    public static (ITypeSymbol? Type, bool CanBeNull) Of(IOperation value)
    {
        value = Operations.Marked(value);
        if (value.ConstantValue is { HasValue: true, Value: var constant })
            return constant is null ? (null, true) : (OfType(value.Type).Type, false);

        switch (value)
        {
            // An interpolated string is a text, or the FormattableString C# makes where one is asked for.
            case IConversionOperation { Operand: IInterpolatedStringOperation, Type: { } asked } when asked.Name is "FormattableString" or "IFormattable":
                return (value.SemanticModel?.Compilation.GetTypeByMetadataName("System.FormattableString"), false);

            // An operator of the consumer's own makes what it says it returns.
            case IConversionOperation { Conversion: { IsUserDefined: true, MethodSymbol: { } made }, Operand: { Type: { } from } operand, Type: { } to }:
                return (OfType(to).Type, MakesANull(made, operand, from, Of(operand).CanBeNull));

            case IConversionOperation { Conversion.IsUserDefined: false, Type: { } to } conversion:
            {
                if (to.TypeKind == TypeKind.TypeParameter || (to.IsValueType && !TypeRules.IsNullable(to)))
                    return OfType(to);

                var (type, canBeNull) = Of(conversion.Operand);
                return (to.IsReferenceType ? type ?? OfType(to).Type : OfType(to).Type, canBeNull || (conversion.IsTryCast && !IsAlwaysTaken(conversion)));
            }

            case IDefaultValueOperation { Type: { } type }:
                return type.IsReferenceType || TypeRules.IsNullable(type) ? (null, true) : OfType(type);

            // new int?(5) is the number in a Nullable<T>, and new int?() a null.
            case IObjectCreationOperation { Type: { } wrapped } made when TypeRules.IsNullable(wrapped):
                return made.Arguments.Length == 0 ? (null, true) : (TypeRules.Underlying(wrapped), false);

            // A text joined to anything is a text, also to a null (#644).
            case IObjectCreationOperation or IArrayCreationOperation or IAnonymousObjectCreationOperation or IInterpolatedStringOperation
                or IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, OperatorMethod: null, Type.SpecialType: SpecialType.System_String }
                or ITypeOfOperation or IDelegateCreationOperation
                or IFieldReferenceOperation { Field: { IsStatic: true, Name: nameof(string.Empty), ContainingType.SpecialType: SpecialType.System_String } }:
                return (value.Type, false);

            // One of two values: a ?? is null where its right side is.
            case ICoalesceOperation { ValueConversion: { IsUserDefined: true, MethodSymbol: { } made }, Value.Type: { } from } coalesce:
                return (OfType(value.Type).Type, MakesANull(made, coalesce.Value, TypeRules.Underlying(from), false) || (Of(coalesce.Value).CanBeNull && Of(coalesce.WhenNull).CanBeNull));
            case ICoalesceOperation coalesce:
                return Of(coalesce.Value) is { CanBeNull: false } decided ? decided : (Either(value, coalesce.Value, coalesce.WhenNull), Of(coalesce.WhenNull).CanBeNull);
            case IConditionalOperation { WhenFalse: { } otherwise } choice:
                return (Either(value, choice.WhenTrue, otherwise), Of(choice.WhenTrue).CanBeNull || Of(otherwise).CanBeNull);

            default:
                return OfType(value.Type);
        }
    }

    /// <summary>What <see cref="Of" /> says of each value one can be, and of any other value the one.</summary>
    public static IEnumerable<(ITypeSymbol? Type, bool CanBeNull)> Choices(IOperation value) => (value = Operations.Marked(value)) switch
    {
        { ConstantValue.HasValue: true } => [Of(value)],
        IConversionOperation { Conversion.IsUserDefined: false, IsTryCast: false, Type.IsReferenceType: true } box when Operations.Marked(box.Operand) is IConditionalOperation or ICoalesceOperation or IConversionOperation => Choices(box.Operand),
        IConditionalOperation { WhenFalse: { } otherwise } choice => Choices(choice.WhenTrue).Concat(Choices(otherwise)),

        // An operator on the left side makes one type of both.
        ICoalesceOperation { ValueConversion.IsUserDefined: true } => [Of(value)],

        // The left side of a ?? is what it is where it is no null, and the whole where it cannot be one.
        ICoalesceOperation coalesce when Of(coalesce.Value).CanBeNull => Choices(coalesce.Value).Select(left => (left.Type, false)).Concat(Choices(coalesce.WhenNull)),
        ICoalesceOperation coalesce => Choices(coalesce.Value),
        _ => [Of(value)],
    };

    /// <summary>The constants a value can be: of both sides of a <c>?:</c>, in a box, and of any other value the one it is; null for one that is none.</summary>
    public static IEnumerable<object?> Constants(IOperation value) => (value = Operations.Marked(value)) switch
    {
        { ConstantValue.HasValue: true } => [Constant(value)],
        IConversionOperation { Conversion.IsUserDefined: false, IsTryCast: false, Type.IsReferenceType: true } box when Operations.Marked(box.Operand) is IConditionalOperation or IConversionOperation => Constants(box.Operand),
        IConditionalOperation { WhenFalse: { } otherwise } choice => Constants(choice.WhenTrue).Concat(Constants(otherwise)),
        _ => [Constant(value)],
    };

    // Whether an operator can hand out a null, by its signature. It promises a value where its return type
    // cannot be null, and only for an argument its parameter takes: Made(string s) says nothing of a null.
    // Written without annotations it says nothing at all. Over Nullable<T> C# lifts it, and a null stays one.
    // Of a struct every type has a default, which no constructor made: string(Slug s) => s._v hands out a null
    // for it against its signature, so only a constant is known to be a value the operator was written for.
    private static bool MakesANull(IMethodSymbol made, IOperation operand, ITypeSymbol from, bool canBeNull)
    {
        if (canBeNull && IsLifted(made, from))
            return true;
        if (made.ReturnType.IsValueType && !TypeRules.IsNullable(made.ReturnType))
            return false;
        if (made.Parameters[0].Type.IsValueType && Constant(operand) is null)
            return true;

        var said = made.GetReturnTypeAttributes().Select(attribute => attribute.AttributeClass)
            .Where(attribute => attribute?.ContainingNamespace?.ToDisplayString() == "System.Diagnostics.CodeAnalysis").Select(attribute => attribute!.Name).ToList();
        if (!canBeNull && said.Contains("NotNullIfNotNullAttribute"))
            return false;

        var isAValue = said.Contains("NotNullAttribute")
                       || (made.ReturnType.IsReferenceType && made.ReturnNullableAnnotation == NullableAnnotation.NotAnnotated && !said.Contains("MaybeNullAttribute"));
        return !isAValue || (canBeNull && made.Parameters[0].NullableAnnotation != NullableAnnotation.Annotated);
    }

    /// <summary>Whether C# lifts an operator over the <c>Nullable&lt;T&gt;</c> it is handed: a null stays one, and the operator is not asked.</summary>
    public static bool IsLifted(IMethodSymbol made, ITypeSymbol? from)
        => TypeRules.IsNullable(from) && made.Parameters[0].Type is { IsValueType: true } taken && !TypeRules.IsNullable(taken);

    /// <summary>Whether an operator of the consumer's own makes the value or a part of it: it may hand out a type derived from the one it says.</summary>
    public static bool IsMadeByAnOperator(IOperation value)
        => value is IConversionOperation { Conversion.IsUserDefined: true } or ICoalesceOperation { ValueConversion.IsUserDefined: true } || value.ChildOperations.Any(IsMadeByAnOperator);

    // The type of one of two values: the type of the two together, and under object the one both have.
    private static ITypeSymbol? Either(IOperation whole, IOperation one, IOperation other)
        => OfType(whole.Type).Type
           ?? (IsDecidedNull(one) ? Of(other).Type
               : IsDecidedNull(other) || SymbolEqualityComparer.Default.Equals(Of(one).Type, Of(other).Type) ? Of(one).Type
               : null);

    // Whether an as is no question: to object, an interface or a class what is cast already is.
    private static bool IsAlwaysTaken(IConversionOperation cast)
        => cast is { Operand: { Type: { } from } operand, Type: { } to, SemanticModel.Compilation: { } compilation }
           && (TypeRules.IsA(from, to, compilation) || (Of(operand).Type is { } held && TypeRules.IsA(held, to, compilation)));

    /// <summary>The null literal, a constant that is null, and <c>default</c> of a reference type or of a <c>Nullable&lt;T&gt;</c>, under the conversions around them.</summary>
    /// <remarks>What an operator of the consumer's own makes of a null is its own to say (#743), and <see cref="Of" /> reads its signature.</remarks>
    public static bool IsDecidedNull(IOperation value)
    {
        var core = Operations.AsCompiled(value);
        while (core is IConversionOperation conversion)
        {
            if (conversion.Conversion.IsUserDefined)
                return false;

            core = Operations.AsCompiled(conversion.Operand);
        }

        return core.ConstantValue is { HasValue: true, Value: null }
               || core is IObjectCreationOperation { Type: { } wrapped, Arguments.Length: 0 } && TypeRules.IsNullable(wrapped)
               || (core is IDefaultValueOperation { Type: { } type } && (type.IsReferenceType || TypeRules.IsNullable(type)));
    }

    /// <summary>
    /// The constant a value is, also where a <c>Nullable&lt;T&gt;</c> is made of it, as of the number
    /// a nullable property is compared with: C# has no constant of such a type. Null for a value
    /// that is none, and for a null.
    /// </summary>
    public static object? Constant(IOperation value)
        => (value = Operations.Marked(value)).ConstantValue is { HasValue: true, Value: var constant } ? constant
         : value is IConversionOperation { Conversion: { IsImplicit: true, IsUserDefined: false }, Type: { } to } conversion && TypeRules.IsNullable(to) && Constant(conversion.Operand) is { } inner
             ? As(inner, TypeRules.Underlying(to))

         // In a box it is the constant it was: (object)65.5m.
         : value is IConversionOperation { Conversion: { IsUserDefined: false }, Type: { IsReferenceType: true } } box && (!box.IsTryCast || IsAlwaysTaken(box)) ? Constant(box.Operand)
         : value is IObjectCreationOperation { Type.SpecialType: SpecialType.System_Decimal } made ? Decimal(made)
         : value is IObjectCreationOperation { Type: { } wrapped, Arguments.Length: 1 } nullable && TypeRules.IsNullable(wrapped) ? Constant(nullable.Arguments[0].Value)
         : null;

    // new decimal(65.5) is no constant to C#, and says its number all the same. A runtime rounds a double to
    // 15 digits or, from .NET 11 on, to more, which is what the lambda is then translated on.
    private static object? Decimal(IObjectCreationOperation made)
    {
        var arguments = made.Arguments.OrderBy(argument => argument.Parameter?.Ordinal).Select(argument => Constant(argument.Value)).ToList();
        try
        {
            return arguments switch
            {
                { Count: 1 } when arguments[0] is double wide  => new decimal(wide),
                { Count: 1 } when arguments[0] is float narrow => new decimal(narrow),
                { Count: 1 } when arguments[0] is { } whole && TypeRules.IsNumber(whole) => Convert.ToDecimal(whole, CultureInfo.InvariantCulture),
                { Count: 5 } when arguments[0] is int low && arguments[1] is int middle && arguments[2] is int high && arguments[3] is bool negative && arguments[4] is byte scale
                    => new decimal(low, middle, high, negative, scale),
                _ => null,
            };
        }
        catch (Exception e) when (e is OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    // An implicit conversion keeps the number, and its type is what a rule reads beside it.
    private static object As(object constant, ITypeSymbol type)
        => type.SpecialType switch
        {
            SpecialType.System_Int32  => Convert.ToInt32(constant, CultureInfo.InvariantCulture),
            SpecialType.System_UInt32 => Convert.ToUInt32(constant, CultureInfo.InvariantCulture),
            SpecialType.System_Int64  => Convert.ToInt64(constant, CultureInfo.InvariantCulture),
            SpecialType.System_UInt64 => Convert.ToUInt64(constant, CultureInfo.InvariantCulture),
            _                         => constant,
        };

    private static (ITypeSymbol? Type, bool CanBeNull) OfType(ITypeSymbol? type)
    {
        if (type is null)
            return (null, true);

        var underlying = TypeRules.Underlying(type);
        var said = underlying.TypeKind is not (TypeKind.TypeParameter or TypeKind.Interface)
                   && underlying.SpecialType is not (SpecialType.System_Object or SpecialType.System_ValueType);

        return (said ? underlying : null, !type.IsValueType || TypeRules.IsNullable(type));
    }
}
