using System.Linq.Expressions;
using System.Net;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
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

    /// <summary>Such a string in front of a number, by itself, as a <c>??</c> and as one that can be null.</summary>
    private static readonly Expression<Func<Paper, string>>[] InFrontOfANumber =
    [
        x => x.Doc + (x.Total + x.Code), x => (object)x.Doc + (x.Total + x.Code), x => x.Maybe + (x.Total + x.Code),
        x => (x.Maybe ?? x.Doc) + (x.Total + x.Code), x => (x.Maybe ?? "1") + (x.Total + x.Code),
    ];

    private static readonly Expression<Func<Paper, string>>[] BehindANumber =
    [
        x => x.Total + (x.Doc + x.Code), x => 7 + (x.Doc + x.Code), x => x.Total + (x.Maybe + x.Code), x => x.Total + ((x.Maybe ?? x.Doc) + x.Code),
        x => x.Maybe + (x.Doc + x.Code),
    ];

    private static readonly Expression<Func<Paper, string>>[] TwoOfTheType = [x => x.Doc + x.Other, x => x.Doc + (x.Other + x.Code), x => x.Doc + (x.Other + (x.Total + x.Code))];

    private static readonly Expression<Func<Paper, string>>[] BesideAText =
        [x => x.Code + x.Maybe, x => x.Maybe + x.Code, x => x.Doc + x.Code, x => x.Code + x.Doc, x => x.Total + (x.Total + (x.Doc + x.Code))];

    private static readonly Expression<Func<Paper, string>>[] BesideALiteral = [x => "a" + x.Doc, x => x.Doc + "-" + x.Code, x => x.Doc + "1"];

    /// <summary>The keys over a type, but for those of <see cref="Where_the_type_has_an_operator_of_its_own_the_server_joins_otherwise_than_CSharp" />.</summary>
    private static IEnumerable<Expression<Func<Paper, string>>> KeysOver(string storeType) => storeType switch
    {
        "ltree" => InFrontOfANumber,
        "jsonb" => [.. InFrontOfANumber, .. BehindANumber, .. BesideAText],
        _       => [.. InFrontOfANumber, .. BehindANumber, .. TwoOfTheType, .. BesideAText, .. BesideALiteral],
    };

    private static NpgsqlConnection Papers(LiveDatabase database)
    {
        var connection = database.Open();
        connection.Execute("CREATE EXTENSION citext; CREATE EXTENSION ltree; CREATE EXTENSION seg; CREATE TYPE mood AS ENUM ('sad', 'ok'); CREATE DOMAIN email AS text");
        return connection;
    }

    /// <summary>pgvector is no extension of the server's own: a server without it is inconclusive here and fails on CI.</summary>
    private static void CreateVectors(NpgsqlConnection connection)
    {
        if (connection.Column("SELECT name::text FROM pg_available_extensions WHERE name = 'vector'").Count == 0)
        {
            const string missing = "The server of SCHEMAKIT_TEST_PG has no pgvector; the image pgvector/pgvector has.";
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))) Assert.Fail(missing);
            Assert.Inconclusive(missing);
        }

        connection.Execute("CREATE EXTENSION vector");
    }

    /// <summary>The table with two rows, of which the second has a value where the first has null.</summary>
    private static Paper[] Fill(NpgsqlConnection connection, string storeType, string doc, string other)
    {
        connection.Execute($"""
            DROP TABLE IF EXISTS papers;
            CREATE TABLE papers ("Id" int, "Total" int NOT NULL, "Doc" {storeType} NOT NULL, "Other" {storeType} NOT NULL, "Maybe" {storeType}, "Code" text NOT NULL);
            INSERT INTO papers VALUES (1, 5, '{doc}', '{other}', NULL, 'z'), (2, -6, '{other}', '{doc}', '{doc}', 'y')
            """);
        return [new() { Id = 1, Total = 5, Doc = doc, Other = other, Code = "z" }, new() { Id = 2, Total = -6, Doc = other, Other = doc, Maybe = doc, Code = "y" }];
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

                // Only what the server rejects without it has a cast, but for a domain the lambda converts, of which nobody knows that it is over a text (#769).
                if (storeType is "email" && key.ToString().Contains("Convert(x.Doc", StringComparison.Ordinal) || !statement.Contains("::text", StringComparison.Ordinal)) continue;
                var without = statement.Replace("::text", "", StringComparison.Ordinal);
                var rejected = Assert.ThrowsExactly<PostgresException>(() => connection.Execute(without), $"{storeType}: {without}");
                CollectionAssert.Contains(new[] { "42883", "22P02", "42601" }, rejected.SqlState, $"{storeType}: {without}");
            }
        }
    }

    /// <summary>
    /// Records of keys (#688, decided by the maintainer on 2026-12-26): the server has an operator of the type's own, and the
    /// value is another than the lambda's, or a literal is no value of the type. A condition over one is refused. EF Core's query has the same operator. One that fails says
    /// that the text or the server changed.
    /// </summary>
    [TestMethod]
    public void Where_the_type_has_an_operator_of_its_own_the_server_joins_otherwise_than_CSharp()
    {
        const string json = "{\"a\": 1}";
        (string StoreType, string Doc, Expression<Func<Paper, string>> Key, string InTheDatabase)[] records =
        [
            // The regressions of 11.0.0-rc.1: preview.7 joined them as they are grouped, which is what C# has.
            ("jsonb", json, x => x.Doc + (x.Other + x.Code), "{\"a\": 1, \"b\": 2}z"),
            ("jsonb", json, x => "1" + (x.Doc + x.Code), "[1, {\"a\": 1}]z"),
            ("jsonb", json, x => "a" + (x.Doc + x.Code), "22P02"),
            ("jsonb", json, x => x.Doc + ("1" + x.Code), "[{\"a\": 1}, 1]z"),
            ("jsonb", json, x => x.Doc + ("-" + x.Code), "22P02"),

            ("jsonb", json, x => x.Doc + x.Other, "{\"a\": 1, \"b\": 2}"),
            ("jsonb", json, x => x.Doc + x.Other + x.Code, "{\"a\": 1, \"b\": 2}z"),
            ("jsonb", json, x => x.Doc + "1", "[{\"a\": 1}, 1]"),
            ("jsonb", json, x => x.Doc + "-" + x.Code, "22P02"),
            ("ltree", "a.b", x => x.Doc + x.Other, "a.b.a.b"),
            ("ltree", "a.b", x => x.Doc + x.Code, "a.b.z"),
            ("ltree", "a.b", x => x.Code + x.Doc, "z.a.b"),
            ("ltree", "a.b", x => "a" + x.Doc, "a.a.b"),
            ("ltree", "a.b", x => x.Code + x.Total + x.Doc, "z5.a.b"),
            ("ltree", "a.b", x => x.Total + (x.Doc + x.Code), "42883"),
        ];

        using var database = new LiveDatabase();
        using var connection = Papers(database);

        foreach (var (storeType, doc, key, expected) in records)
        {
            var row = Fill(connection, storeType, doc, storeType == "jsonb" ? "{\"b\": 2}" : doc)[0];
            connection.Execute("DELETE FROM papers WHERE \"Id\" = 2");
            Assert.AreNotEqual(expected, key.Compile()(row), key.ToString());

            string found;
            try { found = Indexed(connection, Statement(storeType, key)).Single(); }
            catch (PostgresException rejected) { found = rejected.SqlState; }
            Assert.AreEqual(expected, found, key.ToString());
        }
    }

    /// <summary>The text of a multirange is not immutable, so no index has it, with the cast or without (42P17); its value is the lambda's.</summary>
    [TestMethod]
    public void A_multirange_is_joined_as_CSharp_does_and_no_index_takes_it()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        var rows = Fill(connection, "int4multirange", "{[1,2)}", "{[5,6)}");

        // Not the one with a literal in a ??, which is no multirange.
        foreach (var key in KeysOver("int4multirange").Where(key => !key.ToString().Contains("?? \"1\"", StringComparison.Ordinal)))
        {
            using var context = new PaperContext("int4multirange", key);
            var text = context.Stored().Replace('{', '"').Replace('}', '"');
            CollectionAssert.AreEqual(rows.Select(key.Compile()).ToList(), connection.Column($"SELECT ({text})::text FROM papers ORDER BY \"Id\""), text);
            Assert.AreEqual("42P17", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(context.Statement())).SqlState, text);
        }
    }

    // ── A condition (#688) ──

    /// <summary>
    /// The way out the message names, followed to the rows: with the text of each operand as SQL, an index covers the
    /// rows the lambda is true of, and a guard keeps those and no other.
    /// </summary>
    [TestMethod]
    [DataRow("jsonb", "{\"a\": 1}", "{\"b\": 2}")]
    [DataRow("ltree", "a.b", "c")]
    public void With_the_text_of_each_operand_as_SQL_a_condition_is_true_of_the_rows_its_lambda_is(string storeType, string doc, string other)
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        var rows = Fill(connection, storeType, doc, other);
        var joined = $"{doc}{other}z";
        CollectionAssert.AreEqual(new[] { true, false }, rows.Select(x => x.Doc + x.Other + x.Code == joined).ToArray());
        Assert.IsNotNull(Refusal(storeType, x => x.Doc + x.Other + x.Code == joined));

        Expression<Func<Paper, bool>> asSql = x => Sql.Raw<string>("{Doc}::text") + Sql.Raw<string>("{Other}::text") + x.Code == joined;
        using (var index = new PaperContext(storeType, asSql)) connection.Execute(index.Statement());
        var covered = connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{PaperContext.Index}'::regclass").Single();
        CollectionAssert.AreEqual(new[] { "1" }, connection.Column($"SELECT \"Id\"::text FROM papers WHERE {covered}"));

        using var guard = new PaperContext(storeType, pg => [pg.DeleteGuard("rc", when: asSql)], guarded: true);
        foreach (var statement in guard.Statements().Where(sql => sql.Contains("codometis_row_constraint", StringComparison.Ordinal))) connection.Execute(statement);
        Assert.AreEqual("23514", Assert.ThrowsExactly<PostgresException>(() => connection.Execute("DELETE FROM papers WHERE \"Id\" = 1")).SqlState);
        connection.Execute("DELETE FROM papers WHERE \"Id\" = 2");
        CollectionAssert.AreEqual(new[] { "1" }, connection.Column("SELECT \"Id\"::text FROM papers"));
    }

    /// <summary>With one that can be null further back, which the message names as well: left as it is, the server rejects it.</summary>
    [TestMethod]
    [DataRow("jsonb", "{\"a\": 1}", "{\"b\": 2}")]
    [DataRow("ltree", "a.b", "c")]
    public void With_one_that_can_be_null_the_way_out_is_the_text_of_each_that_is_named(string storeType, string doc, string other)
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        var rows = Fill(connection, storeType, doc, other);
        var joined = $"{doc}{other}";
        Assert.IsTrue(rows[0].Doc + rows[0].Other + rows[0].Maybe == joined);
        StringAssert.Contains(Refusal(storeType, x => x.Doc + x.Other + x.Maybe == joined), "'x.Maybe' is stored as");

        void Create(Expression<Func<Paper, bool>> where)
        {
            using var index = new PaperContext(storeType, where);
            connection.Execute(index.Statement());
        }

        Create(x => Sql.Raw<string>("{Doc}::text") + Sql.Raw<string>("{Other}::text") + Sql.Raw<string>("{Maybe}::text") == joined);
        var covered = connection.Column($"SELECT pg_get_expr(indpred, indrelid) FROM pg_index WHERE indexrelid = '{PaperContext.Index}'::regclass").Single();
        CollectionAssert.AreEqual(new[] { "1" }, connection.Column($"SELECT \"Id\"::text FROM papers WHERE {covered}"));

        connection.Execute($"DROP INDEX {PaperContext.Index}");
        if (storeType == "jsonb")
            Assert.AreEqual("22P02", Assert.ThrowsExactly<PostgresException>(() => Create(x => Sql.Raw<string>("{Doc}::text") + Sql.Raw<string>("{Other}::text") + x.Maybe == joined)).SqlState);
    }

    /// <summary>
    /// Records of keys whose query EF Core writes otherwise (#706, decided by the maintainer on 2026-12-26): the key holds the text C# makes and
    /// serves no query with the same lambda. Of an <c>ltree</c> in front of a number the query has a dot, and of an <c>xml</c> that can be null the
    /// same text under another expression.
    /// </summary>
    [TestMethod]
    public void A_key_that_holds_the_text_of_CSharp_serves_no_query_EF_Core_writes_otherwise()
    {
        Expression<Func<Paper, string>>[] required = [x => x.Doc + x.Total, x => x.Doc + (x.Total + x.Code)];
        Expression<Func<Paper, string>>[] nullable = [x => x.Maybe + x.Total, x => x.Maybe + (x.Total + x.Code)];

        using var database = new LiveDatabase();
        using var connection = Papers(database);
        connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off; SET enable_sort = off");
        foreach (var (storeType, doc, other, key) in from key in required.Concat(nullable) select ("ltree", "a.b", "c", key))
            Hold(storeType, doc, other, key, sameText: false);
        foreach (var key in nullable) Hold("xml", "<a/>", "<b/>", key, sameText: true);

        // The control: over an xml that is required the two are one expression.
        Fill(connection, "xml", "<a/>", "<b/>");
        Assert.IsTrue(Uses("xml", required[0]));

        void Hold(string storeType, string doc, string other, Expression<Func<Paper, string>> key, bool sameText)
        {
            var rows = Fill(connection, storeType, doc, other);
            var inCSharp = rows.Select(key.Compile()).ToList();
            CollectionAssert.AreEqual(inCSharp, Indexed(connection, Statement(storeType, key)), key.ToString());
            using var context = new PaperContext(storeType, key);
            var query = context.Set<Paper>().OrderBy(row => row.Id).Select(key).ToQueryString();
            Assert.AreEqual(sameText, connection.Column($"SELECT v::text FROM ({query.TrimEnd(';')}) AS q(v)").SequenceEqual(inCSharp), query);
            Assert.IsFalse(Uses(storeType, key), key.ToString());
        }

        bool Uses(string storeType, Expression<Func<Paper, string>> key)
        {
            using var context = new PaperContext(storeType, key);
            connection.Execute(context.Statement());
            var plan = string.Join("\n", connection.Column("EXPLAIN " + context.Set<Paper>().OrderBy(key).Select(row => row.Id).ToQueryString()));
            connection.Execute($"DROP INDEX {PaperContext.Index}");
            return plan.Contains(PaperContext.Index, StringComparison.Ordinal);
        }
    }

    private sealed class Blob
    {
        public int Id { get; set; }
        public byte[] Data { get; set; } = [];
        public string Code { get; set; } = "";
        public IPAddress? Address { get; set; }
    }

    private sealed class Blobs(string connection) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options) => options.UseNpgsql(connection, o => o.UseSchemaKit());

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Blob>(blob =>
        {
            blob.ToTable("blobs").Property(x => x.Id).ValueGeneratedNever();
            blob.DeclarePostgres(pg => [pg.Unique(x => x.Data + x.Code, name: "ux_blob"), pg.BTree(x => x.Address + x.Code, name: "ix_address")]);
        });
    }

    /// <summary>
    /// A record (#705): the text of a <c>bytea</c> depends on the session's <c>bytea_output</c>, though PostgreSQL calls the cast
    /// immutable. A unique index over it takes the same bytes twice from a session with another setting, and EF Core's query
    /// orders by the text of its own session.
    /// </summary>
    [TestMethod]
    public void A_key_that_joins_bytes_is_their_text_under_the_sessions_bytea_output()
    {
        using var database = new LiveDatabase();
        using var context = new Blobs(database.ConnectionString);
        context.Database.EnsureCreated();
        using var connection = database.Open();
        const string insert = "INSERT INTO blobs (\"Id\", \"Data\", \"Code\") VALUES ({0}, '\\x27ff', 'z')";

        connection.Execute(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, 1));
        Assert.AreEqual("23505", Assert.ThrowsExactly<PostgresException>(() => connection.Execute(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, 2))).SqlState);

        connection.Execute("SET bytea_output = 'escape'");
        connection.Execute(string.Format(System.Globalization.CultureInfo.InvariantCulture, insert, 2));
        CollectionAssert.AreEqual(new[] { "1" }, connection.Column("SELECT count(DISTINCT \"Data\")::text FROM blobs"));

        // The text EF Core's query orders by in each session, over one and the same bytes. It has no query that reads that text.
        var ordered = context.Set<Blob>().OrderBy(x => x.Data + x.Code).Select(x => x.Id).ToQueryString();
        var query   = $"SELECT {ordered[(ordered.IndexOf("ORDER BY ", StringComparison.Ordinal) + 9)..]} FROM blobs AS b WHERE \"Id\" = 1";
        CollectionAssert.AreEqual(new[] { "'\\377z" }, connection.Column(query));
        connection.Execute("SET bytea_output = 'hex'");
        CollectionAssert.AreEqual(new[] { "\\x27ffz" }, connection.Column(query));
    }

    /// <summary>The page's example of a key that serves no query (#706): the query over an address that can be null leaves the null out, and C# has the text behind it.</summary>
    [TestMethod]
    public void A_key_over_an_address_that_can_be_null_holds_the_text_of_CSharp_and_serves_no_query()
    {
        using var database = new LiveDatabase();
        using var context = new Blobs(database.ConnectionString);
        context.Database.EnsureCreated();
        using var connection = database.Open();
        Blob[] rows = [new() { Id = 1, Code = "a" }, new() { Id = 2, Code = "b", Address = IPAddress.Parse("10.0.0.1") }];
        context.AddRange(rows);
        context.SaveChanges();

        var stored = connection.Column("SELECT pg_get_indexdef('ix_address'::regclass, 1, true)").Single();
        // The text of an inet has its mask, which C# leaves out: the database's text of it (#518).
        CollectionAssert.AreEqual(new[] { "a", "10.0.0.1/32b" }, connection.Column($"SELECT {stored} FROM blobs ORDER BY \"Id\""));
        connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off; SET enable_sort = off");
        var query = context.Set<Blob>().OrderBy(x => x.Address + x.Code).Select(x => x.Id).ToQueryString();
        Assert.IsFalse(connection.Column("EXPLAIN " + query).Any(line => line.Contains("ix_address", StringComparison.Ordinal)), query);
    }

    private static readonly System.Reflection.MethodInfo OfTexts = typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!;
    private static readonly System.Reflection.MethodInfo OfObjects = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    /// <summary>Every operand beside every other, two and three in a row, as C# joins them. One literal is a value of the column's type.</summary>
    internal static IEnumerable<Expression<Func<Paper, string>>> Joined(string ofTheType = "1")
    {
        var x = Expression.Parameter(typeof(Paper), "x");
        Expression Of(string property) => Expression.Property(x, property);
        Expression[] operands =
        [
            Of(nameof(Paper.Code)), Expression.Constant("a"), Expression.Constant(ofTheType), Expression.Convert(Of(nameof(Paper.Total)), typeof(object)),
            Of(nameof(Paper.Doc)), Of(nameof(Paper.Other)), Of(nameof(Paper.Maybe)), Expression.Convert(Of(nameof(Paper.Doc)), typeof(object)),
            Expression.Convert(Of(nameof(Paper.Maybe)), typeof(object)),
        ];

        Expression Join(Expression left, Expression right)
            => Expression.Add(left, right, left.Type == typeof(string) && right.Type == typeof(string) ? OfTexts : OfObjects);

        return from joined in (from a in operands from b in operands select Join(a, b))
                   .Concat(from a in operands from b in operands from c in operands select Join(Join(a, b), c))
               where !joined.ToString().StartsWith("(\"", StringComparison.Ordinal) || joined.ToString().Contains("x.", StringComparison.Ordinal)
               select Expression.Lambda<Func<Paper, string>>(joined, x);
    }

    /// <summary>
    /// The keys with an operand the server joins otherwise than C#, which are EF Core's text. Not one of a <c>jsonb</c> that
    /// can be null, whose query the server rejects (22P02), nor beside a number, which the query casts.
    /// </summary>
    internal static IEnumerable<Expression<Func<Paper, string>>> JoinedAsTheQueryHas(string storeType)
        => Joined().Where(key => key.ToString() is var text && !text.Contains("Convert(") && !(storeType == "jsonb" && text.Contains("x.Maybe"))
                                 && Refusal(storeType, Expression.Lambda<Func<Paper, bool>>(Expression.Equal(key.Body, Expression.Constant("a")), key.Parameters)) is not null);

    /// <summary>A pull request asks about the two types PostgreSQL itself joins otherwise, and the rest is the nightly run's (#814).</summary>
    private static IEnumerable<TestDataRow<(string StoreType, string Doc, string Other)>> JoinedOtherwise =>
    [
        new(("jsonb", "{\"a\": 1}", "{\"b\": 2}")),
        new(("json", "{\"a\": 1}", "{\"b\": 2}")) { TestCategories = ["Nightly"] },
        new(("xml", "<a/>", "<b/>")) { TestCategories = ["Nightly"] },
        new(("ltree", "a.b", "c")),
        new(("citext", "A", "b")) { TestCategories = ["Nightly"] },
        new(("public.ltree", "a.b", "c")) { TestCategories = ["Nightly"] },
        new(("pg_catalog.jsonb", "{\"a\": 1}", "{\"b\": 2}")) { TestCategories = ["Nightly"] },
        new(("vector", "[1,2]", "[3]")) { TestCategories = ["Nightly"] },
        new(("public.halfvec(2)", "[1,2]", "[3,4]")) { TestCategories = ["Nightly"] },
    ];

    /// <summary>
    /// Exactly the operands the server joins otherwise than C#, by the text a condition has for each lambda, which is a key's without the casts
    /// that has for EF Core's query (#757). No condition is
    /// refused whose value is C#'s, and none is taken whose value is another: it is C#'s, or the server rejects it.
    /// </summary>
    [TestMethod]
    [DynamicData(nameof(JoinedOtherwise))]
    public void A_condition_is_refused_exactly_where_the_server_joins_otherwise(string storeType, string doc, string other)
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        var vectors = storeType.Contains("vec", StringComparison.Ordinal);
        if (vectors) CreateVectors(connection);
        var rows = Fill(connection, storeType, doc, other);
        Expression<Func<Paper, string>>[] keys = [.. Joined(vectors ? "[7]" : "1")];

        var asACondition = new JoinedKeys.WithoutTheCastOfTheQuery();
        using var written = new PaperContext(storeType, pg => [.. keys.Select((key, i) => pg.BTree(x => x.Id, name: $"ix_{i}").Map(index => index with { Keys = [new BTreeKey(KeyTarget.Of(key.InMarker(), asACondition))] }))]);
        List<string> wrong = [];
        var refusals = 0;

        // Loud, and as before: a number in front of an ltree, and what a type by another name gets no cast for (#673).
        string[] rejectedAsBefore = storeType switch { "ltree" or "public.ltree" => ["42883"], "vector" or "public.halfvec(2)" => ["42883", "22P02"], _ => [] };

        for (var i = 0; i < keys.Length; i++)
        {
            var text = written.Stored($"ix_{i}").Replace('{', '"').Replace('}', '"');
            string answer;
            try
            {
                var found = connection.Column($"SELECT ({text})::text FROM papers ORDER BY \"Id\"");
                answer = found.SequenceEqual(rows.Select(keys[i].Compile())) ? "right" : "otherwise";
            }
            catch (PostgresException rejected) { answer = rejected.SqlState; }

            var condition = Expression.Lambda<Func<Paper, bool>>(Expression.Equal(keys[i].Body, Expression.Constant("a")), keys[i].Parameters);
            var refused = Refusal(storeType, condition) is not null;
            if (refused) refusals++;
            if (refused ? answer == "right" : answer != "right" && !rejectedAsBefore.Contains(answer))
                wrong.Add($"{keys[i].Body}: {(refused ? "refused" : "taken")}, and {answer} on the server as {text}");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} of {keys.Length}:\n{string.Join("\n", wrong)}");
        Assert.AreEqual(vectors || storeType.EndsWith("jsonb", StringComparison.Ordinal) || storeType.EndsWith("ltree", StringComparison.Ordinal), refusals > 0);
    }

    /// <summary>
    /// A record: a domain over such a type is joined as the type is, and its store type does not say what it is over. The condition is refused for a type nobody
    /// has measured (#715), and inside <c>Sql.Unchecked</c>, where these are, it is taken. It goes when the model can say so.
    /// </summary>
    [TestMethod]
    public void A_domain_over_such_a_type_is_joined_as_the_type_is_and_no_model_says_so()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        connection.Execute("CREATE DOMAIN payload AS jsonb; CREATE DOMAIN route AS ltree");

        foreach (var (storeType, doc, other, merged) in new[] { ("payload", "{\"a\": 1}", "{\"b\": 2}", "{\"a\": 1, \"b\": 2}"), ("route", "a.b", "c", "a.b.c") })
        {
            Fill(connection, storeType, doc, other);
            Assert.IsNull(Refusal(storeType, x => x.Doc + x.Other == "a"));
            Assert.AreEqual(merged, Indexed(connection, Statement(storeType, x => x.Doc + x.Other))[0]);
        }
    }

    /// <summary>
    /// A domain the lambda converts to <c>object</c> has the cast of EF Core's query, whatever it is over (#769). The planner takes the index for the
    /// query, the index holds the text C# has, and a unique one tells the rows apart that the query does, asked with a constant and with a variable.
    /// Without the cast one over an <c>ltree</c> was joined with a dot, and one over a <c>jsonb</c> read the literal as JSON; one over a text was right.
    /// </summary>
    [TestMethod]
    public void A_domain_the_lambda_converts_is_the_text_the_query_joins()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        connection.Execute("CREATE DOMAIN payload AS jsonb; CREATE DOMAIN route AS ltree; SET enable_seqscan = off; SET enable_bitmapscan = off");

        foreach (var (storeType, doc, other, behindAText, inFrontOfALiteral) in new[] { ("payload", "[1]", "1", true, false), ("route", "a.b", "c", false, false), ("email", "a", "b", true, true) })
        foreach (var (key, before, right) in new (Expression<Func<Paper, string>>, string, bool)[]
                 {
                     (x => x.Code + (object)x.Doc, "\"Code\" || \"Doc\"", behindAText), (x => (object)x.Doc + "1", "\"Doc\" || '1'", inFrontOfALiteral),
                 })
        {
            var rows      = Fill(connection, storeType, doc, other);
            var expected  = rows.Select(key.Compile()).ToList();
            var statement = Statement(storeType, key);
            Assert.AreEqual(right, connection.Column($"SELECT ({before})::text FROM papers ORDER BY \"Id\"").SequenceEqual(expected), $"{storeType}: {before}");
            CollectionAssert.AreEqual(expected, Indexed(connection, statement.Replace("CREATE INDEX", "CREATE UNIQUE INDEX", StringComparison.Ordinal)), $"{storeType}: {statement}");

            connection.Execute(statement);
            using var context = new PaperContext(storeType, _ => [], database.ConnectionString);
            var plan = string.Join("\n", connection.Column("EXPLAIN " + context.Set<Paper>().OrderBy(key).Select(x => x.Id).ToQueryString()));
            StringAssert.Contains(plan, $" using {PaperContext.Index} ", $"{storeType}: {statement}\n{plan}");

            var value = expected[1];
            Expression<Func<string>> variable = () => value;
            foreach (var side in new[] { Expression.Constant(value), variable.Body })
                CollectionAssert.AreEqual(new[] { 2 }, context.Set<Paper>().Where(Expression.Lambda<Func<Paper, bool>>(Expression.Equal(key.Body, side), key.Parameters)).Select(x => x.Id).ToArray(), $"{storeType}: {key}");
        }
    }

    private static string? Refusal(string storeType, Expression<Func<Paper, bool>> condition)
    {
        using var context = new PaperContext(storeType, condition);
        try { _ = context.Model; return null; }
        catch (NotSupportedException refused) { return refused.Message; }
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
    /// The index and the query are one expression to the planner, also over two <c>jsonb</c>, which both merge (#688).
    /// But of an <c>ltree</c> in front of a number, which the query joins with a dot and the index as C# does.
    /// </summary>
    [TestMethod]
    public void The_index_serves_the_query_EF_Core_writes_with_the_same_lambda_unless_that_puts_a_dot_in()
    {
        using var database = new LiveDatabase();
        using var connection = Papers(database);
        connection.Execute("SET enable_seqscan = off");

        bool Serves(string storeType, Expression<Func<Paper, string>> key, string value)
        {
            using var context = new PaperContext(storeType, key);
            connection.Execute(context.Statement());
            var query = context.Set<Paper>().Where(Expression.Lambda<Func<Paper, bool>>(Expression.Equal(key.Body, Expression.Constant(value)), key.Parameters)).ToQueryString();
            var plan = string.Join("\n", connection.Column("EXPLAIN " + query));
            connection.Execute($"DROP INDEX {PaperContext.Index}");
            return plan.Contains(PaperContext.Index, StringComparison.Ordinal);
        }

        foreach (var (storeType, doc, other) in NoText)
        {
            Fill(connection, storeType, doc, other);
            Assert.AreEqual(storeType != "ltree", Serves(storeType, x => x.Doc + (x.Total + x.Code), "a"), storeType);
            if (storeType != "ltree") Assert.IsTrue(Serves(storeType, x => x.Total + (x.Doc + x.Code), "a"), storeType);
        }

        Fill(connection, "jsonb", "{}", "{}");
        Assert.IsTrue(Serves("jsonb", x => x.Doc + (x.Other + x.Code), "a"));

        // Every key a condition over which is refused serves its query (#688): the price of the operator is paid for that.
        foreach (var storeType in new[] { "jsonb", "ltree" })
        {
            Fill(connection, storeType, "1", "2");
            var served = 0;
            foreach (var key in JoinedAsTheQueryHas(storeType))
            {
                try { Assert.IsTrue(Serves(storeType, key, "1"), $"{storeType}: {key}"); served++; }
                catch (PostgresException rejected) when (rejected.SqlState == "22P02") { Assert.AreEqual("jsonb", storeType, "A literal that is no JSON."); }
            }

            Assert.IsGreaterThan(20, served);
        }
    }
}
