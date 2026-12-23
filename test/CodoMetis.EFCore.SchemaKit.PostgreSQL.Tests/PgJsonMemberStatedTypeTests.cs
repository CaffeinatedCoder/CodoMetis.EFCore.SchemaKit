using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// A member of a JSON document whose column type the model states with <c>HasColumnType</c>
/// (#553). A query casts the member to that type and the snapshot keeps it, so the index is the
/// query's expression and the next diff is empty. Each row is one pair of a C# type and a stated
/// type; the same rows are on a server in <c>PgJsonMemberStatedTypeLiveTests</c>.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgJsonMemberStatedTypeTests
{
    public enum Tone
    {
        Low,
        High,
    }

    public sealed class Reading
    {
        public int Id { get; set; }
        public ReadingDoc Doc { get; set; } = new();
    }

    public sealed class ReadingDoc
    {
        public int I { get; set; }
        public int? In { get; set; }
        public long L { get; set; }
        public decimal D { get; set; }
        public double F { get; set; }
        public string S { get; set; } = "";
        public DateTime T { get; set; }
        public Guid G { get; set; }
        public bool B { get; set; }
        public Tone E { get; set; }
        public byte[] Y { get; set; } = [];
    }

    /// <summary>One pair: how the model is built, the expression PostgreSQL is given, and the query it has to serve.</summary>
    /// <param name="Name">The C# type and the stated one.</param>
    /// <param name="Type">The stated type.</param>
    /// <param name="Expression">What the index reads, or null where the package refuses the type (<c>SK4002</c>).</param>
    /// <param name="Build">The model; false builds it without the index.</param>
    /// <param name="Written">What EF Core's query writes for the same lambda.</param>
    /// <param name="Query">A query the index serves.</param>
    internal sealed record Pair(
        string Name, string Type, string? Expression, Action<ModelBuilder, bool> Build, Func<DbContext, string> Written, Func<DbContext, IQueryable<Reading>> Query)
    {
        public bool IsCondition { get; init; }

        public Action<ModelBuilder> Declared => modelBuilder => Build(modelBuilder, true);

        public string Create => IsCondition ? $"CREATE INDEX ix ON readings (\"Id\") WHERE {Expression};" : $"CREATE INDEX ix ON readings (({Expression}));";
    }

    private static void Model<T>(ModelBuilder modelBuilder, Expression<Func<ReadingDoc, T>> member, string? type)
        => modelBuilder.Entity<Reading>().ToTable("readings").ComplexProperty(x => x.Doc, doc =>
        {
            doc.ToJson();
            var property = doc.Property(member);
            if (type is not null) property.HasColumnType(type);
        });

    private static string After(IQueryable query, string keyword)
    {
        var sql = query.ToQueryString();
        return sql[(sql.IndexOf(keyword, StringComparison.Ordinal) + keyword.Length)..].Trim().Replace("r.", "", StringComparison.Ordinal);
    }

    private static Pair Key<T>(string name, Expression<Func<ReadingDoc, T>> member, string type, Expression<Func<Reading, T>> key, string? expression, Expression<Func<Reading, bool>> query)
        => new(name, type, expression,
            (m, declared) =>
            {
                Model(m, member, type);
                if (declared) m.Entity<Reading>().DeclarePostgres(pg => [pg.BTree(key, name: "ix")]);
            },
            context => After(context.Set<Reading>().OrderBy(key).Select(x => x.Id), "ORDER BY "),
            context => context.Set<Reading>().Where(query));

    private static Pair Condition<T>(string name, Expression<Func<ReadingDoc, T>> member, string type, Expression<Func<Reading, bool>> condition, string expression)
        => new(name, type, expression,
            (m, declared) =>
            {
                Model(m, member, type);
                if (declared) m.Entity<Reading>().DeclarePostgres(pg => [pg.BTree(x => x.Id, where: condition, name: "ix")]);
            },
            context => After(context.Set<Reading>().Where(condition).Select(x => x.Id), "WHERE "),
            context => context.Set<Reading>().Where(condition).Where(x => x.Id > 3)) { IsCondition = true };

    internal static readonly Pair[] Pairs =
    [
        Key("int", x => x.I, "bigint", x => x.Doc.I, "CAST(\"Doc\" ->> 'I' AS bigint)", x => x.Doc.I == 5),
        Key("int", x => x.I, "smallint", x => x.Doc.I, "CAST(\"Doc\" ->> 'I' AS smallint)", x => x.Doc.I == 5),
        Key("int", x => x.I, "numeric(10,2)", x => x.Doc.I, "CAST(\"Doc\" ->> 'I' AS numeric(10,2))", x => x.Doc.I == 5),
        Key("int", x => x.I, "text", x => x.Doc.I, "\"Doc\" ->> 'I'", x => x.Doc.I == 5),
        Key("int?", x => x.In, "bigint", x => x.Doc.In, "CAST(\"Doc\" ->> 'In' AS bigint)", x => x.Doc.In == 5),
        Key("long", x => x.L, "numeric(20,0)", x => x.Doc.L, "CAST(\"Doc\" ->> 'L' AS numeric(20,0))", x => x.Doc.L == 5),
        Key("decimal", x => x.D, "numeric(12,4)", x => x.Doc.D, "CAST(\"Doc\" ->> 'D' AS numeric(12,4))", x => x.Doc.D == 5),
        Key("decimal", x => x.D, "money", x => x.Doc.D, null, x => x.Doc.D == 5),
        Key("double", x => x.F, "real", x => x.Doc.F, "CAST(\"Doc\" ->> 'F' AS real)", x => x.Doc.F == 5),
        Key("double", x => x.F, "numeric", x => x.Doc.F, "CAST(\"Doc\" ->> 'F' AS numeric)", x => x.Doc.F == 5),
        Key("string", x => x.S, "character varying(20)", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "text", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "citext", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "character(3)", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "my_domain", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        // Read as text, so no cast an index refuses: the rule of SK4002 is the cast's and not the type's (#588).
        Key("string", x => x.S, "xml", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "int4multirange", x => x.Doc.S, "\"Doc\" ->> 'S'", x => x.Doc.S == "a"),
        Key("string", x => x.S, "jsonb", x => x.Doc.S, "\"Doc\" -> 'S'", x => x.Doc.S == "\"a\""),
        Key("DateTime", x => x.T, "timestamp without time zone", x => x.Doc.T, null, x => x.Doc.T == new DateTime(2026, 1, 1)),
        Key("Guid", x => x.G, "uuid", x => x.Doc.G, "CAST(\"Doc\" ->> 'G' AS uuid)", x => x.Doc.G == Guid.Empty),
        Key("bool", x => x.B, "boolean", x => x.Doc.B, "CAST(\"Doc\" ->> 'B' AS boolean)", x => x.Doc.B),
        Key("enum", x => x.E, "smallint", x => x.Doc.E, "CAST(\"Doc\" ->> 'E' AS smallint)", x => x.Doc.E == Tone.High),
        Key("byte[]", x => x.Y, "bytea", x => x.Doc.Y, "decode(\"Doc\" ->> 'Y', 'base64')", x => x.Doc.Y == new byte[] { 1 }),
        Condition("int in a condition", x => x.I, "bigint", x => x.Doc.I == 5, "(CAST(\"Doc\" ->> 'I' AS bigint)) = 5"),
        Condition("decimal in a condition", x => x.D, "numeric(12,4)", x => x.Doc.D == 5, "(CAST(\"Doc\" ->> 'D' AS numeric(12,4))) = 5.0"),
    ];

    public static IEnumerable<object[]> Taken => Pairs.Where(pair => pair.Expression is not null).Select(pair => new object[] { pair.Name, pair.Type });

    public static IEnumerable<object[]> Refused => Pairs.Where(pair => pair.Expression is null).Select(pair => new object[] { pair.Name, pair.Type });

    internal static Pair Of(string name, string type) => Pairs.Single(pair => pair.Name == name && pair.Type == type);

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static List<string> First(ModelOf context)
        => [.. context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).OfType<SqlOperation>().Select(o => o.Sql)];

    /// <summary>
    /// The index is the expression the query has, on the model and on its snapshot, and the diff
    /// between the two is empty: Up, Down and as <c>migrations remove</c> asks.
    /// </summary>
    [TestMethod, DynamicData(nameof(Taken))]
    public void A_member_is_cast_to_the_stated_type_as_the_query_casts_it(string name, string type)
    {
        var pair = Of(name, type);
        using var context = Leaving.Context(Npgsql, pair.Declared);

        Assert.AreEqual(pair.Expression, pair.Written(context), "the query");
        CollectionAssert.AreEqual(new[] { pair.Create }, First(context), "the model");

        var (snapshot, code) = Snapshots.Written(context);
        StringAssert.Contains(code, $".HasColumnType(\"{type}\")", "what #208 found missing in a snapshot");
        CollectionAssert.AreEqual(
            new[] { pair.Create },
            context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Prepared(context, snapshot)).OfType<SqlOperation>().Select(o => o.Sql).ToList(), "its snapshot");

        foreach (var answer in Leaving.Ask(context, snapshot))
        {
            Assert.IsNull(answer.Refusal, answer.Way);
            Assert.IsEmpty(answer.Shape, answer.Way);
        }
    }

    /// <summary>A type whose cast an index does not take is refused as it is where nothing is stated.</summary>
    [TestMethod, DynamicData(nameof(Refused))]
    public void A_stated_type_whose_cast_is_not_immutable_is_SK4002(string name, string type)
    {
        using var context = Leaving.Context(Npgsql, Of(name, type).Declared);
        var finding = Assert.ThrowsExactly<SchemaValidationException>(() => First(context)).Diagnostics.Single();

        Assert.AreEqual("SK4002", finding.Id);
        StringAssert.Contains(finding.Message, $"'{type}'");
    }

    /// <summary>
    /// A record: Npgsql maps no string to one of these types, so there is no such model, with
    /// SchemaKit or without it. When one builds, whether its index is taken is a question to ask.
    /// </summary>
    [TestMethod]
    [DataRow("date"), DataRow("time"), DataRow("timestamp without time zone"), DataRow("timestamp with time zone"), DataRow("interval"), DataRow("money"), DataRow("daterange")]
    public void A_string_stated_as_a_type_an_index_refuses_is_no_model(string type)
    {
        using var context = Leaving.Context(options => options.UseNpgsql(Contexts.Offline), m => Model(m, x => x.S, type));
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => Leaving.Own(context)).Message, $"could not be mapped to the database type '{type}'");
    }

    /// <summary>A stated type that changes is another expression, so another index; one a query reads as the same text is the same one.</summary>
    [TestMethod]
    public void A_stated_type_that_changes_rebuilds_the_index_where_the_query_changes()
    {
        List<string> Diff(Pair from, Pair to)
        {
            using var context = Leaving.Context(Npgsql, to.Declared);
            var up = Leaving.Ask(context, Leaving.Written(Npgsql, from.Declared)).Single(answer => answer.Way == "Up");
            Assert.IsNull(up.Refusal);
            return [.. up.Shape];
        }

        CollectionAssert.AreEqual(
            new[] { "DROP INDEX ix;", Of("int", "bigint").Create }, Diff(Of("int", "smallint"), Of("int", "bigint")));
        Assert.IsEmpty(Diff(Of("string", "text"), Of("string", "character varying(20)")));
    }

    /// <summary>An operator class is judged by the stated type, which is what the key is.</summary>
    [TestMethod]
    public void An_operator_class_is_judged_by_the_stated_type()
    {
        static Action<ModelBuilder> With(string? type) => m =>
        {
            Model(m, x => x.I, type);
            m.Entity<Reading>().DeclarePostgres(pg => [pg.BTree([pg.Key(x => x.Doc.I).Ops(new BTreeOpClass("text_pattern_ops"))], name: "ix")]);
        };

        using var taken = Leaving.Context(Npgsql, With("text"));
        CollectionAssert.AreEqual(new[] { "CREATE INDEX ix ON readings ((\"Doc\" ->> 'I') text_pattern_ops);" }, First(taken));

        using var refused = Leaving.Context(Npgsql, With(null));
        Assert.AreEqual("SK4004", Assert.ThrowsExactly<SchemaValidationException>(() => First(refused)).Diagnostics.Single().Id);
    }

    /// <summary>The element of an exclusion constraint and the condition of a row guard read the same expression.</summary>
    [TestMethod]
    public void A_constraint_and_a_guard_read_the_member_as_the_stated_type()
    {
        using var context = Leaving.Context(Npgsql, m =>
        {
            Model(m, x => x.I, "bigint");
            m.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            m.Entity<Reading>().DeclarePostgres(pg =>
            [
                pg.Exclusion(pg.Equal(x => x.Doc.I).WithUncheckedOperator(x => x.Id, "<>"), name: "ex"),
                pg.DeleteGuard("rc", when: x => x.Doc.I == 5),
            ]);
        });

        var statements = First(context);
        CollectionAssert.Contains(statements, "ALTER TABLE readings ADD CONSTRAINT ex EXCLUDE USING gist ((CAST(\"Doc\" ->> 'I' AS bigint)) WITH =, \"Id\" WITH <>);");
        Assert.IsTrue(statements.Exists(sql => sql.Contains("WHEN ((CAST(OLD.\"Doc\" ->> 'I' AS bigint)) = 5)", StringComparison.Ordinal)), string.Join("\n", statements));

        foreach (var answer in Leaving.Ask(context, Snapshots.Written(context).Model))
        {
            Assert.IsNull(answer.Refusal, answer.Way);
            Assert.IsEmpty(answer.Shape, answer.Way);
        }
    }

    /// <summary>
    /// A 5.x project with such an index moves with no operations. The statement is the one the
    /// published 5.6.0 wrote for a stated <c>bigint</c> (measured for #553).
    /// </summary>
    [TestMethod]
    public void An_index_5x_built_on_a_member_with_a_stated_type_is_the_one_declared_here()
    {
        var snapshot = Leaving.Written(Npgsql, m =>
        {
            Model(m, x => x.I, "bigint");
            m.HasAnnotation("CustomIndex:RenderingVersion", 3);
            m.Entity<Reading>().HasAnnotation("CustomIndex:CompositeIndexes", """[{"paths":["Doc.I"],"unique":false,"name":"ix"}]""");
        });

        using var context = Leaving.Context(Npgsql, Of("int", "bigint").Declared);
        foreach (var answer in Leaving.Ask(context, snapshot))
        {
            Assert.IsNull(answer.Refusal, answer.Way);
            Assert.IsEmpty(answer.Shape, answer.Way);
        }

        CollectionAssert.AreEqual(new[] { "CREATE INDEX ix ON readings ((CAST(\"Doc\" ->> 'I' AS bigint)));" }, First(context));
    }
}
