using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A key with a group that EF Core's query coalesces as one operand (issue 782, decided by the maintainer on 2026-12-28): a class and what can be null, joined
/// to a text. It has the query's text. <c>CoalescedGroupKeyLiveTests</c> asks the server.
/// </summary>
[TestClass]
public sealed class CoalescedGroupKeyTests
{
    private static string Key(Expression<Func<Satchel, string>> key, string page = "xml")
    {
        using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix")], page: page);
        return context.Key("ix")[2..^2];
    }

    private static void IsTheQuery(DbContext context, Expression<Func<Satchel, string>> key, string query)
        => StringAssert.EndsWith(context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString().Replace("s.", "", StringComparison.Ordinal), "ORDER BY " + query, key.ToString());

    /// <summary>Beside EF Core's query for the same lambda, whose keyword is in capitals and whose groups have no parentheses.</summary>
    [TestMethod]
    public void It_is_what_the_query_has()
    {
        var prefix = "p";
        using var context = new SatchelContext(_ => []);
        foreach (var (key, written, query) in new (Expression<Func<Satchel, string>>, string, string)[]
                 {
                     // Joined from the left the two jsonb were merged.
                     (x => x.Doc + (x.Sheet + x.Nick), "\"Doc\" || coalesce((\"Sheet\" || \"Nick\"), '')", "\"Doc\" || COALESCE(\"Sheet\" || \"Nick\", '')"),
                     (x => x.Code + (x.Sheet + x.Nick), "\"Code\" || coalesce((\"Sheet\" || \"Nick\"), '')", "\"Code\" || COALESCE(\"Sheet\" || \"Nick\", '')"),
                     (x => x.Code + (x.Data + x.Nick), "\"Code\" || coalesce((\"Data\" || \"Nick\"), '')", "\"Code\" || COALESCE(\"Data\" || \"Nick\", '')"),
                     (x => x.Code + (x.MaybeData + x.Code), "\"Code\" || coalesce((\"MaybeData\" || \"Code\"), '')", "\"Code\" || COALESCE(\"MaybeData\" || \"Code\", '')"),
                     (x => x.Code + (x.Pairs + x.Nick), "\"Code\" || coalesce((\"Pairs\" || \"Nick\"), '')", "\"Code\" || COALESCE(\"Pairs\" || \"Nick\", '')"),
                     (x => x.Code + ((x.MaybeData ?? x.Data) + x.Nick), "\"Code\" || coalesce((coalesce(\"MaybeData\", \"Data\") || \"Nick\"), '')", "\"Code\" || COALESCE(COALESCE(\"MaybeData\", \"Data\") || \"Nick\", '')"),
                     (x => x.Code + (x.Papers.Data + x.Nick), "\"Code\" || coalesce(((decode(\"Papers\" ->> 'Data', 'base64')) || \"Nick\"), '')", "\"Code\" || COALESCE((decode(\"Papers\" ->> 'Data', 'base64')) || \"Nick\", '')"),
                     // What stands beside the group is the query's too.
                     (x => x.Code + (x.Sheet + x.Nick) + x.Total, "(\"Code\" || coalesce((\"Sheet\" || \"Nick\"), '')) || \"Total\"::text", "\"Code\" || COALESCE(\"Sheet\" || \"Nick\", '') || \"Total\"::text"),
                     (x => x.Code + (x.Sheet + x.Nick) + x.MaybeData, "(\"Code\" || coalesce((\"Sheet\" || \"Nick\"), '')) || coalesce(\"MaybeData\", '')", "\"Code\" || COALESCE(\"Sheet\" || \"Nick\", '') || COALESCE(\"MaybeData\", '')"),
                     (x => x.Doc + x.Doc + (x.Sheet + x.Nick), "(\"Doc\" || \"Doc\") || coalesce((\"Sheet\" || \"Nick\"), '')", "\"Doc\" || \"Doc\" || COALESCE(\"Sheet\" || \"Nick\", '')"),
                     (x => x.Page + (x.Data + x.Nick), "\"Page\" || coalesce((\"Data\" || \"Nick\"), '')", "\"Page\" || COALESCE(\"Data\" || \"Nick\", '')"),
                     (x => x.Code + (x.Data + x.Nick) + x.MaybePairs, "(\"Code\" || coalesce((\"Data\" || \"Nick\"), '')) || coalesce(\"MaybePairs\", '')", "\"Code\" || COALESCE(\"Data\" || \"Nick\", '') || COALESCE(\"MaybePairs\", '')"),
                     (x => x.Code + (x.Data + x.Nick) + x.MaybePage, "(\"Code\" || coalesce((\"Data\" || \"Nick\"), '')) || coalesce(\"MaybePage\", '')", "\"Code\" || COALESCE(\"Data\" || \"Nick\", '') || COALESCE(\"MaybePage\", '')"),
                     // A string in a column with a length and a class C# has the text of: both are left out where the other is null, which C# does not do.
                     (x => x.Code + (x.Short + x.MaybeData), "\"Code\" || coalesce((\"Short\" || \"MaybeData\"), '')", "\"Code\" || COALESCE(\"Short\" || \"MaybeData\", '')"),
                     (x => x.Code + (x.Ip + x.Nick), "\"Code\" || coalesce((\"Ip\" || \"Nick\"), '')", "\"Code\" || COALESCE(\"Ip\" || \"Nick\", '')"),
                     // And what stands in it.
                     (x => x.Code + (x.MaybeData + (x.Code + x.MaybeData)), "\"Code\" || coalesce(((\"MaybeData\" || \"Code\") || coalesce(\"MaybeData\", '')), '')", "\"Code\" || COALESCE(\"MaybeData\" || \"Code\" || COALESCE(\"MaybeData\", ''), '')"),
                     // A method has the length its column has, and a varchar without one has none: the whole is a text, and so its group is coalesced.
                     (x => x.Name.ToLower() + (x.Data + x.Nick), "lower(\"Name\") || coalesce((\"Data\" || \"Nick\"), '')", "lower(\"Name\") || COALESCE(\"Data\" || \"Nick\", '')"),
                     // Replace on a value has the type of the column it is handed, a text.
                     (x => "v-{c}".Replace("{c}", x.Code) + (x.Sheet + x.Nick), "replace('v-{c}', '{c}', \"Code\") || coalesce((\"Sheet\" || \"Nick\"), '')", "replace('v-{c}', '{c}', \"Code\") || COALESCE(\"Sheet\" || \"Nick\", '')"),
                     (x => (prefix + "{c}").Replace("{c}", x.Code) + (x.Sheet + x.Nick), "replace('p{c}', '{c}', \"Code\") || coalesce((\"Sheet\" || \"Nick\"), '')", "replace(@p, '{c}', \"Code\") || COALESCE(\"Sheet\" || \"Nick\", '')"),
                     // A ?? has the length of its first column, whatever stands behind it.
                     (x => x.Code + ((x.MaybeShort ?? x.Short) + x.MaybeData), "\"Code\" || coalesce((coalesce(\"MaybeShort\", \"Short\") || \"MaybeData\"), '')", "\"Code\" || COALESCE(COALESCE(\"MaybeShort\", \"Short\") || \"MaybeData\", '')"),
                     (x => x.Code + ((x.MaybeShort ?? x.Code) + x.MaybeData), "\"Code\" || coalesce((coalesce(\"MaybeShort\", \"Code\") || \"MaybeData\"), '')", "\"Code\" || COALESCE(COALESCE(\"MaybeShort\", \"Code\") || \"MaybeData\", '')"),
                     // What the query casts to a text is one, an int in front of an xml too.
                     (x => (x.Total + x.Page) + (x.Short + x.MaybePairs), "(\"Total\"::text || \"Page\") || coalesce((\"Short\" || \"MaybePairs\"), '')", "\"Total\"::text || \"Page\" || COALESCE(\"Short\" || \"MaybePairs\", '')"),
                     // For the same reason a text the lambda converts is cast behind it, with no group in the key.
                     (x => x.Name.ToLower() + x.Data + (object)x.Path, "(lower(\"Name\") || \"Data\") || \"Path\"::text", "lower(\"Name\") || \"Data\" || \"Path\"::text"),
                 })
        {
            Assert.AreEqual(written, Key(key), key.ToString());
            IsTheQuery(context, key, query);
        }
    }

    /// <summary>A group with a class in it that the query does not coalesce as one: the key has its operands in one row.</summary>
    [TestMethod]
    public void A_group_the_query_does_not_coalesce_is_its_operands()
    {
        using var context = new SatchelContext(_ => []);
        foreach (var (key, written, query) in new (Expression<Func<Satchel, string>>, string, string)[]
                 {
                     // A method and a ?? have the length of their column, the first one's, and here that is none.
                     (x => x.Code + (x.Name.ToLower() + x.MaybePairs), "(\"Code\" || lower(\"Name\")) || coalesce(\"MaybePairs\"::text, '')", "\"Code\" || lower(\"Name\") || COALESCE(\"MaybePairs\", '')"),
                     (x => x.Code + (x.Name.ToLower().ToUpper() + x.MaybeData), "(\"Code\" || upper(lower(\"Name\"))) || coalesce(\"MaybeData\"::text, '')", "\"Code\" || upper(lower(\"Name\")) || COALESCE(\"MaybeData\", '')"),
                     (x => x.Code + ((x.MaybeName ?? x.Code) + x.MaybeData), "(\"Code\" || coalesce(\"MaybeName\", \"Code\")) || coalesce(\"MaybeData\"::text, '')", "\"Code\" || COALESCE(\"MaybeName\", \"Code\") || COALESCE(\"MaybeData\", '')"),
                     // An hstore keeps its type in front of a text (NpgsqlSqlExpressionFactory), where a byte[] gives way to it. The query is NULL for a row without a Nick.
                     (x => (x.Pairs + x.Nick) + (x.Total + x.Code), "((\"Pairs\" || coalesce(\"Nick\", '')) || \"Total\") || \"Code\"", "\"Pairs\" || \"Nick\" || \"Total\"::text || \"Code\""),
                     (x => (x.Short + x.MaybePairs) + (x.Code + x.Total), "((\"Short\" || coalesce(\"MaybePairs\"::text, '')) || \"Code\") || \"Total\"", "\"Short\" || \"MaybePairs\" || \"Code\" || \"Total\"::text"),
                 })
        {
            Assert.AreEqual(written, Key(key), key.ToString());
            IsTheQuery(context, key, query);
        }

        Expression<Func<Satchel, string>> front = x => (x.Data + x.Nick) + (x.Total + x.Code);
        Assert.AreEqual("(coalesce((\"Data\" || \"Nick\"), '') || \"Total\"::text) || \"Code\"", Key(front));
        IsTheQuery(context, front, "COALESCE(\"Data\" || \"Nick\", '') || \"Total\"::text || \"Code\"");
    }

    /// <summary>
    /// A record: the query coalesces a group, PostgreSQL runs it (<c>CoalescedGroupKeyLiveTests</c>), and the key is written as it was, so its index serves no
    /// such query. What the kernel hands a spelling does not say what the query makes of these.
    /// </summary>
    [TestMethod]
    public void A_group_that_is_left_as_it_was_though_its_query_runs()
    {
        using var context = new SatchelContext(_ => []);
        foreach (var (key, written, query) in LeftAsTheyWere)
        {
            Assert.AreEqual(written, Key(key), key.ToString());
            IsTheQuery(context, key, query);
        }
    }

    internal static (Expression<Func<Satchel, string>> Key, string Written, string Query)[] LeftAsTheyWere
    {
        get
        {
            string? none = null, prefix = "p";
            return
            [
                // A second class, whose operator only the provider picks, and what the lambda converts in front of a class.
                (x => x.Code + (x.Data + (x.Data + x.Nick)), "((\"Code\" || \"Data\") || \"Data\") || coalesce(\"Nick\", '')", "\"Code\" || COALESCE(\"Data\" || \"Data\" || \"Nick\", '')"),
                (x => x.Code + ((object)x.Doc + (x.Sheet + x.Nick)), "((\"Code\" || \"Doc\") || \"Sheet\") || coalesce(\"Nick\", '')", "\"Code\" || COALESCE(\"Doc\" || \"Sheet\" || \"Nick\", '')"),
                // A value beside a class.
                (x => x.Code + (x.MaybePairs + ""), "(\"Code\" || coalesce(\"MaybePairs\"::text, '')) || ''", "\"Code\" || COALESCE(\"MaybePairs\" || '', '')"),
                (x => x.Code + (x.Data + none), "(\"Code\" || \"Data\") || ''", "\"Code\" || COALESCE(\"Data\" || NULL, '')"),
                // A method around the group, and a class in front of a text that begins with what C# boxes.
                (x => x.Code + (x.Data + x.Nick).ToLower(), "\"Code\" || lower((\"Data\" || coalesce(\"Nick\", '')))", "\"Code\" || COALESCE(lower(\"Data\" || \"Nick\"), '')"),
                (x => x.Code + ((x.Pairs + x.Nick) + (x.Total + x.Code)), "(((\"Code\" || \"Pairs\") || coalesce(\"Nick\", '')) || \"Total\") || \"Code\"", "\"Code\" || COALESCE(\"Pairs\" || \"Nick\" || \"Total\"::text || \"Code\", '')"),
                (x => x.Code + (x.MaybePairs + (x.Code + x.Total)), "((\"Code\" || coalesce(\"MaybePairs\"::text, '')) || \"Code\") || \"Total\"", "\"Code\" || COALESCE(\"MaybePairs\" || \"Code\" || \"Total\"::text, '')"),
                // A value in front of a column in an operand.
                (x => x.Code + (x.MaybePairs + (prefix ?? x.Nick)), "(\"Code\" || coalesce(\"MaybePairs\"::text, '')) || 'p'", "\"Code\" || COALESCE(\"MaybePairs\" || @prefix, '')"),
                (x => x.Code + ("v-{c}".Replace("{c}", x.Short) + x.MaybeData), "(\"Code\" || replace('v-{c}', '{c}', \"Short\")) || coalesce(\"MaybeData\"::text, '')", "\"Code\" || COALESCE(replace('v-{c}', '{c}', \"Short\") || \"MaybeData\", '')"),
                (x => x.Code + (x.MaybePairs + (x.Total + x.Code)), "((\"Code\" || coalesce(\"MaybePairs\"::text, '')) || \"Total\") || \"Code\"", "\"Code\" || COALESCE(\"MaybePairs\" || \"Total\"::text || \"Code\", '')"),
            ];
        }
    }

    /// <summary>
    /// Nothing the query coalesces as one, or a query the server rejects by the types in it: the key is written as it was.
    /// </summary>
    [TestMethod]
    public void Any_other_key_is_written_as_it_was()
    {
        var (prefix, template) = ("p", "v-{c}");
        foreach (var (key, written) in new (Expression<Func<Satchel, string>>, string)[]
                 {
                     (x => x.Doc + (x.Sheet + x.Code), "(\"Doc\" || \"Sheet\") || \"Code\""),
                     (x => x.Doc + (x.Body + x.Nick), "(\"Doc\" || \"Body\"::text) || coalesce(\"Nick\", '')"),
                     (x => x.Doc + (x.Nick + x.Sheet), "(\"Doc\" || coalesce(\"Nick\", '')) || \"Sheet\""),
                     (x => x.Code + x.Data + x.Nick, "(\"Code\" || \"Data\") || coalesce(\"Nick\", '')"),
                     (x => (x.Sheet + x.Nick) + x.Doc, "(\"Sheet\" || coalesce(\"Nick\", '')) || \"Doc\""),
                     (x => x.Total + (x.Sheet + x.Nick), "(\"Total\"::text || \"Sheet\") || coalesce(\"Nick\", '')"),
                     (x => "1" + (x.Sheet + x.Nick), "('1' || \"Sheet\"::text) || coalesce(\"Nick\", '')"),
                     (x => x.Code + (x.Sheet + "1" + x.Nick), "((\"Code\" || \"Sheet\") || '1') || coalesce(\"Nick\", '')"),
                     (x => x.Code + (x.Data + x.Nick + x.Total), "((\"Code\" || \"Data\") || coalesce(\"Nick\", '')) || \"Total\""),
                     // EF Core has no query for SQL written by hand, in the group or elsewhere in the key.
                     (x => x.Code + (x.Data + Sql.Raw<string>("{Nick}")), "(\"Code\" || \"Data\") || coalesce((\"Nick\"), '')"),
                     (x => x.Code + (x.Data + Sql.Raw<string>("lower({Code})")), "(\"Code\" || \"Data\") || coalesce((lower(\"Code\")), '')"),
                     (x => x.Code + (x.Data + (x.Nick ?? Sql.Raw<string>("{Code}"))), "(\"Code\" || \"Data\") || coalesce(coalesce(\"Nick\", (\"Code\")), '')"),
                     (x => (Sql.Raw<string>("{MaybeDoc} ->> 'a'") ?? x.Code + (x.Data + x.Nick)) + x.Code, "coalesce((\"MaybeDoc\" ->> 'a'), ((\"Code\" || \"Data\") || coalesce(\"Nick\", ''))) || \"Code\""),
                     (x => x.Code + (x.Data + Sql.Raw<string>("{Nick}").ToLower()), "(\"Code\" || \"Data\") || coalesce(lower((\"Nick\")), '')"),
                     // A value in front of a ??, which is all of it here and a parameter in the query: "MaybePairs" || 'p' is no hstore (42601).
                     (x => x.Code + (x.MaybePairs + (prefix ?? x.Nick)), "(\"Code\" || coalesce(\"MaybePairs\"::text, '')) || 'p'"),
                     (x => x.Code + (x.Sheet + (prefix ?? x.Nick)), "(\"Code\" || \"Sheet\") || 'p'"),
                     (x => x.Code + ((prefix ?? x.Short) + x.MaybeData), "(\"Code\" || 'p') || coalesce(\"MaybeData\"::text, '')"),
                     // Replace on a value has the type of the column it is handed, a varchar(20), and so the query coalesces no group.
                     (x => template.Replace("{c}", x.Short) + (x.Sheet + x.Nick), "(replace('v-{c}', '{c}', \"Short\") || \"Sheet\") || coalesce(\"Nick\", '')"),
                     (x => "v-{c}".Replace("{c}", x.Short).ToLower() + (x.Ip + x.Nick), "(lower(replace('v-{c}', '{c}', \"Short\")) || \"Ip\") || coalesce(\"Nick\", '')"),
                     (x => template.Replace("{c}", prefix ?? x.Nick) + (x.Data + x.Nick), "(replace('v-{c}', '{c}', 'p') || \"Data\") || coalesce(\"Nick\", '')"),
                     (x => (template.Replace("{c}", x.Short) ?? x.Code) + (x.Sheet + x.Nick), "(replace('v-{c}', '{c}', \"Short\") || \"Sheet\") || coalesce(\"Nick\", '')"),
                     // Two joined inside a method or a ??, whose type the query has from one of them.
                     (x => x.Code + (x.MaybeData + ("a" + x.Code).ToLower()), "(\"Code\" || coalesce(\"MaybeData\"::text, '')) || lower(('a' || \"Code\"))"),
                     (x => x.Code + (x.MaybeData + "v-{c}".Replace("{c}", "a" + x.Code)), "(\"Code\" || coalesce(\"MaybeData\"::text, '')) || replace('v-{c}', '{c}', ('a' || \"Code\"))"),
                     (x => x.Code + (x.Data + (x.Nick ?? x.Code + x.MaybeData)), "(\"Code\" || \"Data\") || coalesce(\"Nick\", (\"Code\" || coalesce(\"MaybeData\"::text, '')))"),
                     // Rejected: '' is no jsonb (22P02), wherever it stands, and a bytea and a jsonb have no || (42883).
                     (x => x.Code + (x.Sheet + x.Nick) + x.MaybeDoc, "((\"Code\" || \"Sheet\") || coalesce(\"Nick\", '')) || coalesce(\"MaybeDoc\"::text, '')"),
                     (x => x.Code + (x.Data + x.MaybeDoc), "(\"Code\" || \"Data\") || coalesce(\"MaybeDoc\"::text, '')"),
                     (x => x.Code + (x.MaybeData + x.Doc), "(\"Code\" || coalesce(\"MaybeData\"::text, '')) || \"Doc\""),
                     (x => x.Doc + x.Page + (x.Data + x.Nick), "((\"Doc\"::text || \"Page\") || \"Data\") || coalesce(\"Nick\", '')"),
                     (x => x.Page + x.Page + (x.Data + x.Nick), "((\"Page\"::text || \"Page\") || \"Data\") || coalesce(\"Nick\", '')"),
                     // An ltree takes the group in as labels, which most of them are none (42601).
                     (x => x.Path + (x.Data + x.Nick), "(\"Path\"::text || \"Data\") || coalesce(\"Nick\", '')"),
                 })
            Assert.AreEqual(written, Key(key), key.ToString());

        // A domain: over a jsonb a bytea is joined to none (42883), and no store type says what it is over.
        Assert.AreEqual("(\"Code\" || coalesce(\"MaybeData\"::text, '')) || \"Page\"", Key(x => Sql.Unchecked(x.Code + (x.MaybeData + x.Page)), "ext_paper"));
        Assert.AreEqual("((\"Code\" || \"Data\") || coalesce(\"Nick\", '')) || \"Page\"", Key(x => Sql.Unchecked(x.Code + (x.Data + x.Nick) + x.Page), "ext_paper"));
    }

    /// <summary>A snapshot of a version before holds the text it wrote: the index is dropped and created, once, and each way.</summary>
    [TestMethod]
    public void An_index_stored_as_it_was_written_before_is_dropped_and_created_once()
    {
        foreach (var (key, before, now) in new (Expression<Func<Satchel, string>>, string, string)[]
                 {
                     // As preview.7 wrote it, whose text for this one had the query's values and served no query.
                     (x => x.Doc + (x.Sheet + x.Nick), "({Doc} || ({Sheet} || coalesce({Nick}, '')))", "(\"Doc\" || coalesce((\"Sheet\" || \"Nick\"), ''))"),
                     (x => x.Code + (x.Data + x.Nick), "({Code} || ({Data} || coalesce({Nick}, '')))", "(\"Code\" || coalesce((\"Data\" || \"Nick\"), ''))"),
                 })
        {
            using var stored = new SatchelContext(pg => [pg.BTree(x => Sql.Raw<string>(before), name: "ix")]);
            using var model  = new SatchelContext(pg => [pg.BTree(key, name: "ix")]);
            var differ = model.GetService<IMigrationsModelDiffer>();

            CollectionAssert.AreEqual(new[] { "DROP INDEX ix;", $"CREATE INDEX ix ON satchels (({now}));" }, differ.GetDifferences(Snapshot(stored), model.Relational()).Sql().ToArray(), key.ToString());
            Assert.HasCount(2, differ.GetDifferences(model.Relational(), Snapshot(stored)));
            Assert.IsEmpty(differ.GetDifferences(Snapshot(model), model.Relational()));
            Assert.IsEmpty(differ.GetDifferences(model.Relational(), Snapshot(model)));
        }

        static IRelationalModel Snapshot(DbContext context)
            => context.GetService<IModelRuntimeInitializer>().Initialize(Snapshots.Of(context).Model, designTime: true, validationLogger: null).GetRelationalModel();
    }
}
