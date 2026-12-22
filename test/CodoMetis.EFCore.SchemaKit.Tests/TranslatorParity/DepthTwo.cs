using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.Tests.TranslatorParity;

/// <summary>
/// A way in which the translator's text and EF Core's differ on purpose, told by the two texts and
/// not by a row, so that a row the catalogue makes tomorrow is judged as today's are.
/// </summary>
/// <param name="Name">What the live lane reports the pairs under.</param>
/// <param name="Reason">Why nothing is to be done about it.</param>
/// <param name="Served">Whether PostgreSQL's planner uses the index all the same. The live lane holds each class to it.</param>
/// <param name="Has">Whether a row's two texts differ this way.</param>
internal sealed record AcceptedDifference(string Name, string Reason, bool Served, Func<ParityResult, bool> Has)
{
    /// <summary>Whether the two are one expression by the rules, and only the server says that the query is not served.</summary>
    public bool ByTheServerAlone { get; init; }
}

/// <summary>The depth-two sweep: its results, and what they are held against.</summary>
internal static partial class DepthTwo
{
    private static readonly Lazy<IReadOnlyList<ParityResult>> Cached = new(() => Run(ParitySweep.OfflineConnection));

    public static IReadOnlyList<ParityResult> Results => Cached.Value;

    public static IReadOnlyList<ParityResult> Run(string connection) => ParitySweep.Run(connection, DepthTwoCatalogue.Build(DepthTwoTables.Of(Shipped.Spelling)));

    private static readonly IReadOnlySet<string> AllRules = PostgresCanonicalForm.Rules.Concat(PostgresCanonicalForm.DepthTwoRules).ToHashSet();

    /// <summary>The first that fits says what a pair is.</summary>
    public static readonly IReadOnlyList<AcceptedDifference> Accepted =
    [
        new("HasValue of a converted flag",
            "EF Core 11.0.0 takes the HasValue of a bool? with a converter for true of every row. C# and the translator ask the column.",
            Served: false, row => row.Case.Lambda.Contains("x.NFlag.HasValue", StringComparison.Ordinal)),

        new("a converted flag beside a computed boolean",
            "Neither text is SQL the server takes: a flag stored as text is no boolean (42883). To be refused when the model is built (#549).",
            Served: false, row => ConvertedFlagBesideAComputedOne().IsMatch(row.Case.Lambda)) { ByTheServerAlone = true },

        new("a comparison with a captured null",
            "Null whatever the row holds. A < or > with null is false of every row to C#, and no query is written with one.",
            Served: false, row => ComparisonWithNull().IsMatch(row.Package!)),

        new("a part that is true of every row",
            "x.NInt == null || x.NInt != null: EF Core leaves it out of the query. It is no one test but two that make up all there is, and folding them is not copied.",
            Served: false, row => Tautology().IsMatch(row.Package!)) { ByTheServerAlone = true },

        new("a required member of a document",
            "No table promises that a document has the key of a member: one written before the class got the property lacks it. The null test and the ?? stay, and EF Core's query "
            + "drops both by the model's word.",
            Served: false, row => row.Case.Lambda.Contains("x.Doc.", StringComparison.Ordinal) && (row.Package!.Contains(" IS N", StringComparison.Ordinal) || row.Package.Contains("coalesce(", StringComparison.Ordinal))),

        new("the same for every row",
            "A condition that reads no row, or that is true of every row or of none, whatever the row holds: EF Core evaluates it and leaves it out of the query. "
            + "Folding a constant is not copied, and no index is declared on purpose with one.",
            Served: false, row => row.EfCore is "TRUE" or "FALSE" || !Column().IsMatch(row.EfCore!) || row.Case.Lambda.Contains("\"ab\" ??", StringComparison.Ordinal)),

        new("the literal of a float",
            "EF Core writes 0.1f as 0.1, a numeric no real is equal to; the translator the double the float is (#127).",
            Served: false, row => row.Case.Lambda.Contains("0.1f", StringComparison.Ordinal)),

        new("the narrowing by the other side's mapping",
            "EF Core reads a computed operand by the mapping of what it is compared with: a length beside a short is cast to a smallint, which fails for a longer text, and a "
            + "?? of an int and a long is an int. Not copied.",
            Served: false, row => row.EfCore!.Contains("::smallint", StringComparison.Ordinal)
                                  || (row.Case.Lambda.Contains("(x.NInt ?? x.NLong)", StringComparison.Ordinal) || row.Case.Lambda.Contains("(x.NInt ?? 5L)", StringComparison.Ordinal))
                                  && row.Package!.Contains("CAST(\"", StringComparison.Ordinal)),

        new("a key that is a column under a widening",
            "A key that is one property is that column, whatever number type the lambda makes of it.",
            Served: false, row => row.Case.Kind == ParityKind.Expression && row.Case.Lambda is "x => ((long)x.Int)" or "x => ((long?)x.NInt)"),

        new("the negation of a converted flag",
            "The comparison with the other of the two values a converter writes; PostgreSQL proves the one from the other.",
            Served: true, row => row.Case.Lambda.Contains("x.Flag", StringComparison.Ordinal) && row.Package!.Contains("NOT", StringComparison.Ordinal)),
    ];

    /// <summary>Whether the two texts are one expression once PostgreSQL's own rewrites are done to both.</summary>
    public static bool IsOneExpression(ParityResult row) => row.Outcome == ParityOutcome.Agree || row.Outcome == ParityOutcome.Differ && AgreeUnder(row, AllRules);

    public static bool AgreeUnder(ParityResult row, IReadOnlySet<string> rules)
    {
        try
        {
            return PostgresCanonicalForm.Of(row.Package!, rules) == PostgresCanonicalForm.Of(row.EfCore!, rules);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>The rules without which a row's two texts are not one expression.</summary>
    public static IEnumerable<string> RulesNeeded(ParityResult row)
        => PostgresCanonicalForm.DepthTwoRules.Where(rule => !AgreeUnder(row, AllRules.Where(other => other != rule).ToHashSet()));

    public static AcceptedDifference? AcceptedAs(ParityResult row) => Accepted.FirstOrDefault(accepted => accepted.Has(row));

    [GeneratedRegex(@"x\.Flag [!=]= (x\.\w+\.HasValue|\()|(\.HasValue|\)) [!=]= x\.Flag")]
    private static partial Regex ConvertedFlagBesideAComputedOne();

    [GeneratedRegex("(<|<=|>|>=) NULL")]
    private static partial Regex ComparisonWithNull();

    [GeneratedRegex("\"(\\w+)\" IS NULL\\)* OR \"\\1\" IS NOT NULL|\"(\\w+)\" IS NOT NULL OR (?:\\(\"\\2\" <> 5 OR )?\"\\2\" IS NULL")]
    private static partial Regex Tautology();

    [GeneratedRegex("\"[A-Z]")]
    private static partial Regex Column();
}
