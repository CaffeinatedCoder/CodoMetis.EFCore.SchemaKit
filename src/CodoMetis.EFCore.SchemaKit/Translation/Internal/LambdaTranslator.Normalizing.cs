using System.Collections.Immutable;
using System.Linq.Expressions;

namespace CodoMetis.EFCore.SchemaKit.Translation.Internal;

// What EF Core does to a lambda between its tree and its SQL, and the walk in the other file asks
// for before it writes. An index serves a query only when the two are one expression, and EF
// Core's query is not the lambda as it stands: two passes shorten it (issue 548). Each rule here is
// a step of theirs, read from 11.0.0 and 11.0.1, which are alike:
//
//   R1, R2   a ?? ends at its first operand that cannot be null, and one operand stands alone
//            (SqlExpressionFactory.Coalesce, the COALESCE branch of
//            SqlNullabilityProcessor.VisitSqlFunction, and the distinct operands of
//            SqlExpressionSimplifyingExpressionVisitor): Alternatives
//   R5       a computed operand compared with a wider integer is cast, as #125 casts a column
//            (SqlExpressionFactory.Convert): WidenedOperand
//   R6       a value inside an expression is written by the mapping of its type: ModelFacts.LiteralOf
//   R7       a null test settles its column for what is to the right of it (_nonNullableColumns
//            and _nullValueColumns of SqlNullabilityProcessor.VisitSqlBinary): Learned; and for the
//            other values of the list it is one of, on either side: InTheList
//   R8       a null test of what cannot be null is dropped (ProcessNullNotNull, and the constants
//            SqlExpressionFactory.AndAlso and OrElse take out): Decided
//
// Not copied, each a decision with a test: the narrowing of a value by the other side's mapping,
// the literal of a float (#127), and the folding of a constant (f && x.Bool), which PostgreSQL
// does itself and which would take a group apart that a stored condition has.
//
// What is left out of the SQL is left out only by the model's word. Where the lambda is written
// the C# types would say it too, but nothing of that translation is stored but the answer to one
// question, whether a key is one property, and x.Code ?? "a" is none whatever its annotation says.
internal static partial class LambdaTranslator
{
    // ── ?? ──

    /// <summary>
    /// The operands of a chain of <c>??</c> that a query keeps, each with its SQL, in the order C#
    /// asks them: none twice, and none behind the first that cannot be null. One is left where that
    /// is the first.
    /// </summary>
    private static List<(System.Linq.Expressions.Expression Node, string Sql)> Alternatives(BinaryExpression coalesce, Scope root)
    {
        List<(System.Linq.Expressions.Expression, string)> kept = [];
        HashSet<string> written = [];
        var ended = false;

        // Whoever wants the operands asks about their columns, those of a ?? inside one among them.
        var chain = Coalesced(coalesce, root).ToList();
        root = AskingAround(chain, root);
        foreach (var operand in chain)
        {
            // An operand that is not kept is written too: what the translator has no SQL for is
            // refused wherever it stands in the lambda.
            var sql = Visit(operand, root);
            if (ended || (root.Facts.OfTheModel && !written.Add(sql)))
                continue;

            kept.Add((operand, sql));
            ended = NeverNull(operand, root);
        }

        return kept;
    }

    // ── What a null test says of what is behind it ──

    /// <summary>The columns a condition says are not null where it holds, and those it says are null.</summary>
    private readonly record struct Settled(ImmutableHashSet<string> NotNull, ImmutableHashSet<string> Null)
    {
        public static readonly Settled Nothing = new([], []);
    }

    /// <summary>The scope of the right side of an AND or an OR: what the left side has settled is known there.</summary>
    /// <remarks>
    /// The right side of an AND counts only where the left holds, and of an OR only where it does
    /// not: <c>x.Count != null &amp;&amp; …</c> and <c>x.Count == null || …</c> both say that the
    /// column is not null in what follows. So <c>!(x.Count &gt; 5)</c> behind either is
    /// <c>"Count" &lt;= 5</c>, for the rows it was and in the text the query has.
    /// </remarks>
    private static Scope Behind(System.Linq.Expressions.Expression left, Scope root, bool negated, bool and) => Behind(Learned(left, root, negated), root, and);

    private static Scope Behind(Settled left, Scope root, bool and) => root with { NotNull = root.NotNull.Union(and ? left.NotNull : left.Null) };

    private static Settled Learned(System.Linq.Expressions.Expression node, Scope root, bool negated)
    {
        node = Conversions.Unconverted(node);

        switch (node)
        {
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                return Learned(not.Operand, root, !negated);

            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
            {
                // A list with a value in it settles nothing, and one of nulls alone is the null test.
                if (!root.AsCSharp && AsOneList(logical, root, negated) is { } list)
                    return list.Values is not [null]        ? Settled.Nothing
                         : list.Equal                       ? Settled.Nothing with { Null = [list.Column] }
                         :                                    Settled.Nothing with { NotNull = [list.Column] };

                var and = logical.NodeType == ExpressionType.AndAlso ^ negated;
                var left = Learned(logical.Left, root, negated);
                var right = Learned(logical.Right, Behind(left, root, and), negated);
                return and
                    ? new Settled(left.NotNull.Union(right.NotNull), left.Null.Intersect(right.Null))
                    : new Settled(left.NotNull.Intersect(right.NotNull), left.Null.Union(right.Null));
            }
        }

        if (NullTested(node, root, negated) is not { } test || TestedColumns(test.Operand, root).Distinct().ToList() is not [{ } column])
            return Settled.Nothing;

        return test.IsNull ? Settled.Nothing with { Null = [column] } : Settled.Nothing with { NotNull = [column] };
    }

    /// <summary>A column compared with several values by one operator, as a query holds the comparisons.</summary>
    private readonly record struct ValueList(string Column, bool Equal, IReadOnlyList<object?> Values);

    // Two comparisons of one column with values, both == or both !=, are one list to EF Core before
    // it looks at nulls (SqlExpressionSimplifyingExpressionVisitor.SimplifySqlBinary), and a null
    // among them is a value of the list: x.Count != null && x.Count != 0 is NOT IN (NULL, 0). It
    // writes the list out again as the comparisons and one null test, and has settled nothing by
    // it for what is behind the list. What is in the list is InTheList's.
    private static ValueList? AsOneList(System.Linq.Expressions.Expression node, Scope root, bool negated)
    {
        node = Conversions.Unconverted(node);

        switch (node)
        {
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                return AsOneList(not.Operand, root, !negated);

            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
            {
                if (AsOneList(logical.Left, root, negated) is not { } left || AsOneList(logical.Right, root, negated) is not { } right
                    || left.Column != right.Column || left.Equal != right.Equal)
                    return null;

                var and = logical.NodeType == ExpressionType.AndAlso ^ negated;
                return left with { Values = [.. and == left.Equal ? left.Values.Intersect(right.Values) : left.Values.Union(right.Values)] };
            }

            case BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } comparison:
            {
                var (column, value) = DependsOnParameter(comparison.Left, root) ? (comparison.Left, comparison.Right) : (comparison.Right, comparison.Left);
                return !DependsOnParameter(value, root) && WidenedTo(column) is null && PathOf(column, root) is { } path && root.Facts.IsColumn(path)
                           ? new ValueList(path, comparison.NodeType == ExpressionType.Equal ^ negated, [Evaluate(value)])
                           : null;
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// The scope of one side of a list with a null in it: every comparison of the list is written
    /// without its null rows, on whichever side of the null test it stands, as the query's
    /// <c>NOT IN ('a', 'b') AND "Nick" IS NOT NULL</c> is.
    /// </summary>
    /// <remarks>
    /// Without it only the first value behind the test was settled, and <c>x.Nick != null &amp;&amp;
    /// x.Nick != "a" &amp;&amp; x.Nick != "b"</c> kept an OR that SQL Server takes in no filter. The
    /// side that holds the null is left as it is, or its null test would be one of a settled column
    /// and dropped; its own sides are asked in their turn.
    /// </remarks>
    private static Scope InTheList(BinaryExpression logical, System.Linq.Expressions.Expression side, Scope scope, bool negated)
        => AsOneList(logical, scope, negated) is { Equal: false } list && list.Values.Contains(null)
           && AsOneList(side, scope, negated) is { } part && !part.Values.Contains(null)
               ? scope with { NotNull = scope.NotNull.Add(list.Column) }
               : scope;

    /// <summary>What a node tests for null, and which way, when it is a null test: <c>== null</c>, <c>!= null</c> or <c>HasValue</c>.</summary>
    private static (System.Linq.Expressions.Expression Operand, bool IsNull)? NullTested(System.Linq.Expressions.Expression node, Scope root, bool negated)
    {
        switch (node)
        {
            case BinaryExpression { NodeType: ExpressionType.Equal or ExpressionType.NotEqual } test:
            {
                var isNull = test.NodeType == ExpressionType.Equal ^ negated;
                return IsNullValue(test.Right, root) ? (test.Left, isNull)
                     : IsNullValue(test.Left, root)  ? (test.Right, isNull)
                     :                                 null;
            }

            case MemberExpression { Expression: { } target } when IsHasValue(node, root):
                return (target, negated);

            default:
                return null;
        }
    }

    // The columns the null test of an operand is written over, as NullCheck writes it: a function's
    // over its inputs that can be null, a ??'s over its operands. A column is settled only where
    // the test is one column's; null stands for anything that is no column of the table, such as a
    // member of a JSON document, which EF Core settles nothing of.
    private static IEnumerable<string?> TestedColumns(System.Linq.Expressions.Expression node, Scope root)
    {
        node = Conversions.Unconverted(node);

        if (!CanBeNull(node, root))
            return [];

        return node switch
        {
            BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce
                => Coalesced(coalesce, root, underAnyConversion: true).SelectMany(operand => TestedColumns(operand, root)),
            MemberExpression { Expression: { } target } member when DependsOnParameter(target, root) && TryGetValueMember(member, root, out _)
                => TestedColumns(target, root),
            MethodCallExpression { Object: { } target } call when root.Spelling.Methods.ContainsKey(call.Method)
                => TestedColumns(target, root).Concat(call.Arguments.SelectMany(argument => TestedColumns(argument, root))),
            _ => [PathOf(node, root) is { } path && (root.AsCSharp || root.Facts.IsColumn(path)) ? path : null],
        };
    }

    // ── A null test of what cannot be null ──

    /// <summary>
    /// What a part of a condition says of every row alike, because all it asks is whether something
    /// that cannot be null is: true, false, or null where it tells rows apart. A value of the
    /// lambda's own is not looked into: <c>f &amp;&amp; x.Bool</c> keeps its group.
    /// </summary>
    private static bool? Decided(System.Linq.Expressions.Expression node, Scope root, bool negated)
    {
        node = Conversions.Unconverted(node);

        switch (node)
        {
            case UnaryExpression { NodeType: ExpressionType.Not } not:
                return Decided(not.Operand, root, !negated);

            case BinaryExpression { NodeType: ExpressionType.AndAlso or ExpressionType.OrElse } logical:
            {
                var and = logical.NodeType == ExpressionType.AndAlso ^ negated;
                var left = Decided(logical.Left, root, negated);
                var right = Decided(logical.Right, Behind(logical.Left, root, negated, and), negated);
                return left == !and || right == !and ? !and
                     : left == and && right == and   ? and
                     :                                 null;
            }
        }

        return NullTested(node, root, negated) is { } test && DependsOnParameter(test.Operand, root) && NeverNull(test.Operand, root)
                   ? !test.IsNull
                   : null;
    }

    /// <summary>
    /// Whether an operand is null in no row of the table, by the model's word, so that what asks
    /// for a null there can be left out of the SQL. False where the lambda is written.
    /// </summary>
    private static bool NeverNull(System.Linq.Expressions.Expression node, Scope root)
        => root.Facts.OfTheModel && !CanBeNull(node, root with { OfTheTable = true });
}
