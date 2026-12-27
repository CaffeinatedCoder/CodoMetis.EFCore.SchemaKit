using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace SchemaKit.Spikes.H;

/// <summary>
/// EF Core's own query for the lambda of a declaration, over the same rows in the same database (the amendment
/// of #715): whether it answers as the object does or as C# does. Asked in three forms, since EF Core sends a
/// constant of the lambda as a literal and a variable as a parameter.
/// </summary>
internal static class Queries
{
    public static void Ask<T>(Server server, string cell, Database db, Setup setup, Expression<Func<T, bool>> condition, string byObject, string bySharp, (string Name, string? Sql)[] sessions)
        where T : class, IRow
    {
        foreach (var (name, session) in sessions)
        foreach (var (form, lambda) in new[] { ("as written", condition), ("constant", Values.In(condition, asParameter: false)), ("variable", Values.In(condition, asParameter: true)) })
        {
            var where = $"{cell}, QUERY {form}{(name == "" ? "" : ", " + name)}";
            using var context = db.Context(setup);
            try
            {
                context.Database.OpenConnection();
                if (session is not null) context.Database.ExecuteSqlRaw(session);
                var query = context.Set<T>().AsNoTracking().Where(lambda).OrderBy(x => x.Id).Select(x => x.Id);
                var rows = string.Join(",", query.ToArray());
                var text = query.ToQueryString().ReplaceLineEndings(" ");
                Say.Cell(server, where, $"{Answer(rows, byObject, bySharp)} {{{rows}}}, object {{{byObject}}}, C# {{{bySharp}}}. {text}");
            }
            catch (Exception thrown)
            {
                Say.Cell(server, where, "NO QUERY. " + Say.Of(thrown).Replace("refused by the package", "refused by EF Core or its provider"));
            }
        }
    }

    /// <summary>For a unique key: the rows EF Core's query calls equal to another by the key, <c>x.Key == y.Key</c>.</summary>
    public static void Equals<T, TKey>(Server server, string cell, Database db, Setup setup, Expression<Func<T, TKey>> key)
        where T : class, IRow
    {
        using var context = db.Context(setup);
        try
        {
            var query = context.Set<T>().Join(context.Set<T>(), key, key, (x, y) => new { X = x.Id, Y = y.Id }).Where(pair => pair.X < pair.Y);
            var pairs = query.ToArray();
            Say.Cell(server, cell + ", QUERY of two rows equal by the key", $"{(pairs.Length == 0 ? "none is equal to another" : string.Join(", ", pairs.Select(pair => $"{pair.X} = {pair.Y}")))}. {query.ToQueryString().ReplaceLineEndings(" ")}");
        }
        catch (Exception thrown)
        {
            Say.Cell(server, cell + ", QUERY of two rows equal by the key", "NO QUERY. " + Say.Of(thrown).Replace("refused by the package", "refused by EF Core or its provider"));
        }
    }

    private static string Answer(string rows, string byObject, string bySharp)
        => rows == byObject ? rows == bySharp ? "ALL ALIKE" : "AS THE OBJECT" : rows == bySharp ? "AS C#" : "NEITHER";

    /// <summary>Every part of the lambda that reads nothing from the row, as a constant or as a variable the lambda captured.</summary>
    private sealed class Values(ParameterExpression row, bool asParameter) : ExpressionVisitor
    {
        public static Expression<Func<T, bool>> In<T>(Expression<Func<T, bool>> lambda, bool asParameter)
            => Expression.Lambda<Func<T, bool>>(new Values(lambda.Parameters[0], asParameter).Visit(lambda.Body)!, lambda.Parameters);

        public override Expression? Visit(Expression? node)
        {
            if (node is null || new Reads(row).Any(node)) return base.Visit(node);

            var value = Expression.Lambda<Func<object?>>(Expression.Convert(node, typeof(object))).Compile()();
            // A null is written as one, and a conversion to object stays around its value.
            if (value is null) return Expression.Constant(null, node.Type);
            var type = Nullable.GetUnderlyingType(node.Type) ?? (node.Type == typeof(object) ? value.GetType() : node.Type);
            Expression written = asParameter
                ? Expression.Field(Expression.Constant(Activator.CreateInstance(typeof(Captured<>).MakeGenericType(type), value)), "Value")
                : Expression.Constant(value, type);
            return type == node.Type ? written : Expression.Convert(written, node.Type);
        }
    }

    private sealed class Captured<T>(T value)
    {
        public readonly T Value = value;
    }

    private sealed class Reads(ParameterExpression row) : ExpressionVisitor
    {
        private bool _found;

        public bool Any(Expression node)
        {
            Visit(node);
            return _found;
        }

        protected override Expression VisitParameter(ParameterExpression node)
        {
            _found |= node == row;
            return node;
        }
    }
}
