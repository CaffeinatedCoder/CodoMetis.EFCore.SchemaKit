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
    /// <returns>The operands to hand the spelling, a <c>??</c> with the store type it was told by where it is joined to nothing.</returns>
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
        throw new NotSupportedException(hasAQuery ? SchemaKitStrings.NotJoined(concat, root.Facts.EntityType, reason) : SchemaKitStrings.NotJoinedInAQuery(concat, root.Facts.EntityType, reason));

        // A ?? whose columns have several store types, or beside SQL written by hand, has none, and its C# type says nothing: a list is in a
        // jsonb as well. So it is asked about by each of its columns. Any other operand, and one that is joined, stays as it is.
        SpelledOperand ToldByAColumn(SpelledOperand operand, System.Linq.Expressions.Expression node)
            => operand is { StoreType: null, IsValue: false } && Conversions.Peel(node).Core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                   ? Alternatives(coalesce, root).Select(part => operand with { StoreType = StoreType(part.Node, root) }).Where(told => told.StoreType is not null && root.Spelling.WhyNotJoined([told]) is not null).Append(operand).First()
                   : operand;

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
    // some operands a NULL in the query: no key needs one, so none is taken. A key that joins no array has its groups said to the
    // spelling (WithTheGroupsOfTheQuery).
    private static bool HasAQuery(BinaryExpression concat, Scope root, bool saysItsGroups = false)
    {
        var isAText = As(concat, root) is not JoinedAs.AClass;
        return (isAText || IsAString(concat.Left) || IsAString(concat.Right)) && Has(concat.Left) && Has(concat.Right);

        bool Has(System.Linq.Expressions.Expression operand)
            => IsJoined(operand, root) is { } inner
                   ? ReferenceEquals(operand, inner) && HasAQuery(inner, root, saysItsGroups) && (saysItsGroups || !(isAText && IsNullForANull(inner)))
                   : DependsOnParameter(operand, root) || Evaluate(operand) is not null;

        // Whether one of its operands can be null that the query has no empty text for.
        bool IsNullForANull(BinaryExpression inner)
            => Concatenated(inner, root).Zip(AreCoalescedInTheQuery(inner, root)).Any(part => !part.Second && CanBeNull(part.First, root));

        bool IsAString(System.Linq.Expressions.Expression side) => As(side, root) is JoinedAs.AString or JoinedAs.AStringOfAType or JoinedAs.AText;
    }

    // A group that has the type of a class is null where an operand of it is, and joined to a text EF Core's query has the empty text for the whole of it:
    // x.Doc + (x.Sheet + x.Nick) is "Doc" || COALESCE("Sheet" || "Nick", ''), and joined from the left the two jsonb in front were merged, 1 and [1] beside
    // one Sheet a single value (#782, decided by the maintainer on 2026-12-28). So the spelling is asked for a key with such a group as one operand,
    // where EF Core has a query for it, which it has for no lambda with SQL written by hand anywhere in it. Null where there is none, or the spelling has no word on it.
    private static string? WithTheGroupsOfTheQuery(BinaryExpression concat, IReadOnlyList<SpelledOperand> operands, Scope root)
    {
        if (root.OfACondition || root.HoldsSqlByHand || !root.Facts.OfTheModel || !HasAQuery(concat, root, saysItsGroups: true) || HoldsADictionaryBeforeAText(concat, root)
            || Concatenated(concat, root).Any(operand => HidesItsType(operand, root))) return null;

        var at = 0;
        var grouped = Operands(concat);
        return grouped.Any(operand => operand.Group is not null) ? root.Spelling.ConcatenationWithGroups(grouped) : null;

        List<SpelledOperand> Operands(BinaryExpression joined)
        {
            var isAText = As(joined, root) is not JoinedAs.AClass;
            return [.. Side(joined.Left), .. Side(joined.Right)];

            List<SpelledOperand> Side(System.Linq.Expressions.Expression side)
            {
                if (IsJoined(side, root) is not { } inner) return [operands[at++]];

                var group = Operands(inner);
                return isAText && group.Any(operand => operand is { CanBeNull: true, IsCoalescedInTheQuery: false })
                           ? [new SpelledOperand(root.Spelling.Concatenation([.. group.Select(operand => operand with { CanBeNull = operand.IsCoalescedInTheQuery })]), typeof(string), CanBeNull: true,
                               HasDefaultStoreType(inner, root), IsCoalescedInTheQuery: true, Group: group)]
                           : group;
            }
        }
    }

    // An operand whose type the rules here do not say as the query has it, so that a key with one is written as it was. name ?? x.Nick is the value alone in the SQL
    // and a parameter in the query, whose type is the one beside it: "MaybePairs" || 'p' is no hstore (42601). "v-{c}".Replace("{c}", x.Short) has the type of the
    // column it is handed, where every rule asks what a method is called on: over a text the two are one. And two joined inside a method or a ?? are taken for a
    // string of the provider's own, where the query has one operand's type, the text's of ("a" + x.Code).ToLower(), and coalesces what is in them by it.
    private static bool HidesItsType(System.Linq.Expressions.Expression operand, Scope root)
    {
        var search = new JoinSearch();
        search.Visit(operand);
        return search.Found || BeginsWithAValue(operand);

        bool BeginsWithAValue(System.Linq.Expressions.Expression node)
            => DependsOnParameter(node, root) && Conversions.Unconverted(node) switch
            {
                MethodCallExpression { Object: { } target } when DependsOnParameter(target, root) => BeginsWithAValue(target),
                MethodCallExpression { Object: not null } call
                    => call.Arguments.FirstOrDefault(argument => argument.Type == typeof(string) && DependsOnParameter(argument, root)) is { } handed && (!HasDefaultStoreType(handed, root) || BeginsWithAValue(handed)),
                BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => Coalesced(coalesce, root).First() is var first && (!DependsOnParameter(first, root) || BeginsWithAValue(first)),
                _ => false,
            };
    }

    // What reads nothing of the row is one value by now, a + of two of them too (UnboundLambda).
    private sealed class JoinSearch : ExpressionVisitor
    {
        public bool Found { get; private set; }

        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            Found |= IsConcatenation(node);
            return base.VisitBinary(node);
        }
    }

    // (x.Pairs + x.Nick) + (x.Total + x.Code): a class in front of a text and what has no type gives way to that text, and so its group is coalesced.
    // A provider can keep a dictionary's type there: Npgsql does for an hstore, whatever stands behind it, and coalesces nothing in front or behind. Which it is no
    // facts say, so such a key is written as it was.
    private static bool HoldsADictionaryBeforeAText(BinaryExpression concat, Scope root)
    {
        return As(concat.Left, root) is JoinedAs.AClass && As(concat.Right, root) is JoinedAs.AText && IsADictionaryIn(concat.Left) || Holds(concat.Left) || Holds(concat.Right);

        bool Holds(System.Linq.Expressions.Expression side) => IsJoined(side, root) is { } inner && HoldsADictionaryBeforeAText(inner, root);

        bool IsADictionaryIn(System.Linq.Expressions.Expression side)
            => IsJoined(side, root) is { } inner
                   ? IsADictionaryIn(inner.Left) || IsADictionaryIn(inner.Right)
                   : Conversions.Unconverted(side).Type.IsAssignableTo(typeof(IEnumerable<KeyValuePair<string, string>>));
    }
}
