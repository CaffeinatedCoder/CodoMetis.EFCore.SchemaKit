using System.Linq.Expressions;
using System.Reflection;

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
            // member, the value of a nullable.
            target = KeyTarget.Of(lambda, Columns.Instance);
        }
        catch (NotSupportedException refused)
        {
            throw refuse(lambda.ToString(), refused);
        }

        return target is KeyTarget.Column column ? column.Path : throw refuse(lambda.ToString(), null);
    }

    /// <summary>
    /// The spelling the walk is handed: it spells nothing. A lambda that needs one is no path,
    /// and is refused before any text of it is kept.
    /// </summary>
    /// <remarks>
    /// Audit: the contract's one way from a lambda to a property path is <c>KeyTarget.Of</c>,
    /// which takes a spelling, also for a declaration that keeps no SQL. How SQL Server's queries
    /// spell a condition is the spelling a filter comes with (issue 379).
    /// </remarks>
    private sealed class Columns : SqlSpelling
    {
        private Columns() : base("SQL Server")
        {
        }

        public static Columns Instance { get; } = new();

        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods { get; } = new Dictionary<MethodInfo, SpelledCall>();

        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members { get; } = new Dictionary<MemberInfo, Func<string, string>>();

        public override IReadOnlySet<Type> LiteralTypes { get; } = new HashSet<Type>();

        public override string Literal(object value) => throw NoSql();

        public override string ConcatenationOperand(string operand, Type type, bool canBeNull) => throw NoSql();

        public override string Concatenation(string left, string right) => throw NoSql();

        public override string Coalesce(string left, string right) => throw NoSql();

        public override string Condition(string value, bool negated) => throw NoSql();

        public override string UnlessTrue(string comparison) => throw NoSql();

        private static NotSupportedException NoSql() => new(SqlServerStrings.ColumnsOnly);
    }
}
