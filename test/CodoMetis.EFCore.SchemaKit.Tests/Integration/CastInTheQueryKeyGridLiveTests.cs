using System.Linq.Expressions;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>
/// A key that joins what the lambda casts to <c>object</c> itself (issue 757) or a member read as JSON (issue 747), and a character or a value beside a merged <c>jsonb</c> (issue 768), beside every other operand, two and
/// three in a row, over the table of <see cref="ArrayKeyGridLiveTests" />. It is written otherwise than before only where the server rejected it or its
/// index served no query, and what it holds then is what EF Core's query has or the text of each operand. One that is as it was is held to the query too, or
/// has its reason.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class CastInTheQueryKeyGridLiveTests
{
    private const string AsOne = "(object)(B + B)";

    /// <summary>Each operand, and its own text on the server.</summary>
    private static (string Name, Expression Operand, string Text)[] Operands()
    {
        static Expression ByHand(string path) => Expression.Convert(ArrayKeyGridLiveTests.Of(path), typeof(object));

        return
        [
            .. new[] { "T", "NT", "V", "B", "NB", "J", "X", "L", "I", "M", "Je", "Jd", "Data", "Four", "Pairs", "Tags" }.Select(name => (name, ArrayKeyGridLiveTests.Of(name), Text(name))),
            ("Plain", ArrayKeyGridLiveTests.Of("Doc.Plain"), "(\"Doc\" ->> 'Plain')"), ("Json", ArrayKeyGridLiveTests.Of("Doc.Json"), "(\"Doc\" -> 'Json')::text"),
            ("1", Expression.Constant("1"), "'1'::text"), ("7", Expression.Constant(7), "'7'::text"), ("c", Expression.Constant('c'), "'c'::text"),
            .. new[] { "T", "V", "Ci", "B", "NB", "J", "X", "L", "Q", "S", "Jd", "Data", "Pairs", "Tags" }.Select(name => ($"(object){name}", ByHand(name), Text(name))),
            ("(object)Json", ByHand("Doc.Json"), "(\"Doc\" -> 'Json')::text"),
            // A value the lambda converts, and two joined that it converts as one.
            ("(object)1", Expression.Convert(Expression.Constant("1"), typeof(object)), "'1'::text"),
            (AsOne, Expression.Convert(Expression.Add(ArrayKeyGridLiveTests.Of("B"), ArrayKeyGridLiveTests.Of("B"), typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])), typeof(object)), "(\"B\"::text || \"B\"::text)"),
            ("(object)(NB ?? B)", Expression.Convert(Expression.Coalesce(ArrayKeyGridLiveTests.Of("NB"), ArrayKeyGridLiveTests.Of("B")), typeof(object)), "coalesce(\"NB\", \"B\")::text"),
        ];

        static string Text(string name) => $"coalesce(\"{name}\"::text, '')";
    }

    /// <summary>
    /// What the server rejects though the query runs, by a reason of its own for each, and rejected before: an <c>ltree</c> or a domain over one with a
    /// number beside it, what stands behind an <c>hstore</c>, whose type EF Core casts nothing to, and a <c>jsonb</c>
    /// that can be null behind a class, which the query does not coalesce, and two the lambda converts as one (issue 781). A key that joins an array is <see cref="ArrayKeyGridLiveTests" />'.
    /// </summary>
    private static bool IsRejectedThoughTheQueryRuns(List<string> names)
        => names.Contains("L") || names.Contains(AsOne) || names.Contains("(object)Q") || names[0] is "Pairs" || names is [_, "Jd", "NB"] or ["Jd", _, "NB"];

    /// <summary>
    /// What is taken and holds another value than a query that runs, and not C#'s either, by its reason, and null for none. It held that before: a key
    /// that moved has no reason here, or a rejection would become a wrong index without a word.
    /// </summary>
    private static string? WhyAnotherValue(List<string> names)
        => names.Contains("(object)Tags")        ? "#756: the text of an array is no key, and an array the lambda converts stays one"
         : names.Contains(AsOne)     ? "#781: two joined that the lambda converts as one"
         : names.Contains("(object)Q")           ? "#769: no model says what a domain is over"
         : names is ["Jd", _, "NT" or "NB" or "(object)NB"] or [_, "Jd", "NT" or "NB" or "(object)NB"] ? "behind a class the query does not coalesce, and is NULL where the key has the others"
         :                                         null;

    [TestMethod]
    public void A_key_moved_only_where_it_served_no_query_and_is_what_the_query_has()
    {
        using var context = new ArrayKeyGridLiveTests.Crates();
        var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(ArrayKeyGridLiveTests.Crate))!;
        var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));

        string Written(Expression<Func<ArrayKeyGridLiveTests.Crate, string>> key, SqlSpelling spelling)
            => resolver.Template(RawSql.Template(UnboundLambda.Of(key.InMarker(), spelling, isPredicate: false).Translate(facts))).ToString();

        var name = $"sk_{Guid.NewGuid():N}";
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
            connection.Open();
            connection.Execute(ArrayKeyGridLiveTests.Table);
            connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off; SET jit = off");

            // The type and the values, or the server's code.
            Dictionary<string, string> answers = [];
            string Answer(string sql)
            {
                if (answers.TryGetValue(sql, out var known)) return known;
                try { known = string.Join("|", connection.Column($"SELECT concat(pg_typeof({sql}), ' ', ({sql})::text) FROM crates ORDER BY \"Id\"")); }
                catch (PostgresException rejected) { known = rejected.SqlState; }
                return answers[sql] = known;
            }

            // Whether an index over the key is used for the query's order, and null where the server takes none.
            bool? Serves(string key, string query)
            {
                try { connection.Execute($"BEGIN; CREATE INDEX ix_key ON crates (({key}))"); }
                catch (PostgresException) { connection.Execute("ROLLBACK"); return null; }
                try { return connection.Column($"EXPLAIN SELECT 1 FROM crates ORDER BY {query}") is var plan && plan.Any(line => line.Contains(" using ix_key ", StringComparison.Ordinal)) && !plan.Any(line => line.Contains("Sort", StringComparison.Ordinal)); }
                catch (PostgresException) { return false; }
                finally { connection.Execute("ROLLBACK"); }
            }

            var operands = Operands();
            var before   = new JoinedKeys.WithoutTheCastOfTheQuery();
            List<string> wrong = [];
            HashSet<string> rejectedByName = [], anotherValue = [];
            var (asked, moved, served, textOfEach) = (0, 0, 0, 0);

            foreach (var parts in (from a in operands from b in operands select new[] { a, b }).Concat(from a in operands from b in operands from c in operands select new[] { a, b, c }))
            {
                if (!parts.Any(part => part.Name is "Json" or "c" || part.Name[0] == '(') && parts.Count(part => part.Name is "B") < 2 || ArrayKeyGridLiveTests.Joined([.. parts.Select(part => (part.Name, part.Operand))]) is not { } joined) continue;

                asked++;
                var key    = Expression.Lambda<Func<ArrayKeyGridLiveTests.Crate, string>>(joined, ArrayKeyGridLiveTests.X);
                var (was, now, query) = (Written(key, before), Written(key, PgSchema.Spelling), JoinedKeys.InTheQuery(context, key));
                var (holds, inTheQuery) = (Answer(now), query is null ? null : Answer(query));
                var names  = parts.Select(part => part.Name).ToList();
                var chain  = string.Join(" + ", names);
                var isText = holds == Answer(string.Join(" || ", parts.Select(part => part.Text)));

                if (was != now)
                {
                    moved++;
                    if (names.Contains(AsOne)) wrong.Add($"{chain}: {was} is written as {now}, and a key with two joined that the lambda converts as one is left as it was (#781)");
                    else if (query is not null && Serves(was, query) is true) wrong.Add($"{chain}: {was} served {query}, and it is written as {now}");
                    else if (!IsRejected(holds) && holds != inTheQuery && !isText) wrong.Add($"{chain}: {now} is {holds}, where {was} was {Answer(was)} and the query has {query}, {inTheQuery}");
                    else if (!IsRejected(holds) && holds != inTheQuery) textOfEach++;
                }

                if (query is null || IsRejected(inTheQuery!)) continue;
                if (IsRejected(holds) && !names.Contains("Tags") && !names.Contains("(object)Tags"))
                {
                    if (IsRejectedThoughTheQueryRuns(names)) rejectedByName.Add(chain); else wrong.Add($"{chain}: {now} is rejected, {holds}, and the query has {query}, {inTheQuery}");
                }
                else if (holds == inTheQuery)
                {
                    served++;
                    // An xml that can be null is coalesced with a cast, on purpose (#706), and no index holds the text of an array.
                    if (was != now && Serves(now, query) is false) wrong.Add($"{chain}: {now} does not serve {query}");
                }
                else if (!IsRejected(holds) && !isText)
                {
                    if (was == now && WhyAnotherValue(names) is { } reason) anotherValue.Add(reason);
                    else wrong.Add($"{chain}: {now} is taken and holds {holds}, where {was} was {Answer(was)} and the query has {query}, {inTheQuery}");
                }
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}, {moved} of which moved:\n{string.Join("\n", wrong.Take(80))}");
            Console.WriteLine($"{asked} asked, {moved} moved, {served} as the query, {textOfEach} the text of each where the query is another, {rejectedByName.Count} rejected though the query runs");
            Assert.IsGreaterThan(25000, asked);
            Assert.IsGreaterThan(4500, moved);
            Assert.HasCount(4, anotherValue, "A reason no key needs any more is taken off the list.");

            static bool IsRejected(string answer) => Regex.IsMatch(answer, "^[0-9][0-9A-Z]{4}$");
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
