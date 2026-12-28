using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.SqlServer.Tests.Harness;

/// <summary>A row of the depth-two catalogue on SQL Server: the lambda, what the package wrote for it, or why it is refused, and what EF Core's query has.</summary>
internal sealed record DepthTwoResult(ParityCase Case, LambdaExpression Lambda, string? Package, string? EfCore, string? Refused)
{
    /// <summary>Whether the two texts are one expression to SQL Server.</summary>
    public bool Agree { get; init; }

    /// <summary>A condition as it is stored, which is what the package judges as the filter of an index.</summary>
    public SqlTemplate? Filter { get; init; }

    public override string ToString() => $"{Case.Kind}: {Case.Lambda}\n    package: {Package ?? Refused}\n    EF Core: {EfCore ?? "-"}";
}

/// <summary>A way in which the package's text and EF Core's differ on purpose, told by the two texts and not by a row.</summary>
/// <param name="Name">What a test reports the rows under.</param>
/// <param name="Reason">Why nothing is to be done about it.</param>
/// <param name="Has">Whether a row's two texts differ this way.</param>
internal sealed record AcceptedDifference(string Name, string Reason, Func<DepthTwoResult, bool> Has);

/// <summary>
/// The kernel's depth-two catalogue (issue 548) with this package's spelling and EF Core's SQL
/// Server provider. The kernel shows this project nothing internal, so a lambda becomes SQL the way
/// it does for a package: declared on a model and read when that is finalized.
/// </summary>
internal static partial class DepthTwoSweep
{
    private static readonly Lazy<IReadOnlyList<DepthTwoResult>> Cached = new(Run);

    public static IReadOnlyList<DepthTwoResult> Results => Cached.Value;

    public static DbContextOptions<ParityQueryContext> Options(string? connection = null)
        => new DbContextOptionsBuilder<ParityQueryContext>().UseSqlServer(connection ?? Contexts.Offline).Options;

    private static IReadOnlyList<DepthTwoResult> Run()
    {
        var cases = DepthTwoCatalogue.Build(DepthTwoTables.Of(SqlServerSchema.Spelling));
        var lambdas = ParityRows.Compile(cases);

        // Where the lambda is written, and then the rest on a model.
        var refused = new string?[cases.Count];
        var package = new string?[cases.Count];
        var filters = new SqlTemplate?[cases.Count];
        List<(int Row, SpelledSql Declaration)> taken = [];
        for (var i = 0; i < cases.Count; i++)
        {
            if (lambdas[i] is not { } lambda) continue;
            try
            {
                var name = $"r{i}";
                taken.Add((i, cases[i].Kind == ParityKind.Filter
                    ? new SpelledSql(name) { Where = Predicate.Of((Expression<Func<ParityRow, bool>>)lambda.InMarker(), SqlServerSchema.Spelling) }
                    : new SpelledSql(name) { Value = KeyTarget.Of(lambda.InMarker(), SqlServerSchema.Spelling) }));
            }
            catch (NotSupportedException e)
            {
                refused[i] = e.Message;
            }
        }

        Parallel.ForEach(taken.Chunk(500), some => Bind(some, package, filters, refused));

        var options = Options();
        using var contexts = new ThreadLocal<ParityQueryContext>(() => new ParityQueryContext(options), trackAllValues: true);
        var results = new DepthTwoResult?[cases.Count];
        Parallel.For(0, cases.Count, i =>
        {
            if (lambdas[i] is not { } lambda) return;
            var efCore = package[i] is null ? null : ParityRows.EfCoreSql(contexts.Value!, cases[i].Kind, lambda) is { } sql ? DocumentMember().Replace(Alias().Replace(sql, ""), "[Doc_$1]") : null;
            results[i] = new DepthTwoResult(cases[i], lambda, package[i], efCore, refused[i]) { Agree = efCore is not null && OneShape(package[i]!, efCore), Filter = filters[i] };
        });

        foreach (var context in contexts.Values) context.Dispose();
        return results.OfType<DepthTwoResult>().ToList();
    }

    public static bool OneShape(string package, string efCore)
    {
        try
        {
            return TSqlShape.Of(package) == TSqlShape.Of(efCore);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    // ── What the two texts may differ in ──

    private static readonly IReadOnlySet<string> Rules = PostgresCanonicalForm.Rules.Concat(PostgresCanonicalForm.DepthTwoRules).ToHashSet();

    /// <summary>
    /// Whether the two texts are one condition once each is written the shortest way: the rules the
    /// kernel's sweep has for PostgreSQL's planner, which are true of any database, over the text
    /// with SQL Server's spellings of a name, a string and a boolean read as that parser reads them.
    /// Whether SQL Server takes the index for the query is <c>SqlServerDepthTwoLiveTests</c>' to say.
    /// </summary>
    public static bool IsOneExpression(DepthTwoResult row)
    {
        if (row.Agree) return true;
        if (row.EfCore is null) return false;

        try
        {
            return PostgresCanonicalForm.Of(Standard(row.Package!), Rules) == PostgresCanonicalForm.Of(Standard(row.EfCore), Rules);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static string Standard(string sql)
        => Name().Replace(sql.Replace("N'", "'", StringComparison.Ordinal).Replace("CAST(1 AS bit)", "TRUE", StringComparison.Ordinal).Replace("CAST(0 AS bit)", "FALSE", StringComparison.Ordinal), "\"$1\"");

    // The spelling hands a member of a document on as its path, and the dialect writes it: a member
    // is one operand to both texts here.
    [GeneratedRegex(@"(?:CAST\()?JSON_VALUE\(\[Doc\], '\$\.(\w+)'\)(?: AS \w+(?:\([^)]*\))?\))?")]
    private static partial Regex DocumentMember();

    [GeneratedRegex(@"\[(\w+)\]")]
    private static partial Regex Name();

    [GeneratedRegex(@"\[[A-Z]")]
    private static partial Regex Column();

    [GeneratedRegex(@"^\[\w+\] IS (NOT )?NULL$")]
    private static partial Regex NullTestAlone();

    [GeneratedRegex(@"ISNULL\((CAST\()?\[\w+\]( AS bigint\))?, (CAST\()?\[\w+\]( AS bigint\))?\)")]
    private static partial Regex WiderFirst();

    public static readonly IReadOnlyList<AcceptedDifference> Accepted =
    [
        new("HasValue of a converted flag",
            "EF Core 11.0.0 takes the HasValue of a bool? with a converter for true of every row. C# and the translator ask the column.",
            row => row.Case.Lambda.Contains("x.NFlag.HasValue", StringComparison.Ordinal)),

        new("a required member of a document",
            "No table promises that a document has the key of a member: one written before the class got the property lacks it. The null test and the ?? stay, and EF Core's query "
            + "drops both by the model's word.",
            row => row.Case.Lambda.Contains("x.Doc.", StringComparison.Ordinal) && (row.Package!.Contains(" IS N", StringComparison.Ordinal) || row.Package.Contains("ISNULL(", StringComparison.Ordinal))),

        new("the same for every row",
            "A condition that reads no row, or that is true of every row or of none: EF Core evaluates it. Folding a constant is not copied.",
            row => row.EfCore is "TRUE" or "FALSE" or "0 = 1" || !Column().IsMatch(row.EfCore!) || row.Case.Lambda.Contains("\"ab\" ??", StringComparison.Ordinal)),

        new("the narrowing by the other side's mapping",
            "EF Core reads a computed operand and a value by the mapping of what it is compared with, a smallint beside a short. Not copied.",
            row => row.EfCore!.Contains("AS smallint)", StringComparison.Ordinal) || row.EfCore.Contains("AS tinyint)", StringComparison.Ordinal)
                   || (row.Case.Lambda.Contains("(x.NInt ?? x.NLong)", StringComparison.Ordinal) || row.Case.Lambda.Contains("(x.NInt ?? 5L)", StringComparison.Ordinal))
                      && row.Package!.Contains(" AS bigint)", StringComparison.Ordinal)),

        new("a null test compared with true or false",
            "x.NInt.HasValue == true: the query is the null test. The package compares the bit the test is with 1, one of 0 and 1 for every row; PostgreSQL's planner "
            + "makes the null test of it, so its stored conditions keep the comparison.",
            row => row.EfCore is not null && NullTestAlone().IsMatch(row.EfCore) && row.Package!.Contains("CASE WHEN", StringComparison.Ordinal)),

        new("a narrower column beside a wider one in a ??",
            "x.NLong ?? x.Int: the query casts the int and has ISNULL. The package leaves the cast out where another operand says the wider type, as it is stored for every provider, "
            + "and writes COALESCE, whose type is the wider of the two. The two answer alike.",
            row => WiderFirst().IsMatch(row.EfCore!) && row.Package!.Contains("COALESCE(", StringComparison.Ordinal)),

        new("a ?? that ends with two texts stored in two ways",
            "x.NStr ?? (x.NAnsi + x.NVar): to EF Core a varchar and an nvarchar(50) joined are a text of no type of its own, and the query has ISNULL. The package writes COALESCE "
            + "wherever nothing says that every operand is stored by default, which answers the same and cuts nothing off.",
            row => row.Case.Lambda.Contains("x.NAnsi", StringComparison.Ordinal) && row.Package!.StartsWith("COALESCE([NStr], ", StringComparison.Ordinal) && row.EfCore!.StartsWith("ISNULL([NStr], ", StringComparison.Ordinal)),

        new("the negation of a converted flag",
            "The comparison with the other of the two values a converter writes.",
            row => row.Case.Lambda.Contains("x.Flag", StringComparison.Ordinal) && row.Package!.Contains("<>", StringComparison.Ordinal)),

        new("a key that is a column under a widening",
            "A key that is one property is that column, whatever number type the lambda makes of it.",
            row => row.Case.Kind == ParityKind.Expression && row.Case.Lambda is "x => ((long)x.Int)" or "x => ((long?)x.NInt)"),
    ];

    // ── Binding ──

    // A model refuses all its declarations for one, so a model that is refused is halved until the one is found.
    private static void Bind(ReadOnlySpan<(int Row, SpelledSql Declaration)> some, string?[] package, SqlTemplate?[] filters, string?[] refused)
    {
        try
        {
            foreach (var (row, declaration) in Bound(some.ToArray()))
            {
                filters[row] = declaration.Where?.Template;
                package[row] = Columns(declaration.Where?.Template.ToString() ?? (declaration.Value is KeyTarget.Column column ? "{" + column.Path + "}" : ((KeyTarget.Template)declaration.Value!).Sql.ToString()));
            }
        }
        catch (NotSupportedException e)
        {
            if (some.Length == 1)
            {
                refused[some[0].Row] = e.Message;
                return;
            }

            Bind(some[..(some.Length / 2)], package, filters, refused);
            Bind(some[(some.Length / 2)..], package, filters, refused);
        }
    }

    private static List<(int Row, SpelledSql Declaration)> Bound((int Row, SpelledSql Declaration)[] some)
    {
        var rows = some.ToDictionary(one => one.Declaration.Named, one => one.Row);
        return Spelled.Bound<ParityRow>(entity =>
            {
                ParityModel.Map(entity);
                entity.Metadata.Declare([.. some.Select(one => one.Declaration)]);
            })
            .Select(declaration => (rows[declaration.Named], declaration)).ToList();
    }

    /// <summary>A path as the column it is: <c>{Place.City}</c> is <c>[Place_City]</c>, and <c>{Email.Value}</c> the column of the property.</summary>
    private static string Columns(string template) => Path().Replace(template, match => $"[{match.Groups[1].Value.Replace(".Value", "", StringComparison.Ordinal).Replace('.', '_')}]");

    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9.]*)\}")]
    private static partial Regex Path();

    [GeneratedRegex(@"\[p\]\.")]
    private static partial Regex Alias();
}
