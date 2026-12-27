using System.Linq.Expressions;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests.Integration;
using CodoMetis.EFCore.SchemaKit.Tests.Harness;
using CodoMetis.EFCore.SchemaKit.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CodoMetis.EFCore.SchemaKit.PostgreSQL.Tests;

public readonly record struct Share(double Value);

public sealed class Density
{
    public int Id { get; set; }
    public double Ratio { get; set; }
    public double? Maybe { get; set; }
    public float Single { get; set; }
    public double Cents { get; set; }
    public double Fine { get; set; }
    public double Whole { get; set; }
    public Share Share { get; set; }
    public double Wide { get; set; }
    public decimal Exact { get; set; }
    public double[] Series { get; set; } = [];
    public float?[] Rounded { get; set; } = [];
}

/// <summary>
/// A <c>double</c> or a <c>float</c> compared with a <c>numeric</c> column (issue 697). What no row can hold is
/// refused. Any other number has the literal it had: which one is right depends on who saved the row, and #697 is
/// open for it.
/// </summary>
[TestClass]
public sealed class NumericLiteralTests
{
    private static ModelOf Context(Action<ModelBuilder>? declare = null, string? connection = null)
        => Leaving.Context(options => options.UseNpgsql(connection ?? Contexts.Offline, o => o.UseSchemaKit()), modelBuilder =>
        {
            modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
            modelBuilder.Entity<Density>(readings =>
            {
                readings.ToTable("readings").Property(x => x.Id).ValueGeneratedNever();
                readings.Property(x => x.Ratio).HasColumnType("numeric");
                readings.Property(x => x.Maybe).HasColumnType("decimal");
                readings.Property(x => x.Single).HasColumnType("numeric");
                readings.Property(x => x.Cents).HasColumnType("numeric(10,2)");
                readings.Property(x => x.Fine).HasColumnType("numeric(30,15)");
                readings.Property(x => x.Whole).HasColumnType("numeric(10)");
                readings.Property(x => x.Share).HasConversion(v => v.Value, v => new Share(v)).HasColumnType("numeric");
                readings.Property(x => x.Series).HasColumnType("numeric[]");
                readings.Property(x => x.Rounded).HasColumnType("numeric(10,2)[]");
            });
            declare?.Invoke(modelBuilder);
        });

    private static string Create(Func<PgSchema<Density>, IPgDeclaration<Density>> declare)
    {
        using var context = Context(modelBuilder => modelBuilder.Entity<Density>().DeclarePostgres(pg => [declare(pg)]));
        return context.GetServiceOf<IMigrationsModelDiffer>().GetDifferences(null, Leaving.Own(context)).Sql()
            .Single(sql => sql.Contains(" probe ", StringComparison.Ordinal));
    }

    private static string Index(Expression<Func<Density, bool>> condition) => Create(pg => pg.BTree(x => x.Id, where: condition, name: "probe"));

    private static string Where(Expression<Func<Density, bool>> condition) => Index(condition)["CREATE INDEX probe ON readings (\"Id\") WHERE ".Length..^1];

    private static string Key<TValue>(Expression<Func<Density, TValue>> key) => Create(pg => pg.BTree(key, name: "probe"))["CREATE INDEX probe ON readings (".Length..^2];

    /// <summary>A record (#697): the shortest digits beside a double, and those of the double beside a float. A change of one moves what a snapshot holds.</summary>
    [TestMethod]
    public void A_number_a_row_can_hold_keeps_its_literal()
    {
        Assert.AreEqual("\"Ratio\" = 0.0", Where(x => x.Ratio == 0));
        Assert.AreEqual("\"Ratio\" > -5.5", Where(x => x.Ratio > -5.5));
        Assert.AreEqual("\"Ratio\" = 0.1", Where(x => x.Ratio == 0.1));
        Assert.AreEqual("(\"Maybe\" <> 0.1 OR \"Maybe\" IS NULL)", Where(x => x.Maybe != 0.1));
        Assert.AreEqual("\"Single\" = 5.5", Where(x => x.Single == 5.5f));
        Assert.AreEqual("\"Single\" = 0.10000000149011612", Where(x => x.Single == 0.1f));
        Assert.AreEqual("\"Single\" = 9.999999682655225E-21", Where(x => x.Single == 1e-20f));
        Assert.AreEqual("\"Share\" = 0.1", Where(x => x.Share == new Share(0.1)));
        Assert.AreEqual("\"Share\" = 0.1", Where(x => x.Share.Value == 0.1));
        Assert.AreEqual("\"Share\" = 5", Where(x => x.Share.Value == 5));
        Assert.AreEqual("coalesce(\"Maybe\", 0.1) = 0.1", Where(x => (x.Maybe ?? 0.1) == 0.1));
        Assert.AreEqual("(coalesce(\"Maybe\", 0.1))", Key(x => x.Maybe ?? 0.1));
        Assert.AreEqual("\"Cents\" = 2.675", Where(x => x.Cents == 2.675));
        Assert.AreEqual("\"Whole\" > 2.1", Where(x => x.Whole > 2.1));
        Assert.AreEqual("\"Fine\" = 0.123456789012346", Where(x => x.Fine == 0.123456789012346));

        // The largest a decimal has room for, and the one behind it, which is refused.
        Assert.AreEqual("\"Ratio\" < 79000000000000000000000000000.0", Where(x => x.Ratio < 7.9e28));
        Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Ratio < 8e28));

        // Another type than a double's, on either side.
        Assert.AreEqual("\"Exact\" = 0.1", Where(x => x.Exact == 0.1m));
        Assert.AreEqual("\"Wide\" = 0.10000000000000001", Where(x => x.Wide == 0.1));
        Assert.AreEqual("\"Wide\" = 'NaN'", Where(x => x.Wide == double.NaN));
    }

    [TestMethod]
    public void An_array_is_refused_by_its_elements()
    {
        Assert.AreEqual("\"Series\" = ARRAY[0.1,5.0,-0.1]::numeric[]", Where(x => x.Series == new[] { 0.1, 5, -0.1 }));
        Assert.AreEqual("\"Rounded\" = ARRAY[0.1,NULL]::numeric(10,2)[]", Where(x => x.Rounded == new float?[] { 0.1f, null }));
        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Series == new[] { 1, double.NaN })).Message, "'Series' on Density cannot be written as that column stores it: Npgsql saves no NaN");
    }

    /// <summary>What Npgsql does not save into a numeric, or saves as another number, is refused when the model is built, on every route.</summary>
    [TestMethod]
    public void A_number_no_row_holds_is_refused_with_what_to_write()
    {
        foreach (var (value, said) in new[] { (double.NaN, "NaN"), (double.PositiveInfinity, "Infinity"), (double.NegativeInfinity, "-Infinity"), (1e300, "1E+300"), (-1e29, "-1E+29") })
            foreach (var (condition, path, type) in Beside(value))
                Assert.AreEqual(
                    $"A value compared with '{path}' on Density cannot be written as that column stores it: Npgsql saves no {said} into a column of the type '{type}', so no row holds it. "
                    + "Compare it with a number the column holds, or store the property as a floating-point number, with HasColumnType(\"double precision\").",
                    Assert.ThrowsExactly<NotSupportedException>(() => Where(condition), condition.ToString()).Message);

        foreach (var (value, said, held) in new[] { (double.Epsilon, "5E-324", "0"), (1.23456789012345E-20, "1.23456789012345E-20", "0.0000000000000000000123456789") })
            foreach (var (condition, path, type) in Beside(value))
                Assert.AreEqual(
                    $"A value compared with '{path}' on Density cannot be written as that column stores it: Npgsql saves {said} into a column of the type '{type}' as {held}, which is another number. "
                    + $"Compare it with {held}, or store the property as a floating-point number, with HasColumnType(\"double precision\").",
                    Assert.ThrowsExactly<NotSupportedException>(() => Where(condition), condition.ToString()).Message);

        foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.MaxValue, float.Epsilon })
            StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Where(x => x.Single == value)).Message, "'Single' on Density");

        StringAssert.Contains(Assert.ThrowsExactly<NotSupportedException>(() => Key(x => x.Maybe ?? double.NaN)).Message, "Npgsql saves no NaN");

        static (Expression<Func<Density, bool>>, string, string)[] Beside(double value) =>
        [
            (x => x.Ratio == value, "Ratio", "numeric"), (x => x.Ratio != value, "Ratio", "numeric"), (x => x.Ratio > value, "Ratio", "numeric"), (x => x.Maybe == value, "Maybe", "decimal"),
            (x => x.Cents == value, "Cents", "numeric(10,2)"), (x => x.Share == new Share(value), "Share", "numeric"), (x => x.Share.Value < value, "Share.Value", "numeric"),
            (x => (x.Maybe ?? value) > 5, "Maybe", "decimal"), (x => (x.Maybe ?? 5) == value, "Maybe", "decimal"),
        ];
    }

    /// <summary>A record: when it fails, Npgsql writes another literal, and #697 is to be read again.</summary>
    [TestMethod]
    public void EF_Cores_query_has_the_shortest_digits_and_a_bare_NaN()
    {
        using var context = Context();
        StringAssert.EndsWith(context.Set<Density>().Where(x => x.Ratio == 0.1).ToQueryString(), "\"Ratio\" = 0.1");
        StringAssert.EndsWith(context.Set<Density>().Where(x => x.Ratio == double.NaN).ToQueryString(), "\"Ratio\" = NaN");
    }

    /// <summary>
    /// What the published <c>11.0.0-preview.7</c>, restored from nuget.org, wrote into a snapshot on
    /// 2026-12-26 for a model with 0.1 in an index, a guard and a fallback, 0.5 in an index and 5E-324 in one. The
    /// declarations are as it wrote them; the names of the context and of the namespace are this test's.
    /// </summary>
    private const string Preview7 = """"
        using Microsoft.EntityFrameworkCore;
        using Microsoft.EntityFrameworkCore.Infrastructure;
        using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

        #nullable disable

        namespace Scaffolded;

        [DbContext(typeof(DbContext))]
        partial class Preview7Snapshot : ModelSnapshot
        {
            protected override void BuildModel(ModelBuilder modelBuilder)
            {
                modelBuilder
                    .HasAnnotation("CodoMetis:Pg.RowConstraintFunction:0ae29ffbf967ea4d", "{\"$kind\":\"function\",\"v\":3,\"r\":1,\"name\":\"codometis_row_constraint\",\"signature\":[]}")
                    .HasAnnotation("CodoMetis:SchemaKit", "1")
                    .HasAnnotation("ProductVersion", "11.0.0")
                    .HasAnnotation("Relational:MaxIdentifierLength", 63);

                NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

                modelBuilder.Entity("Density", b =>
                    {
                        b.Property<int>("Id")
                            .HasColumnType("integer");

                        b.Property<double?>("Maybe")
                            .HasColumnType("numeric");

                        b.Property<double>("Ratio")
                            .HasColumnType("numeric");

                        b.HasKey("Id");

                        b.ToTable("readings");

                        b
                            .HasAnnotation("CodoMetis:Pg.Index:0be9bd0cad7cbb2f", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ux_maybe\",\"keys\":[{\"sql\":[\"coalesce(\",{\"col\":\"Maybe\"},\", 0.1)\"],\"desc\":false}],\"unique\":{\"nullsDistinct\":true},\"include\":[],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:1ebc82dbf6f2605f", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_least\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" = 0.0\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:6c54d640b135d2e1", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_tenth\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" = 0.1\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.Index:c83143a96852313a", "{\"$kind\":\"btree\",\"v\":3,\"r\":1,\"name\":\"ix_half\",\"keys\":[{\"column\":\"Id\",\"desc\":false}],\"include\":[],\"where\":[{\"col\":\"Ratio\"},\" > 0.5\"],\"concurrently\":false}")
                            .HasAnnotation("CodoMetis:Pg.RowConstraint:b26e039468e3d24e", "{\"$kind\":\"delete\",\"v\":3,\"r\":1,\"name\":\"rc_tenth\",\"when\":[{\"col\":\"Ratio\"},\" = 0.1\"]}");
                    });
            }
        }
        """";

    private static Action<ModelBuilder> Now(params Func<PgSchema<Density>, IPgDeclaration<Density>>[] more) => modelBuilder =>
    {
        modelBuilder.DeclarePostgres(pg => [pg.RowConstraintFunction()]);
        modelBuilder.Entity<Density>(readings =>
        {
            readings.ToTable("readings").Property(x => x.Id).ValueGeneratedNever();
            readings.Property(x => x.Ratio).HasColumnType("numeric");
            readings.Property(x => x.Maybe).HasColumnType("numeric");
            foreach (var other in typeof(Density).GetProperties().Select(property => property.Name).Except(["Id", "Ratio", "Maybe"])) readings.Ignore(other);
            readings.DeclarePostgres(pg =>
            [
                pg.BTree(x => x.Id, where: x => x.Ratio == 0.1, name: "ix_tenth"),
                pg.DeleteGuard("rc_tenth", when: x => x.Ratio == 0.1),
                pg.Unique(x => x.Maybe ?? 0.1, name: "ux_maybe"),
                pg.BTree(x => x.Id, where: x => x.Ratio > 0.5, name: "ix_half"),
                .. more.Select(declare => declare(pg)),
            ]);
        });
    };

    /// <summary>
    /// The snapshot is read, with the number that is refused now too, since it holds a text and no lambda, and nothing else
    /// in it moves. The model that still has the refused number is not built, and the one its message leads to is no
    /// migration at all.
    /// </summary>
    [TestMethod]
    public void A_snapshot_with_a_number_that_is_refused_now_is_read_and_left()
    {
        static void Provider(DbContextOptionsBuilder<ModelOf> options) => options.UseNpgsql(Contexts.Offline, o => o.UseSchemaKit());

        Assert.ThrowsExactly<NotSupportedException>(() =>
        {
            using var still = Leaving.Context(Provider, Now(pg => pg.BTree(x => x.Id, where: x => x.Ratio == 5E-324, name: "ix_least")));
            _ = Leaving.Own(still);
        });

        // Compared with 0, as the message says, the index is the one there is.
        foreach (var (model, up, down) in new (Action<ModelBuilder>, string[], string[])[]
                 {
                     (Now(), ["DROP INDEX ix_least;"], ["CREATE INDEX ix_least ON readings (\"Id\") WHERE \"Ratio\" = 0.0;"]),
                     (Now(pg => pg.BTree(x => x.Id, where: x => x.Ratio == 0, name: "ix_least")), [], []),
                 })
        {
            using var context = Leaving.Context(Provider, model);
            var answers = Leaving.Ask(context, Snapshots.Compile(Preview7));
            foreach (var answer in answers) Assert.IsNull(answer.Refusal, $"{answer.Way}: {answer.Refusal}");
            CollectionAssert.AreEqual(up, answers[0].Shape.ToList(), string.Join("\n", answers[0].Shape));
            CollectionAssert.AreEqual(down, answers[1].Shape.ToList(), string.Join("\n", answers[1].Shape));
        }
    }

    /// <summary>
    /// What is refused is no value a row holds: Npgsql saves none of them, and the least number as 0. And a record of why the
    /// others are not (#697): the row EF Core saves on .NET 11 and the one a statement has written hold two numbers for 0.1, both
    /// are read as 0.1, and the condition is true of the second alone.
    /// </summary>
    [TestMethod]
    [TestCategory("Integration")]
    public void No_row_holds_what_is_refused_and_two_rows_hold_two_numbers_for_one()
    {
        using var database = new LiveDatabase();
        using (var tables = Context(connection: database.ConnectionString)) tables.Database.EnsureCreated();

        foreach (var none in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 8e28, 1e300 })
        {
            using var context = Context(connection: database.ConnectionString);
            context.Add(new Density { Id = 1, Ratio = none });
            Assert.ThrowsExactly<DbUpdateException>(() => context.SaveChanges(), none.ToString("R"));
        }

        using (var context = Context(connection: database.ConnectionString))
        {
            context.AddRange(new Density { Id = 1, Ratio = double.Epsilon }, new Density { Id = 2, Ratio = 0.1 }, new Density { Id = 3, Ratio = 7.9e28 }, new Density { Id = 4 });
            context.SaveChanges();
        }

        using var connection = database.Open();
        connection.Execute("UPDATE readings SET \"Ratio\" = 0.1 WHERE \"Id\" = 4");
        CollectionAssert.AreEqual(new[] { "0", "0.1000000000000000055511151231", "78999999999999996926548246528", "0.1" }, connection.Column("SELECT \"Ratio\"::text FROM readings ORDER BY \"Id\"").ToArray());
        CollectionAssert.AreEqual(new[] { "4" }, connection.Column($"SELECT \"Id\"::text FROM readings WHERE {Where(x => x.Ratio == 0.1)}").ToArray());
        using (var context = Context(connection: database.ConnectionString))
            CollectionAssert.AreEqual(new[] { 2, 4 }, context.Set<Density>().AsEnumerable().Where(x => x.Ratio == 0.1).Select(x => x.Id).Order().ToArray());
    }
}
