using System.Linq.Expressions;
using System.Net;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

/// <summary>
/// Every kind of member of a JSON document by every type a model can state for it (#553): an index
/// that is taken is the query's expression, and the model is no migration against its own snapshot,
/// Up, Down and as <c>migrations remove</c> asks. A pair that breaks this scaffolds once and is a
/// rebuild in every migration after it, so nobody sees it where the model is written.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class PgJsonMemberTypeGridTests
{
    public enum Tone
    {
        Low,
        High,
    }

    /// <summary>An enum of PostgreSQL's in the default schema, and one in a schema of its own under a name that needs quotes.</summary>
    public enum Mood
    {
        Sad,
        Happy,
    }

    public enum Pitch
    {
        Flat,
        Sharp,
    }

    public readonly record struct Code(string Value);

    public sealed class Sample
    {
        public int Id { get; set; }
        public SampleDoc Doc { get; set; } = new();
    }

    public sealed class SampleDoc
    {
        public int I { get; set; }
        public int? In { get; set; }
        public long L { get; set; }
        public long Lc { get; set; }
        public short H { get; set; }
        public byte U { get; set; }
        public uint Ui { get; set; }
        public ulong Ul { get; set; }
        public decimal D { get; set; }
        public decimal? Dn { get; set; }
        public decimal Dp { get; set; }
        public decimal Dz { get; set; }
        public decimal? Dzn { get; set; }
        public ulong Uz { get; set; }
        public long Lz { get; set; }
        public double F { get; set; }
        public float R { get; set; }
        public string S { get; set; } = "";
        public string? Sm { get; set; }
        public char C { get; set; }
        public DateTime T { get; set; }
        public DateOnly Da { get; set; }
        public Guid G { get; set; }
        public bool B { get; set; }
        public bool? Bn { get; set; }
        public Tone E { get; set; }
        public Tone Es { get; set; }
        public Code K { get; set; }
        public long Lt { get; set; }
        public Guid Gt { get; set; }
        public DateTime Tt { get; set; }
        public bool Bt { get; set; }
        public byte[] Y { get; set; } = [];
        public int[] Ia { get; set; } = [];
        public List<string> Sl { get; set; } = [];
        public Mood Mo { get; set; }
        public Mood? Mon { get; set; }
        public Mood Mt { get; set; }
        public Mood Mi { get; set; }
        public string Ms { get; set; } = "";
        public List<Mood> Ml { get; set; } = [];
        public Pitch Pi { get; set; }
        public NpgsqlRange<int> Ri { get; set; }
        public NpgsqlRange<DateOnly>? Rd { get; set; }
        public NpgsqlRange<int>[] Mr { get; set; } = [];
        public TimeOnly To { get; set; }
        public TimeSpan Ts { get; set; }
        public DateTimeOffset Of { get; set; }
        public IPAddress Ip { get; set; } = IPAddress.None;
        public SampleSub Sub { get; set; } = new();
    }

    public sealed class SampleSub
    {
        public long Deep { get; set; }
        public Pitch Low { get; set; }
        public decimal Flat { get; set; }
    }

    // null is nothing stated. The aliases and the blanks are what the provider reads as the same type.
    private static readonly string?[] Types =
    [
        null, "integer", "int4", "bigint", "smallint", "numeric", "decimal", "numeric(10,2)", "numeric(20,0)", "NUMERIC(10, 2)", "real", "float8", "double precision",
        "text", "varchar(20)", "character varying", "char(3)", "citext", "my_domain", "jsonb", "json", "boolean", "uuid", "bytea", "date", "timestamp without time zone", "money", "oid",
        "xml", "interval", "daterange", "timestamptz(3)",
        "integer[]", "bigint[]", "text[]", "varchar(20)[]",
    ];

    /// <summary>A member, how its type is stated, and the index on it.</summary>
    private sealed record Member(string Name, Action<ModelBuilder, string?> State, Func<PgSchema<Sample>, IPgDeclaration<Sample>> Index, Func<DbContext, string> Query);

    private static void Tables(ModelBuilder modelBuilder) => modelBuilder.Entity<Sample>().ToTable("samples").ComplexProperty(x => x.Doc, doc =>
    {
        doc.ToJson();
        doc.Property(x => x.Lc).HasConversion<decimal>();
        doc.Property(x => x.Dp).HasPrecision(8, 3);
        // A snapshot holds no scale of 0: HasPrecision(8, 0) is HasPrecision(8) there.
        doc.Property(x => x.Dz).HasPrecision(8, 0);
        doc.Property(x => x.Dzn).HasPrecision(8, 0);
        doc.Property(x => x.Uz).HasPrecision(20, 0);
        doc.Property(x => x.Lz).HasConversion<decimal>().HasPrecision(12, 0);
        doc.ComplexProperty(x => x.Sub, sub => sub.Property(x => x.Flat).HasPrecision(8, 0));
        // Stored as text: the snapshot's type is another one, and the SQL is the same.
        doc.Property(x => x.Lt).HasConversion<string>();
        doc.Property(x => x.Gt).HasConversion<string>();
        doc.Property(x => x.Tt).HasConversion<string>();
        doc.Property(x => x.Bt).HasConversion<string>();
        doc.Property(x => x.Sm).HasMaxLength(9);
        doc.Property(x => x.Es).HasConversion<string>();
        // An enum of PostgreSQL's stored as something else, and something else stored as one.
        doc.Property(x => x.Mt).HasConversion<string>();
        doc.Property(x => x.Mi).HasConversion<int>();
        doc.Property(x => x.Ms).HasConversion(text => text == "sad" ? Mood.Sad : Mood.Happy, mood => mood == Mood.Sad ? "sad" : "happy");
        // Found by EF Core's convention it is a primitive collection, written -> here and cast in the
        // query. No project has one: EF Core 11.0.0 with Npgsql saves no range in a document at all
        // (a NullReferenceException), so this asks of the cast alone.
        doc.Property(x => x.Mr);
        doc.Property(x => x.K).HasConversion(code => code.Value, value => new Code(value));
    });

    private static Member Of<T>(string name, Expression<Func<Sample, T>> key, Action<ComplexPropertyBuilder<SampleDoc>, string> state)
        => new(name,
            (m, type) =>
            {
                Tables(m);
                if (type is not null) m.Entity<Sample>().ComplexProperty(x => x.Doc, doc => state(doc, type));
            },
            pg => pg.BTree(key, name: "ix"),
            context =>
            {
                var sql = context.Set<Sample>().OrderBy(key).Select(x => x.Id).ToQueryString();
                return sql[(sql.IndexOf("ORDER BY ", StringComparison.Ordinal) + "ORDER BY ".Length)..].Trim().Replace("s.", "", StringComparison.Ordinal);
            });

    private static Member Of<T>(string name, Expression<Func<Sample, T>> key, Expression<Func<SampleDoc, T>> member) => Of(name, key, (doc, type) => doc.Property(member).HasColumnType(type));

    private static readonly Member[] Members =
    [
        Of("int", x => x.Doc.I, x => x.I), Of("int?", x => x.Doc.In, x => x.In), Of("long", x => x.Doc.L, x => x.L), Of("long stored as a decimal", x => x.Doc.Lc, x => x.Lc),
        Of("short", x => x.Doc.H, x => x.H), Of("byte", x => x.Doc.U, x => x.U), Of("uint", x => x.Doc.Ui, x => x.Ui), Of("ulong", x => x.Doc.Ul, x => x.Ul),
        Of("decimal", x => x.Doc.D, x => x.D), Of("decimal?", x => x.Doc.Dn, x => x.Dn), Of("decimal with a precision", x => x.Doc.Dp, x => x.Dp), Of("decimal with a scale of 0", x => x.Doc.Dz, x => x.Dz),
        Of("decimal? with a scale of 0", x => x.Doc.Dzn, x => x.Dzn), Of("ulong with a scale of 0", x => x.Doc.Uz, x => x.Uz), Of("long stored as a decimal with a scale of 0", x => x.Doc.Lz, x => x.Lz),
        Of("long as text", x => x.Doc.Lt, x => x.Lt), Of("Guid as text", x => x.Doc.Gt, x => x.Gt), Of("DateTime as text", x => x.Doc.Tt, x => x.Tt), Of("bool as text", x => x.Doc.Bt, x => x.Bt),
        Of("double", x => x.Doc.F, x => x.F), Of("float", x => x.Doc.R, x => x.R),
        Of("string", x => x.Doc.S, x => x.S), Of("string with a length", x => x.Doc.Sm, x => x.Sm), Of("char", x => x.Doc.C, x => x.C),
        Of("DateTime", x => x.Doc.T, x => x.T), Of("DateOnly", x => x.Doc.Da, x => x.Da), Of("Guid", x => x.Doc.G, x => x.G), Of("bool", x => x.Doc.B, x => x.B), Of("bool?", x => x.Doc.Bn, x => x.Bn),
        Of("enum", x => x.Doc.E, x => x.E), Of("enum as text", x => x.Doc.Es, x => x.Es), Of("value object", x => x.Doc.K, x => x.K), Of("byte[]", x => x.Doc.Y, x => x.Y),
        Of("int[]", x => x.Doc.Ia, (doc, type) => doc.PrimitiveCollection(x => x.Ia).HasColumnType(type)), Of("List<string>", x => x.Doc.Sl, (doc, type) => doc.PrimitiveCollection(x => x.Sl).HasColumnType(type)),
        Of("mapped enum", x => x.Doc.Mo, x => x.Mo), Of("mapped enum?", x => x.Doc.Mon, x => x.Mon), Of("mapped enum in a schema", x => x.Doc.Pi, x => x.Pi),
        Of("mapped enum as text", x => x.Doc.Mt, x => x.Mt), Of("mapped enum as a number", x => x.Doc.Mi, x => x.Mi), Of("string stored as a mapped enum", x => x.Doc.Ms, x => x.Ms),
        Of("List of a mapped enum", x => x.Doc.Ml, (doc, type) => doc.PrimitiveCollection(x => x.Ml).HasColumnType(type)),
        Of("nested mapped enum", x => x.Doc.Sub.Low, (doc, type) => doc.ComplexProperty(x => x.Sub, sub => sub.Property(x => x.Low).HasColumnType(type))),
        Of("range", x => x.Doc.Ri, x => x.Ri), Of("range?", x => x.Doc.Rd, x => x.Rd), Of("multirange", x => x.Doc.Mr, x => x.Mr),
        Of("TimeOnly", x => x.Doc.To, x => x.To), Of("TimeSpan", x => x.Doc.Ts, x => x.Ts), Of("DateTimeOffset", x => x.Doc.Of, x => x.Of), Of("IPAddress", x => x.Doc.Ip, x => x.Ip),
        Of("nested long", x => x.Doc.Sub.Deep, (doc, type) => doc.ComplexProperty(x => x.Sub, sub => sub.Property(x => x.Deep).HasColumnType(type))),
        Of("nested decimal with a scale of 0", x => x.Doc.Sub.Flat, (doc, type) => doc.ComplexProperty(x => x.Sub, sub => sub.Property(x => x.Flat).HasColumnType(type))),
    ];

    public static IEnumerable<object[]> Names => Members.Select(member => new object[] { member.Name });

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o =>
    {
        o.UseSchemaKit();
        o.MapEnum<Mood>("mood");
        o.MapEnum<Pitch>("Pitch", "ext");
    });

    /// <summary>
    /// Whether the server takes no index over what the query writes for a member (42P17), by the
    /// list the live test asks it about: the expression is a cast to one of those types.
    /// </summary>
    private static bool RefusedByTheServer(string query)
    {
        const string cast = " AS ";
        if (!query.StartsWith("CAST(", StringComparison.Ordinal)) return false;

        var type = query[(query.LastIndexOf(cast, StringComparison.Ordinal) + cast.Length)..^1];
        return type is "mood" or "ext.\"Pitch\"" || Integration.PgJsonMemberLiveTests.RefusedByTheServer.Contains(System.Text.RegularExpressions.Regex.Replace(type, @"\(\d+\)", ""));
    }

    /// <summary>
    /// A project whose index every migration rebuilt, until <c>SK1011</c>: with the type stated the
    /// next migration rebuilds it once more, and the one after it is empty.
    /// </summary>
    [TestMethod]
    [DataRow("ulong", "numeric(20,0)"), DataRow("long stored as a decimal", "numeric(20,0)"), DataRow("decimal with a scale of 0", "numeric(8,0)")]
    public void With_the_type_stated_the_index_is_rebuilt_once_more_and_no_more(string name, string type)
    {
        var member = Members.Single(member => member.Name == name);
        ModelOf Declared(string? stated) => Leaving.Context(Npgsql, m => { member.State(m, stated); m.Entity<Sample>().DeclarePostgres(pg => [member.Index(pg)]); });

        using var before = Declared(null);
        var finding = (SchemaDiagnostic.JsonMemberTypeNotKept)Assert.ThrowsExactly<SchemaValidationException>(
            () => before.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(before))).Diagnostics.Single();
        Assert.AreEqual(type, finding.StoreType);

        using var after = Declared(type);
        var up = Leaving.Ask(after, Snapshots.Written(before).Model)[0];
        Assert.IsNull(up.Refusal);
        CollectionAssert.AreEqual(new[] { "DROP INDEX", "CREATE INDEX" }, up.Operations.OfType<SqlOperation>().Select(o => string.Join(" ", o.Sql.Split(' ').Take(2))).ToList());
        foreach (var answer in Leaving.Ask(after, Snapshots.Written(after).Model)) Assert.IsTrue(answer.Refusal is null && answer.Operations.Count == 0, answer.Way);
    }

    private static string Plain(string sql) => sql.Replace(" ", "", StringComparison.Ordinal).Replace("(", "", StringComparison.Ordinal).Replace(")", "", StringComparison.Ordinal);

    [TestMethod, DynamicData(nameof(Names))]
    public void A_member_of_any_stated_type_is_the_querys_and_no_migration_against_its_own_snapshot(string name)
    {
        var member = Members.Single(member => member.Name == name);
        List<string> wrong = [];
        int taken = 0, notImmutable = 0;
        foreach (var type in Types)
        {
            void Wrong(string what) => wrong.Add($"{name} as {type ?? "nothing stated"}: {what}");

            Action<ModelBuilder> bare = m => member.State(m, type), declared = m => { member.State(m, type); m.Entity<Sample>().DeclarePostgres(pg => [member.Index(pg)]); };
            using var without = Leaving.Context(Npgsql, bare);
            try
            {
                _ = Leaving.Own(without);
            }
            catch (Exception)
            {
                // EF Core has no such model, or its provider throws for one: a string as an integer[].
                continue;
            }

            // The list of SK4002 has xml, which the server refuses as a cast. No kind of member is
            // read as one, so nothing says of xml that it is refused.
            if (type == "xml" && member.Query(without) is var asXml && asXml.StartsWith("CAST(", StringComparison.Ordinal)) Wrong($"read as {asXml}");

            using var own = Leaving.Context(Npgsql, declared);
            var snapshot = Snapshots.Written(own).Model;
            void Left()
            {
                foreach (var answer in Leaving.Ask(without, snapshot))
                    if (answer.Refusal is { } refused) Wrong($"its snapshot cannot be left, {answer.Way}: {refused.Message}");
            }

            // Bytes as an integer[]: the snapshot has no mapping, and no version scaffolded one.
            var unread = name == "byte[]" && type is not null && type.EndsWith("[]", StringComparison.Ordinal);

            string created;
            try
            {
                created = own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own)).OfType<SqlOperation>().Single().Sql;
            }
            catch (SchemaValidationException refused)
            {
                if (refused.Diagnostics is not [{ Id: "SK4002" or "SK4006" or "SK1011" }]) Wrong($"refused with {string.Join(", ", refused.Diagnostics.Select(finding => finding.Id))}");

                if (refused.Diagnostics is [JsonMemberNotImmutable])
                {
                    notImmutable++;
                    if (member.Query(without) is var read && !RefusedByTheServer(read)) Wrong($"refused with SK4002, and the server takes what the query writes, {read}");
                }

                // What the message says to state is taken, and is what the query casts to.
                if (refused.Diagnostics is [SchemaDiagnostic.JsonMemberTypeNotKept { StoreType: var named }])
                {
                    // It is refused for a reason: a context neither model is the own one of reads
                    // both, and they are two objects to it.
                    if (!unread && without.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(Leaving.Prepared(without, snapshot), Leaving.Own(own)).Count == 0)
                        Wrong("refused, and its snapshot is the same object");

                    using var followed = Leaving.Context(Npgsql, m => { member.State(m, named); m.Entity<Sample>().DeclarePostgres(pg => [member.Index(pg)]); });
                    foreach (var answer in Leaving.Ask(followed, Snapshots.Written(followed).Model))
                        if (answer.Refusal is not null || answer.Operations.Count > 0) Wrong($"with {named} stated, as the message says, {answer.Way}: {answer.Refusal?.Message ?? string.Join(" ", answer.Shape)}");
                }

                if (!unread) Left();
                continue;
            }

            Left();

            taken++;
            foreach (var answer in Leaving.Ask(own, snapshot))
            {
                if (answer.Refusal is { } refused) Wrong($"{answer.Way} against its own snapshot is refused: {refused.Message}");
                else if (answer.Operations.Count > 0) Wrong($"{answer.Way} against its own snapshot: {string.Join(" ", answer.Shape)}");
            }

            var query = member.Query(without);
            if (RefusedByTheServer(query)) Wrong($"taken, and the server refuses {query} in an index");
            if (Plain(created) != Plain($"CREATE INDEX ix ON samples (({query}));")) Wrong($"the index is {created}, and the query orders by {query}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));

        // The premise: each kind reached one of the two answers more than once.
        Assert.IsGreaterThan(0, taken + notImmutable, "Nothing was asked.");
        if (!name.StartsWith("mapped enum", StringComparison.Ordinal) && notImmutable == 0) Assert.IsGreaterThan(2, taken, "Nothing was asked.");
    }
}
