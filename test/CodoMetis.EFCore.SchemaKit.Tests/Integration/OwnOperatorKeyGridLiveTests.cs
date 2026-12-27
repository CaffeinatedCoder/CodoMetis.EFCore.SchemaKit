using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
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
/// A key that joins what is no string and has a <c>||</c> of its own (issue 705), beside every other operand, two and three in a
/// row: it is the text of each operand joined, or the server rejects it. Each cast is needed, so that no key
/// that held its text before is written otherwise: without it the server rejects the key or joins something else.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class OwnOperatorKeyGridLiveTests
{
    public sealed class Trunk
    {
        public int Id { get; set; }
        public string T { get; set; } = "";
        public string? NT { get; set; }
        public int I { get; set; }
        public int? NI { get; set; }
        public string B { get; set; } = "";
        public string? NB { get; set; }
        public string X { get; set; } = "";
        public string L { get; set; } = "";
        public byte[] Data { get; set; } = [];
        public byte[]? NData { get; set; }
        public BitArray Bits { get; set; } = new(0);
        public BitArray Four { get; set; } = new(4);
        public JsonElement Je { get; set; }
        public NpgsqlTsVector Words { get; set; } = NpgsqlTsVector.Empty;
        public NpgsqlTsQuery Asked { get; set; } = new NpgsqlTsQueryLexeme("a");
        public Dictionary<string, string> Pairs { get; set; } = [];
        public string[] Tags { get; set; } = [];
        public int[] Numbers { get; set; } = [];
        public TrunkDoc Doc { get; set; } = new();
    }

    public sealed class TrunkDoc
    {
        public string Plain { get; set; } = "";
        public string Json { get; set; } = "";
    }

    private sealed class Trunks : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Trunk>(trunk =>
        {
            trunk.ToTable("trunks");
            foreach (var (property, type) in new[] { ("B", "jsonb"), ("NB", "jsonb"), ("X", "xml"), ("L", "ltree"), ("Bits", "bit varying"), ("Four", "bit(4)"), ("Pairs", "hstore") }) trunk.Property(property).HasColumnType(type);
            trunk.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Json).HasColumnType("json"); });
        });
    }

    private const string Table =
        """
        CREATE EXTENSION hstore; CREATE EXTENSION ltree;
        CREATE TABLE trunks ("Id" int, "T" text NOT NULL, "NT" text, "I" int NOT NULL, "NI" int, "B" jsonb NOT NULL, "NB" jsonb, "X" xml NOT NULL, "L" ltree NOT NULL, "Data" bytea NOT NULL, "NData" bytea,
            "Bits" bit varying NOT NULL, "Four" bit(4) NOT NULL, "Je" jsonb NOT NULL, "Words" tsvector NOT NULL, "Asked" tsquery NOT NULL, "Pairs" hstore NOT NULL, "Tags" text[] NOT NULL, "Numbers" int[] NOT NULL, "Doc" jsonb NOT NULL);
        INSERT INTO trunks VALUES
            (1, 'z', NULL, 5, NULL, '{"a": 1}', NULL, '<x/>', 'a.b', '\x27ff', NULL, B'101', B'0011', '{"d": 4}', '''cat'' ''dog'':2', '''cat'' & ''dog''', '"k"=>"v"', '{p,q}', '{1,2}', '{"Plain": "p", "Json": "v"}'),
            (2, 'y', 'n', -6, 7, '[1]', '{"n": 1}', '<y/>', 'd', '\x01', '\x02', B'0', B'1100', '[4]', '''it'':1A', '''a''', '', '{}', '{}', '{"Plain": "o", "Json": "w"}');
        """;

    private static readonly string[] OwnOperator = ["Data", "NData", "Bits", "Four", "Je", "Words", "Asked", "Pairs", "Tags", "Numbers"];

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Trunk), "x");
    private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    /// <summary>Each operand, and its own text on the server.</summary>
    private static (string Name, Expression Operand, string Text)[] Operands()
    {
        static Expression Of(string path) => path.Split('.').Aggregate((Expression)X, Expression.PropertyOrField);
        static Expression AnObject(Expression operand) => operand.Type.IsValueType ? Expression.Convert(operand, typeof(object)) : operand;

        return
        [
            .. typeof(Trunk).GetProperties().Where(p => p.Name is not ("Id" or "Doc")).Select(p => (p.Name, AnObject(Of(p.Name)), $"coalesce(\"{p.Name}\"::text, '')")),
            ("Plain", Of("Doc.Plain"), "(\"Doc\" ->> 'Plain')"), ("Json", Of("Doc.Json"), "(\"Doc\" -> 'Json')::text"),
            ("a", Expression.Constant("a"), "'a'::text"), ("1", Expression.Constant("1"), "'1'::text"), ("7", AnObject(Expression.Constant(7)), "'7'::text"), ("sign", AnObject(Expression.Constant('9')), "'9'::text"),
            ("either", Expression.Coalesce(Of("NData"), Of("Data")), "coalesce(\"NData\", \"Data\")::text"),
        ];
    }

    [TestMethod]
    public void A_key_is_the_text_of_each_operand_or_is_rejected_and_every_cast_is_needed()
    {
        using var context = new Trunks();
        var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Trunk))!;
        var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));

        string Written(Expression joined) => resolver.Template(RawSql.Template(
            UnboundLambda.Of(Expression.Lambda<Func<Trunk, string>>(joined, X), PgSchema.Spelling, isPredicate: false).Translate(facts))).ToString();

        var name = $"sk_{Guid.NewGuid():N}";
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
            connection.Open();
            connection.Execute(Table);

            // The type and the values, or the server's code.
            string Answer(string sql)
            {
                try { return string.Join("|", connection.Column($"SELECT concat(pg_typeof({sql}), ' ', ({sql})::text) FROM trunks ORDER BY \"Id\"")); }
                catch (PostgresException rejected) { return rejected.SqlState; }
            }

            var operands = Operands();
            List<string> wrong = [];
            var (asked, casts) = (0, 0);

            foreach (var parts in from a in operands from b in operands from c in operands.Select(o => ((string Name, Expression Operand, string Text)?)o).Prepend(null)
                                  select c is { } third ? new[] { a, b, third } : [a, b])
            {
                if (!parts.Any(part => OwnOperator.Contains(part.Name) || part.Name is "either")) continue;

                asked++;
                var joined   = parts.Select(part => part.Operand).Aggregate((left, right) => Expression.Add(left, right, Concat));
                var written  = Written(joined);
                var answer   = Answer(written);
                var expected = Answer(string.Join(" || ", parts.Select(part => part.Text)));

                if (answer != expected && !IsRejected(answer) && !IsAsBefore(parts.Select(part => part.Name).ToList(), answer))
                    wrong.Add($"{joined}: {written} is {answer}, and not {expected}");

                // Every cast of such a column by itself. Not asked of a key the server rejects as it is written, nor beside an array
                // that is cast as well: no index holds an array's text (42P17).
                if (IsRejected(answer) || parts.Take(2).Any(part => part.Name is "Tags" or "Numbers")) continue;
                foreach (Match cast in Regex.Matches(written, "\"(?<column>Data|Bits|Four|Je|Words|Asked|Pairs)\"(?<cast>::text)"))
                {
                    casts++;
                    var without = written.Remove(cast.Groups["cast"].Index, cast.Groups["cast"].Length);
                    if (Answer(without) is var before && before == answer && !HoldsTheSameDigits(parts.Select(part => part.Name).ToList())) wrong.Add($"{joined}: {written} has a cast it does not need, {without} is the same");
                }
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}:\n{string.Join("\n", wrong.Take(60))}");
            Assert.IsGreaterThan(9000, asked);
            Assert.IsGreaterThan(1000, casts);

            static bool IsRejected(string answer) => Regex.IsMatch(answer, "^[0-9][0-9A-Z]{4}$");
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }

    /// <summary>
    /// Two bit strings are joined to the digits their texts have. The first has its cast all the same, since a number behind them
    /// has no operator otherwise (#656); beside a literal of the two digits it has none
    /// (<c>Bits_beside_a_literal_of_their_digits_are_left_where_a_text_column_stands_behind</c>).
    /// </summary>
    private static bool HoldsTheSameDigits(List<string> parts) => parts.Take(2).All(name => name is "Bits" or "Four");

    /// <summary>
    /// What is joined by an operator of another operand's, as before: a string in a <c>jsonb</c> or an <c>ltree</c>, which a key joins as
    /// the query does (#688), a member that is read as JSON among them (#693), and an array beside a text, which the query has as an array too.
    /// </summary>
    private static bool IsAsBefore(List<string> parts, string answer)
        => parts.Contains("L") || parts.Take(2).Count(name => name is "B" or "Json") == 2 || parts.Take(2).Any(name => name is "B" or "Json") && parts.Take(2).Any(name => name is "a" or "1" or "sign")
           || parts.Any(name => name is "Tags" or "Numbers") && Regex.IsMatch(answer, @"^(text|integer)\[\] ");
}
