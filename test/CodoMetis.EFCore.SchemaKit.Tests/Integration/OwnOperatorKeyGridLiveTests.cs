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
/// row: it is the text of each operand joined, or the server rejects it, or another operand's operator joins it as it did without the rule. No cast is one the
/// key did not need, so no key that held its text is written otherwise: without it the server rejects the key or joins something else.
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
        public JsonDocument Jd { get; set; } = null!;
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
        public byte[] By { get; set; } = [];
        public BitArray Bi { get; set; } = new(0);
        public JsonElement El { get; set; }

        /// <summary>Stated <c>json</c>, and read as a <c>jsonb</c>.</summary>
        public JsonElement Ej { get; set; }
    }

    private sealed class Trunks : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Trunk>(trunk =>
        {
            trunk.ToTable("trunks");
            foreach (var (property, type) in new[] { ("B", "jsonb"), ("NB", "jsonb"), ("X", "xml"), ("L", "ltree"), ("Bits", "bit varying"), ("Four", "bit(4)"), ("Pairs", "hstore") }) trunk.Property(property).HasColumnType(type);
            trunk.ComplexProperty(x => x.Doc, doc => { doc.ToJson(); doc.Property(x => x.Json).HasColumnType("json"); doc.Property(x => x.Bi).HasColumnType("bit varying"); doc.Property(x => x.Ej).HasColumnType("json"); });
        });
    }

    private const string Table =
        """
        CREATE EXTENSION hstore; CREATE EXTENSION ltree;
        CREATE TABLE trunks ("Id" int, "T" text NOT NULL, "NT" text, "I" int NOT NULL, "NI" int, "B" jsonb NOT NULL, "NB" jsonb, "X" xml NOT NULL, "L" ltree NOT NULL, "Data" bytea NOT NULL, "NData" bytea,
            "Bits" bit varying NOT NULL, "Four" bit(4) NOT NULL, "Je" jsonb NOT NULL, "Jd" jsonb NOT NULL, "Words" tsvector NOT NULL, "Asked" tsquery NOT NULL, "Pairs" hstore NOT NULL, "Tags" text[] NOT NULL, "Numbers" int[] NOT NULL, "Doc" jsonb NOT NULL);
        INSERT INTO trunks VALUES
            (1, 'z', NULL, 5, NULL, '{"a": 1}', NULL, '<x/>', 'a.b', '\x27ff', NULL, B'101', B'0011', '{"d": 4}', '{"s": 5}', '''cat'' ''dog'':2', '''cat'' & ''dog''', '"k"=>"v"', '{p,q}', '{1,2}', '{"Plain": "p", "Json": "v", "By": "J/8=", "Bi": "110", "El": {"e": 6}, "Ej": {"j": 7}}'),
            (2, 'y', 'n', -6, 7, '[1]', '{"n": 1}', '<y/>', 'd', '\x01', '\x02', B'0', B'1100', '[4]', '[5]', '''it'':1A', '''a''', '', '{}', '{}', '{"Plain": "o", "Json": "w", "By": "AQ==", "Bi": "1", "El": [6], "Ej": [7]}');
        """;

    private static readonly string[] OwnOperator = ["Data", "NData", "Bits", "Four", "Je", "Jd", "Words", "Asked", "Pairs", "Tags", "Numbers", "By", "Bi", "El", "Ej"];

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
            ("By", Of("Doc.By"), "decode(\"Doc\" ->> 'By', 'base64')::text"), ("Bi", Of("Doc.Bi"), "(\"Doc\" ->> 'Bi')"), ("El", AnObject(Of("Doc.El")), "(\"Doc\" -> 'El')::text"), ("Ej", AnObject(Of("Doc.Ej")), "(\"Doc\" -> 'Ej')::text"),
            ("a", Expression.Constant("a"), "'a'::text"), ("1", Expression.Constant("1"), "'1'::text"), ("", Expression.Constant(""), "''::text"), ("7", AnObject(Expression.Constant(7)), "'7'::text"), ("sign", AnObject(Expression.Constant('9')), "'9'::text"),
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

        string Written(Expression joined, SqlSpelling spelling) => resolver.Template(RawSql.Template(
            UnboundLambda.Of(Expression.Lambda<Func<Trunk, string>>(joined, X).InMarker(), spelling, isPredicate: false).Translate(facts))).ToString();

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
            var uncast   = new JoinedKeys.WithoutACast();
            List<string> wrong = [];
            var (asked, casts, asBefore, inTheQuery, arrays) = (0, 0, 0, 0, 0);

            foreach (var parts in from a in operands from b in operands from c in operands.Select(o => ((string Name, Expression Operand, string Text)?)o).Prepend(null)
                                  select c is { } third ? new[] { a, b, third } : [a, b])
            {
                if (!parts.Any(part => OwnOperator.Contains(part.Name) || part.Name is "either")) continue;

                asked++;
                var names    = parts.Select(part => part.Name).ToList();
                var joined   = parts.Select(part => part.Operand).Aggregate((left, right) => Expression.Add(left, right, Concat));
                var written  = Written(joined, PgSchema.Spelling);
                var answer   = Answer(written);
                var expected = Answer(string.Join(" || ", parts.Select(part => part.Text)));

                // As it was: without the casts of this rule. Of two that are no text to the server the first has had its cast since #656 and
                // #673. With an array behind them no cast is taken for granted: it is asked what the key was without any (#727).
                var inFrontOfAnArray  = names.Skip(1).Any(IsAnArray);
                var isTakenForGranted = !inFrontOfAnArray && names.Take(2).All(IsNoText);
                var before            = inFrontOfAnArray ? Answer(Written(joined, uncast)) : answer;
                if (Casts.Matches(written) is { Count: > 0 } all)
                {
                    var ofTheRule = all.Where(cast => cast.Index > written.IndexOf("||", StringComparison.Ordinal) || !isTakenForGranted).ToList();
                    if (!inFrontOfAnArray) before = ofTheRule.Count == 0 ? answer : Answer(ofTheRule.OrderByDescending(cast => cast.Index).Aggregate(written, (sql, cast) => sql.Remove(cast.Groups["cast"].Index, cast.Groups["cast"].Length)));

                    // One that held its text is written as it was. An array's is rejected as a key, whatever it is here (42P17).
                    foreach (var cast in ofTheRule.Where(_ => !IsRejected(answer) && !names.Take(2).Any(IsAnArray)))
                    {
                        casts++;
                        var without = written.Remove(cast.Groups["cast"].Index, cast.Groups["cast"].Length);
                        if (Answer(without) == answer) wrong.Add($"{joined}: {written} has a cast it does not need, {without} is the same");
                    }
                }

                if (answer != expected && before == expected && !IsRejected(expected)) wrong.Add($"{joined}: {written} is {answer}, and was right");
                if (answer == expected || IsRejected(answer)) continue;
                if (answer == before && IsJoinedByAnother(names)) asBefore++;
                // Behind a string that is a jsonb or read as one, and merged with what stands beside it, a JsonElement has the cast of the query (#747, #768).
                else if (names is [_, _, "Je" or "El" or "Ej"] && names.Take(2).Any(name => name is "Json" or "B") && JoinedKeys.InTheQuery(context, Expression.Lambda<Func<Trunk, string>>(joined, X)) is { } cast && Answer(cast) == answer) inTheQuery++;
                // The text is an element of the array behind it in EF Core's query too.
                else if (inFrontOfAnArray && JoinedKeys.InTheQuery(context, Expression.Lambda<Func<Trunk, string>>(joined, X)) is { } query && Answer(query) == answer) inTheQuery++;
                // C# has no + for a number and what is no string either. With a string behind the two it has, and ArrayKeyGridLiveTests asks the query.
                else if (names is [_, _, "Tags"] && parts.Take(2).All(part => part.Operand.Type != typeof(string)) && parts.Take(2).Any(part => part.Operand is UnaryExpression)) inTheQuery++;
                // The query casts a JsonElement beside a column, and the key beside a literal too, for which there is no query.
                else if (names is [_, _, "Tags"] && names.Take(2).Any(IsAJsonElement) && names.Take(2).Any(name => name is "a" or "1" or "" or "sign")) inTheQuery++;
                else if (names.Take(2).Any(IsAnArray)) arrays++;
                else wrong.Add($"{joined}: {written} is {answer}, and not {expected}; it was {before}");
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}:\n{string.Join("\n", wrong.Take(60))}");
            Assert.IsGreaterThan(27000, asked);
            Assert.IsGreaterThan(1000, casts);
            Console.WriteLine($"{asked} asked, {casts} casts, {asBefore} joined by another operator as before, {inTheQuery} an element of an array as in the query, {arrays} over an array's text");

            static bool IsRejected(string answer) => Regex.IsMatch(answer, "^[0-9][0-9A-Z]{4}$");
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }

    /// <summary>
    /// What is joined by an operator of another operand's, which the rule leaves: a string in an <c>ltree</c> or a <c>jsonb</c>, which a key
    /// joins as the query does (#688), beside a literal, another and a <c>JsonDocument</c>, a member that is read as JSON among them
    /// (#693), and an array beside a text or behind one, which the query has as an array too.
    /// </summary>
    private static bool IsJoinedByAnother(List<string> names)
    {
        var (first, second) = (names[0], names[1]);
        return names.Contains("L") || names.Any(IsAnArray) || IsAJsonString(first) && IsMergedWithOne(second) || IsAJsonString(second) && IsMergedWithOne(first);

        static bool IsAJsonString(string name) => name is "B" or "Json";
        static bool IsMergedWithOne(string name) => IsAJsonString(name) || name is "Jd" or "a" or "1" or "" or "sign";
    }

    private static readonly Regex Casts = new(
        """("(Data|Bits|Four|Je|Jd|Words|Asked|Pairs|Tags|Numbers)"|\(decode\("Doc" ->> 'By', 'base64'\)\)|\(CAST\("Doc" ->> 'Bi' AS bit varying\)\)|\("Doc" -> '(El|Ej)'\))(?<cast>::text)(?!, '')""");

    private static bool IsAnArray(string name) => name is "Tags" or "Numbers";

    private static bool IsAJsonElement(string name) => name is "Je" or "El" or "Ej";

    // To the server, that is: a string in a jsonb or an xml is none either (#673).
    private static bool IsNoText(string name) => name is "I" or "7" or "B" or "X" or "either" || OwnOperator.Contains(name) && name is not "NData";
}
