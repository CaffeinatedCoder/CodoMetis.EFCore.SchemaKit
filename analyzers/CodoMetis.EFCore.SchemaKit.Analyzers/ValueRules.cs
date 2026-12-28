using System.Collections.Generic;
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
        value = Chosen(value);
        return Folding.Fold(value) is { } constant ? (constant.Type, constant.Value is null) : Written(value);
    }

    // The value, or the side of a ?: whose condition the code decides, which the compiler takes out where it calls
    // the condition a constant, and does not with the marker in it.
    private static IOperation Chosen(IOperation value)
    {
        while ((value = Operations.AsCompiled(value)) is IConditionalOperation { WhenFalse: { } otherwise } choice && Folding.IsDecided(choice.Condition, out var chosen))
            value = chosen is true ? choice.WhenTrue : otherwise;

        return value;
    }

    private static (ITypeSymbol? Type, bool CanBeNull) Written(IOperation value)
    {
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
                return Of(coalesce.Value) is { CanBeNull: false } decided ? (OfAValueType(value.Type) ?? decided.Type, false) : (Either(value, coalesce.Value, coalesce.WhenNull), Of(coalesce.WhenNull).CanBeNull);
            case IConditionalOperation { WhenFalse: { } otherwise } choice:
                return (Either(value, choice.WhenTrue, otherwise), Of(choice.WhenTrue).CanBeNull || Of(otherwise).CanBeNull);

            default:
                return OfType(value.Type);
        }
    }

    /// <summary>What <see cref="Of" /> says of each value one can be, and of any other value the one.</summary>
    public static IEnumerable<(ITypeSymbol? Type, bool CanBeNull)> Choices(IOperation value) => (value = Chosen(value)) switch
    {
        _ when Folding.IsDecided(value, out _) => [Of(value)],
        IConversionOperation { Conversion.IsUserDefined: false, IsTryCast: false, Type.IsReferenceType: true } box when Chosen(box.Operand) is IConditionalOperation or ICoalesceOperation or IConversionOperation => Choices(box.Operand),
        IConditionalOperation { WhenFalse: { } otherwise } choice => Choices(choice.WhenTrue).Concat(Choices(otherwise)),

        // An operator on the left side makes one type of both.
        ICoalesceOperation { ValueConversion.IsUserDefined: true } => [Of(value)],

        // Both sides are made the type of the whole where that is a value type: v ?? 0.1 is a double, whichever it is (#772).
        ICoalesceOperation coalesce when OfAValueType(coalesce.Type) is not null => [Of(value)],

        // The left side of a ?? is what it is where it is no null, and the whole where it cannot be one.
        ICoalesceOperation coalesce when Of(coalesce.Value).CanBeNull => Choices(coalesce.Value).Select(left => (left.Type, false)).Concat(Choices(coalesce.WhenNull)),
        ICoalesceOperation coalesce => Choices(coalesce.Value),
        _ => [Of(value)],
    };

    /// <summary>The constants a value can be: of both sides of a <c>?:</c>, in a box, and of any other value the one it is; null for one that is none.</summary>
    public static IEnumerable<object?> Constants(IOperation value) => (value = Chosen(value)) switch
    {
        _ when Folding.IsDecided(value, out var constant) => [constant],
        IConversionOperation { Conversion.IsUserDefined: false, IsTryCast: false, Type.IsReferenceType: true } box when Chosen(box.Operand) is IConditionalOperation or IConversionOperation => Constants(box.Operand),
        IConditionalOperation { WhenFalse: { } otherwise } choice => Constants(choice.WhenTrue).Concat(Constants(otherwise)),
        _ => [null],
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
        // Said on a type that promises a value too, it says what the operator does with a null all the same.
        if (said.Contains("NotNullIfNotNullAttribute"))
            return canBeNull;

        var isAValue = said.Contains("NotNullAttribute")
                       || (made.ReturnType.IsReferenceType && made.ReturnNullableAnnotation == NullableAnnotation.NotAnnotated && !said.Contains("MaybeNullAttribute"));
        return !isAValue || (canBeNull && made.Parameters[0].NullableAnnotation != NullableAnnotation.Annotated);
    }

    // Whether C# lifts an operator over the Nullable<T> it is handed: a null stays one, and the operator is not asked.
    private static bool IsLifted(IMethodSymbol made, ITypeSymbol? from)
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

    /// <summary>Whether an <c>as</c> is no question: to object, an interface or a class what is cast already is, and to its own <c>Nullable&lt;T&gt;</c>.</summary>
    private static bool IsAlwaysTaken(IConversionOperation cast)
        => cast is { Operand: { Type: { } from } operand, Type: { } to, SemanticModel.Compilation: { } compilation }
           && (TypeRules.IsA(from, to, compilation) || (Of(operand).Type is { } held && (TypeRules.IsA(held, to, compilation) || SymbolEqualityComparer.Default.Equals(held, TypeRules.Underlying(to)))));

    /// <summary>The null literal, a constant that is null, and <c>default</c> of a reference type or of a <c>Nullable&lt;T&gt;</c>, under the conversions around them.</summary>
    /// <remarks>What an operator of the consumer's own makes of a null is its own to say (#743), and <see cref="Of" /> reads its signature.</remarks>
    public static bool IsDecidedNull(IOperation value) => Folding.IsDecided(value, out var constant) && constant is null;

    /// <summary>The constant a value is, as <see cref="Folding" /> reads it. Null for a value that is none, and for a null.</summary>
    public static object? Constant(IOperation value) => Folding.IsDecided(value, out var constant) ? constant : null;

    private static ITypeSymbol? OfAValueType(ITypeSymbol? type) => type is { IsValueType: true } ? OfType(type).Type : null;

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
