using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The keys that have a cast of EF Core's query (issues 747, 757 and 768), created by the statement of a migration: PostgreSQL uses the index for
/// the query, and a unique one is about the values C# has. <c>ArrayKeyGridLiveTests</c> of the kernel's tests has every operand beside every other.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class CastInTheQueryKeyLiveTests
{
    private static Satchel Row(int id, string doc) => new()
    {
        Id = id, Data = [0x27], Doc = doc, Path = "a.b", Page = "<p/>", Code = "z", Total = 5, Pairs = new() { ["k"] = "v" }, Sheet = JsonDocument.Parse("[2]"), Body = JsonElement.Parse("[3]"), Tags = ["p"], Papers = new() { Plain = "p", J = "w", K = "k", Xml = "<x/>" },
    };

    private static NpgsqlConnection Satchels(LiveDatabase database, params Satchel[] rows)
    {
        using var context = new SatchelContext(_ => [], database.ConnectionString, saving: true);
        context.Database.EnsureCreated();
        context.AddRange(rows);
        context.SaveChanges();
        var connection = database.Open();
        connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
        return connection;
    }

    private static string Statement(SatchelContext context) => context.Statements().Single(sql => sql.Contains("INDEX ix_key ", StringComparison.Ordinal));

    /// <summary>With the text each had before, and what the server said to it: a code, or the value it held.</summary>
    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_and_the_key_as_it_was_did_not()
    {
        const char letter = '9';
        const string j = "(\"Papers\" -> 'J')";
        (Expression<Func<Satchel, string>> Key, string Before, string Said, string Holds)[] keys =
        [
            (x => x.Total + x.Papers.J, $"\"Total\" || {j}", "42883", "text 5\"w\""),
            (x => x.Papers.J + x.Total, $"{j} || \"Total\"", "42883", "text \"w\"5"),
            (x => x.Papers.J + x.Papers.K + x.Total, $"({j} || (\"Papers\" -> 'K')) || \"Total\"", "42883", "text [\"w\", \"k\"]5"),
            (x => x.Total + x.Papers.J + x.Tags, $"(\"Total\" || {j}) || \"Tags\"", "42883", "text[] {\"5\\\"w\\\"\",p}"),
            (x => x.Doc + (object)x.Doc, "\"Doc\" || \"Doc\"", "jsonb [1, 1]", "text [1][1]"),
            (x => (object)x.Doc + "1", "\"Doc\" || '1'", "jsonb [1, 1]", "text [1]1"),
            (x => "1" + (object)x.Doc, "'1' || \"Doc\"", "jsonb [1, 1]", "text 1[1]"),
            (x => (object)x.Doc + "a", "\"Doc\" || 'a'", "22P02", "text [1]a"),
            (x => x.Doc + (object)x.Sheet, "\"Doc\" || \"Sheet\"", "jsonb [1, 2]", "text [1][2]"),
            (x => (object)x.Papers.J + "1", $"{j} || '1'", "jsonb [\"w\", 1]", "text \"w\"1"),
            (x => x.Papers.J + (object)x.Page, $"{j} || \"Page\"", "42883", "text \"w\"<p/>"),
            (x => x.Code + (object)x.Path, "\"Code\" || \"Path\"", "ltree z.a.b", "text za.b"),
            (x => (object)x.Path + x.Code, "\"Path\" || \"Code\"", "ltree a.b.z", "text a.bz"),
            (x => x.Doc + letter, "\"Doc\" || '9'", "jsonb [1, 9]", "text [1]9"),
            (x => letter + x.Doc, "'9' || \"Doc\"", "jsonb [9, 1]", "text 9[1]"),
            (x => x.Doc + x.Doc + x.Body, "(\"Doc\" || \"Doc\") || \"Body\"", "jsonb [1, 1, 3]", "text [1, 1][3]"),
            (x => x.Doc + x.Doc + x.Total, "(\"Doc\" || \"Doc\") || \"Total\"", "42883", "text [1, 1]5"),
            (x => x.Total + ((object)x.Path + x.Code), "(\"Total\" || \"Path\") || \"Code\"", "42883", "text 5a.bz"),
        ];

        using var database = new LiveDatabase();
        using var connection = Satchels(database, Row(1, "[1]"));
        foreach (var (key, before, said, holds) in keys)
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            var query = context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString();

            if (said.Contains(' '))
            {
                Assert.AreEqual(said, connection.Column($"SELECT concat(pg_typeof({before}), ' ', {before}) FROM satchels").Single(), before);
                connection.Execute($"CREATE INDEX ix_key ON satchels (({before}))");
                Assert.IsFalse(Uses(connection, query), $"{before}: {query}");
                connection.Execute("DROP INDEX ix_key");
            }
            else
            {
                Assert.AreEqual(said, Assert.ThrowsExactly<PostgresException>(() => connection.Execute($"CREATE INDEX ix_key ON satchels (({before}))"), before).SqlState, before);
            }

            connection.Execute(Statement(context));
            var stored = connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single();
            Assert.AreEqual(holds, connection.Column($"SELECT concat(pg_typeof({stored}), ' ', {stored}) FROM satchels").Single(), key.ToString());
            Assert.IsTrue(Uses(connection, query), query);
            connection.Execute("DROP INDEX ix_key");
        }
    }

    /// <summary>
    /// <c>1</c> and <c>[1]</c> are two texts, each joined to itself, and one merged document. The query finds the rows the lambda is true of, with a
    /// constant and with a variable.
    /// </summary>
    [TestMethod]
    public void A_unique_index_lets_through_and_refuses_what_CSharp_says()
    {
        const char letter = '9';
        foreach (var (key, value, before) in new (Expression<Func<Satchel, string>> Key, string Value, string Before)[]
                 {
                     (x => x.Doc + (object)x.Doc, "[1][1]", "\"Doc\" || \"Doc\""), (x => (object)x.Doc + "1", "[1]1", "\"Doc\" || '1'"), (x => "1" + (object)x.Doc, "1[1]", "'1' || \"Doc\""),
                     (x => x.Doc + letter, "[1]9", "\"Doc\" || '9'"), (x => letter + x.Doc, "9[1]", "'9' || \"Doc\""),
                 })
        {
            Satchel[] rows = [Row(1, "1"), Row(2, "[1]")];
            using var database = new LiveDatabase();
            using var connection = Satchels(database, rows);
            Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => connection.Execute($"CREATE UNIQUE INDEX ix_key ON satchels (({before}))")).SqlState, before);

            using var context = new SatchelContext(pg => [pg.Unique(key, name: "ix_key")], database.ConnectionString);
            connection.Execute(Statement(context));
            Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => connection.Execute("UPDATE satchels SET \"Doc\" = '1' WHERE \"Id\" = 2")).SqlState, key.ToString());
            connection.Execute("UPDATE satchels SET \"Doc\" = '[1, 1]' WHERE \"Id\" = 1");
            connection.Execute("UPDATE satchels SET \"Doc\" = '1' WHERE \"Id\" = 1");

            Expression<Func<string>> variable = () => value;
            foreach (var side in new[] { Expression.Constant(value), variable.Body })
            {
                var where = Expression.Lambda<Func<Satchel, bool>>(Expression.Equal(key.Body, side), key.Parameters);
                CollectionAssert.AreEqual(new[] { 2 }, rows.Where(where.Compile()).Select(x => x.Id).ToArray(), where.ToString());
                CollectionAssert.AreEqual(new[] { 2 }, context.Set<Satchel>().Where(where).Select(x => x.Id).ToArray(), where.ToString());
            }
        }
    }

    private static bool Uses(NpgsqlConnection connection, string query) => connection.Column("EXPLAIN " + query).Any(line => line.Contains(" using ix_key ", StringComparison.Ordinal));
}
