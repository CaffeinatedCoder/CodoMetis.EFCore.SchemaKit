using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Query;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

/// <summary>
/// A lambda as a declaration holds it between the call that wrote it and the moment its model is
/// finalized: checked, with every value it captured read, and not yet SQL.
/// </summary>
/// <remarks>
/// <para>
/// It is made where the lambda is written, and making it translates the lambda once: what the
/// translator has no SQL for is refused on the consumer's own line. The translation is thrown away;
/// the one that is stored is made when the model is finalized (issue 114).
/// </para>
/// <para>
/// Two of them are one when their trees are: that is what lets a declaration said twice be refused
/// at the call, before either is SQL.
/// </para>
/// </remarks>
internal sealed class UnboundLambda : IEquatable<UnboundLambda>
{
    private UnboundLambda(LambdaExpression lambda, SqlSpelling spelling, bool isPredicate)
    {
        Lambda = lambda;
        Spelling = spelling;
        IsPredicate = isPredicate;
    }

    /// <summary>The lambda, with each value it read from outside as a constant.</summary>
    public LambdaExpression Lambda { get; }

    /// <summary>The spelling of the provider the declaration is for.</summary>
    public SqlSpelling Spelling { get; }

    /// <summary>Whether the lambda is a condition; otherwise it is an expression.</summary>
    public bool IsPredicate { get; }

    public static UnboundLambda Of(LambdaExpression lambda, SqlSpelling spelling, bool isPredicate)
    {
        var unbound = new UnboundLambda((LambdaExpression)new CapturedValues().Visit(lambda)!, spelling, isPredicate);
        unbound.Translate();
        return unbound;
    }

    /// <summary>The lambda as SQL with placeholders.</summary>
    /// <param name="facts">What the model says of the properties the lambda reads; null for what their C# types say, where it is written.</param>
    public string Translate(TranslationFacts? facts = null)
        => IsPredicate ? LambdaTranslator.Predicate(Lambda, Spelling, facts) : LambdaTranslator.Expression(Lambda, Spelling, facts);

    public bool Equals(UnboundLambda? other)
        => other is not null
           && IsPredicate == other.IsPredicate
           && ReferenceEquals(Spelling, other.Spelling)
           && ExpressionEqualityComparer.Instance.Equals(Lambda, other.Lambda);

    public override bool Equals(object? obj) => Equals(obj as UnboundLambda);

    public override int GetHashCode() => HashCode.Combine(IsPredicate, ExpressionEqualityComparer.Instance.GetHashCode(Lambda));

    /// <summary>The lambda as C# prints it, for a message.</summary>
    public override string ToString() => Lambda.ToString();

    /// <summary>
    /// Replaces every part of the lambda that reads no parameter by the value it has now. A local
    /// that changes after the declaration was written, or a method whose answer does, would
    /// otherwise be read when the model is finalized: the declaration would say what nobody wrote.
    /// </summary>
    private sealed class CapturedValues : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node)
        {
            if (node is null or ConstantExpression or DefaultExpression or LambdaExpression or ParameterExpression
                || node.NodeType == ExpressionType.Quote
                || new Parameters().Reads(node))
                return base.Visit(node);

            // Around a value alone Sql.Unchecked says nothing, and as a call it throws.
            return Expression.Constant(AsItIsNow(Expression.Lambda(UncheckedParts.Without(node, out _)).Compile().DynamicInvoke()), node.Type);
        }

        // A value is one constant, whether the lambda casts it to object or reads a variable that is one, and beside a property
        // that is no object the two are not alike: x.Code != (object)text is a cast on one side, and
        // x.Code != boxed has none. The cast is put back where the comparison would lose it.
        protected override Expression VisitBinary(BinaryExpression node)
        {
            var read = base.VisitBinary(node);
            if (node.NodeType is not (ExpressionType.Equal or ExpressionType.NotEqual) || read is not BinaryExpression comparison
                || LambdaTranslator.CastOnOneSide(node) is not { } side || LambdaTranslator.CastOnOneSide(comparison) is not null)
                return read;

            return ReferenceEquals(side, node.Left)
                ? comparison.Update(Expression.Convert(comparison.Left, typeof(object)), comparison.Conversion, comparison.Right)
                : comparison.Update(comparison.Left, comparison.Conversion, Expression.Convert(comparison.Right, typeof(object)));
        }

        // The new of an initializer that reads the entity is no value by itself, and no constant can
        // stand in its place: the lambda is the translator's to refuse, and was an error of the
        // visitor's (#604).
        protected override Expression VisitMemberInit(MemberInitExpression node) => node;

        protected override Expression VisitListInit(ListInitExpression node) => node;

        // A constant of a class holds a reference, and an object changed in place between the
        // call and the end of OnModelCreating was written as it was then: a mutable value object
        // compared with a property through its converter said what nobody wrote (#231). It is
        // copied here, field by field, as a struct is when it is boxed. A string and what C# has
        // no way to change are kept as they are.
        private static object? AsItIsNow(object? value)
            => value is null or string or Type or MemberInfo or Delegate or Expression || value.GetType().IsValueType
                ? value
                : ShallowCopy.Invoke(value, null);

        private static readonly MethodInfo ShallowCopy
            = typeof(object).GetMethod(nameof(MemberwiseClone), BindingFlags.Instance | BindingFlags.NonPublic)!;

        private sealed class Parameters : ExpressionVisitor
        {
            private bool _found;

            public bool Reads(Expression node)
            {
                Visit(node);
                return _found;
            }

            public override Expression? Visit(Expression? node) => _found ? node : base.Visit(node);

            protected override Expression VisitParameter(ParameterExpression node)
            {
                _found = true;
                return node;
            }

            // SQL written by hand is no value: evaluated, the marker throws. What it is handed is
            // one, and is read like every other.
            protected override Expression VisitMethodCall(MethodCallExpression node)
            {
                if (RawSql.Is(node)) _found = true;
                return base.VisitMethodCall(node);
            }
        }
    }
}
