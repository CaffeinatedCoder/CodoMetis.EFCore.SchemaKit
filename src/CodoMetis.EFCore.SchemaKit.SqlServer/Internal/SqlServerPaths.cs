using System.Linq.Expressions;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Internal;

/// <summary>
/// The path of the one property a lambda names. An index of SQL Server is made of columns: its
/// keys and what it carries. Anything else a lambda holds is refused where it is written.
/// </summary>
internal static class SqlServerPaths
{
    /// <summary>The path, or the refusal <paramref name="refuse" /> makes of the lambda's text.</summary>
    /// <param name="lambda">The lambda, as it was written.</param>
    /// <param name="refuse">The exception for a lambda that is more than one property, from the lambda's text and what refused it.</param>
    public static string Of(LambdaExpression lambda, Func<string, Exception?, Exception> refuse)
    {
        KeyTarget target;
        try
        {
            // The kernel's walk from a lambda to a path, so that a path is here what it is for
            // every other declaration: through a complex property, a converted value object's
            // member, the value of a nullable. A lambda that is more than a path is spelled, as
            // any lambda is, and then refused below for being more.
            target = KeyTarget.Of(lambda, SqlServerSpelling.Instance);
        }
        catch (NotSupportedException refused)
        {
            throw refuse(lambda.ToString(), refused);
        }

        return target is KeyTarget.Column column ? column.Path : throw refuse(lambda.ToString(), null);
    }
}
