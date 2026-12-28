using System.Collections;
using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using System.Text.Json;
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
/// A key that joins an array (issue 727), beside every other operand, two and three in a row, and four with a <c>string</c> or a <c>jsonb</c> in
/// third place and the array in fourth, which are not all there are (issue 756). PostgreSQL takes a text beside an
/// array as one more element of it, so a cast can turn what the server rejects into an index that holds no text. Whether that
/// is right, EF Core's own query says: it has the same array, or the server rejects the key, or took it without that cast as well. What
/// is rejected though the query has it is on a list.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ArrayKeyGridLiveTests
{
    public sealed class Crate
    {
        public int Id { get; set; }
        public string T { get; set; } = "";
        public string? NT { get; set; }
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

    private sealed class Crates : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Crate>(crate =>
        {
            crate.ToTable("crates");
            foreach (var (property, type) in new[] { ("Ci", "citext"), ("B", "jsonb"), ("NB", "jsonb"), ("J", "json"), ("X", "xml"), ("NX", "xml"), ("L", "ltree"), ("Q", "ext.branch"), ("S", "seg"), ("Bits", "bit varying"), ("Four", "bit(4)"), ("Ten", "bit varying(10)"), ("One", "bit"), ("Pairs", "hstore") })
                crate.Property(property).HasColumnType(type);
            crate.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Json).HasColumnType("json"); doc.Property(x => x.Fm).HasColumnType("bit(4)"); });
        });
    }

    private const string Table =
        """
        CREATE EXTENSION hstore; CREATE EXTENSION ltree; CREATE EXTENSION citext; CREATE EXTENSION seg; CREATE SCHEMA ext; CREATE DOMAIN ext.branch AS ltree;
        CREATE TABLE crates ("Id" int, "T" text NOT NULL, "NT" text, "Ci" citext NOT NULL, "B" jsonb NOT NULL, "NB" jsonb, "J" json NOT NULL, "X" xml NOT NULL, "NX" xml, "L" ltree NOT NULL, "Q" ext.branch NOT NULL, "S" seg NOT NULL,
            "I" int NOT NULL, "NI" int, "M" numeric NOT NULL, "G" uuid NOT NULL, "O" boolean NOT NULL, "C" character(1) NOT NULL, "D" timestamptz NOT NULL, "R" int4range NOT NULL, "Ip" inet NOT NULL,
            "Data" bytea NOT NULL, "NData" bytea, "Bits" bit varying NOT NULL, "Four" bit(4) NOT NULL, "Ten" bit varying(10) NOT NULL, "One" bit NOT NULL, "Je" jsonb NOT NULL, "Jd" jsonb NOT NULL, "Words" tsvector NOT NULL, "Asked" tsquery NOT NULL, "Pairs" hstore NOT NULL,
            "Tags" text[] NOT NULL, "NTags" text[], "Numbers" int[] NOT NULL, "Doc" jsonb NOT NULL);
        INSERT INTO crates VALUES
            (1, 'z', NULL, 'Q', '{"a": 1}', NULL, '{"c": 3}', '<x/>', NULL, 'a.b', 'q.r', '1', 5, NULL, 1.5, '00000000-0000-0000-0000-0000000000ab', true, 'k', '2020-01-01', '[1,3)', '10.0.0.1',
                '\x27ff', NULL, B'101', B'0011', B'110', B'1', '{"d": 4}', '{"s": 5}', '''cat'' ''dog'':2', '''cat'' & ''dog''', '"k"=>"v"', '{p,q}', NULL, '{1,2}', '{"Plain": "p", "Json": "v", "By": "J/8=", "Fm": "1001", "El": {"e": 6}}'),
            (2, 'y', 'n', 'r', '[1]', '{"n": 1}', '[3]', '<y/>', '<n/>', 'd', 's', '2', -6, 7, 2.5, '00000000-0000-0000-0000-0000000000cd', false, 'j', '2021-01-01', '[5,6)', '10.0.0.2',
                '\x01', '\x02', B'0', B'1100', B'01', B'0', '[4]', '[5]', '''it'':1A', '''a''', '', '{}', '{r}', '{}', '{"Plain": "o", "Json": "w", "By": "AQ==", "Fm": "0110", "El": [6]}');
        """;

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Crate), "x");
    private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    private static (string Name, Expression Operand)[] Operands()
    {
        static Expression Of(string path) => path.Split('.').Aggregate((Expression)X, Expression.PropertyOrField);

        return
        [
            .. typeof(Crate).GetProperties().Where(p => p.Name is not ("Id" or "Doc")).Select(p => (p.Name, Of(p.Name))),
            .. typeof(CrateDoc).GetProperties().Select(p => (p.Name, Of($"Doc.{p.Name}"))),
            ("a", Expression.Constant("a")), ("7", Expression.Constant(7)),
            // Cast by hand, which the query writes as a cast to text (#537).
            ("(object)B", Expression.Convert(Of("B"), typeof(object))), ("(object)X", Expression.Convert(Of("X"), typeof(object))),
        ];
    }

    /// <summary>Grouped as C# has to: a <c>+</c> has a string on one side, so the first string takes in what stands in front of it.</summary>
    private static Expression? Joined(params (string Name, Expression Operand)[] parts)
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

    /// <summary>
    /// What the server rejects for its types (42883, 22P02) though EF Core's query runs, by name. None was taken without the rule of #727 either: a
    /// number behind an array that stands behind a text, which the query casts to one; what the lambda casts to <c>object</c> by hand beside a
    /// <c>jsonb</c> or a literal, where the package leaves the cast out (#757); and a member stated <c>json</c> beside a number (#747).
    /// </summary>
    private static bool IsRejectedAsBefore(List<string> names)
    {
        return names is ["T" or "NT" or "Ci" or "Plain", "Tags", var behind] && IsCastByTheQuery(behind)
               || names is ["(object)B", "B" or "(object)B" or "a", ..] or ["B" or "Jd" or "a", "(object)B", ..]
               || names is ["Json", var second, ..] && IsCastByTheQuery(second) || names is [var first, "Json", ..] && IsCastByTheQuery(first);

        static bool IsCastByTheQuery(string name) => name is "I" or "M" or "G" or "O" or "Je" or "El" or "7" or "(object)B" or "(object)X";
    }

    [TestMethod]
    public void A_key_over_an_array_is_what_EF_Cores_query_has_or_no_cast_made_the_server_take_it()
    {
        using var context = new Crates();
        var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Crate))!;
        var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));

        string Written(Expression joined, SqlSpelling spelling) => resolver.Template(RawSql.Template(
            UnboundLambda.Of(Expression.Lambda<Func<Crate, string>>(joined, X).InMarker(), spelling, isPredicate: false).Translate(facts))).ToString();

        var name = $"sk_{Guid.NewGuid():N}";
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
            connection.Open();
            connection.Execute(Table);

            // The type and the values, or null and the server's code where it takes no index over it.
            string? Holds(string? sql, out string? code)
            {
                code = null;
                if (sql is null) return null;
                try { connection.Execute($"BEGIN; CREATE INDEX ix ON crates (({sql})); ROLLBACK"); }
                catch (PostgresException rejected) { connection.Execute("ROLLBACK"); code = rejected.SqlState; return null; }
                return string.Join("|", connection.Column($"SELECT concat(pg_typeof({sql}), ' ', ({sql})::text) FROM crates ORDER BY \"Id\""));
            }

            var operands = Operands();
            var arrays   = operands.Where(operand => operand.Name is "Tags" or "NTags" or "Numbers").ToArray();
            var tags     = arrays[0];
            var behind   = operands.Where(operand => operand.Name is "T" or "B").ToArray();
            var uncast   = new JoinedKeys.WithoutACast();

            var chains = (from a in operands from b in operands select new[] { a, b })
                         .Concat(from a in operands from b in operands from c in operands select new[] { a, b, c })
                         .Where(parts => parts.Any(arrays.Contains))
                         // Two that are no string to C# stand in front of one it can join them to.
                         .Concat(from a in operands from b in operands from c in behind select new[] { a, b, c, tags });

            List<string> wrong = [];
            var (asked, asTheQuery, withoutACast, rejected, textOfAnArray) = (0, 0, 0, 0, 0);
            Dictionary<string, string> asBefore = [];
            foreach (var parts in chains)
            {
                if (Joined(parts) is not { } joined) continue;

                asked++;
                var (key, query) = (Written(joined, PgSchema.Spelling), JoinedKeys.InTheQuery(context, Expression.Lambda<Func<Crate, string>>(joined, X)));
                var (holds, inTheQuery) = (Holds(key, out var code), Holds(query, out _));

                if (holds is null)
                {
                    rejected++;
                    if (inTheQuery is null) continue;

                    var names = parts.Select(part => part.Name).ToList();
                    // No index holds the text of an array: the package writes one that can be null as a text, and one of the first two (#705).
                    if (code is "42P17") textOfAnArray++;
                    else if (IsRejectedAsBefore(names)) asBefore[string.Join("+", names)] = code!;
                    else wrong.Add($"{string.Join("+", parts.Select(part => part.Name))} {code}: {key} is rejected, and the query has {query}, {inTheQuery}");
                }
                else if (holds == inTheQuery) asTheQuery++;
                // No cast made these, and an index over one is the array its operands say: #746.
                else if (Holds(Written(joined, uncast), out _) is not null) withoutACast++;
                // A JsonElement is cast beside a literal as the query casts it beside a column (#705).
                else if (parts.Any(part => part.Name is "a") && parts.Any(part => part.Name is "Je" or "El")) asTheQuery++;
                else wrong.Add($"{joined}: {key} is {holds} by a cast alone, and the query is {(query is null ? "none" : $"{query}, {inTheQuery ?? "rejected"}")}");
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}:\n{string.Join("\n", wrong.Take(60))}");
            // Each is on the list for a reason of its own, and goes off it when the server takes it.
            Assert.HasCount(86, asBefore, string.Join("; ", asBefore.Select(chain => $"{chain.Key} {chain.Value}")));
            Assert.IsGreaterThan(9000, asked);
            Assert.IsGreaterThan(1000, asTheQuery);
            Console.WriteLine($"{asked} asked, {asTheQuery} as the query, {withoutACast} taken without a cast too, {rejected} rejected, {textOfAnArray} of them an array's text");
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
