using System.Linq.Expressions;
using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// <see cref="Sql.Unchecked{T}" /> in a lambda: how the call is told, and the lambda without it.
/// </summary>
/// <remarks>
/// The marker is taken out of the tree before anything reads it, so that what is translated, and every other
/// refusal, is that of the lambda without it. What it was around is remembered by its nodes, and
/// two rules ask for them: <c>LambdaTranslator.RequireMeasured</c> for the members, and <c>LambdaTranslator.CastCheck</c> for the conversions.
/// </remarks>
internal static class UncheckedParts
{
    private static readonly MethodInfo Marker = typeof(Sql).GetMethod(nameof(Sql.Unchecked))!;

    /// <summary>Whether the node is a call of the marker.</summary>
    public static bool Is(Expression? node)
        => node is MethodCallExpression { Method: { IsGenericMethod: true } method } && method.GetGenericMethodDefinition() == Marker;

    /// <summary>The body of a lambda without the markers in it, and the members and the conversions that stood inside one.</summary>
    /// <param name="body">The body.</param>
    /// <param name="inside">Each member and each conversion inside a marker, by its node in what is returned.</param>
    public static Expression Without(Expression body, out IReadOnlySet<Expression> inside)
    {
        var visitor = new Visitor();
        var without = visitor.Visit(body);
        inside = visitor.Inside;
        return without;
    }

    private sealed class Visitor : ExpressionVisitor
    {
        private int _depth;

        public HashSet<Expression> Inside { get; } = new(ReferenceEqualityComparer.Instance);

        protected override Expression VisitMethodCall(MethodCallExpression node)
        {
            if (!Is(node)) return base.VisitMethodCall(node);

            _depth++;
            var part = Visit(node.Arguments[0]);
            _depth--;
            return part;
        }

        // One around the marker, (IComparable)Sql.Unchecked(x.Total), is outside.
        protected override Expression VisitUnary(UnaryExpression node)
        {
            var without = base.VisitUnary(node);
            if (_depth == 0 || Conversions.Converted(without) is not { } operand) return without;

            var conversion = Expression.MakeUnary(without.NodeType, operand, without.Type, ((UnaryExpression)without).Method);
            Inside.Add(conversion);
            return conversion;
        }

        // A node of its own for each: a tree built by hand may hold one node inside the marker and beside it. A member read of what
        // is inside is inside too: Sql.Unchecked(x.Tag).Value, Sql.Unchecked(x).Zone.
        protected override Expression VisitMember(MemberExpression node)
        {
            var target = Visit(node.Expression);
            if (_depth == 0 && !(node.Expression is { } of && Is(Conversions.Unconverted(of))) && !(target is not null && Inside.Contains(Conversions.Unconverted(target))))
                return node.Update(target);

            var member = Expression.MakeMemberAccess(target, node.Member);
            Inside.Add(member);
            return member;
        }
    }
}
