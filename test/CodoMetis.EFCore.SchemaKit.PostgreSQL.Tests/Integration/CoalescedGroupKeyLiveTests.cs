using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// A key with a group that EF Core's query coalesces as one (issue 782), created by the statement of a migration: the index serves the query, by order and
/// with a constant and a variable, where the text before served none, and a unique one is about the query's values.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class CoalescedGroupKeyLiveTests
{
    // The first two differ in Doc alone, and are one merged document. The last two differ inside a group with a null.
    private static Satchel[] Rows => [Row(1, "1", "n", 1), Row(2, "[1]", "n", 1), Row(3, "1", null, 1), Row(4, "1", null, 2)];

    private static Satchel Row(int id, string doc, string? nick, byte data) => new()
    {
        Id = id, Data = [data], MaybeData = nick is null ? null : [data], Doc = doc, Path = "a.b", Page = "<p/>", Code = "z", Nick = nick, Total = 5, Pairs = new() { ["k"] = $"{data}" },
        Sheet = JsonDocument.Parse($"[{data}]"), Body = JsonElement.Parse("[3]"), Papers = new() { Plain = "p", J = "w", K = "k", Xml = "<x/>" },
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

    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_and_the_key_as_it_was_did_not()
    {
        using var database   = new LiveDatabase();
        using var connection = Satchels(database, Rows);
        foreach (var (key, before, held, holds) in new (Expression<Func<Satchel, string>>, string, string, string)[]
                 {
                     (x => x.Doc + (x.Sheet + x.Nick), "(\"Doc\" || \"Sheet\") || coalesce(\"Nick\", '')", "[1, 1]n|[1, 1]n|[1, 1]|[1, 2]", "1[1]n|[1][1]n|1|1"),
                     (x => x.Code + (x.Sheet + x.Nick), "(\"Code\" || \"Sheet\") || coalesce(\"Nick\", '')", "z[1]n|z[1]n|z[1]|z[2]", "z[1]n|z[1]n|z|z"),
                     (x => x.Code + (x.Data + x.Nick), "(\"Code\" || \"Data\") || coalesce(\"Nick\", '')", @"z\x01n|z\x01n|z\x01|z\x02", @"z\x01n|z\x01n|z|z"),
                     (x => x.Code + (x.MaybeData + x.Code), "(\"Code\" || coalesce(\"MaybeData\"::text, '')) || \"Code\"", @"z\x01z|z\x01z|zz|zz", @"z\x01z|z\x01z|z|z"),
                     (x => x.Code + (x.Pairs + x.Nick) + x.Total, "((\"Code\" || \"Pairs\") || coalesce(\"Nick\", '')) || \"Total\"", "z\"k\"=>\"1\"n5|z\"k\"=>\"1\"n5|z\"k\"=>\"1\"5|z\"k\"=>\"2\"5", "z\"k\"=>\"1\"n5|z\"k\"=>\"1\"n5|z5|z5"),
                 })
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            var order = context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToQueryString();

            Assert.AreEqual(held, Values(before), before);
            connection.Execute($"CREATE INDEX ix_key ON satchels (({before}))");
            Assert.IsFalse(IsUsed(connection.Column("EXPLAIN " + order)), $"{before}: {order}");
            connection.Execute("DROP INDEX ix_key");

            connection.Execute(Statement(context));
            Assert.AreEqual(holds, Values(connection.Column("SELECT pg_get_indexdef('ix_key'::regclass, 1, true)").Single()), key.ToString());
            Assert.AreEqual(holds, Values(order[(order.IndexOf("ORDER BY ", StringComparison.Ordinal) + 9)..].Replace("s.", "", StringComparison.Ordinal)), order);
            Assert.IsTrue(IsUsed(connection.Column("EXPLAIN " + order)), order);

            // A comparison with the value of the first row. A variable is a parameter of the type of a jsonb in front, which the server does not compare (42883).
            var value = holds.Split('|')[0];
            Expression<Func<string>> variable = () => value;
            foreach (var side in new[] { Expression.Constant(value), variable.Body })
            {
                var where = context.Set<Satchel>().Where(Expression.Lambda<Func<Satchel, bool>>(Expression.Equal(key.Body, side), key.Parameters)).Select(x => x.Id);
                if (before.StartsWith("(\"Doc\"", StringComparison.Ordinal) && side is not ConstantExpression)
                {
                    Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => where.ToList()).SqlState, where.ToQueryString());
                    continue;
                }

                CollectionAssert.AreEqual(Enumerable.Range(1, 4).Where(id => holds.Split('|')[id - 1] == value).ToArray(), where.ToList().Order().ToArray(), where.ToQueryString());
                Assert.IsTrue(IsUsed(Plan(where, connection)), where.ToQueryString());
            }

            connection.Execute("DROP INDEX ix_key");
        }

        string Values(string sql) => string.Join("|", connection.Column($"SELECT ({sql})::text FROM satchels ORDER BY \"Id\""));
    }

    private static bool IsUsed(IEnumerable<string> plan) => plan.Any(line => line.Contains(" using ix_key ", StringComparison.Ordinal));

    /// <summary>The plan of a query with its variables, which its text does not have.</summary>
    private static List<string> Plan(IQueryable query, NpgsqlConnection connection)
    {
        using var asked = (NpgsqlCommand)query.CreateDbCommand();
        using var plan  = new NpgsqlCommand("EXPLAIN " + asked.CommandText, connection);
        foreach (NpgsqlParameter parameter in asked.Parameters) plan.Parameters.Add(parameter.Clone());
        using var reader = plan.ExecuteReader();
        List<string> lines = [];
        while (reader.Read()) lines.Add(reader.GetString(0));
        return lines;
    }

    /// <summary>
    /// Two rows that differ in what stands in front are two, which the key as it was took for one. And two that differ inside a group with a null are one, as
    /// in the query, which the key as it was took for two. C# has the class's name there, and calls them one as well.
    /// </summary>
    [TestMethod]
    public void A_unique_index_is_about_the_querys_values()
    {
        Expression<Func<Satchel, string>> merged = x => x.Doc + (x.Sheet + x.Nick), inside = x => x.Code + (x.Data + x.Nick);
        Satchel[] inFront = [.. Rows.Take(2)], withANull = [.. Rows.Skip(2)];

        Assert.AreEqual(2, inFront.Select(merged.Compile()).Distinct().Count());
        Assert.AreEqual(1, withANull.Select(inside.Compile()).Distinct().Count());

        Assert.AreEqual("23505", Created(inFront, "CREATE UNIQUE INDEX ix_key ON satchels (((\"Doc\" || \"Sheet\") || coalesce(\"Nick\", '')))"));
        Assert.IsNull(Created(inFront, Unique(merged)));

        Assert.IsNull(Created(withANull, "CREATE UNIQUE INDEX ix_key ON satchels (((\"Code\" || \"Data\") || coalesce(\"Nick\", '')))"));
        Assert.AreEqual("23505", Created(withANull, Unique(inside)));

        // C# has the text of these two, and calls the rows two, as the key as it was did and the key without the brackets does.
        foreach (var (key, without, change) in new (Expression<Func<Satchel, string>>, Expression<Func<Satchel, string>>, Action<Satchel, string>)[]
                 {
                     (x => x.Code + (x.Short + x.MaybeData), x => x.Code + x.Short + x.MaybeData, (row, value) => row.Short = value),
                     (x => x.Code + (x.Ip + x.Nick), x => x.Code + x.Ip + x.Nick, (row, value) => row.Ip = IPAddress.Parse("::" + value)),
                 })
        {
            foreach (var hasANull in new[] { true, false })
            {
                Satchel[] rows = hasANull ? [Row(1, "1", null, 1), Row(2, "1", null, 1)] : [Row(1, "1", "n", 1), Row(2, "1", "n", 1)];
                change(rows[0], "a");
                change(rows[1], "b");

                Assert.AreEqual(2, rows.Select(key.Compile()).Distinct().Count(), key.ToString());
                Assert.AreEqual(hasANull ? "23505" : null, Created(rows, Unique(key)), key.ToString());
                Assert.IsNull(Created(rows, Unique(without)), without.ToString());

                using var database   = new LiveDatabase();
                using var connection = Satchels(database, rows);
                using var context    = new SatchelContext(_ => [], database.ConnectionString);
                Assert.AreEqual(hasANull ? 1 : 2, context.Set<Satchel>().Select(key).Distinct().Count(), key.ToString());
            }
        }

        static string Unique(Expression<Func<Satchel, string>> key)
        {
            using var context = new SatchelContext(pg => [pg.Unique(key, name: "ix_key")]);
            return Statement(context);
        }

        static string? Created(Satchel[] rows, string statement)
        {
            using var database   = new LiveDatabase();
            using var connection = Satchels(database, rows);
            try { connection.Execute(statement); }
            catch (PostgresException rejected) { return rejected.SqlState; }
            return null;
        }
    }

    /// <summary>The keys left as they were because the server rejects the query: it does, and takes the key.</summary>
    [TestMethod]
    public void A_key_whose_query_the_server_rejects_is_taken_as_it_was()
    {
        using var database   = new LiveDatabase();
        using var connection = Satchels(database, Rows);
        foreach (var (key, said) in new (Expression<Func<Satchel, string>>, string)[]
                 {
                     (x => x.Code + (x.Sheet + x.Nick) + x.MaybeDoc, "22P02"), (x => x.Code + (x.Data + x.MaybeDoc), "42883"), (x => x.Code + (x.MaybeData + x.Doc), "42883"),
                     (x => x.Doc + x.Page + (x.Data + x.Nick), "42883"), (x => x.Path + (x.Data + x.Nick), "42601"), (x => x.Code + (x.Sheet + "1" + x.Nick), "42883"), (x => x.Total + (x.Sheet + x.Nick), "42846"),
                     (x => x.Page + x.Page + (x.Data + x.Nick), "42883"),
                 })
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            Assert.AreEqual(said, Assert.ThrowsExactly<PostgresException>(() => context.Set<Satchel>().OrderBy(key).Select(x => x.Id).ToList(), key.ToString()).SqlState, key.ToString());
            connection.Execute(Statement(context));
            connection.Execute("DROP INDEX ix_key");
        }

        // And a domain over a jsonb, which stands beside something in the marker alone.
        connection.Execute("CREATE DOMAIN ext_paper AS jsonb; ALTER TABLE satchels ALTER \"Page\" TYPE ext_paper USING '1'");
        Expression<Func<Satchel, string>> plain = x => x.Code + (x.MaybeData + x.Page);
        using var marked = new SatchelContext(pg => [pg.BTree(x => Sql.Unchecked(x.Code + (x.MaybeData + x.Page)), name: "ix_key")], database.ConnectionString, page: "ext_paper");
        Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => marked.Set<Satchel>().OrderBy(plain).Select(x => x.Id).ToList()).SqlState);
        connection.Execute(Statement(marked));
    }

    /// <summary>The keys that are left as they were though the server runs the query: the index is there and serves none.</summary>
    [TestMethod]
    public void A_key_left_as_it_was_though_its_query_runs_serves_no_query()
    {
        using var database   = new LiveDatabase();
        using var connection = Satchels(database, Rows);
        foreach (var (key, _, _) in CoalescedGroupKeyTests.LeftAsTheyWere)
        {
            using var context = new SatchelContext(pg => [pg.BTree(key, name: "ix_key")], database.ConnectionString);
            var query = context.Set<Satchel>().OrderBy(key).Select(x => x.Id);
            Assert.HasCount(4, query.ToList(), key.ToString());
            connection.Execute(Statement(context));
            Assert.IsFalse(IsUsed(Plan(query, connection)), key.ToString());
            connection.Execute("DROP INDEX ix_key");
        }
    }
}
