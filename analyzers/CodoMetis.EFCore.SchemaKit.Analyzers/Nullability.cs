using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Operations;

namespace CodoMetis.EFCore.SchemaKit.Analyzers;

/// <summary>
/// Whether what a lambda reads can be null by what the C# types say, and what a null test in front
/// of it has settled: the translator's <c>CanBeNull</c> and <c>Learned</c>, over operations (#550).
/// The kernel's tests hold the two to each other, row by row.
/// </summary>
internal static class Nullability
{
    private readonly struct Learned(ImmutableHashSet<string> notNull, ImmutableHashSet<string> isNull)
    {
        public ImmutableHashSet<string> NotNull { get; } = notNull;

        public ImmutableHashSet<string> Null { get; } = isNull;
    }

    private static readonly Learned Nothing = new([], []);

    /// <summary>The paths that are not null where a node stands: what the left side of each AND and OR around it says of its right side.</summary>
    public static ImmutableHashSet<string> Settled(IOperation node, IParameterSymbol entity)
    {
        var around = new Stack<IBinaryOperation>();
        for (var (child, parent) = (node, node.Parent); parent is not null and not IAnonymousFunctionOperation; (child, parent) = (parent, parent.Parent))
            if (parent is IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical && ReferenceEquals(logical.RightOperand, child))
                around.Push(logical);

        // From the outermost in: what is settled there is known where the next left side is read.
        ImmutableHashSet<string> settled = [];
        while (around.Count > 0)
        {
            var logical = around.Pop();
            var left = Of(logical.LeftOperand, negated: false, settled, entity);
            settled = settled.Union(logical.OperatorKind == BinaryOperatorKind.ConditionalAnd ? left.NotNull : left.Null);
        }

        return settled;
    }

    private static Learned Of(IOperation node, bool negated, ImmutableHashSet<string> settled, IParameterSymbol entity)
    {
        node = Operations.Unconverted(node);
        switch (node)
        {
            case IUnaryOperation { OperatorKind: UnaryOperatorKind.Not } not:
                return Of(not.Operand, !negated, settled, entity);

            case IBinaryOperation { OperatorKind: BinaryOperatorKind.ConditionalAnd or BinaryOperatorKind.ConditionalOr } logical:
            {
                var and = logical.OperatorKind == BinaryOperatorKind.ConditionalAnd ^ negated;
                var left = Of(logical.LeftOperand, negated, settled, entity);
                var right = Of(logical.RightOperand, negated, settled.Union(and ? left.NotNull : left.Null), entity);
                return and
                    ? new Learned(left.NotNull.Union(right.NotNull), left.Null.Intersect(right.Null))
                    : new Learned(left.NotNull.Intersect(right.NotNull), left.Null.Union(right.Null));
            }
        }

        // A comparison with a variable is a null test where the variable holds null, x.Nick != none,
        // and what is reported has to be refused whatever it holds (#602).
        bool MayBeNull(IOperation value) => ValueRules.IsDecidedNull(value) || (!Reads(value, entity) && ValueRules.Of(value).CanBeNull);

        var (operand, isNull) = node switch
        {
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } test when MayBeNull(test.RightOperand)
                => (test.LeftOperand, test.OperatorKind == BinaryOperatorKind.Equals ^ negated),
            IBinaryOperation { OperatorKind: BinaryOperatorKind.Equals or BinaryOperatorKind.NotEquals } test when MayBeNull(test.LeftOperand)
                => (test.RightOperand, test.OperatorKind == BinaryOperatorKind.Equals ^ negated),
            IPropertyReferenceOperation { Property.Name: "HasValue", Instance: { } target } value when TypeRules.IsNullable(value.Property.ContainingType)
                => (target, negated),
            _ => ((IOperation?)null, false),
        };

        var tested = operand is null ? [] : Tested(operand, settled, entity).Distinct().ToList();
        if (tested.Count != 1 || tested[0] is not { } path)
            return Nothing;

        return isNull ? new Learned([], [path]) : new Learned([path], []);
    }

    // The paths a null test is a test of: a function's inputs that can be null, a ??'s operands.
    private static IEnumerable<string?> Tested(IOperation node, ImmutableHashSet<string> settled, IParameterSymbol entity)
    {
        node = Operations.Unconverted(node);
        if (!CanBeNull(node, settled, inner => Reads(inner, entity), unknownCan: true))
            return [];

        return node switch
        {
            ICoalesceOperation coalesce => Tested(coalesce.Value, settled, entity).Concat(Tested(coalesce.WhenNull, settled, entity)),
            IInvocationOperation { Instance: { } target } call when !Operations.IsRaw(call)
                => Tested(target, settled, entity).Concat(call.Arguments.SelectMany(argument => Tested(argument.Value, settled, entity))),
            IPropertyReferenceOperation { Instance: { Type: { } owner } instance } when TypeRules.IsScalar(owner) => Tested(instance, settled, entity),
            _ => [Path(node)],
        };
    }

    /// <summary>
    /// Whether a node can be null by the C# types: a <c>??</c> only when every operand can, a
    /// concatenation never, a property when any member on its path can, and anything computed when
    /// an input can.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="settled">The paths a null test has settled.</param>
    /// <param name="reads">Whether a node reads the entity; one that does not is a value, and only a null the code decides is one.</param>
    /// <param name="unknownCan">Whether a member without an annotation can be null.</param>
    public static bool CanBeNull(IOperation node, ImmutableHashSet<string> settled, Func<IOperation, bool> reads, bool unknownCan = false)
    {
        node = Operations.Unconverted(node);
        if (!reads(node))
            return ValueRules.IsDecidedNull(node);

        switch (node)
        {
            case ICoalesceOperation coalesce:
                return CanBeNull(coalesce.Value, settled, reads, unknownCan) && CanBeNull(coalesce.WhenNull, settled, reads, unknownCan);

            case IBinaryOperation { OperatorKind: BinaryOperatorKind.Add, Type.SpecialType: SpecialType.System_String }:
                return false;

            case IInvocationOperation raw when Operations.IsRaw(raw):
                return raw.Type is { } type && (!type.IsValueType || TypeRules.IsNullable(type));

            case IMemberReferenceOperation { Instance: { } instance } member:
            {
                if (Path(member) is { } path && settled.Contains(path))
                    return false;
                if (member is IPropertyReferenceOperation { Property.Name: "HasValue" } value && TypeRules.IsNullable(value.Property.ContainingType))
                    return false;

                // A string's length and Nullable<T>.Value are null where what they are read of is.
                var ofTheEntity = instance.Type is not { } owner || !TypeRules.IsScalar(owner);
                return ofTheEntity && Annotated(member, unknownCan) || CanBeNull(instance, settled, reads, unknownCan);
            }

            default:
                return node.ChildOperations.Any(child => CanBeNull(child is IArgumentOperation argument ? argument.Value : child, settled, reads, unknownCan));
        }
    }

    // As NullabilityInfoContext reads a member, which the translator asks: the attributes on what is
    // read of it have the word over the annotation (#602).
    private static bool Annotated(IMemberReferenceOperation member, bool unknownCan)
    {
        var said = (member.Member is IPropertySymbol { GetMethod: { } getter } ? member.Member.GetAttributes().AddRange(getter.GetReturnTypeAttributes()) : member.Member.GetAttributes())
            .Where(attribute => attribute.AttributeClass is { ContainingNamespace: { } ns } && ns.ToDisplayString() == "System.Diagnostics.CodeAnalysis")
            .Select(attribute => attribute.AttributeClass!.Name).ToList();
        if (said.Contains("NotNullAttribute"))
            return false;

        var (type, annotation) = member.Member switch
        {
            IPropertySymbol property => (property.Type, property.NullableAnnotation),
            IFieldSymbol field       => (field.Type, field.NullableAnnotation),
            _                        => ((ITypeSymbol?)null, NullableAnnotation.None),
        };

        if (type is null)
            return false;
        if (type.IsValueType)
            return TypeRules.IsNullable(type);

        // What a base type declares as T is as T can be, whatever a derived type closes it with:
        // the class Labelled : Keyed<string> has a Key that can be null, unless T cannot.
        var declared = member.Member.OriginalDefinition switch { IPropertySymbol property => property.Type, IFieldSymbol field => field.Type, _ => null };
        if (declared is ITypeParameterSymbol open)
            return !open.HasNotNullConstraint && !(open.HasReferenceTypeConstraint && open.ReferenceTypeConstraintNullableAnnotation != NullableAnnotation.Annotated);

        return said.Contains("MaybeNullAttribute") || annotation == NullableAnnotation.Annotated || (unknownCan && annotation == NullableAnnotation.None);
    }

    /// <summary>The names of a property path, without the <c>Value</c> of a <c>Nullable&lt;T&gt;</c>; null for a node that is none.</summary>
    private static string? Path(IOperation node)
    {
        var names = new Stack<string>();
        IOperation? current = Operations.Peel(node).Core;
        while (current is IMemberReferenceOperation member)
        {
            names.Push(member.Member.Name);

            // A property of a derived type is that type's: another one's of the name is another column (#85).
            if (member.Instance is IConversionOperation { Type: { } derived, Operand: IParameterReferenceOperation })
                names.Push($"({derived.ToDisplayString()})");

            current = member.Instance is null ? null : Operations.Peel(member.Instance).Core;
        }

        return current is IParameterReferenceOperation && names.Count > 0 ? string.Join(".", names) : null;
    }

    private static bool Reads(IOperation node, IParameterSymbol entity)
        => node is IParameterReferenceOperation reference
               ? SymbolEqualityComparer.Default.Equals(reference.Parameter, entity)
               : node is IInvocationOperation call && Operations.IsRaw(call) || node.ChildOperations.Any(child => Reads(child, entity));
}
