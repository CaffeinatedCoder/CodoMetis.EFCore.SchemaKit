using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;

/// <summary>
/// A concatenation over a string in a column whose type is no text to the server (issue 673): <c>jsonb</c>, <c>xml</c>,
/// <c>ltree</c>. C# joins it as the text it reads, and PostgreSQL has no <c>||</c> for it and a number.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ConcatenationStoreTypeLiveTests
{
    /// <summary>Each type with two values, as the server writes them.</summary>
    private static readonly (string StoreType, string Doc, string Other)[] NoText =
    [
        ("jsonb", "{\"a\": 1}", "{\"b\": 2}"), ("json", "{\"a\": 1}", "{\"b\": 2}"), ("xml", "<a/>", "<b/>"), ("jsonpath", "$.\"a\"", "$.\"b\""),
        ("ltree", "a.b", "c"), ("lquery", "a.b", "c"), ("ltxtquery", "a", "c"), ("seg", "1", "2"),
    ];

    private static readonly (string StoreType, string Doc, string Other)[] Texts =
        [("text", "A", "b"), ("varchar(10)", "A", "b"), ("character(3)", "abc", "def"), ("citext", "A", "b"), ("name", "A", "b"), ("email", "A", "b")];

    /// <summary>A key for each place such a string stands in, whatever its type does with the others.</summary>
    private static readonly Expression<Func<Paper, string>>[] Keys =
    [
        // The two of the issue, behind a number and in front of one, and a value in front.
        x => x.Total + (x.Doc + x.Code), x => x.Doc + (x.Total + x.Code), x => 7 + (x.Doc + x.Code), x => (object)x.Doc + (x.Total + x.Code),
        // One that can be null, and a ?? of such columns.
        x => x.Total + (x.Maybe + x.Code), x => x.Maybe + (x.Total + x.Code), x => x.Code + x.Maybe, x => x.Maybe + x.Code,
        x => (x.Maybe ?? x.Doc) + (x.Total + x.Code), x => x.Total + ((x.Maybe ?? x.Doc) + x.Code), x => (x.Maybe ?? "1") + (x.Total + x.Code),
    ];

    private static readonly Expression<Func<Paper, string>>[] BesideAText =
        [x => "a" + x.Doc, x => x.Doc + "-" + x.Code, x => x.Doc + x.Code, x => x.Code + x.Doc, x => x.Total + (x.Total + (x.Doc + x.Code))];

    private static readonly Expression<Func<Paper, string>>[] TwoOfTheType = [x => x.Doc + x.Other, x => x.Doc + (x.Other + x.Code)];

    /// <summary>The keys over a type, but for those it has a <c>||</c> of its own for (<see cref="Where_the_type_has_an_operator_of_its_own_the_server_joins_otherwise_than_CSharp" />).</summary>
    private static IEnumerable<Expression<Func<Paper, string>>> KeysOver(string storeType)
        => storeType switch { "ltree" => Keys, "jsonb" => [.. Keys, .. BesideAText], _ => [.. Keys, .. BesideAText, .. TwoOfTheType] };

    private static NpgsqlConnection Papers(LiveDatabase database)
    {
        var connection = database.Open();
        connection.Execute("CREATE EXTENSION citext; CREATE EXTENSION ltree; CREATE EXTENSION seg; CREATE TYPE mood AS ENUM ('sad', 'ok'); CREATE DOMAIN email AS text");
        return connection;
    }

    /// <summary>The table with two rows, of which the second has a value where the first has null.</summary>
    private static Paper[] Fill(NpgsqlConnection connection, string storeType, string doc, string other)
    {
        connection.Execute($"""
            DROP TABLE IF EXISTS papers;
            CREATE TABLE papers ("Id" int, "Total" int NOT NULL, "Doc" {storeType} NOT NULL, "Other" {storeType} NOT NULL, "Maybe" {storeType}, "Code" text NOT NULL);
            INSERT INTO papers VALUES (1, 5, '{doc}', '{other}', NULL, 'z'), (2, -6, '{other}', '{doc}', '{doc}', '')
            """);
        return [new() { Id = 1, Total = 5, Doc = doc, Other = other, Code = "z" }, new() { Id = 2, Total = -6, Doc = other, Other = doc, Maybe = doc }];
    }

    private static string Statement(string storeType, Expression<Func<Paper, string>> key)
    {
        using var context = new PaperContext(storeType, key);
        return context.Statement();
    }

    /// <summary>What the index holds for each row.</summary>
    private static List<string> Indexed(NpgsqlConnection connection, string statement)
    {
        connection.Execute(statement);
        var stored = connection.Column($"SELECT pg_get_indexdef('{PaperContext.Index}'::regclass, 1, true)").Single();
        connection.Execute($"DROP INDEX {PaperContext.Index}");
        return connection.Column($"SELECT ({stored})::text FROM papers ORDER BY \"Id\"");
    }

    [TestMethod]
    public void A_key_that_joins_a_string_that_is_no_text_is_what_its_lambda_is()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);

        foreach (var (storeType, doc, other) in NoText.Concat(Texts))
        {
            var rows = Fill(connection, storeType, doc, other);
            foreach (var key in KeysOver(storeType))
            {
                var statement = Statement(storeType, key);
                CollectionAssert.AreEqual(rows.Select(key.Compile()).ToList(), Indexed(connection, statement), $"{storeType}: {statement}");

                // Only what the server rejects has a cast: of a jsonb, 42883 beside a number and 22P02 beside an empty text.
                if (statement.Contains("::text", StringComparison.Ordinal))
                {
                    var without = statement.Replace("::text", "", StringComparison.Ordinal);
                    var rejected = Assert.ThrowsExactly<PostgresException>(() => connection.Execute(without), $"{storeType}: {without}");
                    CollectionAssert.Contains(new[] { "42883", "22P02", "42601" }, rejected.SqlState, $"{storeType}: {without}");
                }
            }
        }
    }

    /// <summary>
    /// Records: the server takes these, by an operator of the type's own, and the value is another than the lambda's.
    /// EF Core's query has the same operator. One that fails says that the text or the server changed.
    /// </summary>
    [TestMethod]
    public void Where_the_type_has_an_operator_of_its_own_the_server_joins_otherwise_than_CSharp()
    {
        (string StoreType, string Doc, string Other, Expression<Func<Paper, string>> Key, string InTheDatabase)[] records =
        [
            ("jsonb", "{\"a\": 1}", "{\"b\": 2}", x => x.Doc + x.Other, "{\"a\": 1, \"b\": 2}"),
            ("jsonb", "{\"a\": 1}", "{\"b\": 2}", x => x.Doc + (x.Other + x.Code), "{\"a\": 1, \"b\": 2}z"),
            ("ltree", "a.b", "c", x => x.Doc + x.Other, "a.b.c"),
            ("ltree", "a.b", "c", x => x.Doc + x.Code, "a.b.z"),
            ("ltree", "a.b", "c", x => x.Code + x.Doc, "z.a.b"),
            ("ltree", "a.b", "c", x => "a" + x.Doc, "a.a.b"),
            ("ltree", "a.b", "c", x => x.Code + x.Total + x.Doc, "z5.a.b"),
        ];

        using var database = new LiveDatabase();
        using var connection = Papers(database);

        foreach (var (storeType, doc, other, key, expected) in records)
        {
            var row = Fill(connection, storeType, doc, other)[0];
            connection.Execute("DELETE FROM papers WHERE \"Id\" = 2");
            Assert.AreNotEqual(expected, key.Compile()(row), key.ToString());
            Assert.AreEqual(expected, Indexed(connection, Statement(storeType, key)).Single(), key.ToString());
        }
    }

    /// <summary>
    /// Records: a type the package does not know is written as a text, since a domain over one is. An enum is none, and
    /// its text is not immutable, so that no index is built over it with a cast either.
    /// </summary>
    [TestMethod]
    public void A_type_the_package_does_not_know_is_the_servers_to_reject()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);

        foreach (var (storeType, value, withACast) in new[] { ("mood", "sad", "42P17"), ("refcursor", "A", null) })
        {
            Fill(connection, storeType, value, value);
            var statement = Statement(storeType, x => x.Total + (x.Doc + x.Code));
            Assert.AreEqual("42883", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(statement)).SqlState, statement);

            var cast = statement.Replace("\"Doc\"", "\"Doc\"::text", StringComparison.Ordinal);
            if (withACast is null)
                connection.Execute(cast);
            else
                Assert.AreEqual(withACast, Assert.ThrowsExactly<PostgresException>(() => connection.Execute(cast)).SqlState, cast);
        }
    }

    /// <summary>
    /// The query casts the number and the index the string: one expression to the planner. But over an
    /// <c>ltree</c>, where the query's is the type's own operator and has another value than the lambda.
    /// </summary>
    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_with_the_same_lambda()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);

        foreach (var (storeType, doc, other) in NoText.Where(type => type.StoreType != "ltree"))
        {
            Fill(connection, storeType, doc, other);
            foreach (var key in Keys.Take(2))
            {
                using var context = new PaperContext(storeType, key);
                connection.Execute(context.Statement());
                var query = context.Set<Paper>().Where(Expression.Lambda<Func<Paper, bool>>(Expression.Equal(key.Body, Expression.Constant("a")), key.Parameters)).ToQueryString();
                connection.Execute("SET enable_seqscan = off");
                StringAssert.Contains(string.Join("\n", connection.Column("EXPLAIN " + query)), PaperContext.Index, query);
                connection.Execute($"DROP INDEX {PaperContext.Index}");
            }
        }
    }
}
