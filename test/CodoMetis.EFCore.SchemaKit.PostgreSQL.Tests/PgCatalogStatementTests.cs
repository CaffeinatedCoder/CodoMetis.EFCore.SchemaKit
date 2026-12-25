using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Internal;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// The statements the verifier sends that name anything of the catalog's, read for a name
/// without its schema (#292). PostgreSQL finds a relation and a type in the session's temporary
/// schema ahead of <c>pg_catalog</c>, and a function wherever the search path has it first, so
/// an unqualified name is one a session can put something else under. The live tests show the
/// hole for the names they try; this one holds every name, also one added later. A statement
/// added to the reader or to the shadow gets its line here.
/// </summary>
[TestClass]
public sealed partial class PgCatalogStatementTests
{
    private static readonly (string Of, string Text)[] Statements =
    [
        ("the reader", PgCatalog.Query),
        ("the shadow's columns", PgCatalog.ShadowQuery),
        ("the settings put aside", PgCatalog.UnderItsOwnSettings("")),
        ("the temporary schema's name", PgShadow.TemporarySchemaQuery),
        ("the shadow's literals", PgShadow.PlainLiterals),
        ("the row guard's function", PgFunctionCatalog.Query),
        ("the row guards", PgTriggerCatalog.Query),
    ];

    // What stands in front of a parenthesis and is no function: SQL's own COALESCE, and the
    // aliases that list their columns.
    private static readonly HashSet<string> NoFunctions = ["coalesce", "q", "e", "base", "asked", "tree", "f", "parts", "v"];

    // What stands behind FROM or JOIN and is no table of the catalog's: the queries' own recursive lists.
    private static readonly HashSet<string> NoCatalogTables = ["base", "tree", "parts"];

    [GeneratedRegex(@"'(?:[^']|'')*'")]
    private static partial Regex Literal();

    [GeneratedRegex(@"'((?:[^']|'')*)'::pg_catalog\.reg[a-z]+")]
    private static partial Regex NameInALiteral();

    [GeneratedRegex(@"(?<![\w.])([a-z_][a-z0-9_]*)\s*\(")]
    private static partial Regex CallWithoutASchema();

    [GeneratedRegex(@"\b([a-z_][a-z0-9_]*)\.[a-z_][a-z0-9_]*\s*\(")]
    private static partial Regex CallWithASchema();

    [GeneratedRegex(@"\b(?:FROM|JOIN)\s+([a-z_][a-z0-9_.]*)")]
    private static partial Regex Relation();

    [GeneratedRegex(@"::\s*([A-Za-z_""][A-Za-z0-9_."" ]*)")]
    private static partial Regex Cast();

    [TestMethod]
    public void Every_name_of_the_catalogs_carries_its_schema()
    {
        List<string> unqualified = [];
        var (calls, relations, casts, literals) = (0, 0, 0, 0);

        foreach (var (of, statement) in Statements)
        {
            // A name inside a regtype or regproc literal is looked up as one outside it is.
            foreach (Match name in NameInALiteral().Matches(statement))
            {
                literals++;
                if (!name.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)) unqualified.Add($"{of}: the name {name.Value}");
            }

            var text = Literal().Replace(statement, "''");

            foreach (Match call in CallWithoutASchema().Matches(text))
                if (!NoFunctions.Contains(call.Groups[1].Value)) unqualified.Add($"{of}: the function {call.Groups[1].Value}");

            foreach (Match call in CallWithASchema().Matches(text))
            {
                calls++;
                if (call.Groups[1].Value != "pg_catalog") unqualified.Add($"{of}: the function {call.Value}");
            }

            foreach (Match relation in Relation().Matches(text))
            {
                if (NoCatalogTables.Contains(relation.Groups[1].Value)) continue;
                relations++;
                if (!relation.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)) unqualified.Add($"{of}: the table {relation.Groups[1].Value}");
            }

            foreach (Match cast in Cast().Matches(text))
            {
                casts++;
                if (!cast.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)) unqualified.Add($"{of}: the type {cast.Groups[1].Value.Trim()}");
            }
        }

        Assert.AreEqual("", string.Join("\n", unqualified.Distinct()));

        // The patterns found what they are for: a statement rewritten into a form they do not read would pass on nothing.
        Assert.IsTrue(calls >= 44 && relations >= 47 && casts >= 28 && literals >= 15, $"{calls} calls, {relations} tables, {casts} casts and {literals} names in literals were read.");
    }

    [GeneratedRegex(@"\(\d+, (?<asked>.+?), '(?<flag>[a-z]+)', ")]
    private static partial Regex Flag();

    /// <summary>
    /// Every flag the two statements read is in the table of what is changed on a partition, which
    /// the live test goes through (#593): one that is read of the table alone, or added without its
    /// row, fails here. Whether an index is a primary key's is asked of the index itself, since the
    /// partition's copy may be the partition's own key.
    /// </summary>
    [TestMethod]
    public void Every_flag_read_of_a_copy_is_one_a_test_changes_on_a_partition()
    {
        var ofAnIndex = Flag().Matches(PgCatalog.Query).ToDictionary(flag => flag.Groups["flag"].Value, flag => flag.Groups["asked"].Value);
        var ofAGuard = Flag().Matches(PgTriggerCatalog.Query).ToDictionary(flag => flag.Groups["flag"].Value, flag => flag.Groups["asked"].Value);

        CollectionAssert.AreEqual(new[] { "indisprimary" }, ofAnIndex.Where(flag => flag.Value == "x.indexrelid = c.oid").Select(flag => flag.Key).ToList());
        CollectionAssert.AreEquivalent(
            ofAnIndex.Keys.Except(["indisprimary"]).ToList(),
            CatalogColumns.CopiesOfAnIndex.Concat(CatalogColumns.CopiesOfAConstraint).Select(change => change.Flag).ToList());
        CollectionAssert.AreEquivalent(ofAGuard.Keys.ToList(), CatalogColumns.CopiesOfAGuard.Select(change => change.Flag).ToList());
    }

    /// <summary>
    /// The patterns against the statements as <c>main</c> had them: each kind of name without
    /// its schema is one the test above reports.
    /// </summary>
    [TestMethod]
    [DataRow("SELECT c.relname::text FROM pg_class c", "the type text", "the table pg_class")]
    [DataRow("SELECT pg_get_expr(i.indpred, i.indrelid) FROM pg_catalog.pg_index i LEFT JOIN pg_am am ON true", "the function pg_get_expr", "the table pg_am")]
    [DataRow("SELECT 'anyarray'::pg_catalog.regtype, count(*) FILTER (WHERE true)", "the name 'anyarray'::pg_catalog.regtype", "the function count")]
    [DataRow("SELECT other.format('%I', x)::\"text\" FROM unnest(@a, @b) AS q(a, b)", "the function other.format(", "the function unnest")]
    public void A_name_without_its_schema_is_one_the_patterns_find(string statement, string first, string second)
    {
        var found = string.Join(
            "\n",
            NameInALiteral().Matches(statement).Where(name => !name.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)).Select(name => $"the name {name.Value}")
                .Concat(CallWithoutASchema().Matches(Literal().Replace(statement, "''")).Where(call => !NoFunctions.Contains(call.Groups[1].Value)).Select(call => $"the function {call.Groups[1].Value}"))
                .Concat(CallWithASchema().Matches(statement).Where(call => call.Groups[1].Value != "pg_catalog").Select(call => $"the function {call.Value}"))
                .Concat(Relation().Matches(statement).Where(relation => !relation.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)).Select(relation => $"the table {relation.Groups[1].Value}"))
                .Concat(Cast().Matches(statement).Where(cast => !cast.Groups[1].Value.StartsWith("pg_catalog.", StringComparison.Ordinal)).Select(cast => $"the type {cast.Groups[1].Value.Trim()}")));

        StringAssert.Contains(found, first);
        StringAssert.Contains(found, second);
    }
}
