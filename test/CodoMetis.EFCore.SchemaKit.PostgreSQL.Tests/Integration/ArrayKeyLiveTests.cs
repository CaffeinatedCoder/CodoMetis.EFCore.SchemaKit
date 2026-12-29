using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The indexes over a key that joins an array inside <c>Sql.Unchecked</c> (issue 756), created by the statements of a migration.
/// <c>ArrayKeyGridLiveTests</c> of the kernel's tests asks about every group of every kind of operand.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ArrayKeyLiveTests
{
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

    private static Satchel Row(int id, string[] tags) => new() { Id = id, Data = [0x27, 0xff], Tags = tags, Body = JsonElement.Parse("{}"), Doc = "[1]", Path = "a.b", Page = "<p/>", Code = "z", Total = 5, Nick = "n" };

    private static string Index(SatchelContext context) => context.Statements().Single(sql => sql.Contains("INDEX ix_key ", StringComparison.Ordinal));

    /// <summary>
    /// The key holds the array EF Core's query has, a null among its elements where that has one, the query finds the rows in its order, and PostgreSQL
    /// uses the index for it. A unique index tells the arrays apart: a null <c>Nick</c> from an empty one too.
    /// </summary>
    [TestMethod]
    public void A_key_that_joins_an_array_holds_the_array_the_query_has()
    {
        (Expression<Func<Satchel, string>> Key, string[] Holds)[] keys =
        [
            (x => x.Code + x.Tags, ["{b,p,q}", "{z,p,q}", "{z,q}"]),
            (x => x.Tags + x.Nick, ["{p,q,\"\"}", "{p,q,n}", "{q,NULL}"]),
            (x => x.Code + x.Nick + x.Tags, ["{b,p,q}", "{z,q}", "{zn,p,q}"]),
            (x => x.Code + x.Tags + x.Total, ["{b,p,q,3}", "{z,p,q,5}", "{z,q,5}"]),
            (x => x.Total + x.Doc + x.Tags, ["{\"3{\\\"a\\\": 1}\",p,q}", "{5[1],p,q}", "{5[1],q}"]),
            (x => x.Data + (x.Total + x.Code) + x.Tags, ["{\"\\\\x013b\",p,q}", "{\"\\\\x27ff5z\",p,q}", "{\"\\\\x27ff5z\",q}"]),
        ];

        var (first, second, third) = (Row(1, ["p", "q"]), Row(2, ["q"]), Row(3, ["p", "q"]));
        second.Nick = null;
        (third.Code, third.Total, third.Doc, third.Data, third.Nick) = ("b", 3, "{\"a\": 1}", [0x01], "");
        using var database = new LiveDatabase();
        using var connection = Satchels(database, first, second, third);
        foreach (var (key, holds) in keys)
        {
            using var context = new SatchelContext(pg => [pg.Unique(key.InMarker(), name: "ix_key")], database.ConnectionString);
            connection.Execute(Index(context));
            var stored = connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single();
            CollectionAssert.AreEquivalent(holds, connection.Column($"SELECT ({stored})::text FROM satchels"), key.ToString());

            var query = context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString();
            StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), " using ix_key ", query);
            CollectionAssert.AreEqual(connection.Column($"SELECT \"Id\"::text FROM satchels ORDER BY {stored}"), connection.Column($"SELECT q.\"Id\"::text FROM ({query}) AS q"), key.ToString());

            // The same values are refused, and other tags are another array.
            const string copy = "INSERT INTO satchels SELECT (jsonb_populate_record(s, '{\"Id\": 9}')).* FROM satchels AS s WHERE \"Id\" = 1";
            Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(copy)).SqlState, key.ToString());
            connection.Execute("DROP INDEX ix_key");
        }
    }

    /// <summary>
    /// A cast of the array to a base class is written as nothing (issue 805): the index holds what the one without the cast does, and serves the query
    /// without the cast. With it EF Core has none.
    /// </summary>
    [TestMethod]
    public void An_array_cast_to_a_base_class_is_the_array_in_the_marker()
    {
        using var database = new LiveDatabase();
        var second = Row(2, ["q"]);
        second.Nick = null;
        using var connection = Satchels(database, Row(1, ["p", "q"]), second);
        foreach (var (key, without, holds) in new (Expression<Func<Satchel, string>>, Expression<Func<Satchel, string>>, string[])[]
                 {
                     (x => x.Code + (Array)x.Tags, x => x.Code + x.Tags, ["{z,p,q}", "{z,q}"]),
                     // Until then an empty text was in place of the null, which no query has.
                     (x => (Array)x.Tags + x.Nick, x => x.Tags + x.Nick, ["{p,q,n}", "{q,NULL}"]),
                     (x => x.Code + x.Tags + x.Total + (Array)x.Tags, x => x.Code + x.Tags + x.Total + x.Tags, ["{z,p,q,5,p,q}", "{z,q,5,q}"]),
                 })
        {
            using var context = new SatchelContext(pg => [pg.Unique(key.InMarker(), name: "ix_key")], database.ConnectionString);
            connection.Execute(Index(context));
            var stored = connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single();
            CollectionAssert.AreEquivalent(holds, connection.Column($"SELECT ({stored})::text FROM satchels"), key.ToString());

            var query = context.Set<Satchel>().OrderBy(without).Select(x => x.Id).ToQueryString();
            StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), " using ix_key ", query);
            Assert.IsNull(JoinedKeys.InTheQuery(context, key), key.ToString());
            connection.Execute("DROP INDEX ix_key");
        }
    }

    /// <summary>
    /// EF Core's query by a value: a constant that is an array's text finds the row, and a variable is a text the server compares with no array
    /// (42883). So the index is there for the order, and the page says so.
    /// </summary>
    [TestMethod]
    public void The_query_by_a_variable_is_rejected_whatever_the_key_is()
    {
        using var database = new LiveDatabase();
        using var connection = Satchels(database, Row(1, ["p", "q"]), Row(2, ["q"]));
        using var context = new SatchelContext(pg => [pg.BTree(x => Sql.Unchecked(x.Code + x.Tags), name: "ix_key")], database.ConnectionString);
        CollectionAssert.AreEqual(new[] { 1 }, context.Set<Satchel>().Where(x => x.Code + x.Tags == "{z,p,q}").Select(x => x.Id).ToArray());
        var value = "{z,p,q}";
        Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => context.Set<Satchel>().Where(x => x.Code + x.Tags == value).Select(x => x.Id).ToArray()).SqlState);
    }

    /// <summary>
    /// The marker promises the text of EF Core's query and not that the server takes it: such a key is written, and the migration that creates it fails. With
    /// the query's own code, or since no index takes the text of an array, over which the query itself runs.
    /// </summary>
    [TestMethod]
    public void A_key_whose_text_the_server_rejects_fails_when_the_migration_runs()
    {
        using var database = new LiveDatabase();
        using var connection = Satchels(database, Row(1, ["p", "q"]));
        foreach (var (key, rejected, ofTheQuery) in new (Expression<Func<Satchel, string>>, string, string?)[]
                 {
                     (x => x.Doc + x.Tags, "42883", "42883"),
                     (x => x.Code + (object)x.Tags, "42P17", null),
                 })
        {
            using var context = new SatchelContext(pg => [pg.BTree(key.InMarker(), name: "ix_key")], database.ConnectionString);
            var create = Index(context);
            Assert.AreEqual(rejected, Assert.ThrowsExactly<PostgresException>(() => connection.Execute(create)).SqlState, create);

            string? said = null;
            try { _ = context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToArray(); }
            catch (PostgresException refused) { said = refused.SqlState; }
            Assert.AreEqual(ofTheQuery, said, key.ToString());
        }
    }

    /// <summary>
    /// Where no query runs, the SQL the messages and the page name makes a key of it, and two keys tell the rows apart that differ in either.
    /// </summary>
    [TestMethod]
    public void The_ways_out_are_taken()
    {
        using var database = new LiveDatabase();
        using var connection = Satchels(database, Row(1, ["p", "q"]), Row(2, ["q"]));
        foreach (var (declare, holds) in new (Func<PgSchema<Satchel>, IReadOnlyList<IPgDeclaration<Satchel>>>, string)[]
                 {
                     (pg => [pg.Unique(x => Sql.Raw<string>("{Data}::text || {Doc}::text || {Tags}"), name: "ix_key")], "{\"\\\\x27ff[1]\",p,q}"),
                     (pg => [pg.Unique(x => Sql.Raw<string>("{Tags} || ARRAY['a']"), name: "ix_key")], "{p,q,a}"),
                     (pg => [pg.Unique([pg.Key(x => x.Code), pg.Key(x => x.Tags)], name: "ix_key")], "z"),
                 })
        {
            using var context = new SatchelContext(declare, database.ConnectionString);
            connection.Execute(Index(context));
            var stored = connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single();
            Assert.AreEqual(holds, connection.Column($"SELECT ({stored})::text FROM satchels WHERE \"Id\" = 1").Single());
            connection.Execute("DROP INDEX ix_key");
        }
    }
}
