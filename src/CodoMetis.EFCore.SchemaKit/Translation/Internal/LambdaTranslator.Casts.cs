using System.Linq.Expressions;

using CodoMetis.EFCore.SchemaKit.Infrastructure.Internal;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

internal static partial class LambdaTranslator
{
    /// <summary>
    /// Refuses two casts of what the lambda reads from the entity, outside <see cref="Sql.Unchecked{T}" /> (#763, decided by the
    /// maintainer on 2026-12-28): one to an interface, <c>ValueType</c> or <c>Enum</c>, wherever it stands, and one to <c>object</c> that is
    /// written by hand around an operand of a concatenation, or around two joined as one.
    /// </summary>
    /// <remarks>
    /// Under the first C# compares two references, EF Core has a query for a few collection interfaces alone, and no rule about a store
    /// type looked through it, so <c>((IComparable?)x.Ratio ?? 0.1) == (IComparable)0.1</c> passed them all. Under the second a query joins
    /// texts where the database joins two <c>jsonb</c> or an <c>ltree</c>. Asked where the lambda is written, of the two types and the tree alone,
    /// and behind <see cref="ConversionCheck" />, whose refusals keep their words. A lambda whose parameter is an interface has no
    /// cast in it (#316), and <c>((Stay)x).GuestId</c> is a step of a path to a class (#85).
    /// </remarks>
    private sealed class CastCheck(Scope root) : ExpressionVisitor
    {
        public override System.Linq.Expressions.Expression? Visit(System.Linq.Expressions.Expression? node)
            => node is null || !DependsOnParameter(node, root) ? node : base.Visit(node);

        protected override System.Linq.Expressions.Expression VisitUnary(UnaryExpression node)
        {
            if (Conversions.Converted(node) is { } operand && Conversions.IsToAnInterface(node.Type) && !root.Unchecked.Contains(node))
                throw new NotSupportedException(SchemaKitStrings.CastToAnInterface(node, operand.Type, node.Type));

            return base.VisitUnary(node);
        }

        protected override System.Linq.Expressions.Expression VisitBinary(BinaryExpression node)
        {
            if (IsConcatenation(node))
            {
                RequireNoneByHand(node.Left);
                RequireNoneByHand(node.Right);
            }

            return base.VisitBinary(node);
        }

        // The compiler makes an object of a value it joins, x.Code + x.Total, and of no class: over a JsonDocument x.Code + x.Raw has no
        // conversion in it. One of a class is therefore the lambda's own; one of a value, x.Code + (object)x.Total, is the same tree as without.
        // What reads nothing of the entity is a constant by now (UnboundLambda), whatever was cast.
        private void RequireNoneByHand(System.Linq.Expressions.Expression operand)
        {
            foreach (var conversion in Conversions.Around(operand).Conversions)
                if (conversion.Type == typeof(object) && !conversion.Operand.Type.IsValueType && !root.Unchecked.Contains(conversion))
                    throw new NotSupportedException(SchemaKitStrings.CastToObjectInAConcatenation(conversion));
        }

        // A member or a method of the interface itself, ((IHasTag)x).Tag, has no translation, with the marker or without it.
        protected override System.Linq.Expressions.Expression VisitMember(MemberExpression node)
        {
            Visit(ReadOn(node.Expression));
            return node;
        }

        protected override System.Linq.Expressions.Expression VisitMethodCall(MethodCallExpression node)
        {
            Visit(ReadOn(node.Object));
            foreach (var argument in node.Arguments)
                Visit(argument);
            return node;
        }

        private static System.Linq.Expressions.Expression? ReadOn(System.Linq.Expressions.Expression? target)
            => target is not null && Conversions.Converted(target) is { } operand && Conversions.IsToAnInterface(target.Type) ? operand : target;
    }
}
