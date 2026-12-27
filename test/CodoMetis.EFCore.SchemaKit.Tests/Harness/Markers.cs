using System.Linq.Expressions;

namespace CodoMetis.EFCore.SchemaKit.Tests.Harness;

/// <summary>
/// A lambda inside <c>Sql.Unchecked</c>, for a test about what is written beside a column of a type that is on no package's list
/// (#715): a domain, an extension's type in a schema of its own, an array nobody asked about.
/// </summary>
internal static class Markers
{
    public static Expression<T> InMarker<T>(this Expression<T> lambda) => (Expression<T>)InMarker((LambdaExpression)lambda);

    public static LambdaExpression InMarker(this LambdaExpression lambda)
        => Expression.Lambda(lambda.Type, Expression.Call(typeof(CodoMetis.EFCore.SchemaKit.Sql), nameof(CodoMetis.EFCore.SchemaKit.Sql.Unchecked), [lambda.ReturnType], lambda.Body), lambda.Parameters);
}
