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
    /// measured, beside a value its converter makes another one, and a char stored as something else beside a text. It is asked behind every other rule for the same node, so that a value the column cuts is refused as that.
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
        foreach (var (column, path) in OutsideTheMarker(operands, root))
        {
            if (root.Facts.StoreType(path) is { } storeType && root.Facts.StoredAs(path) is { } type
                && !root.Spelling.IsMeasured(new SpelledOperand("{" + path + "}", type, CanBeNull(column, root), root.Facts.HasDefaultStoreType(path), storeType)))
                throw new NotSupportedException(SchemaKitStrings.PairNotMeasured(node, root.Facts.EntityType, path, storeType, Nullable.GetUnderlyingType(column.Type) ?? column.Type, root.Spelling.Provider));

            // No row is read back with a value its converter makes another one, whatever has been measured (#766). A member of a JSON document has no column (#726).
            if (node is BinaryExpression comparison && root.Facts.StoreType(path) is { } cutting && ValueComparison(comparison, root) is var (_, compared, value) && compared == path
                && root.Facts.CutOf(path, value) is { } cut)
                throw new NotSupportedException(SchemaKitStrings.ValueDoesNotComeBack(node, root.Facts.EntityType, path, cutting, cut));

            // A text beside a char that alone is cast, (object)x.Grade != "A" (#798). It was made the char it is and written through the
            // converter, "Grade" <> 65, which leaves out the row with 'A'. C# compares two references and EF Core's query the column's
            // text, "Grade"::text <> 'A', and both keep that row. Taken where the column holds the very text, as SQL Server's of a char does, which a
            // converter that makes another char does not, and for a text that is cast too, (object)"A", which the query writes through the converter
            // as well. A number is never the text, whatever its digits: the character 5 stored as a decimal is 5.00 to the query.
            if (node is BinaryExpression beside && ValueComparison(beside, root) is var (side, asked, one) && asked == path && one is string text
                && (Nullable.GetUnderlyingType(Conversions.Peel(side).Core.Type) ?? Conversions.Peel(side).Core.Type) == typeof(char)
                && (ReferenceEquals(side, beside.Left) ? beside.Right : beside.Left).Type == typeof(string)
                && root.Facts.Literal(path, text) is { Stored: var held }
                && !text.Equals(held is char character ? character.ToString() : held as string, StringComparison.Ordinal))
                throw new NotSupportedException(SchemaKitStrings.TextBesideAConvertedChar(node, root.Facts.EntityType, path, text));

            if (node is BinaryExpression { NodeType: not (ExpressionType.Equal or ExpressionType.NotEqual) } order && ComparisonOperators.ContainsKey(order.NodeType)
                && root.Facts.WhyNotOrdered(path, root.Spelling) is { } reason)
                throw new NotSupportedException(SchemaKitStrings.OrderOfAnEnum(node, root.Facts.EntityType, path, reason));
        }
    }

    // The one place Sql.Unchecked is asked about: what it lifts is refused over these and over nothing else. The columns that
    // stand beside something, with their paths, where the model is known. Beside SQL written by hand alone nothing is judged; two
    // operands that are none stand beside each other, whatever else is in the chain.
    private static IEnumerable<(System.Linq.Expressions.Expression Column, string Path)> OutsideTheMarker(IEnumerable<System.Linq.Expressions.Expression> operands, Scope root)
    {
        if (!root.Facts.OfTheModel) yield break;

        List<System.Linq.Expressions.Expression> cores = [.. operands.Select(Written)];
        if (cores.Exists(RawSql.Is) && cores.Count(core => !RawSql.Is(core)) < 2) yield break;

        foreach (var core in cores)
            if (!root.Unchecked.Contains(core) && PathOf(core, root) is { } path) yield return (core, path);

        // A ?? of which one operand is written is that operand: over a column that cannot be null, x.Zone ?? "" is x.Zone.
        System.Linq.Expressions.Expression Written(System.Linq.Expressions.Expression operand)
        {
            var core = Conversions.Peel(operand).Core;
            while (core is BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce && Alternatives(coalesce, root) is [var (only, _)])
                core = Conversions.Peel(only).Core;
            return core;
        }
    }
}
