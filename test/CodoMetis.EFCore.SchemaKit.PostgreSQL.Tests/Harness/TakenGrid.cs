using System.Collections;
using System.Net;
using System.Net.NetworkInformation;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using NpgsqlTypes;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;

/// <summary>
/// What an index, an exclusion constraint and a row guard can be declared over, as data (#560):
/// every store type, every option of a column, and every way a declared object stands to the
/// column. Each combination is a cell, and nobody chooses one. A new type, a new option and a new
/// way to read a column are one line each.
/// </summary>
/// <remarks>
/// The server's word for every cell is in <c>TakenGrid.16.txt</c> and <c>TakenGrid.18.txt</c>, which
/// <c>TakenGridLiveTests</c> holds to PostgreSQL, and <c>TakenGridTests</c> holds the package to them:
/// what the server refuses is a finding at the diff, or on a list with the reason it is left to
/// the server, and what it takes is none.
/// </remarks>
internal static class TakenGrid
{
    public sealed class Row<T>
    {
        public int Id { get; set; }
        public int Other { get; set; }
        public NpgsqlRange<DateOnly> During { get; set; }
        public T C { get; set; } = default!;

        /// <summary>What a generated column is generated from.</summary>
        public T From { get; set; } = default!;
    }

    /// <summary>The extensions whose types the grid has, and <c>btree_gist</c>, which the package brings by itself.</summary>
    public static readonly string[] Extensions = ["btree_gist", "citext", "cube", "hstore", "ltree", "seg"];

    /// <summary>A domain, an enum and a composite type, which no package can know.</summary>
    public const string OwnTypes = "CREATE TYPE mood AS ENUM ('a', 'b'); CREATE DOMAIN note AS text; CREATE TYPE pair AS (a integer, b integer);";

    public static readonly Mapped[] Types =
    [
        new Mapped<short?>("smallint"), new Mapped<int?>("integer"), new Mapped<long?>("bigint"), new Mapped<decimal?>("numeric"), new Mapped<decimal?>("numeric(10,2)"),
        new Mapped<float?>("real"), new Mapped<double?>("double precision"), new Mapped<decimal?>("money"), new Mapped<bool?>("boolean"),
        new Mapped<string?>("text"), new Mapped<string?>("character varying"), new Mapped<string?>("character varying(50)"), new Mapped<string?>("character(5)"),
        new Mapped<string?>("name"), new Mapped<string?>("citext"), new Mapped<byte[]?>("bytea"), new Mapped<Guid?>("uuid"),
        new Mapped<DateOnly?>("date"), new Mapped<TimeOnly?>("time without time zone"), new Mapped<DateTimeOffset?>("time with time zone"),
        new Mapped<DateTime?>("timestamp without time zone"), new Mapped<DateTime?>("timestamp with time zone"), new Mapped<TimeSpan?>("interval"),
        new Mapped<string?>("json"), new Mapped<string?>("jsonb"), new Mapped<string?>("xml"), new Mapped<string?>("jsonpath"),
        new Mapped<IPAddress?>("inet"), new Mapped<IPNetwork?>("cidr"), new Mapped<PhysicalAddress?>("macaddr"), new Mapped<PhysicalAddress?>("macaddr8"),
        new Mapped<BitArray?>("bit(4)"), new Mapped<BitArray?>("bit varying"),
        new Mapped<NpgsqlPoint?>("point"), new Mapped<NpgsqlLine?>("line"), new Mapped<NpgsqlLSeg?>("lseg"), new Mapped<NpgsqlBox?>("box"),
        new Mapped<NpgsqlPath?>("path"), new Mapped<NpgsqlPolygon?>("polygon"), new Mapped<NpgsqlCircle?>("circle"),
        new Mapped<NpgsqlTsVector?>("tsvector"), new Mapped<NpgsqlTsQuery?>("tsquery"), new Mapped<uint?>("oid"), new Mapped<uint?>("xid"), new Mapped<ulong?>("xid8"), new Mapped<uint?>("cid"),
        new Mapped<NpgsqlLogSequenceNumber?>("pg_lsn"),
        new Mapped<NpgsqlRange<int>?>("int4range"), new Mapped<NpgsqlRange<long>?>("int8range"), new Mapped<NpgsqlRange<decimal>?>("numrange"),
        new Mapped<NpgsqlRange<DateOnly>?>("daterange"), new Mapped<NpgsqlRange<DateTime>?>("tsrange"), new Mapped<NpgsqlRange<DateTime>?>("tstzrange"),
        new Mapped<NpgsqlRange<int>[]?>("int4multirange"), new Mapped<NpgsqlRange<long>[]?>("int8multirange"), new Mapped<NpgsqlRange<decimal>[]?>("nummultirange"),
        new Mapped<NpgsqlRange<DateOnly>[]?>("datemultirange"), new Mapped<NpgsqlRange<DateTime>[]?>("tsmultirange"), new Mapped<NpgsqlRange<DateTime>[]?>("tstzmultirange"),
        new Mapped<int[]?>("integer[]"), new Mapped<long[]?>("bigint[]"), new Mapped<LTree[]?>("ltree[]"), new Mapped<string[]?>("text[]"), new Mapped<string[]?>("citext[]"), new Mapped<Guid[]?>("uuid[]"),
        new Mapped<NpgsqlRange<DateOnly>[]?>("daterange[]"), new Mapped<NpgsqlPoint[]?>("point[]"), new Mapped<string[]?>("json[]"),
        new Mapped<Dictionary<string, string>?>("hstore"), new Mapped<LTree?>("ltree"), new Mapped<string?>("lquery"), new Mapped<string?>("ltxtquery"),
        new Mapped<NpgsqlCube?>("cube"), new Mapped<string?>("seg"), new Mapped<string?>("mood"), new Mapped<string?>("note"), new Mapped<string?>("pair"),
    ];

    public static readonly string[] Options = ["plain", "stored", "virtual"];

    /// <summary>How an object stands to the column: as its key or element, as what it carries, computes from or is limited by.</summary>
    public static readonly (string Name, Func<IPostgresObject> Declared)[] Kinds =
    [
        ("btree", () => new PgIndex.BTree([new BTreeKey(C)]) { Name = "o" }),
        ("unique", () => new PgIndex.BTree([new BTreeKey(C)]) { Unique = new Uniqueness(NullsDistinct: true), Name = "o" }),
        ("btree collated", () => new PgIndex.BTree([new BTreeKey(C) { Collation = "C" }]) { Name = "o" }),
        ("hash", () => new PgIndex.Hash(new HashKey(C)) { Name = "o" }),
        ("gist", () => new PgIndex.Gist([new GistKey(C)]) { Name = "o" }),
        ("spgist", () => new PgIndex.SpGist(new SpGistKey(C)) { Name = "o" }),
        ("gin", () => new PgIndex.Gin([new GinKey(C)]) { Name = "o" }),
        ("brin", () => new PgIndex.Brin([new BrinKey(C)]) { Name = "o" }),
        ("carried by btree", () => new PgIndex.BTree([new BTreeKey(Other)]) { Include = ["C"], Name = "o" }),
        ("carried by gist", () => new PgIndex.Gist([new GistKey(During)]) { Include = ["C"], Name = "o" }),
        ("carried by spgist", () => new PgIndex.SpGist(new SpGistKey(During)) { Include = ["C"], Name = "o" }),
        ("in an expression", () => new PgIndex.BTree([new BTreeKey(new KeyTarget.Template(Over(" IS NULL")))]) { Name = "o" }),
        ("where not null", () => new PgIndex.BTree([new BTreeKey(Other)]) { Where = new Predicate(Over(" IS NOT NULL")), Name = "o" }),
        ("where equal", () => new PgIndex.BTree([new BTreeKey(Other)]) { Where = new Predicate(Equal), Name = "o" }),
        ("exclusion =", () => new PgExclusion.Gist([new ExclusionElement(C, ExclusionOperator.Equal), Overlapping]) { Name = "o" }),
        ("exclusion &&", () => new PgExclusion.Gist([new ExclusionElement(C, ExclusionOperator.Overlaps)]) { Name = "o" }),
        ("exclusion where", () => new PgExclusion.Gist([Overlapping]) { Where = new Predicate(Over(" IS NOT NULL")), Name = "o" }),
        ("spgist exclusion &&", () => new PgExclusion.SpGist(new ExclusionElement(C, ExclusionOperator.Overlaps)) { Name = "o" }),
        ("guard when null", () => new PgRowConstraint.DeleteGuard("o") { When = new Predicate(Over(" IS NULL")) }),
    ];

    private static KeyTarget C => new KeyTarget.Column("C");
    private static KeyTarget Other => new KeyTarget.Column("Other");
    private static KeyTarget During => new KeyTarget.Column("During");
    private static ExclusionElement Overlapping => new(During, ExclusionOperator.Overlaps);
    private static SqlTemplate Over(string text) => SqlTemplate.Of([new SqlSegment.Column("C"), new SqlSegment.Text(text)]);
    private static SqlTemplate Equal => SqlTemplate.Of([new SqlSegment.Column("C"), new SqlSegment.Text(" = "), new SqlSegment.Column("C")]);

    /// <summary>A store type, and the property that is mapped to it.</summary>
    public abstract record Mapped(string Type)
    {
        /// <summary>The C# type of the property, without the <see cref="Nullable{T}" />.</summary>
        public abstract Type Clr { get; }

        /// <summary>The table with the column as the option has it, and an object on it where there is one.</summary>
        public abstract Context Of(string option, IPostgresObject? declared = null);
    }

    private sealed record Mapped<T>(string Type) : Mapped(Type)
    {
        public override Type Clr => Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);

        public override Context Of(string option, IPostgresObject? declared = null) => Context.With(modelBuilder =>
        {
            var row = modelBuilder.Entity<Row<T>>().ToTable("rows");
            row.Property(x => x.Id).ValueGeneratedNever();
            var column = row.Property(x => x.C).HasColumnType(Type).IsRequired(false);
            if (option is "plain")
            {
                row.Ignore(x => x.From);
            }
            else
            {
                row.Property(x => x.From).HasColumnType(Type).IsRequired(false);
                column.HasComputedColumnSql("\"From\"", stored: option is "stored");
            }

            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            if (declared is not null) row.DeclarePostgresUnchecked([declared]);
        });
    }

    public sealed class Context(DbContextOptions<Context> options, Action<ModelBuilder> build) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder) => build(modelBuilder);

        public static Context With(Action<ModelBuilder> build)
            => new(new DbContextOptionsBuilder<Context>()
                .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.ManyServiceProvidersCreatedWarning))
                // Npgsql writes a virtual column for a context that says 18 alone.
                .UseNpgsql("Host=nowhere", o => { o.UseSchemaKit(); o.SetPostgresVersion(18, 0); })
                .ReplaceService<IModelCacheKeyFactory, PerContext>()
                .Options, build);
    }

    /// <summary>Each context has a model of its own.</summary>
    private sealed class PerContext : IModelCacheKeyFactory
    {
        public object Create(DbContext context, bool designTime) => (context.ContextId.InstanceId, designTime);
    }

    /// <summary>
    /// The statements that lead from one model to the other, asked of a third context, for which
    /// neither is its own: only a context's own model is checked, so what the package refuses is
    /// written as well, and the server is asked about the very statement.
    /// </summary>
    public static string Statements(Context asked, Context? from, Context to)
    {
        var operations = asked.GetService<IMigrationsModelDiffer>().GetDifferences(from?.Relational(), to.Relational());
        return string.Join("\n", asked.GetService<IMigrationsSqlGenerator>()
            .Generate(operations, to.GetService<IDesignTimeModel>().Model)
            .Select(command => command.CommandText));
    }

    /// <summary>What the package says of the model at the diff: the ids of its findings, or nothing.</summary>
    public static string Said(Context context)
    {
        try
        {
            context.GetService<IMigrationsModelDiffer>().GetDifferences(null, context.Relational());
            return "";
        }
        catch (SchemaValidationException refused)
        {
            return string.Join(" ", refused.Diagnostics.Select(finding => finding.Id).Distinct());
        }
    }

    // ── The server's word ──

    /// <summary>
    /// The server's answers: for each column, a type with an option, the error each object over it is
    /// refused with. An object the line does not name is one the server takes.
    /// </summary>
    public sealed class Answers
    {
        private const string Table = "no table";

        private readonly Dictionary<(string Type, string Option, string Kind), string> _refused = [];

        public void Add(string type, string option, string kind, string state) => _refused[(type, option, kind)] = state;

        public void NoTable(string type, string option, string state) => Add(type, option, Table, state);

        public bool HasTable(string type, string option) => !_refused.ContainsKey((type, option, Table));

        public string? Of(string type, string option, string kind) => _refused.GetValueOrDefault((type, option, kind));

        public string Written() => string.Concat(
            from mapped in Types
            from option in Options
            select $"{mapped.Type} {option}: {string.Join("; ",
                from kind in Kinds.Select(kind => kind.Name).Prepend(Table)
                where Of(mapped.Type, option, kind) is not null
                select $"{kind} {Of(mapped.Type, option, kind)}")}".TrimEnd() + "\n");

        public static Answers Read(int major)
        {
            Answers answers = new();
            foreach (var line in File.ReadAllText(Path(major)).ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var colon = line.IndexOf(": ", StringComparison.Ordinal) is var at and >= 0 ? at : line.Length - 1;
                var blank = line.LastIndexOf(' ', colon);
                var (type, option) = (line[..blank], line[(blank + 1)..colon]);
                Assert.IsTrue(Types.Any(mapped => mapped.Type == type) && Options.Contains(option), line);

                foreach (var part in line[(colon + 1)..].Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    var last = part.LastIndexOf(' ');
                    Assert.IsTrue(part[..last] is Table || Kinds.Any(kind => kind.Name == part[..last]), part);
                    answers.Add(type, option, part[..last], part[(last + 1)..]);
                }
            }

            return answers;
        }
    }

    /// <summary>The majors the server's word is kept of.</summary>
    public static readonly int[] Majors = [16, 18];

    public static string Path(int major)
        => System.IO.Path.Combine(RepositoryLayout.Root, "test", "CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests", "Harness", $"TakenGrid.{major}.txt");
}
