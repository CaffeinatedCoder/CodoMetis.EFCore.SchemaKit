using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

// A value, or a second operand, beside a column means what C# says only where somebody has asked: the literal
// of a value is the provider's mapping's, and what a database makes of the two is its own. The provider's
// spelling knows which pairs of a store type and a C# type its package has measured, and any other is
// refused when the model is finalized (#715, decided by the maintainer on 2026-12-27). Inside Sql.Unchecked the
// pair is taken, and the declaration means what EF Core's query with the lambda means.
internal static partial class LambdaTranslator
{
    /// <summary>
    /// Refuses a column beside something where the pair of its store type and its C# type is none the provider's package has
    /// measured. It is asked behind every other rule for the same node, so that a value the column cuts is refused as that.
    /// </summary>
    /// <remarks>
    /// Asked of each operand that is a property by itself. One inside a function is that function's input and stands beside
    /// nothing. Beside SQL written by hand nothing is judged, since that SQL is the consumer's own word for
    /// what the column holds.
    /// </remarks>
    /// <param name="node">The comparison, the <c>??</c>, the concatenation, or a boolean property that is compared with what true is stored as.</param>
    /// <param name="operands">What stands beside each other in it.</param>
    /// <param name="root">The scope.</param>
    private static void RequireMeasured(System.Linq.Expressions.Expression node, IEnumerable<System.Linq.Expressions.Expression> operands, Scope root)
    {
        if (!root.Facts.OfTheModel) return;

        List<System.Linq.Expressions.Expression> cores = [.. operands.Select(operand => Conversions.Peel(operand).Core)];
        if (cores.Exists(RawSql.Is)) return;

        foreach (var core in cores)
        {
            if (root.Unchecked.Contains(core) || PathOf(core, root) is not { } path) continue;

            if (root.Facts.StoreType(path) is { } storeType && root.Facts.StoredAs(path) is { } type
                && !root.Spelling.IsMeasured(new SpelledOperand("{" + path + "}", type, CanBeNull(core, root), root.Facts.HasDefaultStoreType(path), storeType)))
                throw new NotSupportedException(SchemaKitStrings.PairNotMeasured(node, root.Facts.EntityType, path, storeType, type, root.Spelling.Provider));

            if (node is BinaryExpression { NodeType: not (ExpressionType.Equal or ExpressionType.NotEqual) } order && ComparisonOperators.ContainsKey(order.NodeType)
                && root.Facts.WhyNotOrdered(path, root.Spelling) is { } reason)
                throw new NotSupportedException(SchemaKitStrings.OrderOfAnEnum(node, root.Facts.EntityType, path, reason));
        }
    }
}
