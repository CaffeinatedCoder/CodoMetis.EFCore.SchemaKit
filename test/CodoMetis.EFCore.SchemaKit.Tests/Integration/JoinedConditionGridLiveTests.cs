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
/// Which concatenations a condition is refused for (issue 688), over every operand beside every other, two and three in
/// a row, in one table: the types with a <c>||</c> of their own under each name a model may state, beside each other,
/// beside types without one, beside literals of a text, a number and a character, and members of a document that state
/// <c>json</c> and are read with their quotes (issue 693). And the way out the message
/// names, followed for each that is refused.
/// </summary>
[TestClass]
[TestCategory("Integration")]
public sealed class JoinedConditionGridLiveTests
{
    public sealed class Folio
    {
        public int Id { get; set; }
        public string T { get; set; } = "";
        public string B { get; set; } = "";
        public string? NB { get; set; }
        public string QB { get; set; } = "";
        public string? PB { get; set; }
        public string L { get; set; } = "";
        public string? NL { get; set; }
        public string QL { get; set; } = "";
        public string? EL { get; set; }
        public string V { get; set; } = "";
        public string? NV { get; set; }
        public string H { get; set; } = "";
        public string J { get; set; } = "";
        public string? NJ { get; set; }
        public int I { get; set; }
        public FolioDoc Doc { get; set; } = new();
    }

    public sealed class FolioDoc
    {
        /// <summary>Stated <c>json</c>.</summary>
        public string A { get; set; } = "";

        /// <summary>Stated <c>jsonb</c>.</summary>
        public string? M { get; set; }

        /// <summary>Stated <c>xml</c>, and read as a text.</summary>
        public string P { get; set; } = "";
    }

    private static readonly Dictionary<string, string> StoreTypes = new()
    {
        ["B"] = "jsonb", ["NB"] = "jsonb", ["QB"] = "\"jsonb\"", ["PB"] = "pg_catalog.jsonb", ["L"] = "ltree", ["NL"] = "ltree", ["QL"] = "\"ext\".\"ltree\"", ["EL"] = "ext.ltree",
        ["V"] = "vector", ["NV"] = "vector(2)", ["H"] = "ext.halfvec", ["J"] = "json", ["NJ"] = "json",
    };

    private sealed class Folios : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder options)
            => options.UseNpgsql("Host=localhost", o => o.UseSchemaKit()).ConfigureWarnings(w => w.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning));

        protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Folio>(folio =>
        {
            folio.ToTable("folios");
            foreach (var (property, type) in StoreTypes) folio.Property(property).HasColumnType(type);
            folio.ComplexProperty(x => x.Doc, doc =>
            {
                doc.ToJson();
                doc.Property(x => x.A).HasColumnType("json");
                doc.Property(x => x.M).HasColumnType("jsonb");
                doc.Property(x => x.P).HasColumnType("xml");
            });
        });
    }

    private static readonly Folio[] Rows =
    [
        new() { Id = 1, T = "z", B = "{\"a\": 1}", QB = "[2]", L = "a.b", QL = "q", V = "[1,2]", H = "[3]", J = "{\"c\": 3}", I = 5, Doc = new() { A = "w", P = "p" } },
        new()
        {
            Id = 2, T = "y", B = "[1]", NB = "{\"n\": 1}", QB = "{\"b\": 2}", PB = "[4]", L = "d", NL = "n.l", QL = "r.s", EL = "e", V = "[4]", NV = "[5,6]", H = "[7,8]", J = "[3]", NJ = "[9]", I = -6, Doc = new() { A = "4", M = "[5]", P = "o" },
        },
    ];

    private static readonly ParameterExpression X = Expression.Parameter(typeof(Folio), "x");
    private static readonly MethodInfo Concat = typeof(string).GetMethod(nameof(string.Concat), [typeof(object), typeof(object)])!;
    private static readonly MethodInfo Raw = typeof(SchemaKit.Sql).GetMethod(nameof(SchemaKit.Sql.Raw))!.MakeGenericMethod(typeof(string));

    /// <summary>Each operand with its text as SQL, which is the way out for one that is named; null for a value.</summary>
    private static List<(Expression Operand, string? AsSql)> Operands()
    {
        static Expression Of(string property) => Expression.Property(X, property);
        static Expression AnObject(Expression operand) => Expression.Convert(operand, typeof(object));

        List<(Expression, string?)> operands = [.. typeof(Folio).GetProperties().Where(p => p.Name is not ("Id" or "Doc"))
            .Select(p => (p.PropertyType.IsValueType ? AnObject(Of(p.Name)) : Of(p.Name), (string?)$"{{{p.Name}}}::text"))];
        operands.AddRange(new[] { "B", "NB", "PB", "NL", "EL", "NV", "NJ" }.Select(name => (AnObject(Of(name)), (string?)$"{{{name}}}::text")));
        operands.AddRange(new[] { ("NB", "B"), ("PB", "B"), ("NL", "L"), ("NV", "H") }
            .Select(pair => ((Expression)Expression.Coalesce(Of(pair.Item1), Of(pair.Item2)), (string?)$"coalesce({{{pair.Item1}}}, {{{pair.Item2}}})::text")));
        operands.AddRange(new[] { "A", "M", "P" }.Select(name => ((Expression)Expression.Property(Of("Doc"), name), (string?)$"{{Doc}} ->> '{name}'")));
        operands.Add((Expression.Coalesce(Expression.Property(Of("Doc"), "M"), Expression.Property(Of("Doc"), "A")), "coalesce({Doc} ->> 'M', {Doc} ->> 'A')"));
        operands.AddRange(new object[] { "a", "1", "[7]", 5, '7' }.Select(value => (value is string ? Expression.Constant(value) : AnObject(Expression.Constant(value)), (string?)null)));
        return operands;
    }

    [TestMethod]
    [TestCategory("Nightly")]
    public void A_condition_is_refused_exactly_where_the_server_joins_otherwise_and_the_way_out_is_the_lambda()
    {
        using var server = PostgresServer.Open();
        if (server.Column("SELECT name::text FROM pg_available_extensions WHERE name = 'vector'").Count == 0)
        {
            const string missing = "The server of SCHEMAKIT_TEST_PG has no pgvector; the image pgvector/pgvector has.";
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CI"))) Assert.Fail(missing);
            Assert.Inconclusive(missing);
        }

        using var context = new Folios();
        var entity   = context.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(Folio))!;
        var facts    = new ModelFacts(entity, mappings: null, types: context.GetService<IRelationalTypeMappingSource>());
        var resolver = context.GetService<SchemaResolverFactory>().Create(entity, new TestGuard.Trigger("Id"));

        // As a condition is written, which has none of the casts a key has for EF Core's query (#757). A condition that is refused has no text of its own.
        var asACondition = new JoinedKeys.WithoutTheCastOfTheQuery();
        string Written(Expression joined) => resolver.Template(RawSql.Template(
            UnboundLambda.Of(Expression.Lambda<Func<Folio, string>>(joined, X).InMarker(), asACondition, isPredicate: false).Translate(facts))).ToString();

        string? Refusal(Expression joined)
        {
            var condition = Expression.Lambda<Func<Folio, bool>>(Expression.Equal(joined, Expression.Constant("a")), X);
            var unbound   = UnboundLambda.Of(condition.InMarker(), PgSchema.Spelling, isPredicate: true);
            try { _ = unbound.Translate(facts); return null; }
            catch (NotSupportedException refused) { return refused.Message; }
        }

        var name = $"sk_{Guid.NewGuid():N}";
        server.Execute($"CREATE DATABASE \"{name}\"");
        try
        {
            using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable(PostgresServer.Variable)) { Database = name, Pooling = false }.ToString());
            connection.Open();
            connection.Execute("CREATE SCHEMA ext; CREATE EXTENSION ltree WITH SCHEMA ext; CREATE EXTENSION vector WITH SCHEMA ext; SET search_path = public, ext");
            connection.Execute($"CREATE TABLE folios (\"Id\" int, \"T\" text, \"I\" int, \"Doc\" jsonb, {string.Join(", ", StoreTypes.Select(type => $"\"{type.Key}\" {type.Value}"))})");
            foreach (var row in Rows)
                connection.Execute($"INSERT INTO folios (\"Id\", \"T\", \"I\", \"Doc\", {string.Join(", ", StoreTypes.Keys.Select(property => $"\"{property}\""))}) VALUES ({row.Id}, '{row.T}', {row.I}, '{JsonSerializer.Serialize(row.Doc)}', " +
                                   $"{string.Join(", ", StoreTypes.Keys.Select(property => typeof(Folio).GetProperty(property)!.GetValue(row) is string value ? $"'{value}'" : "NULL"))})");

            // "right" for C#'s text, "otherwise" for another, or the server's code.
            string Answer(string sql, string[] inCSharp)
            {
                try { return connection.Column($"SELECT ({sql})::text FROM folios ORDER BY \"Id\"").SequenceEqual(inCSharp) ? "right" : "otherwise"; }
                catch (PostgresException rejected) { return rejected.SqlState; }
            }

            var operands = Operands();
            List<string> wrong = [], leftOver = [];
            var (asked, refused, silent, others) = (0, 0, 0, 0);

            foreach (var parts in from a in operands from b in operands from c in operands.Select(o => ((Expression, string?)?)o).Prepend(null)
                                  select c is { } third ? new[] { a, b, third } : [a, b])
            {
                // What reads nothing is a value, and no concatenation.
                if (parts.All(part => part.Item2 is null)) continue;

                var joined   = parts.Select(part => part.Item1).Aggregate((left, right) => Expression.Add(left, right, Concat));
                var compiled = Expression.Lambda<Func<Folio, string>>(joined, X).Compile(preferInterpretation: true);
                string[] inCSharp = [.. Rows.Select(compiled)];
                var text   = Written(joined);
                var answer = Answer(text, inCSharp);
                asked++;

                // A record: a ?? over two store types, two names of one type among them, is told none. It is merged, or read beside a
                // literal, all the same, and is not named beside one that is.
                var overTwoTypes = joined.ToString().Contains("(x.PB ?? x.B)", StringComparison.Ordinal) || joined.ToString().Contains("(x.NV ?? x.H)", StringComparison.Ordinal);

                if (Refusal(joined) is not { } message)
                {
                    if (answer != "otherwise") continue;
                    if (overTwoTypes) silent++;
                    else wrong.Add($"{joined}: taken, and another text on the server as {text}");
                    continue;
                }

                refused++;
                if (answer == "right") wrong.Add($"{joined}: refused, and right on the server as {text}");

                // The way out: each that is named as SQL.
                bool Named(Expression operand) => message.Contains($"'{operand}' is stored as", StringComparison.Ordinal) || message.Contains($"'{operand}' is stated as", StringComparison.Ordinal);
                static bool IsAMember((Expression Operand, string? AsSql) part) => part.AsSql?.Contains("{Doc}", StringComparison.Ordinal) == true;

                var followed = parts.Select(part => part.Item2 is { } asSql && Named(part.Item1)
                    ? Expression.Call(Raw, Expression.Constant(asSql)) : part.Item1).Aggregate((left, right) => Expression.Add(left, right, Concat));
                if (Refusal(followed) is { } again) { wrong.Add($"{joined}: refused again as {followed}: {again}"); continue; }

                var after = Written(followed);
                switch (Answer(after, inCSharp))
                {
                    case "right": break;
                    case not "right" when overTwoTypes: break;
                    case "otherwise": wrong.Add($"{joined}: with the way out another text, {after}"); break;
                    // Rejected with a text column in the place of each piece of SQL too: it is another operand the server rejects.
                    case var code when parts.Any(IsAMember) && Answer(Written(parts.Select(part => Named(part.Item1) ? Expression.Property(X, nameof(Folio.T)) : part.Item1)
                        .Aggregate((left, right) => Expression.Add(left, right, Concat))), []) == code: others++; break;
                    case var code: leftOver.Add($"{joined}: {code} as {after}"); break;
                }
            }

            Assert.IsEmpty(wrong, $"{wrong.Count} of {asked}, {refused} refused:\n{string.Join("\n", wrong.Take(40))}");
            Assert.IsGreaterThan(40000, asked);
            Assert.IsGreaterThan(20000, refused);
            Assert.IsGreaterThan(0, silent, "A ?? over two store types is told one now: take the record out.");

            // Loud, and a record: a json that can be null has no || of its own and is not named. Behind two pieces of SQL by
            // hand, which may be two jsonb, it gets no cast (#673), and the empty text is no json.
            Assert.IsNotEmpty(leftOver);
            Assert.IsEmpty(leftOver.Where(row => !row.Contains("+ x.NJ): 22P02", StringComparison.Ordinal)), $"{leftOver.Count} beside {others}, {asked} asked, {refused} refused\n" + string.Join("\n", leftOver));
        }
        finally
        {
            server.Execute($"DROP DATABASE \"{name}\" WITH (FORCE)");
        }
    }
}
