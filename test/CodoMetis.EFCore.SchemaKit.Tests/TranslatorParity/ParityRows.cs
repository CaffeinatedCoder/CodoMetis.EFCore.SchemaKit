using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

internal enum ParityKind { Filter, Expression }

/// <summary>
/// One row of a sweep: a lambda in C# source, the captured variables it closes over, and the
/// constructs it exercises (for the coverage check).
/// </summary>
internal sealed record ParityCase(ParityKind Kind, string Lambda, string Captures, IReadOnlySet<string> Constructs)
{
    /// <summary>The row's identity in the waiver file: kind, lambda and captures, as written.</summary>
    public string Id => $"{(Kind == ParityKind.Filter ? "filter" : "expression")}: {Lambda}{(Captures.Length == 0 ? "" : "  with " + Captures)}";
}

/// <summary>
/// What every sweep does with its rows whatever the provider: compiles them with Roslyn, and reads
/// what EF Core's query has for each. The SQL Server package's tests link this file, and it names
/// nothing internal of the kernel.
/// </summary>
internal static class ParityRows
{
    // Each row is one method on one line, so a compiler error names its row. Rows that are not C#
    // (x.Bool < true) are dropped; the coverage check guards against dropping a whole construct.
    public static LambdaExpression?[] Compile(IReadOnlyList<ParityCase> cases, bool overflowChecks = false)
        => cases.Chunk(4000).AsParallel().AsOrdered().SelectMany(some => CompileTogether(some, overflowChecks)).ToArray();

    private static LambdaExpression?[] CompileTogether(IReadOnlyList<ParityCase> cases, bool overflowChecks)
    {
        var excluded = new HashSet<int>();

        while (true)
        {
            var source = new StringBuilder();
            source.AppendLine("#nullable enable");
            source.AppendLine("using System; using System.Linq.Expressions; using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;");
            source.AppendLine("public static class ParityRows {");
            source.AppendLine("static LambdaExpression E<T>(Expression<Func<ParityRow, T>> e) => e;");
            source.AppendLine("static LambdaExpression P(Expression<Func<ParityRow, bool>> p) => p;");
            const int firstRowLine = 5;

            for (var i = 0; i < cases.Count; i++)
            {
                var helper = cases[i].Kind == ParityKind.Filter ? "P" : "E";
                source.AppendLine(excluded.Contains(i)
                                      ? "//"
                                      : $"public static LambdaExpression R{i}() {{ {cases[i].Captures} return {helper}({cases[i].Lambda}); }}");
            }

            source.AppendLine("}");

            var compilation = CSharpCompilation.Create(
                overflowChecks ? "TranslatorParity.Generated.Checked" : "TranslatorParity.Generated",
                [CSharpSyntaxTree.ParseText(source.ToString())],
                References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, checkOverflow: overflowChecks));

            using var stream = new MemoryStream();
            var       result = compilation.Emit(stream);

            if (!result.Success)
            {
                var errors = result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
                var rows   = errors.Select(d => d.Location.GetLineSpan().StartLinePosition.Line - firstRowLine).ToHashSet();

                if (rows.Any(r => r < 0 || r >= cases.Count || excluded.Contains(r)))
                    throw new InvalidOperationException("The sweep's generated source does not compile:\n" + string.Join("\n", errors));

                excluded.UnionWith(rows);
                continue;
            }

            var type = Assembly.Load(stream.ToArray()).GetType("ParityRows")!;
            return cases.Select((_, i) => excluded.Contains(i)
                                              ? null
                                              : (LambdaExpression)type.GetMethod($"R{i}")!.Invoke(null, null)!)
                        .ToArray();
        }
    }

    private static readonly Lazy<List<MetadataReference>> References = new(
        () => ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
             .Split(Path.PathSeparator)
             .Append(typeof(ParityRow).Assembly.Location)
             .Distinct()
             .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
             .ToList());

    // Captured values are inlined first, as constants: the package inlines them, and EF Core would
    // otherwise render a parameter.
    public static string? EfCoreSql(ParityQueryContext context, ParityKind kind, LambdaExpression lambda)
    {
        lambda = (LambdaExpression)new CaptureInliner().Visit(lambda);

        try
        {
            if (kind == ParityKind.Filter)
            {
                var sql   = context.Rows.Where((Expression<Func<ParityRow, bool>>)lambda).ToQueryString();
                var where = sql.IndexOf("\nWHERE ", StringComparison.Ordinal);
                return where < 0 ? "TRUE" : Inlined(sql, sql[(where + "\nWHERE ".Length)..]);
            }

            // Select evaluates an untranslatable top-level projection on the client and still shows
            // a query; ORDER BY has no client fallback, so it says whether EF Core translates it.
            var key = Expression.Lambda(lambda.Body, lambda.Parameters);
            ((IQueryable)context.Rows).Provider.CreateQuery<ParityRow>(
                       Expression.Call(typeof(Queryable), nameof(Queryable.OrderBy), [typeof(ParityRow), lambda.ReturnType],
                                       context.Rows.AsQueryable().Expression, Expression.Quote(key)))
                   .ToQueryString();

            var select = ((IQueryable)context.Rows).Provider.CreateQuery(
                                    Expression.Call(typeof(Queryable), nameof(Queryable.Select), [typeof(ParityRow), lambda.ReturnType],
                                                    context.Rows.AsQueryable().Expression, Expression.Quote(lambda)))
                                .ToQueryString();
            var from = select.IndexOf("\nFROM ", StringComparison.Ordinal);
            var begin = select.IndexOf("SELECT ", StringComparison.Ordinal) + "SELECT ".Length;
            return Inlined(select, select[begin..from]);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    // What EF Core evaluated itself is a parameter of the query, declared in front of it: a comment
    // on PostgreSQL, a DECLARE on SQL Server. Its value goes into its place, and the text on one line.
    private static string Inlined(string query, string part)
    {
        foreach (Match match in Regex.Matches(query, @"^-- (@\w+)='(.*?)'(.*)$", RegexOptions.Multiline))
            part = Regex.Replace(part, match.Groups[1].Value + @"\b", match.Groups[3].Value.Contains("Int", StringComparison.Ordinal) ? match.Groups[2].Value : "'" + match.Groups[2].Value + "'");
        foreach (Match match in Regex.Matches(query, @"^DECLARE (@\w+) [^=]+ = (.+);\r?$", RegexOptions.Multiline))
            part = Regex.Replace(part, match.Groups[1].Value + @"\b", match.Groups[2].Value);

        return Regex.Replace(part, @"\s+", " ").Trim();
    }

    private sealed class CaptureInliner : ExpressionVisitor
    {
        protected override Expression VisitMember(MemberExpression node)
            => node.Expression is ConstantExpression closure
                   ? Expression.Constant(node.Member is FieldInfo field ? field.GetValue(closure.Value) : ((PropertyInfo)node.Member).GetValue(closure.Value),
                                         node.Type)
                   : base.VisitMember(node);
    }
}
