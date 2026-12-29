using System.Collections;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL;
using CodoMetis.EFCore.SchemaKit.Resolution.Internal;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Translation.Internal;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>
/// A key that joins an array (issue 756), in every group C# has for two and three operands of every kind, and for four of eleven kinds. Each is refused
/// outside <c>Sql.Unchecked</c>. Inside it the index serves EF Core's query, or the server rejects the key as it rejects an index over the query's own expression, or
/// the key is refused there too; <c>ArrayKeyTextTests</c> holds the texts to each other without a server.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed partial class ArrayKeyGridLiveTests
{
    public sealed class Crate
    {
        public int Id { get; set; }
        public string T { get; set; } = "";
        public string? NT { get; set; }
        public string V { get; set; } = "";
        public string Ci { get; set; } = "";
        public string B { get; set; } = "";
        public string? NB { get; set; }
        public string J { get; set; } = "";
        public string X { get; set; } = "";
        public string? NX { get; set; }
        public string L { get; set; } = "";
        public string Q { get; set; } = "";
        public string S { get; set; } = "";
        public int I { get; set; }
        public int? NI { get; set; }
        public decimal M { get; set; }
        public Guid G { get; set; }
        public bool O { get; set; }
        public char C { get; set; }
        public DateTime D { get; set; }
        public NpgsqlRange<int> R { get; set; }
        public IPAddress Ip { get; set; } = IPAddress.Loopback;
        public byte[] Data { get; set; } = [];
        public byte[]? NData { get; set; }
        public BitArray Bits { get; set; } = new(0);
        public BitArray Four { get; set; } = new(4);
        public BitArray Ten { get; set; } = new(0);
        public BitArray One { get; set; } = new(1);
        public JsonElement Je { get; set; }
        public JsonDocument Jd { get; set; } = null!;
        public NpgsqlTsVector Words { get; set; } = NpgsqlTsVector.Empty;
        public NpgsqlTsQuery Asked { get; set; } = new NpgsqlTsQueryLexeme("a");
        public Dictionary<string, string> Pairs { get; set; } = [];
        public string[] Tags { get; set; } = [];
        public string[]? NTags { get; set; }
        public int[] Numbers { get; set; } = [];

        /// <summary>In a <c>varchar(20)[]</c>: its elements have a length, and the array has none.</summary>
        public string[] VTags { get; set; } = [];
        public CrateDoc Doc { get; set; } = new();
    }

    public sealed class CrateDoc
    {
        public string Plain { get; set; } = "";
        public string Json { get; set; } = "";
        public byte[] By { get; set; } = [];
        public BitArray Fm { get; set; } = new(4);
        public JsonElement El { get; set; }
    }

    internal sealed class Crates : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Crate>(crate =>
        {
            crate.ToTable("crates");
            foreach (var (property, type) in new[] { ("V", "varchar(20)"), ("Ci", "citext"), ("B", "jsonb"), ("NB", "jsonb"), ("J", "json"), ("X", "xml"), ("NX", "xml"), ("L", "ltree"), ("Q", "ext.branch"), ("S", "seg"), ("Bits", "bit varying"), ("Four", "bit(4)"), ("Ten", "bit varying(10)"), ("One", "bit"), ("Pairs", "hstore"), ("VTags", "character varying(20)[]") })
                crate.Property(property).HasColumnType(type);
            crate.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Json).HasColumnType("json"); doc.Property(x => x.Fm).HasColumnType("bit(4)"); });
        });
    }

    internal const string Table =
        """
        CREATE EXTENSION hstore; CREATE EXTENSION ltree; CREATE EXTENSION citext; CREATE EXTENSION seg; CREATE SCHEMA ext; CREATE DOMAIN ext.branch AS ltree;
        CREATE TABLE crates ("Id" int, "T" text NOT NULL, "NT" text, "V" varchar(20) NOT NULL, "Ci" citext NOT NULL, "B" jsonb NOT NULL, "NB" jsonb, "J" json NOT NULL, "X" xml NOT NULL, "NX" xml, "L" ltree NOT NULL, "Q" ext.branch NOT NULL, "S" seg NOT NULL,
            "I" int NOT NULL, "NI" int, "M" numeric NOT NULL, "G" uuid NOT NULL, "O" boolean NOT NULL, "C" character(1) NOT NULL, "D" timestamptz NOT NULL, "R" int4range NOT NULL, "Ip" inet NOT NULL,
            "Data" bytea NOT NULL, "NData" bytea, "Bits" bit varying NOT NULL, "Four" bit(4) NOT NULL, "Ten" bit varying(10) NOT NULL, "One" bit NOT NULL, "Je" jsonb NOT NULL, "Jd" jsonb NOT NULL, "Words" tsvector NOT NULL, "Asked" tsquery NOT NULL, "Pairs" hstore NOT NULL,
            "Tags" text[] NOT NULL, "NTags" text[], "Numbers" int[] NOT NULL, "VTags" varchar(20)[] NOT NULL, "Doc" jsonb NOT NULL);
        INSERT INTO crates VALUES
            (1, 'z', NULL, 'v', 'Q', '{"a": 1}', NULL, '{"c": 3}', '<x/>', NULL, 'a.b', 'q.r', '1', 5, NULL, 1.5, '00000000-0000-0000-0000-0000000000ab', true, 'k', '2020-01-01', '[1,3)', '10.0.0.1',
                '\x27ff', NULL, B'101', B'0011', B'110', B'1', '{"d": 4}', '{"s": 5}', '''cat'' ''dog'':2', '''cat'' & ''dog''', '"k"=>"v"', '{p,q}', NULL, '{1,2}', '{s,t}', '{"Plain": "p", "Json": "v", "By": "J/8=", "Fm": "1001", "El": {"e": 6}}'),
            (2, 'y', 'n', 'u', 'r', '[1]', '{"n": 1}', '[3]', '<y/>', '<n/>', 'd', 's', '2', -6, 7, 2.5, '00000000-0000-0000-0000-0000000000cd', false, 'j', '2021-01-01', '[5,6)', '10.0.0.2',
                '\x01', '\x02', B'0', B'1100', B'01', B'0', '[4]', '[5]', '''it'':1A', '''a''', '', '{}', '{r}', '{}', '{}', '{"Plain": "o", "Json": "w", "By": "AQ==", "Fm": "0110", "El": [6]}');
        """;

    internal static readonly ParameterExpression X = Expression.Parameter(typeof(Crate), "x");
    private static readonly System.Reflection.MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    internal static Expression Of(string path) => path.Split('.').Aggregate((Expression)X, Expression.PropertyOrField);

    private static (string Name, Expression Operand)[] Operands()
    {
        return
        [
            .. typeof(Crate).GetProperties().Where(p => p.Name is not ("Id" or "Doc")).Select(p => (p.Name, Of(p.Name))),
            .. typeof(CrateDoc).GetProperties().Select(p => (p.Name, Of($"Doc.{p.Name}"))),
            ("a", Expression.Constant("a")), ("7", Expression.Constant(7)),
            // A value the lambda converts itself, which the query casts, and a null in one and in none.
            ("null", Expression.Constant(null, typeof(string))),
            ("(object)a", Expression.Convert(Expression.Constant("a"), typeof(object))), ("(object)null", Expression.Convert(Expression.Constant(null, typeof(string)), typeof(object))),
            // Cast by hand, which the query writes as a cast to text (#537, #757), a class too.
            .. new[] { "B", "X", "L", "Jd", "Tags" }.Select(path => ($"(object){path}", (Expression)Expression.Convert(Of(path), typeof(object)))),
        ];
    }

    /// <summary>Grouped as C# has to: a <c>+</c> has a string on one side, so the first string takes in what stands in front of it.</summary>
    internal static Expression? Joined(params (string Name, Expression Operand)[] parts)
    {
        var at = Array.FindIndex(parts, part => part.Operand.Type == typeof(string));
        if (at < 0) return null;

        var joined = parts[at].Operand;
        for (var i = at - 1; i >= 0; i--) joined = Plus(parts[i].Operand, joined);
        foreach (var part in parts[(at + 1)..]) joined = Plus(joined, part.Operand);
        return joined;

        static Expression Plus(Expression left, Expression right) => Expression.Add(AnObject(left), AnObject(right), Concat);
        static Expression AnObject(Expression operand) => operand.Type.IsValueType ? Expression.Convert(operand, typeof(object)) : operand;
    }

    /// <summary>A key by its lambda, what the package writes for it in the marker, or null where it refuses it, and the query's order by it, or null where EF Core throws.</summary>
    internal sealed record Asked(string Name, string? Key, string? Query);

    private static readonly string[] OfFour = ["T", "NT", "B", "I", "NI", "Data", "Four", "Je", "Tags", "a", "7"];

    /// <summary>The chains with an array in them, of two and three operands or of four.</summary>
    internal static List<(string Name, Expression Joined)> Chains(bool ofFour)
    {
        var all    = Operands();
        var few    = all.Where(operand => OfFour.Contains(operand.Name)).ToArray();
        var chains = ofFour
            ? from a in few from b in few from c in few from d in few select new[] { a, b, c, d }
            : (from a in all from b in all select new[] { a, b }).Concat(from a in all from b in all from c in all select new[] { a, b, c });
        List<(string Name, Expression Joined)> asked = [.. chains.Where(parts => parts.Any(part => IsAnArray(part.Name))).SelectMany(parts => JoinedKeys.Groups(parts))];
        if (!ofFour) asked.AddRange(CastAsAWhole(few));
        return asked;

        static bool IsAnArray(string name) => name is "Tags" or "NTags" or "Numbers" or "VTags" or "(object)Tags";

        // A group of two that the lambda converts to object itself, on either side of a third: the query casts what the group makes.
        static IEnumerable<(string, Expression)> CastAsAWhole((string Name, Expression Operand)[] of)
            => from a in of from b in of from c in of
               where IsAnArray(a.Name) || IsAnArray(b.Name) || IsAnArray(c.Name)
               from inner in JoinedKeys.Groups(new[] { a, b })
               let cast = ($"(object){inner.Name}", (Expression)Expression.Convert(inner.Joined, typeof(object)))
               from joined in JoinedKeys.Groups(new[] { cast, c }).Concat(JoinedKeys.Groups(new[] { c, cast }))
               select joined;
    }

    /// <summary>What the package and EF Core say of some of the chains. It asks that each is refused outside the marker.</summary>
    internal static List<Asked> Ask(IEnumerable<(string Name, Expression Joined)> chains)
    {
        List<Asked> asked = [];
        // A context for a few hundred queries: EF Core keeps every one it translated.
        foreach (var some in chains.Chunk(500))
        {
            using var context = new Crates();
            var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Crate))!;
            var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
            var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));
            foreach (var (name, joined) in some)
            {
                var key = Expression.Lambda<Func<Crate, string>>(joined, X);
                // One that converts a class itself is refused for the cast, where it is written (#763). A value is no property.
                var isCast = name.Replace("(object)a", "", StringComparison.Ordinal).Replace("(object)null", "", StringComparison.Ordinal).Contains("(object)", StringComparison.Ordinal);
                StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Written(key), name).Message, isCast ? "converts what a + joins to object. " : "is an array, ", name);

                string? written = null;
                try { written = Written(key.InMarker()); }
                catch (NotSupportedException refused) { StringAssert.Contains(refused.Message, "SchemaKit knows of no such query", name); }
                asked.Add(new Asked(name, written, JoinedKeys.InTheQuery(context, key)));
            }

            string Written(Expression<Func<Crate, string>> key)
                => resolver.Template(RawSql.Template(UnboundLambda.Of(key, PgSchema.Spelling, isPredicate: false).Translate(facts))).ToString();
        }

        return asked;
    }

    /// <summary>
    /// Why a key is refused in the marker though its query runs, by name: EF Core joins two of one class by an operator its provider picks, and the
    /// kernel vouches for none of them. An array joined with another, a <c>tsvector</c>, a <c>bytea</c> or an <c>hstore</c> beside its own. And a group
    /// the lambda converts to <c>object</c> as a whole, whose cast no operand says.
    /// </summary>
    private static string? RefusedThoughItRuns(string name)
        => name.Contains("(object)(", StringComparison.Ordinal)              ? "a group cast by hand"
         : name.Contains("null", StringComparison.Ordinal)                   ? "a null written into it"
         : Arrays().Count(name) > 1                                          ? "two arrays"
         : name.Contains("Words", StringComparison.Ordinal)                  ? "a tsvector"
         : name.Contains("Pairs", StringComparison.Ordinal)                  ? "an hstore"
         : name.Contains("Data", StringComparison.Ordinal)                   ? "a bytea"
         :                                                                     null;

    [GeneratedRegex(@"\b([NV]?Tags|Numbers)\b")]
    private static partial Regex Arrays();

    [TestMethod]
    [DataRow(false, 19000, 1000)]
    [DataRow(true, 10000, 3000)]
    public void A_key_over_an_array_serves_the_query_or_is_rejected_as_the_query_is(bool ofFour, int atLeast, int serving) => Hold(ofFour, atLeast, serving);

    private static void Hold(bool ofFour, int atLeast, int serving)
    {
        var name = $"sk_{Guid.NewGuid():N}";
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            NpgsqlConnection Open()
            {
                var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
                connection.Open();
                return connection;
            }

            using (var connection = Open()) connection.Execute(Table);

            ConcurrentBag<string> wrong = [];
            ConcurrentDictionary<string, int> counted = [];
            var chains = Chains(ofFour);
            Parallel.ForEach(chains.Chunk(500), new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 2, 6) }, some =>
            {
                using var connection = Open();
                connection.Execute("SET enable_seqscan = off; SET enable_bitmapscan = off; SET jit = off");
                foreach (var asked in Ask(some))
                    if (Said(connection, asked) is var (count, isWrong))
                    {
                        counted.AddOrUpdate(count, 1, (_, before) => before + 1);
                        if (isWrong) wrong.Add($"{asked.Name}: {count}. {asked.Key ?? "refused"}, and the query has {asked.Query ?? "none"}");
                    }
            });

            Console.WriteLine($"{chains.Count} asked: {string.Join("; ", counted.OrderByDescending(kind => kind.Value).Select(kind => $"{kind.Value} {kind.Key}"))}");
            Assert.IsEmpty(wrong, $"{wrong.Count} of {chains.Count}:\n{string.Join("\n", wrong.Take(60))}");
            Assert.IsGreaterThan(atLeast, chains.Count);
            Assert.IsGreaterThan(serving, counted.GetValueOrDefault("serve the query"));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }

    /// <summary>What an index over the text of an array is rejected with, or of a time in a zone: the text depends on the session.</summary>
    private const string NotImmutable = "42P17";

    private static (string Kind, bool IsWrong) Said(NpgsqlConnection connection, Asked asked)
    {
        // The codes the server rejects the query with, and an index over the query's own expression.
        var rejected  = asked.Query is null ? null : Code(connection, $"SELECT 1 FROM crates ORDER BY {asked.Query}");
        var asAnIndex = asked.Query is null ? null : Code(connection, $"CREATE INDEX ix ON crates (({asked.Query}))");
        if (asked.Key is null)
            return asked.Query is null         ? ("refused, EF Core throws", false)
                 : rejected is not null        ? ("refused, the server rejects the query", false)
                 : asAnIndex is NotImmutable   ? ("refused, and no index holds what the query orders by", false)
                 : RefusedThoughItRuns(asked.Name) is { } why
                                               ? ($"refused though the query runs, {why}", false)
                 :                               ("refused though the query runs", true);

        if (asked.Query is null) return ("taken, and EF Core throws", true);

        try { connection.Execute($"BEGIN; CREATE INDEX ix ON crates (({asked.Key}))"); }
        catch (PostgresException refused)
        {
            connection.Execute("ROLLBACK");
            return refused.SqlState != asAnIndex    ? ($"rejected with {refused.SqlState}, and the query with {rejected ?? "nothing"}", true)
                 : rejected is not null             ? ("rejected, and so is the query", false)
                 : refused.SqlState is NotImmutable ? ("rejected, and no index holds what the query orders by", false)
                 :                                    ($"rejected with {refused.SqlState}, and the query runs", true);
        }

        try
        {
            if (rejected is not null) return ($"taken, and the query is rejected with {rejected}", true);
            var plan = connection.Column($"EXPLAIN SELECT 1 FROM crates ORDER BY {asked.Query}");
            return plan.Any(line => line.Contains(" using ix ", StringComparison.Ordinal)) && !plan.Any(line => line.Contains("Sort", StringComparison.Ordinal))
                ? ("serve the query", false) : ("taken, and serves no query", true);
        }
        finally
        {
            connection.Execute("ROLLBACK");
        }
    }

    private static string? Code(NpgsqlConnection connection, string statement)
    {
        try { connection.Execute($"BEGIN; {statement}; ROLLBACK"); return null; }
        catch (PostgresException rejected) { connection.Execute("ROLLBACK"); return rejected.SqlState; }
    }
}
