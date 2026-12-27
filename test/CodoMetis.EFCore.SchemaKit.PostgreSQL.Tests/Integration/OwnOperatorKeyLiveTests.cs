using System.Collections;
using System.Linq.Expressions;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// The indexes over a key that joins what is no string (issue 705), created by the statements of a migration, and a string
/// member that states <c>json</c> in a condition (issue 693). <c>OwnOperatorKeyGridLiveTests</c> of the kernel's tests has the texts of
/// every operand beside every other.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class OwnOperatorKeyLiveTests
{
    private static NpgsqlConnection Satchels(LiveDatabase database, params Satchel[] rows)
    {
        using var context = new SatchelContext(_ => [], database.ConnectionString, saving: true);
        context.Database.EnsureCreated();
        context.AddRange(rows);
        context.SaveChanges();
        var connection = database.Open();
        connection.Execute("""UPDATE satchels SET "Papers" = "Papers" || '{"Bits": "110", "Body": {"c": 3}, "Text": [4]}'""");
        return connection;
    }

#pragma warning disable CS0618 // The two words are parsed right.
    private static Satchel Full(int id) => new()
    {
        Id = id, Data = [0x27, 0xff], Bits = new BitArray([true, false, true]), Body = JsonElement.Parse("{\"a\": 1}"), Words = NpgsqlTsVector.Parse("'cat' 'dog':2"), Pairs = new() { ["k"] = "v" }, Tags = ["p", "q"],
        Sheet = JsonDocument.Parse("{\"b\": 2}"), Doc = "[1]", Path = "a.b", Code = "z", Total = 5,
        Papers = new()
        {
            Plain = "p", J = "w", K = "k", Xml = "<x/>", Slip = new() { J = "s" }, Data = [0x27, 0xff],
        },
    };
#pragma warning restore CS0618

    /// <summary>PostgreSQL takes each cast into an index, holds the text the lambda is there and uses the index for that expression.</summary>
    [TestMethod]
    public void An_index_takes_each_cast_and_serves_its_expression()
    {
        (Expression<Func<Satchel, string>> Key, string Holds)[] keys =
        [
            (x => x.Data + "1", "\\x27ff1"), (x => "1" + x.Data, "1\\x27ff"), (x => "1" + (x.Data + x.Code), "1\\x27ffz"), (x => (x.MaybeData ?? x.Data) + "1", "\\x27ff1"),
            (x => x.Bits + "1", "1011"), (x => "a" + x.Bits, "a101"), (x => "1" + (x.Bits + x.Code), "1101z"), (x => "a" + (x.Bits + x.Code), "a101z"),
            (x => x.Words + "1", "'cat' 'dog':21"), (x => "a" + x.Words, "a'cat' 'dog':2"), (x => "1" + (x.Words + x.Code), "1'cat' 'dog':2z"),
            (x => x.Asked + "1", "'a'1"), (x => "a" + x.Asked, "a'a'"), (x => "1" + (x.Asked + x.Code), "1'a'z"),
            (x => x.Pairs + "1", "\"k\"=>\"v\"1"), (x => "a" + x.Pairs, "a\"k\"=>\"v\""), (x => "1" + (x.Pairs + x.Code), "1\"k\"=>\"v\"z"),
            (x => x.Body + "1", "{\"a\": 1}1"), (x => "a" + x.Body, "a{\"a\": 1}"), (x => "1" + (x.Body + x.Code), "1{\"a\": 1}z"), (x => x.Body + x.Doc, "{\"a\": 1}[1]"),
            // A member of a document (#705), and a JsonDocument.
            (x => x.Papers.Data + "1", "\\x27ff1"), (x => x.Papers.Bits + "1", "1101"), (x => x.Papers.Body + "1", "{\"c\": 3}1"), (x => "1" + (x.Papers.Text + x.Code), "1[4]z"), (x => x.Papers.Body + x.Papers.J, "{\"c\": 3}\"w\""),
            (x => x.Sheet + "1", "{\"b\": 2}1"),
            // Without a cast: the empty text adds nothing.
            (x => x.Data + "" + x.Code, "\\x27ffz"), (x => x.Pairs + "" + x.Code, "\"k\"=>\"v\"z"), (x => x.Words + "" + x.Code, "'cat' 'dog':2z"), (x => x.Asked + "" + x.Code, "'a'z"), (x => x.Papers.Data + "" + x.Code, "\\x27ffz"),
        ];

        using var database = new LiveDatabase();
        using var connection = Satchels(database, Full(1));
        connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
        foreach (var (key, holds) in keys)
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            connection.Execute(context.Statements().Single(sql => sql.Contains("INDEX ix_key ", StringComparison.Ordinal)));
            var stored = connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single();
            Assert.AreEqual("text " + holds, connection.Column($"SELECT concat(pg_typeof({stored}), ' ', {stored}) FROM satchels").Single(), key.ToString());
            Assert.IsTrue(Uses(connection, $"SELECT \"Id\" FROM satchels WHERE {context.Key("ix_key")} = 'a'"), key.ToString());

            // A JsonElement alone has a query beside a literal, and an hstore beside the empty one.
            if (key.ToString() is var text && (text.Contains(".Body", StringComparison.Ordinal) || text.Contains("x.Papers.Text", StringComparison.Ordinal) || text.Contains("x.Pairs + \"\"", StringComparison.Ordinal)))
                Assert.IsTrue(Uses(connection, context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString()), key.ToString());
            connection.Execute("DROP INDEX ix_key");
        }
    }

    /// <summary>
    /// The keys over a <c>byte[]</c> beside a text column, which stay as they are written, serve EF Core's query, and so do those over a
    /// <c>JsonDocument</c> beside a string in a <c>jsonb</c>, which the query merges too (#688).
    /// </summary>
    [TestMethod]
    public void What_stays_as_it_is_written_serves_the_query_EF_Core_writes()
    {
        using var database = new LiveDatabase();
        using var connection = Satchels(database, Full(1));
        connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off");
        foreach (var key in new Expression<Func<Satchel, string>>[] { x => x.Data + x.Code, x => x.Code + x.Data, x => x.Data + (x.Total + x.Code), x => x.Code + x.Total + x.Data, x => x.Doc + x.Sheet, x => x.Sheet + (x.Doc + x.Code), x => x.Papers.J + x.Sheet })
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            connection.Execute(context.Statements().Single(sql => sql.Contains("INDEX ix_key ", StringComparison.Ordinal)));
            Assert.IsTrue(Uses(connection, context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString()), key.ToString());
            connection.Execute("DROP INDEX ix_key");
        }
    }

    /// <summary>No index holds the text of an array, so the migration fails where it left an array with one more element.</summary>
    [TestMethod]
    public void The_text_of_an_array_is_rejected()
    {
        using var database = new LiveDatabase();
        using var connection = Satchels(database, Full(1));
        foreach (var key in new Expression<Func<Satchel, string>>[] { x => x.Total + (x.Tags + x.Code), x => x.Count + (x.Tags + x.Code), x => x.Tags + "a", x => "1" + (x.Tags + x.Code) })
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            var statement = context.Statements().Single(sql => sql.Contains("INDEX ix_key ", StringComparison.Ordinal));
            Assert.AreEqual("42P17", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(statement), statement).SqlState, statement);
        }

        Assert.AreEqual("text[] {5,p,q,z}", connection.Column("SELECT concat(pg_typeof(v), ' ', v) FROM (SELECT (\"Total\"::text || \"Tags\") || \"Code\" AS v FROM satchels) AS s").Single());
    }

    /// <summary>
    /// The way out a member's message names, followed to the rows. As the condition was written the member has its quotes, and
    /// the index and the guard are about other rows.
    /// </summary>
    [TestMethod]
    public void Read_as_a_text_by_SQL_a_condition_over_a_member_is_true_of_the_rows_its_lambda_is()
    {
        var (quoted, plain) = (Full(1), Full(2));
        plain.Papers.J = "v";
        quoted.Papers.Nj = null;
        plain.Papers.Nj = "n";
        using var database = new LiveDatabase();
        using var connection = Satchels(database, quoted, plain);

        (Expression<Func<Satchel, bool>> Refused, Expression<Func<Satchel, bool>> Followed, string Before)[] rows =
        [
            (x => x.Code + x.Papers.J == "zw", x => x.Code + Sql.Raw<string>("{Papers} ->> 'J'") == "zw", "(\"Code\" || (\"Papers\" -> 'J')) = 'zw'"),
            (x => x.Papers.J + x.Papers.Slip.J == "ws", x => Sql.Raw<string>("{Papers} ->> 'J'") + Sql.Raw<string>("{Papers} #>> '{Slip,J}'") == "ws", "((\"Papers\" -> 'J') || (\"Papers\" #> '{Slip,J}'))::text = 'ws'"),
            (x => x.Papers.Nj + x.Code == "z", x => Sql.Raw<string>("{Papers} ->> 'Nj'") + x.Code == "z", "(coalesce((\"Papers\" -> 'Nj'), '') || \"Code\") = 'z'"),
        ];

        foreach (var (refused, followed, before) in rows)
        {
            Assert.AreEqual("1", string.Join(",", new[] { quoted, plain }.Where(refused.Compile()).Select(x => x.Id)), refused.ToString());
            using (var context = new SatchelContext(pg => [pg.BTree(x => x.Id, where: refused, name: "ix")])) Assert.ThrowsExactly<NotSupportedException>(() => _ = context.Model);

            // As it was. The empty text is no JSON, so one that can be null was rejected.
            if (before.StartsWith("(coalesce", StringComparison.Ordinal))
                Assert.AreEqual("22P02", Assert.ThrowsExactly<PostgresException>(() => connection.Execute($"CREATE INDEX ix_was ON satchels (\"Id\") WHERE {before}")).SqlState);
            else
                Assert.IsEmpty(connection.Column($"SELECT \"Id\"::text FROM satchels WHERE {before}"), before);

            using var declared = new SatchelContext(pg => [pg.BTree(x => x.Id, where: followed, name: "ix_out"), pg.DeleteGuard("rc", when: followed)], database.ConnectionString, guarded: true);
            foreach (var statement in declared.Statements().Where(sql => sql.Contains("ix_out", StringComparison.Ordinal) || sql.Contains("codometis_row_constraint", StringComparison.Ordinal))) connection.Execute(statement);
            var covered = connection.Column("SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = 'ix_out'::regclass").Single();
            CollectionAssert.AreEqual(new[] { "1" }, connection.Column($"SELECT \"Id\"::text FROM satchels WHERE {covered}"), covered);

            Assert.AreEqual("23514", Assert.ThrowsExactly<PostgresException>(() => connection.Execute("DELETE FROM satchels WHERE \"Id\" = 1")).SqlState);
            connection.Execute("BEGIN; DELETE FROM satchels WHERE \"Id\" = 2; ROLLBACK");
            connection.Execute("DROP INDEX ix_out; DROP TRIGGER rc ON satchels; DROP FUNCTION codometis_row_constraint()");
        }

        // And with the cast the message warns of.
        Assert.AreEqual("\"w\"", connection.Column("SELECT (\"Papers\" -> 'J')::text FROM satchels WHERE \"Id\" = 1").Single());
    }

    private static bool Uses(NpgsqlConnection connection, string query) => connection.Column("EXPLAIN " + query).Any(line => line.Contains(" using ix_key ", StringComparison.Ordinal));
}
