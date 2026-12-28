using System.Linq.Expressions;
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

namespace CodoMetis.EFCore.SchemaKit.Tests.Integration;

/// <summary>
/// What an operand's store type changes of a concatenation (issue 673), over every operand beside every other, two and
/// three in a row: columns of each kind of type under a string, under what else C# has for them and in a <c>??</c>,
/// members of a JSON document and literals. The text with it is held to the text without it, which is the one an index
/// was stored with before: it is another only where the server rejects the former for its types, or joins a
/// <c>JsonElement</c> as JSON (#705), and is then the text C# has, or is rejected as well.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class ConcatenationGridLiveTests
{
    public sealed class Sheet
    {
        public int Id { get; set; }
        public string T { get; set; } = "";
        public string? NT { get; set; }
        public string Ci { get; set; } = "";
        public string B { get; set; } = "";
        public string B2 { get; set; } = "";
        public string? NB { get; set; }
        public string J { get; set; } = "";
        public string X { get; set; } = "";
        public string? NX { get; set; }
        public string L { get; set; } = "";
        public string L2 { get; set; } = "";
        public string? NL { get; set; }
        public string S { get; set; } = "";
        public string M { get; set; } = "";
        public string E { get; set; } = "";
        public string Q { get; set; } = "";
        public int I { get; set; }
        public int? NI { get; set; }
        public Guid G { get; set; }
        public char C { get; set; }
        public JsonElement Je { get; set; }
        public SheetDoc Doc { get; set; } = new();
    }

    /// <summary>Each member is read as a text whatever type it states, but one stated <c>json</c>, which is a <c>jsonb</c>.</summary>
    public sealed class SheetDoc
    {
        public string Plain { get; set; } = "";
        public string Xml { get; set; } = "";
        public string? Path { get; set; }
        public string Json { get; set; } = "";
    }

    private sealed class Sheets : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Sheet>(sheet =>
        {
            sheet.ToTable("sheets");
            foreach (var (properties, type) in StoreTypes)
                foreach (var property in properties) sheet.Property(property).HasColumnType(type);
            sheet.ComplexProperty(x => x.Doc, doc =>
            {
                doc.ToJson();
                doc.Property(x => x.Xml).HasColumnType("xml");
                doc.Property(x => x.Path).HasColumnType("jsonpath");
                doc.Property(x => x.Json).HasColumnType("json");
            });
        });
    }

    private static readonly (string[] Properties, string Type)[] StoreTypes =
    [
        (["Ci"], "citext"), (["B", "B2", "NB", "Je"], "jsonb"), (["J"], "json"), (["X", "NX"], "xml"), (["L", "L2", "NL"], "ltree"), (["S"], "seg"), (["M"], "int4multirange"), (["E"], "email"), (["Q"], "ext.ltree"),
    ];

    private const string Table =
        """
        CREATE EXTENSION citext; CREATE EXTENSION seg; CREATE SCHEMA ext; CREATE EXTENSION ltree WITH SCHEMA ext; CREATE DOMAIN email AS text;
        CREATE TABLE sheets ("Id" int, "T" text, "NT" text, "Ci" citext, "B" jsonb, "B2" jsonb, "NB" jsonb, "J" json, "X" xml, "NX" xml, "L" ltree, "L2" ltree, "NL" ltree,
            "S" seg, "M" int4multirange, "E" email, "Q" ext.ltree, "I" int, "NI" int, "G" uuid, "C" character(1), "Je" jsonb, "Doc" jsonb);
        INSERT INTO sheets VALUES
            (1, 'z', NULL, 'Q', '{"a": 1}', '{"b": 2}', NULL, '{"c": 3}', '<x/>', NULL, 'a.b', 'c', NULL, '1', '{[1,2)}', 'e', 'q.r', 5, NULL, '00000000-0000-0000-0000-0000000000ab', 'k', '{"d": 4}',
                '{"Plain": "p", "Xml": "<m/>", "Path": null, "Json": "v"}'),
            (2, 'y', 'n', 'r', '[1]', '[2]', '{"n": 1}', '[3]', '<y/>', '<n/>', 'd', 'e.f', 'n.l', '2', '{[5,6)}', 'f', 's', -6, 7, '00000000-0000-0000-0000-0000000000cd', 'j', '[4]',
                '{"Plain": "o", "Xml": "<w/>", "Path": "$", "Json": "w"}');
        """;

    // A string member stated json is JSON to the server, with its quotes, in EF Core's query too (#693): the rows have it so.
    private static readonly Sheet[] Rows =
    [
        new()
        {
            Id = 1, T = "z", Ci = "Q", B = "{\"a\": 1}", B2 = "{\"b\": 2}", J = "{\"c\": 3}", X = "<x/>", L = "a.b", L2 = "c", S = "1", M = "{[1,2)}", E = "e", Q = "q.r", I = 5,
            G = new("00000000-0000-0000-0000-0000000000ab"), C = 'k', Je = JsonElement.Parse("{\"d\": 4}"), Doc = new() { Plain = "p", Xml = "<m/>", Json = "\"v\"" },
        },
        new()
        {
            Id = 2, T = "y", NT = "n", Ci = "r", B = "[1]", B2 = "[2]", NB = "{\"n\": 1}", J = "[3]", X = "<y/>", NX = "<n/>", L = "d", L2 = "e.f", NL = "n.l", S = "2", M = "{[5,6)}", E = "f", Q = "s", I = -6, NI = 7,
            G = new("00000000-0000-0000-0000-0000000000cd"), C = 'j', Je = JsonElement.Parse("[4]"), Doc = new() { Plain = "o", Xml = "<w/>", Path = "$", Json = "\"w\"" },
        },
    ];

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Sheet), "x");
    private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;

    private static Expression[] Operands()
    {
        static Expression Of(string path) => path.Split('.').Aggregate((Expression)X, Expression.PropertyOrField);
        static Expression AnObject(Expression operand) => Expression.Convert(operand, typeof(object));

        return
        [
            .. typeof(Sheet).GetProperties().Where(p => p.Name is not ("Id" or "Doc")).Select(p => p.PropertyType.IsValueType ? AnObject(Of(p.Name)) : Of(p.Name)),
            .. typeof(SheetDoc).GetProperties().Select(p => Of($"Doc.{p.Name}")),
            Expression.Constant("a"), Expression.Constant("1"), AnObject(Of("B")), AnObject(Of("X")),
            Expression.Coalesce(Of("NB"), Of("B")), Expression.Coalesce(Of("NX"), Expression.Constant("1")), Expression.Coalesce(Of("NL"), Of("L")),
        ];
    }

    /// <summary>PostgreSQL's spelling as one that is told no store type: what every concatenation was written as before the operand said it.</summary>
    private sealed class WithoutTheStoreType() : SqlSpelling("PostgreSQL")
    {
        public override IReadOnlyDictionary<MethodInfo, SpelledCall> Methods => PgSchema.Spelling.Methods;
        public override IReadOnlyDictionary<MemberInfo, Func<string, string>> Members => PgSchema.Spelling.Members;
        public override IReadOnlySet<Type> LiteralTypes => PgSchema.Spelling.LiteralTypes;
        public override string Literal(object value) => PgSchema.Spelling.Literal(value);
        public override string ConcatenationOperand(SpelledOperand operand) => PgSchema.Spelling.ConcatenationOperand(operand);
        public override string Concatenation(string left, string right) => PgSchema.Spelling.Concatenation(left, right);
        public override string Concatenation(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Concatenation([.. operands.Select(operand => operand with { StoreType = null, IsCastInTheQuery = false })]);
        public override string Coalesce(IReadOnlyList<SpelledOperand> operands) => PgSchema.Spelling.Coalesce(operands);
        public override string Condition(string value, bool negated) => PgSchema.Spelling.Condition(value, negated);
        public override string UnlessTrue(string comparison) => PgSchema.Spelling.UnlessTrue(comparison);
    }

    [TestMethod]
    public void Only_what_the_server_rejects_for_its_types_is_written_otherwise_for_a_store_type()
    {
        using var context = new Sheets();
        var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Sheet))!;
        var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));

        string Written(Expression<Func<Sheet, string>> key, SqlSpelling spelling)
            => resolver.Template(RawSql.Template(UnboundLambda.Of(key.InMarker(), spelling, isPredicate: false).Translate(facts))).ToString();

        var operands = Operands();
        var before   = new WithoutTheStoreType();
        // What a key has for EF Core's query is CastInTheQueryKeyGridLiveTests' to hold (#757).
        var after    = new JoinedKeys.WithoutTheCastOfTheQuery();
        List<(string Lambda, string Before, string Now, string[] InCSharp)> moved = [];
        var asked = 0;

        foreach (var joined in from a in operands from b in operands from c in operands.Prepend(null)
                               let two = Expression.Add(a, b, Concat)
                               select c is null ? two : Expression.Add(two, c, Concat))
        {
            var key = Expression.Lambda<Func<Sheet, string>>(joined, X);
            asked++;
            var (former, now) = (Written(key, before), Written(key, after));
            if (former == now) continue;

            var compiled = key.Compile(preferInterpretation: true);
            moved.Add((joined.ToString(), former, now, [.. Rows.Select(compiled)]));
        }

        Assert.IsGreaterThan(30000, asked);
        Assert.IsGreaterThan(3000, moved.Count);

        List<string> wrong = [];
        var name = $"sk_{Guid.NewGuid():N}";
        using var server = PostgresServer.Open();
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
            connection.Open();
            connection.Execute("SET search_path = public, ext");
            connection.Execute(Table);

            foreach (var (lambda, former, now, inCSharp) in moved)
            {
                // By its types, before a row is read. A JsonElement was merged with a jsonb and a literal, which held no text of C#'s;
                // OwnOperatorKeyGridLiveTests has it beside every operand.
                if (Rejected(connection, $"SELECT {former} FROM sheets WHERE false") is null
                    && !(lambda.Contains("x.Je", StringComparison.Ordinal) && !IsWhatCSharpHas(former, inCSharp)))
                    wrong.Add($"{lambda}: the server takes {former}, and it is written as {now}");
                else if (Rejected(connection, $"SELECT {now} FROM sheets WHERE false") is null && !IsWhatCSharpHas(now, inCSharp))
                    wrong.Add($"{lambda}: {now} is not what C# has, {inCSharp[0]}");
            }

            bool IsWhatCSharpHas(string sql, string[] inCSharp)
            {
                try { return connection.Column($"SELECT ({sql})::text FROM sheets ORDER BY \"Id\"").SequenceEqual(inCSharp); }
                catch (PostgresException) { return false; }
            }
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }

        Assert.IsEmpty(wrong, $"{wrong.Count} of {moved.Count} that moved, of {asked}:\n{string.Join("\n", wrong.Take(40))}");
    }

    private static string? Rejected(NpgsqlConnection connection, string sql)
    {
        try { connection.Execute(sql); return null; }
        catch (PostgresException rejected) { return rejected.SqlState; }
    }
}
