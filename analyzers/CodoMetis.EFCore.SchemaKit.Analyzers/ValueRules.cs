using System;
using System.Globalization;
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
/// </remarks>
internal static class ValueRules
{
    /// <summary>The type of the object a value is, without its <c>Nullable&lt;T&gt;</c>, where the code says it, and whether the value can be null.</summary>
    public static (ITypeSymbol? Type, bool CanBeNull) Of(IOperation value)
    {
        if (value.ConstantValue is { HasValue: true, Value: var constant })
            return constant is null ? (null, true) : (OfType(value.Type).Type, false);

        switch (value)
        {
            // An operator of the consumer's own makes what it says it returns.
            case IConversionOperation { Conversion.IsUserDefined: false, Type: { } to } conversion:
            {
                if (to.TypeKind == TypeKind.TypeParameter || (to.IsValueType && !TypeRules.IsNullable(to)))
                    return OfType(to);

                var (type, canBeNull) = Of(conversion.Operand);
                return (to.IsReferenceType ? type ?? OfType(to).Type : OfType(to).Type, canBeNull || conversion.IsTryCast);
            }

            case IDefaultValueOperation { Type: { } type }:
                return type.IsReferenceType || TypeRules.IsNullable(type) ? (null, true) : OfType(type);

            case IObjectCreationOperation or IArrayCreationOperation:
                return (value.Type, false);

            default:
                return OfType(value.Type);
        }
    }

    /// <summary>The null literal, a constant that is null, and <c>default</c> of a reference type or of a <c>Nullable&lt;T&gt;</c>, under the conversions around them.</summary>
    public static bool IsDecidedNull(IOperation value)
    {
        var core = Operations.Unconverted(value);
        return core.ConstantValue is { HasValue: true, Value: null }
               || (core is IDefaultValueOperation { Type: { } type } && (type.IsReferenceType || TypeRules.IsNullable(type)));
    }

    /// <summary>
    /// The constant a value is, also where a <c>Nullable&lt;T&gt;</c> is made of it, as of the number
    /// a nullable property is compared with: C# has no constant of such a type. Null for a value
    /// that is none, and for a null.
    /// </summary>
    public static object? Constant(IOperation value)
        => value.ConstantValue is { HasValue: true, Value: var constant } ? constant
         : value is IConversionOperation { Conversion: { IsImplicit: true, IsUserDefined: false }, Type: { } to } conversion && TypeRules.IsNullable(to) && Constant(conversion.Operand) is { } inner
             ? As(inner, TypeRules.Underlying(to))

         // In a box it is the constant it was: (object)65.5m.
         : value is IConversionOperation { Conversion: { IsUserDefined: false }, IsTryCast: false, Type: { IsReferenceType: true } } box ? Constant(box.Operand)
         : null;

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
