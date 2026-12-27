using System.Linq.Expressions;
using System.Reflection;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// <see cref="Sql.Unchecked{T}" /> in a lambda: how the call is told, and the lambda without it.
/// </summary>
/// <remarks>
/// The marker is taken out of the tree before anything reads it, so that what is translated, and every other
/// refusal, is that of the lambda without it. What it was around is remembered by its nodes, and
/// one rule asks for them (<c>LambdaTranslator.RequireMeasured</c>).
/// </remarks>
internal static class UncheckedParts
{
    private static readonly MethodInfo Marker = typeof(Sql).GetMethod(nameof(Sql.Unchecked))!;

    /// <summary>Whether the node is a call of the marker.</summary>
    public static bool Is(Expression? node)
        => node is MethodCallExpression { Method: { IsGenericMethod: true } method } && method.GetGenericMethodDefinition() == Marker;

    /// <summary>The body of a lambda without the markers in it, and the members that were read inside one.</summary>
    /// <param name="body">The body.</param>
    /// <param name="inside">Each member read inside a marker, by its node in what is returned.</param>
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

        // A node of its own for each: a tree built by hand may hold one node inside the marker and beside it.
        protected override Expression VisitMember(MemberExpression node)
        {
            if (_depth == 0) return base.VisitMember(node);

            var member = Expression.MakeMemberAccess(Visit(node.Expression), node.Member);
            Inside.Add(member);
            return member;
        }
    }
}
