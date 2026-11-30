using System.Collections.Frozen;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;

/// <summary>
/// The words PostgreSQL does not take for a name where a collation, an operator class, an access
/// method or an extension is named: written bare, such a word is a syntax error, and
/// <c>asc</c> and <c>desc</c> behind a key are its order (issue 284). They are the words it
/// does not take bare for an index, a table, a column or a constraint either (issue 304).
/// </summary>
/// <remarks>
/// <para>
/// The list is the server's: the words <c>pg_get_keywords()</c> gives the category <c>R</c>,
/// reserved, or <c>T</c>, reserved but a function or a type. Those are the keywords the grammar
/// leaves out of a name there (its <c>ColId</c>); the words of the other two categories are
/// taken bare, and are written bare as they were. PostgreSQL 16 and 18 give the same 101.
/// </para>
/// <para>
/// <c>PgIndexLiveTests</c> holds it against the server it runs on, in both directions: a word
/// the server reserves that is missing here would be written bare, and a word here the server
/// does not reserve moves a statement for nothing. Npgsql's own list is not asked: its helper
/// writes <c>collation</c>, <c>system_user</c> and <c>tablesample</c> bare (11.0.0).
/// </para>
/// </remarks>
internal static class PgReservedWords
{
    /// <summary>Every word, in lower case, as the server gives it.</summary>
    public static IReadOnlyCollection<string> All => Words;

    /// <summary>Whether a name, as it is written bare, is one of the words.</summary>
    public static bool Contains(string name) => Words.Contains(name);

    private static readonly FrozenSet<string> Words = FrozenSet.ToFrozenSet(
    [
        "all", "analyse", "analyze", "and", "any", "array", "as", "asc", "asymmetric", "authorization",
        "binary", "both", "case", "cast", "check", "collate", "collation", "column", "concurrently",
        "constraint", "create", "cross", "current_catalog", "current_date", "current_role",
        "current_schema", "current_time", "current_timestamp", "current_user", "default", "deferrable",
        "desc", "distinct", "do", "else", "end", "except", "false", "fetch", "for", "foreign", "freeze",
        "from", "full", "grant", "group", "having", "ilike", "in", "initially", "inner", "intersect",
        "into", "is", "isnull", "join", "lateral", "leading", "left", "like", "limit", "localtime",
        "localtimestamp", "natural", "not", "notnull", "null", "offset", "on", "only", "or", "order",
        "outer", "overlaps", "placing", "primary", "references", "returning", "right", "select",
        "session_user", "similar", "some", "symmetric", "system_user", "table", "tablesample", "then",
        "to", "trailing", "true", "union", "unique", "user", "using", "variadic", "verbose", "when",
        "where", "window", "with",
    ], StringComparer.Ordinal);
}
