using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

// A key that joins what its database does not join to a text. No rule about what stands where in the chain made a text of it (#705, #727,
// #746): the provider's spelling says which operand that is, and the key is refused when the model is finalized unless the operand
// stands in Sql.Unchecked (#756, decided by the maintainer on 2026-12-27).
internal static partial class LambdaTranslator
{
    /// <summary>Refuses a concatenation in a key over a column the provider's spelling does not join, outside the marker.</summary>
    /// <param name="concat">The concatenation.</param>
    /// <param name="nodes">Its operands, from left to right.</param>
    /// <param name="operands">The same as the spelling is handed them.</param>
    /// <param name="root">The scope.</param>
    /// <returns>The operands to hand the spelling, one without a store type of its own with the one it was told by where it is joined to nothing.</returns>
    private static List<SpelledOperand> RequireJoinable(BinaryExpression concat, IReadOnlyList<System.Linq.Expressions.Expression> nodes, List<SpelledOperand> operands, Scope root)
    {
        // Only the model knows a store type, and a condition has rules of its own.
        if (root.OfACondition || !root.Facts.OfTheModel) return operands;

        operands = [.. operands.Zip(nodes, ToldByAColumn)];
        List<SpelledOperand> outside = [.. operands.Where((_, at) => !IsInTheMarker(nodes[at]))];
        var refused = outside.Count > 0 ? root.Spelling.WhyNotJoined(outside) : null;
        if ((refused ?? root.Spelling.WhyNotJoined(operands)) is not { } reason) return operands;

        var hasAQuery = HasAQuery(concat, root);
        if (refused is null && hasAQuery) return operands;

        reason = RawSql.Unmarked(reason);
        throw new NotSupportedException(!hasAQuery               ? SchemaKitStrings.NotJoinedInAQuery(concat, root.Facts.EntityType, reason)
                                       : nodes.Any(IsUnderACast) ? SchemaKitStrings.NotJoinedUnderACast(concat, root.Facts.EntityType, reason)
                                       :                           SchemaKitStrings.NotJoined(concat, root.Facts.EntityType, reason));

        // An operand without a store type of its own, by the column that has the one a key does not join. A ?? whose columns have several, or beside
        // SQL written by hand, has none, and its C# type says nothing: a list is in a jsonb as well. And a column cast to a base class,
        // (Array)x.Tags, has none, and is the column all the same: nothing is written for the cast (#805). Any other operand stays as it is.
        SpelledOperand ToldByAColumn(SpelledOperand operand, System.Linq.Expressions.Expression node)
            => operand is { StoreType: null, IsValue: false }
                   ? ColumnsOf(node).Select(column => operand with { StoreType = StoreType(column, root) }).Where(told => told.StoreType is not null && root.Spelling.WhyNotJoined([told]) is not null).Append(operand).First()
                   : operand;

        // What the operand is under its conversions, and of a ?? each of its own. In the marker a cast to an interface stays: EF Core has a query for one
        // to IEnumerable<string>, which casts the array to a text, so what is joined there is not the array.
        IEnumerable<System.Linq.Expressions.Expression> ColumnsOf(System.Linq.Expressions.Expression node)
            => Conversions.Peel(node) is var (core, conversions) && core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                   ? Alternatives(coalesce, root).SelectMany(part => ColumnsOf(part.Node))
                   : conversions.Any(conversion => conversion.Type.IsInterface) && IsInTheMarker(node) ? [node] : [core];

        // Whether the lambda casts it to a class other than object, or to an interface. EF Core has no query for most of these, and none for one to Array.
        bool IsUnderACast(System.Linq.Expressions.Expression node)
            => Conversions.Peel(node) is var (core, conversions)
               && (conversions.Any(conversion => !conversion.Type.IsValueType && conversion.Type != typeof(object))
                   || core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce && (IsUnderACast(coalesce.Left) || IsUnderACast(coalesce.Right)));

        // A ?? is inside where each of its columns is. SQL written by hand is the consumer's own word for what it is.
        bool IsInTheMarker(System.Linq.Expressions.Expression operand)
            => Conversions.Peel(operand).Core switch
            {
                BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                    => Alternatives(coalesce, root).Where(part => DependsOnParameter(part.Node, root)).All(part => IsInTheMarker(part.Node)),
                var core => root.Unchecked.Contains(core) || RawSql.Is(core),
            };
    }

    // Of each operand, in the order of Concatenated, whether EF Core's query has the empty text for its null. It has one in each join it
    // takes for a text, and none in one that has the type of a class: SqlNullabilityProcessor asks the type of the join.
    private static IEnumerable<bool> AreCoalescedInTheQuery(BinaryExpression concat, Scope root)
    {
        var isAText = As(concat, root) is not JoinedAs.AClass;
        return Operands(concat.Left).Concat(Operands(concat.Right));

        IEnumerable<bool> Operands(System.Linq.Expressions.Expression operand)
            => IsJoined(operand, root) is { } inner ? AreCoalescedInTheQuery(inner, root) : [isAText];
    }

    // Whether EF Core has a query for a concatenation, and the one the two flags of an operand say. In a join that has the type of a class
    // one side has to be a string: a value takes the type of the class, as which a literal throws and a number is a cast no server has; and
    // two classes are joined by an operator only their provider knows, + for most. And a part that is null where an operand of it is,
    // joined to a text, is coalesced as a whole, which no operand says. Nor does one say that a group the lambda converts to object itself is cast
    // as a whole: the compiler writes no conversion around a group unasked. And a value that is null is the empty text here, and beside
    // some operands a NULL in the query: no key needs one, so none is taken.
    private static bool HasAQuery(BinaryExpression concat, Scope root)
    {
        var isAText = As(concat, root) is not JoinedAs.AClass;
        return (isAText || IsAString(concat.Left) || IsAString(concat.Right)) && Has(concat.Left) && Has(concat.Right);

        bool Has(System.Linq.Expressions.Expression operand)
            => IsJoined(operand, root) is { } inner
                   ? ReferenceEquals(operand, inner) && HasAQuery(inner, root) && !(isAText && IsNullForANull(inner))
                   : DependsOnParameter(operand, root) || Evaluate(operand) is not null;

        // Whether one of its operands can be null that the query has no empty text for.
        bool IsNullForANull(BinaryExpression inner)
            => Concatenated(inner, root).Zip(AreCoalescedInTheQuery(inner, root)).Any(part => !part.Second && CanBeNull(part.First, root));

        bool IsAString(System.Linq.Expressions.Expression side) => As(side, root) is JoinedAs.AString or JoinedAs.AStringOfAType or JoinedAs.AText;
    }
}
