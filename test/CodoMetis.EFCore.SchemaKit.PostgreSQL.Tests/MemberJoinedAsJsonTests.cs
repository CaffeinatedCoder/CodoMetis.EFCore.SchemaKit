using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using Microsoft.EntityFrameworkCore;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A <c>string</c> member of a JSON document that states <c>json</c> or <c>jsonb</c> (issue 693, decided by the maintainer on
/// 2026-12-26): it is read as JSON, with the quotes JSON has around a text, in EF Core's query too. Joined it is refused in a
/// condition and left in a key. <c>OwnOperatorKeyLiveTests</c> follows the way out to the rows.
/// </summary>
[TestClass]
public sealed class MemberJoinedAsJsonTests
{
    private static string? Refusal(Expression<Func<Satchel, bool>> where, string stated = "json")
    {
        using var context = new SatchelContext(pg => [pg.BTree(x => x.Id, where: where, name: "ix")], stated: stated);
        try { _ = context.Statements(); return null; }
        catch (NotSupportedException refused) { return refused.Message; }
    }

    private const string WayOut = "Read each out of the document as a text by SQL with the path of the document, Sql.Raw<string>(\"… {Document} …\"): a cast of the member to a text keeps the quotes.";

    /// <summary>Whatever stands beside it: a text column in front makes a text of a <c>jsonb</c> column, and keeps the quotes of a member.</summary>
    [TestMethod]
    public void It_is_refused_in_a_condition_beside_everything()
    {
        Expression<Func<Satchel, bool>>[] conditions =
        [
            x => x.Papers.J + x.Code == "a", x => x.Code + x.Papers.J == "a", x => x.Papers.J + "a" == "a", x => "a" + x.Papers.J == "a", x => x.Code + Sql.Unchecked((object)x.Papers.J) == "a",
            x => x.Total + x.Code + x.Papers.J == "a", x => (x.Code + x.Papers.J).Length > 3, x => x.Total > 1 && !(x.Papers.J + x.Code == "a"), x => x.Papers.J + x.Papers.Plain == "a",
        ];
        foreach (var where in conditions)
        {
            var message = Refusal(where);
            Assert.IsNotNull(message, where.ToString());
            StringAssert.Contains(message, "with the quotes JSON has around a text: '");
            StringAssert.Contains(message, "' is stated as json. The condition would hold");
            StringAssert.EndsWith(message, WayOut);
        }

        StringAssert.Contains(Refusal(x => x.Papers.J + x.Papers.K + x.Papers.Slip.J == "a"), ": 'x.Papers.J' is stated as json and 'x.Papers.K' is stated as jsonb and 'x.Papers.Slip.J' is stated as json. The");
        StringAssert.Contains(Refusal(x => x.Code + x.Papers.Nj == "a"), ": 'x.Papers.Nj' is stated as json. The");
        // One type to the server, whichever of the two each states, and a column beside a member as well.
        StringAssert.Contains(Refusal(x => x.Code + (x.Papers.Nj ?? x.Papers.K) == "a"), ": '(x.Papers.Nj ?? x.Papers.K)' is stated as json. The");
        StringAssert.Contains(Refusal(x => x.Code + (x.MaybeDoc ?? x.Papers.K) == "a"), ": '(x.MaybeDoc ?? x.Papers.K)' is stated as jsonb. The");
    }

    /// <summary>
    /// A column is named with it where the server merges the two, or where the way out alone would leave one that can be null
    /// without its cast; and not where a text stands in front of it.
    /// </summary>
    [TestMethod]
    public void A_column_is_named_beside_it_where_it_is_no_text_either()
    {
        var merged = Refusal(x => x.Doc + x.Papers.J + x.MaybeDoc == "a");
        StringAssert.Contains(merged, "not as texts: 'x.Doc' is stored as jsonb and 'x.MaybeDoc' is stored as jsonb. The");
        StringAssert.Contains(merged, "'x.Papers.J' is stated as json. The");
        // The columns first, since the way out of the members ends the message.
        StringAssert.EndsWith(merged, WayOut);
        StringAssert.Contains(Refusal(x => x.Papers.J + x.Papers.K + x.MaybeDoc == "a"), "'x.MaybeDoc' is stored as jsonb.");

        foreach (var where in new Expression<Func<Satchel, bool>>[]
                 {
                     x => x.Code + x.Doc + x.Papers.J == "a", x => x.Papers.J + "a" + x.Doc == "a", x => x.Papers.J + (x.Total + (x.MaybeDoc + x.Code)) == "a", x => x.Papers.J + x.MaybeDoc == "a",
                 })
            Assert.DoesNotContain("is stored as", Refusal(where)!, where.ToString());
    }

    [TestMethod]
    public void Every_kind_with_a_condition_is_refused()
    {
        Expression<Func<Satchel, bool>> where = x => x.Code + x.Papers.J == "a";
        foreach (var kind in new Func<PgSchema<Satchel>, IPgDeclaration<Satchel>>[]
                 {
                     pg => pg.BTree(x => x.Id, where: where), pg => pg.Unique(x => x.Id, where: where), pg => pg.DeleteGuard("rc", when: where),
                     pg => pg.Exclusion(pg.WithUncheckedOperator(x => x.Total, "<>"), where: where), pg => pg.BTree(x => x.Id).AndWhere(where),
                 })
        {
            using var context = new SatchelContext(pg => [kind(pg)], guarded: true);
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => _ = context.Model).Message, "'x.Papers.J' is stated as json");
        }
    }

    /// <summary>By the store type a model may state: refused exactly where what the dialect reads the member by is a <c>jsonb</c>.</summary>
    [TestMethod]
    [DataRow("json", "\"Papers\" -> 'J'", true)]
    [DataRow("jsonb", "\"Papers\" -> 'J'", true)]
    [DataRow("JSONB", "CAST(\"Papers\" ->> 'J' AS JSONB)", true)]
    [DataRow("\"jsonb\"", "\"Papers\" ->> 'J'", false)]
    [DataRow("pg_catalog.jsonb", "\"Papers\" ->> 'J'", false)]
    [DataRow("text", "\"Papers\" ->> 'J'", false)]
    [DataRow("xml", "\"Papers\" ->> 'J'", false)]
    [DataRow("jsonpath", "\"Papers\" ->> 'J'", false)]
    [DataRow("ltree", "\"Papers\" ->> 'J'", false)]
    [DataRow("character varying(10)", "\"Papers\" ->> 'J'", false)]
    public void What_is_refused_is_what_is_read_as_JSON(string stated, string read, bool isReadAsJson)
    {
        using var context = new SatchelContext(pg => [pg.BTree(x => x.Papers.J + x.Code, name: "ix")], stated: stated);
        Assert.AreEqual($"((({read}) || \"Code\"))", context.Key("ix"));
        Assert.AreEqual(isReadAsJson, Refusal(x => x.Papers.J + x.Code == "a", stated) is not null);
    }

    /// <summary>What is not joined, and what is read as a text, is taken as before, the way out among it.</summary>
    [TestMethod]
    public void What_is_no_such_concatenation_is_taken()
    {
        foreach (var where in new Expression<Func<Satchel, bool>>[]
                 {
                     x => x.Papers.Plain + x.Papers.Xml == "a", x => x.Papers.J == x.Papers.K, x => x.Papers.Nj != null, x => x.Code + Sql.Raw<string>("{Papers} ->> 'J'") == "a",
                     x => x.Code + Sql.Raw<string>("{Papers.Slip.J} #>> '{}'") == "a",
                 })
            Assert.IsNull(Refusal(where), where.ToString());
    }

    /// <summary>A key is the text EF Core's query has, for every such member beside every operand.</summary>
    [TestMethod]
    public void A_key_is_what_EF_Cores_query_has()
    {
        static string Plain(string sql) => sql.Replace("s.", "").Replace("(", "").Replace(")", "").Replace("::text", "").Replace("COALESCE", "coalesce").Trim();

        Expression<Func<Satchel, string>>[] keys =
        [
            x => x.Papers.J + x.Code, x => x.Code + x.Papers.J, x => x.Papers.J + x.Papers.K, x => x.Papers.J + "1", x => "1" + (x.Papers.J + x.Code), x => x.Papers.Nj + x.Code, x => x.Code + x.Papers.Slip.J,
            x => x.Doc + x.Papers.J, x => x.Papers.J + (x.Doc + x.Code), x => x.Papers.J + x.Papers.Plain, x => x.Code + (x.Papers.Nj ?? x.Papers.K), x => x.Papers.J + x.Body, x => x.Body + (x.Papers.J + x.Code),
        ];
        using var context = new SatchelContext(pg => [.. keys.Select((key, i) => pg.BTree(key, name: $"ix_{i}"))]);
        foreach (var (key, i) in keys.Select((key, i) => (key, i)))
        {
            var query = context.Set<Satchel>().Select(key).ToQueryString();
            Assert.AreEqual(Plain(query["SELECT ".Length..query.IndexOf("FROM", StringComparison.Ordinal)]), Plain(context.Key($"ix_{i}")), key.ToString());
        }
    }
}
