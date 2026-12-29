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
    /// measured, beside a value its converter makes another one, and a comparison of which one side alone is cast to <see cref="object" />. It is asked behind every other rule for the same node, so that a value the column cuts is refused as that.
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

            if (node is BinaryExpression { NodeType: not (ExpressionType.Equal or ExpressionType.NotEqual) } order && ComparisonOperators.ContainsKey(order.NodeType)
                && root.Facts.WhyNotOrdered(path, root.Spelling) is { } reason)
                throw new NotSupportedException(SchemaKitStrings.OrderOfAnEnum(node, root.Facts.EntityType, path, reason));
        }

        if (node is BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } equality && CastOnOneSide(equality) is not null && root.Facts.OfTheModel
            && !RawSql.Is(Conversions.Peel(equality.Left).Core) && !RawSql.Is(Conversions.Peel(equality.Right).Core) && new ReadOutside(root).Any(equality))
            throw new NotSupportedException(SchemaKitStrings.OneSideCastToObject(node, root.Facts.EntityType));
    }

    /// <summary>
    /// The side of a comparison that alone is cast to <see cref="object" />, <c>(object)x.Code != "A"</c>, beside one of
    /// a type that is another class or interface; null where there is none.
    /// </summary>
    /// <remarks>
    /// C# compares two references then, and the declaration would compare the values. EF Core's query does the one or the other by the
    /// column's converter, its type and the value (#798, #801, #806, #807), so no text is right. With both sides cast, or beside a
    /// variable that is an <see cref="object" />, it mostly compares the values, as the declaration does. Known not to, and passed over here (#808):
    /// a read-only static field and the result of a static method, which the query has as a constant; a <c>?:</c> or a <c>??</c> that chooses
    /// between such a variable and a text, and takes the text; and two sides that are both cast, one of them a <c>??</c>, beside a text held
    /// as its characters or, on PostgreSQL, over a <c>char</c> beside a blank.
    /// </remarks>
    /// <param name="comparison">The comparison, by <c>==</c> or <c>!=</c>.</param>
    internal static System.Linq.Expressions.Expression? CastOnOneSide(BinaryExpression comparison)
    {
        return IsCast(comparison.Left) && IsAnotherReference(comparison.Right.Type) ? comparison.Left
             : IsCast(comparison.Right) && IsAnotherReference(comparison.Left.Type) ? comparison.Right
             :                                                                        null;

        static bool IsAnotherReference(Type type) => type != typeof(object) && !type.IsValueType;
    }

    // A cast in the lambda, and no variable or property that is an object by itself. A ?? is one where the cast is on an operand of it, and a ?: where both
    // branches are converted. The compiler converts what stands beside an object by itself: the other branch of a ?:, so yes ? boxed : "B" has one conversion and no
    // cast, and a value type behind the ??, so boxed ?? 5 has none.
    internal static bool IsCast(System.Linq.Expressions.Expression node)
        => node.Type == typeof(object)
           && (UncheckedParts.Is(node) ? IsCast(((MethodCallExpression)node).Arguments[0]) : node switch
           {
               BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => IsCast(coalesce.Left) || (IsCast(coalesce.Right) && !(coalesce.Left.Type == typeof(object) && IsBox(coalesce.Right))),
               ConditionalExpression choice                                    => IsCast(choice.IfTrue) && IsCast(choice.IfFalse),
               _                                                               => Conversions.Converted(node) is not null,
           });

    private static bool IsBox(System.Linq.Expressions.Expression node) => Conversions.Converted(node) is { Type.IsValueType: true };

    // Whether a part reads a property outside Sql.Unchecked. The whole part is asked, since the cast may be around something computed.
    private sealed class ReadOutside(Scope root) : ExpressionVisitor
    {
        private bool _found;

        public bool Any(System.Linq.Expressions.Expression part)
        {
            Visit(part);
            return _found;
        }

        protected override System.Linq.Expressions.Expression VisitMember(MemberExpression node)
        {
            if (IsOfEntity(node, root) && !root.Unchecked.Contains(node)) _found = true;
            return base.VisitMember(node);
        }
    }

    // Where Sql.Unchecked is asked about for a column: what it lifts is refused over these, over a cast on one side (ReadOutside) and over a key that joins an array (RequireJoinable). The columns that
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
