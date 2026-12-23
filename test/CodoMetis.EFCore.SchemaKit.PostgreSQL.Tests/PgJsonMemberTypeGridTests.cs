using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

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
        public byte[] Y { get; set; } = [];
        public int[] Ia { get; set; } = [];
        public List<string> Sl { get; set; } = [];
        public SampleSub Sub { get; set; } = new();
    }

    public sealed class SampleSub
    {
        public long Deep { get; set; }
    }

    // null is nothing stated. The aliases and the blanks are what the provider reads as the same type.
    private static readonly string?[] Types =
    [
        null, "integer", "int4", "bigint", "smallint", "numeric", "decimal", "numeric(10,2)", "numeric(20,0)", "NUMERIC(10, 2)", "real", "float8", "double precision",
        "text", "varchar(20)", "character varying", "char(3)", "citext", "my_domain", "jsonb", "json", "boolean", "uuid", "bytea", "date", "timestamp without time zone", "money", "oid",
        "integer[]", "bigint[]", "text[]", "varchar(20)[]",
    ];

    /// <summary>A member, how its type is stated, and the index on it.</summary>
    private sealed record Member(string Name, Action<ModelBuilder, string?> State, Func<PgSchema<Sample>, IPgDeclaration<Sample>> Index, Func<DbContext, string> Query);

    private static void Tables(ModelBuilder modelBuilder) => modelBuilder.Entity<Sample>().ToTable("samples").ComplexProperty(x => x.Doc, doc =>
    {
        doc.ToJson();
        doc.Property(x => x.Lc).HasConversion<decimal>();
        doc.Property(x => x.Dp).HasPrecision(8, 3);
        doc.Property(x => x.Sm).HasMaxLength(9);
        doc.Property(x => x.Es).HasConversion<string>();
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
        Of("decimal", x => x.Doc.D, x => x.D), Of("decimal?", x => x.Doc.Dn, x => x.Dn), Of("decimal with a precision", x => x.Doc.Dp, x => x.Dp), Of("double", x => x.Doc.F, x => x.F), Of("float", x => x.Doc.R, x => x.R),
        Of("string", x => x.Doc.S, x => x.S), Of("string with a length", x => x.Doc.Sm, x => x.Sm), Of("char", x => x.Doc.C, x => x.C),
        Of("DateTime", x => x.Doc.T, x => x.T), Of("DateOnly", x => x.Doc.Da, x => x.Da), Of("Guid", x => x.Doc.G, x => x.G), Of("bool", x => x.Doc.B, x => x.B), Of("bool?", x => x.Doc.Bn, x => x.Bn),
        Of("enum", x => x.Doc.E, x => x.E), Of("enum as text", x => x.Doc.Es, x => x.Es), Of("value object", x => x.Doc.K, x => x.K), Of("byte[]", x => x.Doc.Y, x => x.Y),
        Of("int[]", x => x.Doc.Ia, (doc, type) => doc.PrimitiveCollection(x => x.Ia).HasColumnType(type)), Of("List<string>", x => x.Doc.Sl, (doc, type) => doc.PrimitiveCollection(x => x.Sl).HasColumnType(type)),
        Of("nested long", x => x.Doc.Sub.Deep, (doc, type) => doc.ComplexProperty(x => x.Sub, sub => sub.Property(x => x.Deep).HasColumnType(type))),
    ];

    public static IEnumerable<object[]> Names => Members.Select(member => new object[] { member.Name });

    private static void Npgsql(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

    private static string Plain(string sql) => sql.Replace(" ", "", StringComparison.Ordinal).Replace("(", "", StringComparison.Ordinal).Replace(")", "", StringComparison.Ordinal);

    [TestMethod, DynamicData(nameof(Names))]
    public void A_member_of_any_stated_type_is_the_querys_and_no_migration_against_its_own_snapshot(string name)
    {
        var member = Members.Single(member => member.Name == name);
        List<string> wrong = [];
        var taken = 0;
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

            using var own = Leaving.Context(Npgsql, declared);
            var snapshot = Snapshots.Written(own).Model;
            void Left()
            {
                foreach (var answer in Leaving.Ask(without, snapshot))
                    if (answer.Refusal is { } refused) Wrong($"its snapshot cannot be left, {answer.Way}: {refused.Message}");
            }

            string created;
            try
            {
                created = own.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(own)).OfType<SqlOperation>().Single().Sql;
            }
            catch (SchemaValidationException refused)
            {
                if (refused.Diagnostics is not [{ Id: "SK4002" or "SK4006" or "SK1011" }]) Wrong($"refused with {string.Join(", ", refused.Diagnostics.Select(finding => finding.Id))}");

                // What the message says to state is taken, and is what the query casts to.
                if (refused.Diagnostics is [SchemaDiagnostic.JsonMemberTypeNotKept { StoreType: var named }])
                {
                    using var followed = Leaving.Context(Npgsql, m => { member.State(m, named); m.Entity<Sample>().DeclarePostgres(pg => [member.Index(pg)]); });
                    foreach (var answer in Leaving.Ask(followed, Snapshots.Written(followed).Model))
                        if (answer.Refusal is not null || answer.Operations.Count > 0) Wrong($"with {named} stated, as the message says, {answer.Way}: {answer.Refusal?.Message ?? string.Join(" ", answer.Shape)}");
                }

                // Bytes as an integer[]: the snapshot has no mapping, and no version scaffolded one.
                if (!(name == "byte[]" && type!.EndsWith("[]", StringComparison.Ordinal))) Left();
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
            if (Plain(created) != Plain($"CREATE INDEX ix ON samples (({query}));")) Wrong($"the index is {created}, and the query orders by {query}");
        }

        Assert.IsEmpty(wrong, string.Join("\n", wrong));
        Assert.IsGreaterThan(name is "DateTime" or "DateOnly" ? -1 : 2, taken, "Nothing was asked.");
    }
}
