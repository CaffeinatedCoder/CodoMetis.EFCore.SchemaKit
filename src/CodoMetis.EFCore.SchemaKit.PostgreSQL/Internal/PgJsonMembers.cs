using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// What an index and an exclusion constraint cannot hold of a JSON document: a member whose
/// cast from text is not immutable.
/// </summary>
/// <remarks>
/// <para>
/// Npgsql's queries read a date or a time out of a document as
/// <c>CAST(doc -&gt;&gt; 'At' AS timestamp with time zone)</c>. That cast depends on the session
/// (<c>DateStyle</c>, <c>TimeZone</c>, <c>lc_monetary</c>), or PostgreSQL says so of it, as of a
/// cast to a range, to <c>xml</c> and to an enum (#588), and takes it neither as a
/// key nor in a condition (42P17). The same member written as text is taken, and serves no query
/// EF Core writes. So it is refused where the model is resolved, with the member named: the
/// migration would fail when it is applied, and a text fallback would be an index nobody uses.
/// </para>
/// <para>
/// The list is the server's, asked on 16 and 18 for every type <see cref="PgKeyTypes" /> knows
/// (<c>The_casts_an_index_refuses_are_the_servers</c>). An enum has a name of the model's, so the
/// model is asked for its enums. An enum's owner can make an immutable cast of their own, which the
/// server takes and no model says: refused all the same. A domain and a range type of the model's
/// own are the server's to judge. It is the
/// index's and the constraint's rule and not the dialect's: a trigger may read such a member.
/// </para>
/// </remarks>
internal static class PgJsonMembers
{
    private static readonly FrozenSet<string> RefusedTypes = FrozenSet.ToFrozenSet(
        [
            "date", "time without time zone", "time with time zone", "timestamp without time zone", "timestamp with time zone",
            "interval", "money", "xml", .. PgKeyTypes.Ranges, .. PgKeyTypes.Multiranges,
        ],
        StringComparer.Ordinal);

    /// <summary>The types whose cast from text an index refuses, by PostgreSQL's own names, for the test that asks the server.</summary>
    public static IReadOnlyCollection<string> Refused => RefusedTypes;

    /// <summary>
    /// Whether a cast from text to this store type is one an index refuses, for a type of
    /// PostgreSQL's own. A precision is no part of the rule: <c>timestamp(3) with time zone</c> is
    /// the same cast.
    /// </summary>
    public static bool IsRefused(string storeType) => PgKeyTypes.NameOf(storeType) is { } name && RefusedTypes.Contains(name);

    /// <summary>
    /// A finding for each member among the paths whose cast PostgreSQL takes neither as a key nor in
    /// a condition. The caller attaches them to a part of its statement: thrown where the
    /// declaration is resolved, they would keep a project from leaving a snapshot that holds one (#545).
    /// </summary>
    /// <param name="resolver">The resolver of the declaration.</param>
    /// <param name="own">The context's own model, which declares its enums. The findings are said of no other.</param>
    /// <param name="paths">Every path its keys and its condition read.</param>
    /// <param name="what">What the finding calls the object.</param>
    public static IEnumerable<SchemaDiagnostic> NotImmutable(TableResolver resolver, IReadOnlyModel own, IEnumerable<string> paths, string what)
    {
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            // What the server judges is the cast. A column of such a type is none, and neither is a
            // member the dialect takes out as text or as JSON whatever its type is: a member whose
            // stated type is xml, and a collection of enums, are keys PostgreSQL takes.
            if (resolver.Column(path) is not { IsColumn: false } member || !member.ToString().StartsWith("CAST(", StringComparison.Ordinal)) continue;

            var storeType = resolver.StoreType(path);
            if (IsRefused(storeType) || PgKeyTypes.IsAnEnum(own, storeType)) yield return new JsonMemberNotImmutable(what, path, storeType);
        }
    }

    /// <summary>The fragments with the findings on the first of them, where the statement that creates the object writes them.</summary>
    public static List<SqlFragment> With(this List<SqlFragment> fragments, IEnumerable<SchemaDiagnostic> findings)
        => [findings.Aggregate(fragments[0], (first, finding) => first.WithFinding(finding)), .. fragments.Skip(1)];

    /// <summary>The paths a key or a condition reads: its own, or those of its template.</summary>
    public static IEnumerable<string> PathsOf(KeyTarget target) => target switch
    {
        KeyTarget.Column column     => [column.Path],
        KeyTarget.Template template => PathsOf(template.Sql),
    };

    /// <inheritdoc cref="PathsOf(KeyTarget)" />
    public static IEnumerable<string> PathsOf(SqlTemplate template) => template.Segments.OfType<SqlSegment.Column>().Select(segment => segment.Path);
}
