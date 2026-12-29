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
    private static string Key(Expression<Func<Satchel, string>> key)
    {
        using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix")]);
        return context.Key("ix")[2..^2];
    }

    /// <summary>Beside EF Core's query for the same lambda, whose keyword is in capitals and whose groups have no parentheses.</summary>
    [TestMethod]
    public void It_is_what_the_query_has()
    {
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
                 })
        {
            Assert.AreEqual(written, Key(key), key.ToString());
            StringAssert.EndsWith(context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString().Replace("s.", "", StringComparison.Ordinal), "ORDER BY " + query, key.ToString());
        }
    }

    /// <summary>
    /// Nothing the query coalesces as one, or a query the server rejects by the types in it: the key is written as it was.
    /// </summary>
    [TestMethod]
    public void Any_other_key_is_written_as_it_was()
    {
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
                     // Rejected: '' is no jsonb (22P02), wherever it stands, and a bytea and a jsonb have no || (42883).
                     (x => x.Code + (x.Sheet + x.Nick) + x.MaybeDoc, "((\"Code\" || \"Sheet\") || coalesce(\"Nick\", '')) || coalesce(\"MaybeDoc\"::text, '')"),
                     (x => x.Code + (x.Data + x.MaybeDoc), "(\"Code\" || \"Data\") || coalesce(\"MaybeDoc\"::text, '')"),
                     (x => x.Code + (x.MaybeData + x.Doc), "(\"Code\" || coalesce(\"MaybeData\"::text, '')) || \"Doc\""),
                     (x => x.Doc + x.Page + (x.Data + x.Nick), "((\"Doc\"::text || \"Page\") || \"Data\") || coalesce(\"Nick\", '')"),
                     // An ltree takes the group in as labels, which most of them are none (42601).
                     (x => x.Path + (x.Data + x.Nick), "(\"Path\"::text || \"Data\") || coalesce(\"Nick\", '')"),
                 })
            Assert.AreEqual(written, Key(key), key.ToString());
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
